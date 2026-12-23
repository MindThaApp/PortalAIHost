using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Generation;

/// <summary>
/// One job of the store: who owns it, its state, the last snapshot the API showed (never prompt text), the finished file
/// of a succeeded job, and, only while the job is queued, the request needed to queue it again after a restart.
/// </summary>
public sealed class StoredJob
{
    public required string Id { get; init; }

    /// <summary>One of the <see cref="GenerationJobStore"/> kind words.</summary>
    public required string Kind { get; init; }
    public required string AppId { get; init; }
    public required string DeviceId { get; init; }
    public required string State { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? ErrorCode { get; set; }

    /// <summary>The job as GET showed it (a <c>GenerationJob</c> object). Holds no prompt text.</summary>
    public JsonObject? Snapshot { get; set; }

    /// <summary>The finished file of a succeeded job (in the Host's own output folder).</summary>
    public string? ResultPath { get; set; }

    /// <summary>Only while queued: the request, to queue the job again after a restart. Dropped once the job starts.</summary>
    public JsonNode? Rerun { get; set; }

    /// <summary>The app's own id for the job, and a hash of the request it came with (to tell a repeat from a different job).</summary>
    public string? ClientRef { get; set; }
    public string? ClientRefHash { get; set; }

    /// <summary>
    /// Set before a cloud job is sent: the backend, the provider's job id once it is known, and the clip's size. A record that is
    /// still open and has this may have been charged, so it is never started again.
    /// </summary>
    public JsonObject? Cloud { get; set; }

    /// <summary>The user or the owner has dealt with a cloud job whose end is not known. Until then its record is kept.</summary>
    public bool Settled { get; set; }

    internal StoredJob Clone() => new()
    {
        Id = Id, Kind = Kind, AppId = AppId, DeviceId = DeviceId, State = State, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt,
        ErrorCode = ErrorCode, Snapshot = Snapshot?.DeepClone() as JsonObject, ResultPath = ResultPath, Rerun = Rerun?.DeepClone(),
        ClientRef = ClientRef, ClientRefHash = ClientRefHash, Cloud = Cloud?.DeepClone() as JsonObject, Settled = Settled,
    };
}

/// <summary>A <c>client_ref</c> that was used: kept longer than the job itself, so a late repeat is refused and not started.</summary>
public sealed record UsedClientRef(string Ref, string AppId, string DeviceId, string JobId, string Hash, DateTimeOffset At);

/// <summary>
/// The Host's record of image, video and image upscale jobs, so they outlive a restart (docs/api-v1.md, "Jobs across a
/// restart"). One JSON file in the Host's own data folder, written whole to a temp file that then replaces it
/// (<see cref="AtomicFile"/>), so a crash or failed write leaves the previous version. Only this file is ever written;
/// a file it cannot read is renamed aside under a new unique name, never deleted. Pruning removes only records of this
/// store: finished jobs older than <see cref="Retention"/>, then the oldest finished ones over the count and size caps.
/// Video upscales keep their own records (jobs\upscale) and are not stored here.
/// </summary>
public sealed class GenerationJobStore
{
    public const string FileName = "generation-jobs.json";
    public const int FormatVersion = 1;

    public const string KindImage = "image";
    public const string KindVideo = "video";
    public const string KindImageUpscale = "image_upscale";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, StoredJob> _records = new(StringComparer.Ordinal);
    private readonly Dictionary<(string AppId, string DeviceId, string Ref), UsedClientRef> _refs = [];
    private bool _loaded;
    private bool _triedToLoad;
    private string? _lastLoadProblem;
    private bool _writeFailureLogged;

    public GenerationJobStore(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    public string Path { get; }

    /// <summary>How long a finished job stays readable after it ended.</summary>
    public TimeSpan Retention { get; init; } = TimeSpan.FromHours(24);

    /// <summary>How long a used <c>client_ref</c> is known after its job last changed.</summary>
    public TimeSpan RefRetention { get; init; } = TimeSpan.FromDays(30);

    /// <summary>Most used refs of one app on one device, and of all together. When full, a new one is refused: none is forgotten early.</summary>
    public int MaxRefsPerApp { get; init; } = 2000;
    public int MaxRefs { get; init; } = 20_000;

    /// <summary>Most records kept; the oldest finished ones go first.</summary>
    public int MaxRecords { get; init; } = 1000;

    /// <summary>Largest store file written; the oldest finished records go first, then queued jobs lose their re-run request.</summary>
    public int MaxFileBytes { get; init; } = 4 << 20;

    /// <summary>A request larger than this (for example an inline picture) is not kept: that job cannot be queued again.</summary>
    public int MaxRerunBytes { get; init; } = 64 << 10;

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Host log sink (never prompt text or job content).</summary>
    public Action<string>? Log { get; init; }

    /// <summary>Tests: called inside the temp-file write, after half the bytes; throwing aborts the write.</summary>
    internal Action? WriteFault { get; set; }

    /// <summary>
    /// Reads the file once. A missing file is an empty store; a file that cannot be read or is not this format is
    /// renamed aside (unique name), logged once, and the store starts empty. Never throws.
    /// </summary>
    public IReadOnlyList<StoredJob> Load()
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            return [.. _records.Values.Select(r => r.Clone())];
        }
    }

