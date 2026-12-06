using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhotoFilter;

/// <summary>One line of a cache segment. <c>k</c> is null for a picture record, <c>root</c> or <c>run</c> otherwise.</summary>
internal sealed class CacheLine
{
    [JsonPropertyName("k")] public string? Kind { get; set; }
    [JsonPropertyName("p")] public string? Path { get; set; }
    [JsonPropertyName("s")] public long Size { get; set; }
    [JsonPropertyName("m")] public long Mtime { get; set; }
    [JsonPropertyName("w")] public int Width { get; set; }
    [JsonPropertyName("h")] public int Height { get; set; }
    [JsonPropertyName("e")] public string? Error { get; set; }
    [JsonPropertyName("mo")] public string? Model { get; set; }
    [JsonPropertyName("f")] public List<CacheFace>? Faces { get; set; }

    [JsonPropertyName("r")] public string? Root { get; set; }

    [JsonPropertyName("at")] public string? At { get; set; }
    [JsonPropertyName("cand")] public int Candidates { get; set; }
    [JsonPropertyName("todo")] public int Todo { get; set; }
    [JsonPropertyName("done")] public int Done { get; set; }
    [JsonPropertyName("sec")] public double Seconds { get; set; }
}

internal sealed class CacheFace
{
    [JsonPropertyName("b")] public float[] Box { get; set; } = [];
    [JsonPropertyName("sc")] public float Score { get; set; }
    [JsonPropertyName("q")] public float Quality { get; set; }
    [JsonPropertyName("e")] public string Embedding { get; set; } = "";
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = false)]
[JsonSerializable(typeof(CacheLine))]
internal sealed partial class CacheJsonContext : JsonSerializerContext
{
}

/// <summary>Progress of the latest index run, for <c>status</c>.</summary>
internal sealed record RunInfo(DateTime AtUtc, int Candidates, int Todo, int Done, double Seconds);

/// <summary>
/// The resumable result store: a folder of append-only <c>segment-NNNNNN.jsonl</c> files. A segment is written to a
/// temporary file and then renamed, and is never changed afterwards, so a crash or Ctrl+C leaves a consistent cache.
/// A later record for the same path replaces an earlier one when the cache is loaded.
/// </summary>
internal sealed class FaceCache : IDisposable
{
    public const int SegmentSize = 1000;
    private static readonly TimeSpan MaxBufferAge = TimeSpan.FromSeconds(60);

    private readonly object _lock = new();
    private readonly Dictionary<string, FileRecord> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _roots = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _protected = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CacheLine> _buffer = [];
    private readonly Semaphore? _writerLock;
    private DateTime _bufferStarted = DateTime.UtcNow;
    private int _nextSegment = 1;

    private FaceCache(string directory, Semaphore? writerLock)
    {
        Directory = directory;
        _writerLock = writerLock;
    }

    public string Directory { get; }

    public int SegmentCount { get; private set; }

    /// <summary>Lines that could not be read (cut off or damaged). They are ignored.</summary>
    public int BadLines { get; private set; }

    public RunInfo? LastRun { get; private set; }

    public IReadOnlyCollection<FileRecord> Files
    {
        get
        {
            lock (_lock)
            {
                return [.. _files.Values];
            }
        }
    }

    public IReadOnlyCollection<string> Roots
    {
        get
        {
            lock (_lock)
            {
                return [.. _roots];
            }
        }
    }

    /// <summary>Photos folders and people folders seen by any command. Result folders must stay away from all of them.</summary>
    public IReadOnlyCollection<string> ProtectedFolders
    {
        get
        {
            lock (_lock)
            {
                return [.. _roots.Concat(_protected)];
            }
        }
    }

