using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Download;

/// <summary>Keeps the PC awake while a download runs (Windows: a system-required power request).</summary>
public interface ISleepBlocker
{
    IDisposable Acquire(string reason);
}

public sealed class DownloadOptions
{
    /// <summary>Sent on every request as "PortalAIHost/&lt;version&gt;". No tokens are ever sent.</summary>
    public string UserAgent { get; set; } = "PortalAIHost/" + HostVersion();

    /// <summary>Waits between network retries; after the last one, <see cref="RetryEvery"/> repeats.</summary>
    public IReadOnlyList<TimeSpan> RetryDelays { get; set; } =
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    public TimeSpan RetryEvery { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Network attempts per part before giving up; null retries until cancelled.</summary>
    public int? MaxAttempts { get; init; }

    public int ParallelParts { get; set; } = 2;
    public long DiskCheckIntervalBytes { get; set; } = 1L << 30;
    public long FixedHeadroomBytes { get; set; } = 2L << 30;
    public double HeadroomFraction { get; set; } = 0.02;
    public int BufferBytes { get; set; } = 1 << 20;
    public bool PreventSleep { get; set; } = true;

    /// <summary>Delay function (replaced in tests).</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    private static string HostVersion()
    {
        var v = typeof(DownloadOptions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(DownloadOptions).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        var plus = v.IndexOf('+', StringComparison.Ordinal);
        return plus > 0 ? v[..plus] : v;
    }
}

/// <summary>Progress of one model (all parts). State: queued, downloading, verifying, done, paused, failed.</summary>
public sealed record DownloadProgress(string ModelId, string State, long BytesDone, long BytesTotal, double? EtaSeconds, string? Message, double? SpeedBytesPerSecond = null);

public class DownloadException(string message, Exception? inner = null) : IOException(message, inner);

public sealed class NotDownloadableException(string message) : DownloadException(message);

public sealed class InsufficientDiskSpaceException(long neededBytes, long freeBytes)
    : DownloadException($"This download needs {neededBytes / 1e9:0.0} GB free; the drive has {freeBytes / 1e9:0.0} GB.")
{
    public long NeededBytes { get; } = neededBytes;
    public long FreeBytes { get; } = freeBytes;
}

/// <summary>The drive filled up while writing; the download is paused and can resume when space is freed.</summary>
public sealed class DiskFullException(IOException inner)
    : DownloadException("The drive is full; the download is paused. Free some space and resume.", inner);

/// <summary>The file failed its hash twice (once after a restart from zero): "file damaged at source".</summary>
public sealed class ModelFileDamagedException(string fileName)
    : DownloadException($"'{fileName}' is damaged at the source (hash mismatch twice).");

internal sealed class ResumeState
{
    public string Url { get; set; } = "";
    public long Size { get; init; }
    public string Sha256 { get; set; } = "";
    public string? Etag { get; init; }
    public long BytesDone { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(ResumeState))]
internal sealed partial class DownloadJsonContext : JsonSerializerContext;

/// <summary>
/// Resumable downloader for 60-250 GB models. Each part of a split GGUF is its own resumable unit, written to a
/// host-created ".part" file (via the store) with a ".part.json" sidecar, hashed incrementally, and committed into
/// place only when its SHA-256 matches the catalogue. Cancelling the token pauses (the part stays for resume);
/// <see cref="CancelAsync"/> discards an unfinished download.
/// </summary>
public sealed class ModelDownloader
{
    private readonly HttpClient _http;
    private readonly IModelStoreWriter _store;
    private readonly IDiskInfo _disk;
    private readonly DownloadOptions _options;
    private readonly ISleepBlocker? _sleep;
    private readonly ConcurrentDictionary<string, Lazy<Task<StoredModel>>> _active = new(StringComparer.Ordinal);

    public ModelDownloader(HttpClient http, IModelStoreWriter store, IDiskInfo? disk = null, DownloadOptions? options = null, ISleepBlocker? sleep = null)
    {
        _http = http;
        _store = store;
        _disk = disk ?? SystemDiskInfo.Instance;
        _options = options ?? new DownloadOptions();
        _sleep = sleep;
    }

    /// <summary>
    /// Downloads (or resumes) a model. Only one download per model runs at a time: a second call for the same model
    /// on this downloader joins the running one (its token only stops its own wait), and the store refuses a second
    /// downloader on the same model.
    /// </summary>
    public async Task<StoredModel> DownloadAsync(CatalogueEntry entry, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (!entry.IsDownloadable)
        {
            throw new NotDownloadableException($"'{entry.Id}' has no pinned commit or verified hashes in the catalogue.");
        }

        var mine = new Lazy<Task<StoredModel>>(() => RunAsync(entry, progress, ct));
        var running = _active.GetOrAdd(entry.Id, mine);
        if (!ReferenceEquals(running, mine))
        {
            return await running.Value.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {
            return await mine.Value.ConfigureAwait(false);
        }
        finally
        {
            _active.TryRemove(new KeyValuePair<string, Lazy<Task<StoredModel>>>(entry.Id, mine));
        }
    }

    private async Task<StoredModel> RunAsync(CatalogueEntry entry, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        await Task.Yield();
        using var session = _store.AcquireDownload(entry.Id);
        await _store.EnsureModelAsync(entry.Id, entry.DisplayName, entry.Kind, entry.Engine, ct).ConfigureAwait(false);
        var stored = await _store.GetAsync(entry.Id, ct).ConfigureAwait(false);
        var rawPending = entry.Files
            .Where(f => stored?.Files.FirstOrDefault(s => s.Name == f.Name) is not { State: not StoredFileState.Partial })
            .ToList();
        var pending = rawPending.Count > 1
            ? SplitGguf.OrderFiles(rawPending, f => f.Name)
            : rawPending;

        var total = entry.TotalBytes;
        long alreadyThere = total - pending.Sum(f => f.Size);
        foreach (var f in pending)
        {
            var partial = stored?.Files.FirstOrDefault(s => s.Name == f.Name);
            alreadyThere += Math.Min(partial?.SizeBytes ?? 0, f.Size);
        }

        var tracker = new ProgressTracker(entry.Id, total, alreadyThere, progress);
        CheckDisk(total - alreadyThere);

        using var awake = _options.PreventSleep ? _sleep?.Acquire($"Downloading {entry.DisplayName}") : null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var parallel = new SemaphoreSlim(Math.Max(1, _options.ParallelParts));
        tracker.Report("downloading");
        try
        {
            var tasks = pending.Select(async f =>
            {
                await parallel.WaitAsync(linked.Token).ConfigureAwait(false);
                try
                {
                    await DownloadPartAsync(entry, f, tracker, linked.Token).ConfigureAwait(false);
                }
                catch
                {
                    await linked.CancelAsync().ConfigureAwait(false);
                    throw;
                }
                finally
                {
                    parallel.Release();
                }
            }).ToList();
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            tracker.Report("paused");
            throw;
        }
        catch (Exception ex) when (ex is InsufficientDiskSpaceException or DiskFullException)
        {
            tracker.Report("paused", ex.Message);
            throw;
        }
        catch (Exception ex)
        {
            tracker.Report("failed", ex.Message);
            throw;
        }

        tracker.Report("done");
        return (await _store.GetAsync(entry.Id, ct).ConfigureAwait(false))!;
    }

    /// <summary>Discards an unfinished download (its .part files and finished parts). Finished models are refused.</summary>
    public async Task CancelAsync(string modelId, CancellationToken ct)
    {
        var model = await _store.GetAsync(modelId, ct).ConfigureAwait(false);
        if (model is null)
        {
            return;
        }

        if (model.IsComplete || model.Origin != ModelOrigin.Catalogue)
        {
            throw new InvalidOperationException($"'{modelId}' is not an unfinished download; use Remove.");
        }

        await _store.RemoveAsync(modelId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks before a start that the drive has room for what is still missing (plus headroom), so the window
    /// can say so at once. Throws <see cref="InsufficientDiskSpaceException"/>; reads only, changes nothing.
    /// </summary>
    public async Task CheckSpaceAsync(CatalogueEntry entry, CancellationToken ct)
    {
        var stored = await _store.GetAsync(entry.Id, ct).ConfigureAwait(false);
        long alreadyThere = 0;
        foreach (var f in entry.Files)
        {
            var s = stored?.Files.FirstOrDefault(x => x.Name == f.Name);
            alreadyThere += s is null ? 0 : s.State == StoredFileState.Partial ? Math.Min(s.SizeBytes, f.Size) : f.Size;
        }

        CheckDisk(entry.TotalBytes - alreadyThere);
    }

    private void CheckDisk(long remaining)
    {
        var needed = remaining + (long)(remaining * _options.HeadroomFraction) + _options.FixedHeadroomBytes;
        var free = _disk.GetFreeBytes(_store.Location.Path);
        if (free < needed)
        {
            throw new InsufficientDiskSpaceException(needed, free);
        }
    }

    private async Task DownloadPartAsync(CatalogueEntry entry, CatalogueFile file, ProgressTracker tracker, CancellationToken ct)
    {
        var adopted = await _store.TryAdoptExistingAsync(entry.Id, file.Name, file.Sha256, file.Size, ct).ConfigureAwait(false);
        if (adopted is not null)
        {
            return; // already in place (for example renamed just before a crash); counted as done
        }

        var restartedFromZero = false;
        while (true)
        {
            var partPath = await _store.BeginFileAsync(entry.Id, file.Name, ct).ConfigureAwait(false);
            var hash = await TransferWithRetriesAsync(entry.Id, file, partPath, tracker, ct).ConfigureAwait(false);
            if (string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                await _store.CommitFileAsync(entry.Id, partPath, hash, ct).ConfigureAwait(false);
                return;
            }

            // Hash mismatch: delete our own .part, retry once from zero, then stop.
            tracker.Add(-file.Size);
            await _store.DiscardPartAsync(entry.Id, partPath, ct).ConfigureAwait(false);
            if (restartedFromZero)
            {
                await _store.ForgetIfEmptyAsync(entry.Id, ct).ConfigureAwait(false);
                throw new ModelFileDamagedException(file.Name);
            }

            restartedFromZero = true;
        }
    }

    private async Task<string> TransferWithRetriesAsync(
        string modelId, CatalogueFile file, string partPath, ProgressTracker tracker, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await TransferOnceAsync(modelId, file, partPath, tracker, ct).ConfigureAwait(false);
            }
            catch (IOException io) when (IsDiskFull(io))
            {
                throw new DiskFullException(io);
            }
            catch (IOException io) when (IsSharingViolation(io))
            {
                throw new DownloadException($"'{file.Name}' is in use by another program; the download stopped.", io);
            }
            catch (Exception ex) when (IsRetryable(ex) && !ct.IsCancellationRequested)
            {
                if (_options.MaxAttempts is { } max && attempt >= max)
                {
                    throw new DownloadException($"Download of '{file.Name}' kept failing: {ex.Message}", ex);
                }

                var delay = attempt <= _options.RetryDelays.Count ? _options.RetryDelays[attempt - 1] : _options.RetryEvery;
                tracker.Report("downloading", $"Connection problem, retrying in {delay.TotalSeconds:0} s");
                await _options.Delay(delay, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Network trouble is retried. Store safety refusals, a full disk, sharing violations and download errors are
    /// final and reported.
    /// </summary>
    public static bool IsRetryable(Exception ex) => ex switch
    {
        DownloadException or StoreSafetyException or StoreRefusedException => false,
        IOException io when IsDiskFull(io) || IsSharingViolation(io) => false,
        HttpRequestException h => h.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            || (int?)h.StatusCode >= 500,
        TaskCanceledException => true, // HttpClient timeout (the caller's token is checked separately)
        IOException => true,
        _ => false,
    };

    private static bool IsWin32(IOException e, params int[] codes) =>
        ((uint)e.HResult >> 16) == 0x8007 && codes.Contains(e.HResult & 0xFFFF);

    /// <summary>ERROR_DISK_FULL (112) or ERROR_HANDLE_DISK_FULL (39).</summary>
    public static bool IsDiskFull(IOException e) => IsWin32(e, 0x70, 0x27);

    /// <summary>ERROR_SHARING_VIOLATION (32) or ERROR_LOCK_VIOLATION (33).</summary>
    public static bool IsSharingViolation(IOException e) => IsWin32(e, 0x20, 0x21);

    private async Task<string> TransferOnceAsync(
        string modelId, CatalogueFile file, string partPath, ProgressTracker tracker, CancellationToken ct)
    {
        var url = file.Urls[0];
        var state = await ReadStateAsync(modelId, partPath, ct).ConfigureAwait(false);
        var length = new FileInfo(partPath).Length;
        if (state is not null && (state.Size != file.Size || !string.Equals(state.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase)))
        {
            state = null;
            await ResetAsync(modelId, partPath, length, tracker, ct).ConfigureAwait(false);
            length = 0;
        }

        if (length > file.Size)
        {
            await ResetAsync(modelId, partPath, length, tracker, ct).ConfigureAwait(false);
            length = 0;
        }

        // Only bytes the sidecar vouches for were flushed to disk; anything after them may be lost or zeroed by a
        // power cut, so the store-issued .part is shortened to that point (no sidecar: nothing is vouched for).
        var durable = Math.Min(length, state?.BytesDone ?? 0);
        if (durable < length)
        {
            tracker.Add(-(length - durable));
            await _store.TruncatePartAsync(modelId, partPath, durable, ct).ConfigureAwait(false);
            length = durable;
        }

        // Re-hash the existing prefix so the final hash covers every byte on disk.
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (length > 0)
        {
            await HashPrefixAsync(partPath, length, sha, ct).ConfigureAwait(false);
        }

        if (length == file.Size)
        {
            return Convert.ToHexStringLower(sha.GetHashAndReset());
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Clear();
        request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
        if (length > 0)
        {
            request.Headers.Range = new RangeHeaderValue(length, null);
            if (state?.Etag is { } etag && EntityTagHeaderValue.TryParse(etag, out var tag))
            {
                request.Headers.IfRange = new RangeConditionHeaderValue(tag);
            }
        }

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            await ResetAsync(modelId, partPath, length, tracker, ct).ConfigureAwait(false);
            throw new IOException("Server refused the resume range; restarting the part.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            if (code is 408 or 429 || code >= 500)
            {
                throw new HttpRequestException($"Server returned {code}.", null, response.StatusCode);
            }

            throw new DownloadException($"Server returned {code} for '{file.Name}'.");
        }

        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.From != length || (range.Length is { } len && len != file.Size))
            {
                throw new DownloadException($"Server sent an unexpected range for '{file.Name}'.");
            }
        }
        else
        {
            // 200: full body (resource changed or range ignored). Start this part again from zero.
            if (length > 0)
            {
                await ResetAsync(modelId, partPath, length, tracker, ct).ConfigureAwait(false);
                sha.GetHashAndReset();
                length = 0;
            }

            if (response.Content.Headers.ContentLength is { } cl && cl != file.Size)
            {
                throw new DownloadException($"'{file.Name}' is {cl} bytes at the source; the catalogue says {file.Size}.");
            }
        }

        var etagOut = response.Headers.ETag?.ToString();
        await WriteStateAsync(modelId, partPath, url, file, etagOut, length, ct).ConfigureAwait(false);

        await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        // Re-checked through the store on every attempt: marker, no links on the way, one hard link, same file ID.
        await using var output = await _store.OpenPartForWriteAsync(modelId, partPath, _options.BufferBytes, ct).ConfigureAwait(false);
        output.Seek(length, SeekOrigin.Begin);
        var buffer = new byte[_options.BufferBytes];
        var sinceCheck = 0L;
        int n;
        try
        {
            while ((n = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (length + n > file.Size)
                {
                    throw new DownloadException($"'{file.Name}' is larger at the source than the catalogue says.");
                }

                await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                sha.AppendData(buffer, 0, n);
                length += n;
                sinceCheck += n;
                tracker.Add(n);
                if (sinceCheck >= _options.DiskCheckIntervalBytes)
                {
                    sinceCheck = 0;
                    await output.FlushAsync(ct).ConfigureAwait(false);
                    output.Flush(flushToDisk: true); // durable before the sidecar vouches for it
                    await WriteStateAsync(modelId, partPath, url, file, etagOut, length, ct).ConfigureAwait(false);
                    CheckDisk(tracker.Total - tracker.Done);
                }
            }
        }
        catch
        {
            // Pause, cut connection or error: make what was written durable and record it, so a resume (even after
            // a power cut) starts from a flushed point. Best effort; the original error is what is reported.
            try
            {
                await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
                await WriteStateAsync(modelId, partPath, url, file, etagOut, length, CancellationToken.None).ConfigureAwait(false);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            throw;
        }

        await output.FlushAsync(ct).ConfigureAwait(false);
        output.Flush(flushToDisk: true);
        if (length != file.Size)
        {
            await WriteStateAsync(modelId, partPath, url, file, etagOut, length, ct).ConfigureAwait(false);
            throw new IOException($"Connection closed after {length} of {file.Size} bytes.");
        }

        tracker.Report("verifying");
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private async Task ResetAsync(string modelId, string partPath, long length, ProgressTracker tracker, CancellationToken ct)
    {
        tracker.Add(-length);
        await _store.ResetPartAsync(modelId, partPath, ct).ConfigureAwait(false);
    }

    private static async Task HashPrefixAsync(string path, long length, IncrementalHash sha, CancellationToken ct)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20, useAsync: true);
        var buffer = new byte[1 << 20];
        var left = length;
        while (left > 0)
        {
            var n = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), ct).ConfigureAwait(false);
            if (n == 0)
            {
                throw new IOException("Partial file shrank while resuming.");
            }

            sha.AppendData(buffer, 0, n);
            left -= n;
        }
    }

    private async Task<ResumeState?> ReadStateAsync(string modelId, string partPath, CancellationToken ct)
    {
        var json = await _store.ReadResumeStateAsync(modelId, partPath, ct).ConfigureAwait(false);
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, DownloadJsonContext.Default.ResumeState);
        }
        catch (JsonException)
        {
            return null; // a damaged sidecar only costs the ETag; the prefix is re-hashed anyway
        }
    }

    private Task WriteStateAsync(string modelId, string partPath, string url, CatalogueFile file, string? etag, long done, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(
            new ResumeState { Url = url, Size = file.Size, Sha256 = file.Sha256, Etag = etag, BytesDone = done },
            DownloadJsonContext.Default.ResumeState);
        return _store.WriteResumeStateAsync(modelId, partPath, json, ct);
    }

    private sealed class ProgressTracker(string modelId, long total, long initial, IProgress<DownloadProgress>? progress)
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly long _startDone = initial;
        private long _done = initial;
        private long _lastReportTicks;
        private long _lastSpeedBytes = initial;
        private double _lastSpeedSeconds;
        private double _emaBytesPerSec;

        public long Total => total;
        public long Done => Interlocked.Read(ref _done);

        public void Add(long bytes)
        {
            Interlocked.Add(ref _done, bytes);
            var now = _clock.ElapsedMilliseconds;
            if (now - Interlocked.Read(ref _lastReportTicks) >= 250)
            {
                Interlocked.Exchange(ref _lastReportTicks, now);
                Report("downloading");
            }
        }

        public void Report(string state, string? message = null)
        {
            var done = Done;
            var seconds = _clock.Elapsed.TotalSeconds;
            var dt = seconds - _lastSpeedSeconds;
            if (dt >= 0.5 && done >= _lastSpeedBytes)
            {
                var instant = (done - _lastSpeedBytes) / dt;
                _emaBytesPerSec = _emaBytesPerSec <= 0 ? instant : (0.3 * instant) + (0.7 * _emaBytesPerSec);
                _lastSpeedBytes = done;
                _lastSpeedSeconds = seconds;
            }

            var rate = _emaBytesPerSec > 0 ? _emaBytesPerSec : (seconds > 0.5 && done > _startDone ? (done - _startDone) / seconds : 0);
            double? eta = rate > 0 ? Math.Max(0, (total - done) / rate) : null;
            double? speed = state is "downloading" && rate > 0 ? rate : null;
            progress?.Report(new DownloadProgress(modelId, state, done, total, eta, message, speed));
        }
    }
}