    /// <summary>False while the file on disk could not be read: what it holds is not known, and nothing is written.</summary>
    public bool IsLoaded
    {
        get
        {
            lock (_lock)
            {
                return _loaded;
            }
        }
    }

    // It is tried again and again: each problem is logged once.
    private void LogLoadProblem(string text)
    {
        if (_lastLoadProblem != text)
        {
            _lastLoadProblem = text;
            Log?.Invoke(text);
        }
    }

    // A write never starts from an unread file: the records already on disk are kept. A file another program holds is tried
    // again at the next call; until it was read, nothing is written.
    private void EnsureLoadedLocked()
    {
        if (!_loaded)
        {
            _loaded = LoadLocked();
        }
    }

    /// <summary>False when the file is there but could neither be read nor set aside.</summary>
    private bool LoadLocked()
    {
        byte[] bytes;
        var attempts = _triedToLoad ? 1 : 5; // at the start a scanner may hold the file for a moment
        _triedToLoad = true;
        try
        {
            if (!File.Exists(Path))
            {
                return true;
            }

            var length = new FileInfo(Path).Length;
            if (length > ((long)MaxFileBytes * 2) + (MaxRefs * 1024L))
            {
                return SetAside("too large");
            }

            bytes = ReadFile(attempts);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogLoadProblem("Job store not readable: " + e.GetType().Name);
            return false; // Left in place: it may be readable next time, and it is never written over while unread.
        }

        try
        {
            var root = JsonNode.Parse(bytes) as JsonObject;
            if (root is null || (int?)root["version"] != FormatVersion || root["jobs"] is not JsonArray jobs)
            {
                return SetAside("unknown format");
            }

            var read = new List<StoredJob>();
            foreach (var node in jobs)
            {
                if (FromNode(node as JsonObject) is { } job)
                {
                    read.Add(job);
                }
            }

            var refs = (root["refs"] as JsonArray ?? new JsonArray()).Select(n => RefFromNode(n as JsonObject)).OfType<UsedClientRef>().ToList();

            // What was kept in memory while the file could not be read is newer.
            read.ForEach(job => _records.TryAdd(job.Id, job));
            refs.ForEach(used => _refs.TryAdd((used.AppId, used.DeviceId, used.Ref), used));
            foreach (var job in read)
            {
                if (job is { ClientRef: { } own, ClientRefHash: { } hash })
                {
                    _refs.TryAdd((job.AppId, job.DeviceId, own), new UsedClientRef(own, job.AppId, job.DeviceId, job.Id, hash, job.UpdatedAt));
                }
            }

            return true;
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or InvalidCastException or ArgumentException)
        {
            return SetAside("not readable");
        }
    }