    /// <summary>
    /// Opens the cache folder and loads it. With <paramref name="forWrite"/> the folder is created if missing and only
    /// one writer per cache is allowed at a time.
    /// </summary>
    public static FaceCache Open(string directory, bool forWrite)
    {
        var full = Path.GetFullPath(directory);
        if (!System.IO.Directory.Exists(full))
        {
            if (!forWrite)
            {
                throw new UsageException($"The cache folder does not exist: {full}");
            }

            System.IO.Directory.CreateDirectory(full);
        }

        Semaphore? writerLock = null;
        if (forWrite && OperatingSystem.IsWindows())
        {
            // Named after the real folder, so a junction, a subst drive or a share name for the same cache cannot get a second lock.
            var name = "Local\\PhotoFilterCache-" +
                Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(PathGuard.Real(full).ToUpperInvariant())));
            writerLock = new Semaphore(1, 1, name);
            if (!writerLock.WaitOne(0))
            {
                writerLock.Dispose();
                throw new UsageException("Another photofilter run is already using this cache folder.");
            }
        }

        var cache = new FaceCache(full, writerLock);
        try
        {
            cache.Load();
        }
        catch
        {
            cache.Dispose();
            throw;
        }

        return cache;
    }

    /// <summary>
    /// True if the cache holds a finished result for exactly this file version. Failed reads that may succeed later do not
    /// count, final failures count unless <paramref name="retryFailed"/>, and with a <paramref name="modelKey"/> a result of
    /// another face model is stale.
    /// </summary>
    public bool IsCurrent(ScanItem item, string? modelKey = null, bool retryFailed = false)
    {
        lock (_lock)
        {
            if (!_files.TryGetValue(item.Path, out var r) || r.Size != item.Size || r.MtimeTicks != item.MtimeTicks)
            {
                return false;
            }

            if (r.Error is not null)
            {
                return !retryFailed && Failures.IsPermanent(r.Error);
            }

            return modelKey is null || string.Equals(ModelKeys.Key(r.Model), modelKey, StringComparison.Ordinal);
        }
    }

    public FileRecord? Get(string path)
    {
        lock (_lock)
        {
            return _files.GetValueOrDefault(path);
        }
    }

    public void Add(FileRecord record)
    {
        var line = new CacheLine
        {
            Path = record.Path,
            Size = record.Size,
            Mtime = record.MtimeTicks,
            Width = record.Width,
            Height = record.Height,
            Error = record.Error,
            Model = record.Model,
            Faces = record.Error is null
                ? [.. record.Faces.Select(f => new CacheFace
                {
                    Box = [f.X, f.Y, f.W, f.H],
                    Score = f.Score,
                    Quality = f.Quality,
                    Embedding = Embeddings.Encode(f.Embedding),
                })]
                : null,
        };
        lock (_lock)
        {
            _files[record.Path] = record;
            Buffer(line);
        }
    }

    public void AddRoot(string root)
    {
        lock (_lock)
        {
            if (_roots.Add(root))
            {
                Buffer(new CacheLine { Kind = "root", Root = root });
            }
        }
    }

    /// <summary>Records a folder that results must stay away from (for example the people folder).</summary>
    public void AddProtected(string folder)
    {
        lock (_lock)
        {
            if (_protected.Add(folder))
            {
                Buffer(new CacheLine { Kind = "protect", Root = folder });
            }
        }
    }

    public void AddRun(RunInfo run)
    {
        lock (_lock)
        {
            LastRun = run;
            Buffer(new CacheLine
            {
                Kind = "run",
                At = run.AtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                Candidates = run.Candidates,
                Todo = run.Todo,
                Done = run.Done,
                Seconds = run.Seconds,
            });
        }
    }

    /// <summary>Writes everything buffered as one new segment file.</summary>
    public void Flush()
    {
        lock (_lock)
        {
            FlushLocked();
        }
    }

    public void Dispose()
    {
        try
        {
            Flush();
        }
        finally
        {
            if (_writerLock is not null)
            {
                try
                {
                    _writerLock.Release();
                }
                catch (SemaphoreFullException)
                {
                    // never acquired
                }

                _writerLock.Dispose();
            }
        }
    }

    private void Buffer(CacheLine line)
    {
        if (_buffer.Count == 0)
        {
            _bufferStarted = DateTime.UtcNow;
        }

        _buffer.Add(line);
        if (_buffer.Count >= SegmentSize || DateTime.UtcNow - _bufferStarted > MaxBufferAge)
        {
            FlushLocked();
        }
    }

    private void FlushLocked()
    {
        if (_buffer.Count == 0)
        {
            return;
        }

        var text = new StringBuilder();
        foreach (var line in _buffer)
        {
            text.Append(JsonSerializer.Serialize(line, CacheJsonContext.Default.CacheLine)).Append('\n');
        }

        var start = _nextSegment;
        var path = SafeFiles.WriteNewAtomic(Directory, n => SegmentName(start + n - 1), new UTF8Encoding(false).GetBytes(text.ToString()));
        _nextSegment = ParseSegmentNumber(Path.GetFileName(path)) + 1;
        SegmentCount++;
        _buffer.Clear();
    }

    private static string SegmentName(int number) => $"segment-{number:D6}.jsonl";

    private static int ParseSegmentNumber(string name) =>
        int.TryParse(name.AsSpan("segment-".Length, 6), out var n) ? n : 0;

    private void Load()
    {
        var segments = System.IO.Directory.EnumerateFiles(Directory, "segment-*.jsonl")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (var name in segments)
        {
            _nextSegment = Math.Max(_nextSegment, ParseSegmentNumber(name) + 1);
            SegmentCount++;
            using var stream = SafeFiles.OpenRead(Path.Combine(Directory, name));
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? text;
            while ((text = reader.ReadLine()) is not null)
            {
                if (text.Length == 0)
                {
                    continue;
                }

                CacheLine? line;
                try
                {
                    line = JsonSerializer.Deserialize(text, CacheJsonContext.Default.CacheLine);
                }
                catch (JsonException)
                {
                    BadLines++;
                    continue;
                }

                try
                {
                    if (line is null || !Apply(line))
                    {
                        BadLines++;
                    }
                }
                catch (Exception ex) when (ex is NullReferenceException or ArgumentException or InvalidOperationException or FormatException)
                {
                    BadLines++; // a damaged line (for example a null field) is skipped, not fatal
                }
            }
        }
    }

    private bool Apply(CacheLine line)
    {
        switch (line.Kind)
        {
            case null:
                if (string.IsNullOrEmpty(line.Path))
                {
                    return false;
                }

                var faces = new List<FaceRecord>();
                foreach (var f in line.Faces ?? [])
                {
                    var emb = Embeddings.Decode(f.Embedding, 0);
                    if (emb is null || f.Box.Length != 4)
                    {
                        return false;
                    }

                    faces.Add(new FaceRecord
                    {
                        X = f.Box[0], Y = f.Box[1], W = f.Box[2], H = f.Box[3],
                        Score = f.Score, Quality = f.Quality, Embedding = emb,
                    });
                }

                _files[line.Path] = new FileRecord
                {
                    Path = line.Path,
                    Size = line.Size,
                    MtimeTicks = line.Mtime,
                    Width = line.Width,
                    Height = line.Height,
                    Error = line.Error,
                    Model = line.Model,
                    Faces = faces,
                };
                return true;
            case "root":
            case "protect":
                if (string.IsNullOrEmpty(line.Root))
                {
                    return false;
                }

                (line.Kind == "root" ? _roots : _protected).Add(line.Root);
                return true;
            case "run":
                if (DateTime.TryParse(line.At, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var at))
                {
                    LastRun = new RunInfo(at, line.Candidates, line.Todo, line.Done, line.Seconds);
                }

                return true;
            default:
                return true; // a newer kind of line: ignore it
        }
    }
}

/// <summary>Which error codes are final for a file (it will not get better by retrying).</summary>
internal static class Failures
{
    private static readonly HashSet<string> Permanent = new(StringComparer.Ordinal)
    {
        "decode_failed",
        "unsupported_media",
        "request_too_large",
        "not_an_image",
    };

    /// <summary>What a damaged or odd file explains, so a long streak of them is no reason to worry.</summary>
    private static readonly HashSet<string> ExpectedOnDamagedFiles = new(StringComparer.Ordinal)
    {
        "decode_failed",
        "not_an_image",
        "read_failed",
        "request_too_large",
    };

    public static bool IsPermanent(string code) => Permanent.Contains(code);

    public static bool IsExpectedOnDamagedFiles(string code) => ExpectedOnDamagedFiles.Contains(code);
}