    private byte[] ReadFile(int attempts)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(Path);
            }
            catch (IOException) when (attempt < attempts)
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }

    private bool SetAside(string why)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path)!;
            var stamp = Time.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var target = AtomicFile.UniquePath(dir, System.IO.Path.GetFileNameWithoutExtension(Path) + ".unreadable-" + stamp + ".json");
            File.Move(Path, target, overwrite: false); // Kept for a look by hand; a new store starts beside it.
            Log?.Invoke("Job store set aside (" + why + "); starting empty.");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogLoadProblem("Job store set aside failed: " + e.GetType().Name);
            return false;
        }
    }

    /// <summary>A copy of one record, or null.</summary>
    public StoredJob? Get(string id)
    {
        lock (_lock)
        {
            return _records.TryGetValue(id, out var r) ? r.Clone() : null;
        }
    }

    /// <summary>What this app and device used the ref for, or null. Its job may be gone already.</summary>
    public UsedClientRef? FindClientRef(string appId, string deviceId, string clientRef)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            return _refs.GetValueOrDefault((appId, deviceId, clientRef));
        }
    }

    /// <summary>False when no further ref of this app and device can be remembered.</summary>
    public bool HasRoomForClientRef(string appId, string deviceId)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            Prune();
            return _refs.Count < MaxRefs && _refs.Keys.Count(k => k.AppId == appId && k.DeviceId == deviceId) < MaxRefsPerApp;
        }
    }

    /// <summary>Drops a record that was never started because it could not be written.</summary>
    public void Forget(string id)
    {
        lock (_lock)
        {
            _records.Remove(id);
            foreach (var key in _refs.Where(e => e.Value.JobId == id).Select(e => e.Key).ToList())
            {
                _refs.Remove(key);
            }
        }
    }

    /// <summary>
    /// Adds or replaces a record (a copy is kept), prunes and writes the file. Write failures are logged, never thrown: false
    /// means the record is in memory only.
    /// </summary>
    public bool Put(StoredJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        lock (_lock)
        {
            EnsureLoadedLocked();
            var copy = job.Clone();
            if (copy.State != Contracts.GenerationJobStates.Queued)
            {
                copy.Rerun = null; // The request (with any prompt) is kept only while it is needed.
            }
            else if (copy.Rerun is { } rerun && Encoding.UTF8.GetByteCount(rerun.ToJsonString()) > MaxRerunBytes)
            {
                copy.Rerun = null;
            }

            if (copy.ClientRef is { } taken && _refs.TryGetValue((copy.AppId, copy.DeviceId, taken), out var other) && other.JobId != copy.Id)
            {
                return false; // the file was only read now, and it holds an earlier job with this ref: that one stays
            }

            _records[copy.Id] = copy;
            if (copy is { ClientRef: { } used, ClientRefHash: { } hash })
            {
                _refs[(copy.AppId, copy.DeviceId, used)] = new UsedClientRef(used, copy.AppId, copy.DeviceId, copy.Id, hash, Time.GetUtcNow());
            }

            return SaveLocked();
        }
    }

    /// <summary>Several records in one write (the start-up pass).</summary>
    public void PutAll(IEnumerable<StoredJob> jobs)
    {
        lock (_lock)
        {
            EnsureLoadedLocked();
            foreach (var job in jobs)
            {
                var copy = job.Clone();
                if (copy.State != Contracts.GenerationJobStates.Queued)
                {
                    copy.Rerun = null;
                }

                _records[copy.Id] = copy;
            }

            SaveLocked();
        }
    }

    private bool SaveLocked()
    {
        if (!_loaded)
        {
            return false; // The file on disk was never read: writing now would lose what it holds.
        }

        Prune();
        var refs = RefNodes();
        var limit = MaxFileBytes + (refs is null ? 0 : Encoding.UTF8.GetByteCount(refs.ToJsonString())); // refs never push a job out
        var bytes = Serialize();
        while (bytes.Length > limit && DropOne())
        {
            bytes = Serialize();
        }

        var fault = WriteFault;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                AtomicFile.Write(Path, stream =>
                {
                    if (fault is null)
                    {
                        stream.Write(bytes);
                        return;
                    }

                    stream.Write(bytes, 0, bytes.Length / 2);
                    fault();
                    stream.Write(bytes, bytes.Length / 2, bytes.Length - (bytes.Length / 2));
                });
                _writeFailureLogged = false;
                return true;
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(25 * attempt); // Briefly held open by a reader (for example a virus scanner): try again.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // The previous file stays whole; the next write carries every record.
                if (!_writeFailureLogged)
                {
                    _writeFailureLogged = true;
                    Log?.Invoke("Job store not written: " + e.GetType().Name);
                }

                return false;
            }
        }
    }

    // Which finished record goes first: the plain ones, then those an app may still ask for by its ref, the paid ones last.
    private static int Worth(StoredJob r) => r.ClientRef is null ? 0 : r.Cloud is null ? 1 : 2;

    /// <summary>Finished records past the retention go, then the oldest finished ones over the count cap.</summary>
    private void Prune()
    {
        var now = Time.GetUtcNow();
        foreach (var r in _records.Values.Where(r => MayGo(r) && now - r.UpdatedAt > Retention).ToList())
        {
            _records.Remove(r.Id);
        }

        foreach (var (key, used) in _refs.Where(e => now - e.Value.At > RefRetention && !_records.ContainsKey(e.Value.JobId)).ToList())
        {
            _refs.Remove(key);
        }

        var over = _records.Count - MaxRecords;
        if (over > 0)
        {
            foreach (var r in _records.Values.Where(MayGo).OrderBy(Worth).ThenBy(r => r.UpdatedAt).Take(over).ToList())
            {
                _records.Remove(r.Id);
            }
        }
    }

    // Over the size cap: the oldest finished record goes; with none left, the largest re-run request is dropped.
    private bool DropOne()
    {
        if (_records.Values.Where(MayGo).OrderBy(Worth).ThenBy(r => r.UpdatedAt).FirstOrDefault() is { } oldest)
        {
            _records.Remove(oldest.Id);
            return true;
        }

        if (_records.Values.Where(r => r.Rerun is not null).OrderByDescending(r => r.Rerun!.ToJsonString().Length).FirstOrDefault() is { } big)
        {
            big.Rerun = null;
            return true;
        }

        return false;
    }

    private static bool IsFinal(StoredJob r) => Contracts.GenerationJobStates.IsFinal(r.State);

    // A paid job whose end nobody knows stays until somebody has dealt with it.
    private static bool MayGo(StoredJob r) => IsFinal(r) && (r.Settled || r.ErrorCode != Contracts.ErrorCodes.CloudJobUnknown);

    private byte[] Serialize()
    {
        var jobs = new JsonArray();
        foreach (var r in _records.Values.OrderBy(r => r.CreatedAt))
        {
            jobs.Add((JsonNode)ToNode(r));
        }

        var root = new JsonObject { ["version"] = FormatVersion, ["jobs"] = jobs };
        if (RefNodes() is { } refs)
        {
            root["refs"] = refs;
        }

        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    private JsonArray? RefNodes() => _refs.Count == 0 ? null : new JsonArray([.. _refs.Values.Select(u => (JsonNode)new JsonObject
    {
        ["ref"] = u.Ref,
        ["app_id"] = u.AppId,
        ["device_id"] = u.DeviceId,
        ["job_id"] = u.JobId,
        ["hash"] = u.Hash,
        ["at"] = u.At.ToString("O", CultureInfo.InvariantCulture),
    })]);

    private static UsedClientRef? RefFromNode(JsonObject? o) =>
        o is not null && (string?)o["ref"] is { } used && (string?)o["app_id"] is { } appId && (string?)o["device_id"] is { } deviceId && (string?)o["job_id"] is { } jobId &&
        (string?)o["hash"] is { } hash && (string?)o["at"] is { } at
            ? new UsedClientRef(used, appId, deviceId, jobId, hash, DateTimeOffset.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))
            : null;

    private static JsonObject ToNode(StoredJob r)
    {
        var inv = CultureInfo.InvariantCulture;
        return new JsonObject
        {
            ["id"] = r.Id,
            ["kind"] = r.Kind,
            ["app_id"] = r.AppId,
            ["device_id"] = r.DeviceId,
            ["state"] = r.State,
            ["created_at"] = r.CreatedAt.ToString("O", inv),
            ["updated_at"] = r.UpdatedAt.ToString("O", inv),
            ["error_code"] = r.ErrorCode,
            ["result_path"] = r.ResultPath,
            ["snapshot"] = r.Snapshot?.DeepClone(),
            ["rerun"] = r.Rerun?.DeepClone(),
            ["client_ref"] = r.ClientRef,
            ["client_ref_hash"] = r.ClientRefHash,
            ["cloud"] = r.Cloud?.DeepClone(),
            ["settled"] = r.Settled ? true : null,
        };
    }

    private static StoredJob? FromNode(JsonObject? o)
    {
        if (o is null || (string?)o["id"] is not { Length: > 0 } id || (string?)o["kind"] is not ({ } kind and (KindImage or KindVideo or KindImageUpscale))
            || (string?)o["state"] is not { Length: > 0 } state || (string?)o["app_id"] is not { } appId || (string?)o["device_id"] is not { } deviceId)
        {
            return null; // Not a record of this store: skipped, never acted on.
        }

        var inv = CultureInfo.InvariantCulture;
        var created = DateTimeOffset.Parse((string?)o["created_at"] ?? "", inv, DateTimeStyles.RoundtripKind);
        return new StoredJob
        {
            Id = id,
            Kind = kind,
            AppId = appId,
            DeviceId = deviceId,
            State = state,
            CreatedAt = created,
            UpdatedAt = (string?)o["updated_at"] is { } u ? DateTimeOffset.Parse(u, inv, DateTimeStyles.RoundtripKind) : created,
            ErrorCode = (string?)o["error_code"],
            ResultPath = (string?)o["result_path"],
            Snapshot = o["snapshot"]?.DeepClone() as JsonObject,
            Rerun = o["rerun"]?.DeepClone(),
            ClientRef = (string?)o["client_ref"],
            ClientRefHash = (string?)o["client_ref_hash"],
            Cloud = o["cloud"]?.DeepClone() as JsonObject,
            Settled = (bool?)o["settled"] == true,
        };
    }
}
