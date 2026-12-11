using System.Globalization;
using System.Text.Json;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Dashboard;

/// <summary>
/// The dashboard's numbers, one small file per local day under <c>&lt;data&gt;\dashboard-stats\yyyy-MM-dd.json</c>.
/// Local only and bounded: sums and counts per (model, kind), model ids, kinds and fixed error codes, never any
/// prompt, answer, file name or other content (<see cref="DashboardRules"/> decides what may be stored). Retention is
/// 30, 90 (default) or 365 days; a daily file, the number of model rows and the whole folder have hard caps (oldest
/// days go first). Writes are atomic (<see cref="AtomicFile"/>) and debounced: changes stay in memory and a tick or
/// <see cref="Flush"/> writes them. Mirrors <c>DeviceStatsStore</c> for naming, containment and corrupt-file handling.
/// All methods are thread-safe.
/// </summary>
public sealed class DashboardStore : IDisposable
{
    public const string FolderName = "dashboard-stats";

    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly DashboardLimits _limits;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DashboardModelDay> _index = new(StringComparer.Ordinal);

    private DashboardDayFile? _today;
    private DateOnly _todayKey;
    private bool _dirty;
    private DateTimeOffset _lastFlush;
    private DateTimeOffset? _lastTick;
    private double _uptimeCarry;
    private int _retentionDays;
    private bool _disposed;
    private int _namedRows;

    public DashboardStore(string dataDirectory, TimeProvider? time = null, TimeZoneInfo? zone = null,
        DashboardLimits? limits = null, int retentionDays = DashboardRules.DefaultRetentionDays)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _folder = Path.Combine(Path.GetFullPath(dataDirectory), FolderName);
        _time = time ?? TimeProvider.System;
        _zone = zone ?? TimeZoneInfo.Local;
        _limits = limits ?? new DashboardLimits();
        _retentionDays = DashboardRules.ClampRetention(retentionDays);
        StartedAtUtc = _time.GetUtcNow();
        _lastFlush = StartedAtUtc;
    }

    /// <summary>The folder of the daily files.</summary>
    public string Folder => _folder;

    public DashboardLimits Limits => _limits;

    /// <summary>When this store was created (the host's start).</summary>
    public DateTimeOffset StartedAtUtc { get; }

    /// <summary>Days kept: 30, 90 or 365. Other values become 90. Changing it prunes at once.</summary>
    public int RetentionDays
    {
        get
        {
            lock (_gate)
            {
                return _retentionDays;
            }
        }
        set
        {
            lock (_gate)
            {
                _retentionDays = DashboardRules.ClampRetention(value);
                Roll();
                PruneLocked();
            }
        }
    }

    /// <summary>Local calendar day on this PC.</summary>
    public DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _zone).DateTime);

    public static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // ---- collectors ---------------------------------------------------------------------------

    /// <summary>The host started (counts once per start).</summary>
    public void RecordServiceStart()
    {
        lock (_gate)
        {
            Roll();
            _today!.ServiceStarts = Math.Min(_today.ServiceStarts + 1, int.MaxValue - 1);
            _dirty = true;
        }
    }

    /// <summary>
    /// Adds the time since the previous tick to today's uptime (at most five minutes per tick, so a sleeping PC does not
    /// count) and writes the file when it is due. The host calls this from a timer.
    /// </summary>
    public void Tick()
    {
        lock (_gate)
        {
            Roll();
            var now = _time.GetUtcNow();
            if (_lastTick is { } last)
            {
                var seconds = Math.Clamp((now - last).TotalSeconds, 0, 300);
                _uptimeCarry += seconds;
                var whole = (long)Math.Floor(_uptimeCarry);
                if (whole > 0)
                {
                    _uptimeCarry -= whole;
                    _today!.UptimeSeconds = Add(_today.UptimeSeconds, whole);
                    _dirty = true;
                }
            }

            _lastTick = now;
            FlushIfDueLocked();
        }
    }

    /// <summary>
    /// One finished request. Speeds are derived from the measured times: generation time and prompt time are optional
    /// and used only when they are at least 50 ms and their token counts are above zero; time to first token is only
    /// given for streaming requests. <paramref name="errorCode"/> counts the request as failed.
    /// </summary>
    public void RecordRequest(string? kind, string? modelId, long promptTokens, long completionTokens, long? genMs,
        long? promptEvalMs, long? ttftMs, long activeMs, string? errorCode = null)
    {
        lock (_gate)
        {
            var row = Row(kind, modelId);
            row.Requests = Add(row.Requests, 1);
            row.PromptTokens = Add(row.PromptTokens, promptTokens);
            row.CompletionTokens = Add(row.CompletionTokens, completionTokens);
            if (genMs is >= 50 && completionTokens > 0)
            {
                row.GenTokens = Add(row.GenTokens, completionTokens);
                row.GenMs = Add(row.GenMs, genMs.Value);
            }

            if (promptEvalMs is >= 50 && promptTokens > 0)
            {
                row.PromptEvalTokens = Add(row.PromptEvalTokens, promptTokens);
                row.PromptEvalMs = Add(row.PromptEvalMs, promptEvalMs.Value);
            }

            if (ttftMs is >= 0)
            {
                row.TtftMsSum = Add(row.TtftMsSum, ttftMs.Value);
                row.TtftCount = Add(row.TtftCount, 1);
            }

            row.ActiveMs = Add(row.ActiveMs, activeMs);
            if (errorCode is not null)
            {
                CountError(row, errorCode);
            }

            _dirty = true;
        }
    }

    /// <summary>A request or job failed before it counted as a request (for example while loading the model).</summary>
    public void RecordError(string? kind, string? modelId, string? errorCode)
    {
        lock (_gate)
        {
            CountError(Row(kind, modelId), errorCode);
            _dirty = true;
        }
    }

    /// <summary>
    /// A finished image, video or upscale job. <paramref name="samplingMs"/> is the time of the sampling stage; when it is
    /// null the whole render time stands in for it (the seconds per step then include loading and saving).
    /// </summary>
    public void RecordGenerationJob(string? kind, string? modelId, int steps, long? samplingMs, long renderMs, int images,
        double videoSeconds)
    {
        lock (_gate)
        {
            var row = Row(kind, modelId);
            row.Requests = Add(row.Requests, 1);
            if (steps > 0)
            {
                row.StepsDone = Add(row.StepsDone, steps);
                row.SamplingMs = Add(row.SamplingMs, samplingMs ?? renderMs);
            }

            row.RenderMsSum = Add(row.RenderMsSum, renderMs);
            row.RenderJobs = Add(row.RenderJobs, 1);
            row.ActiveMs = Add(row.ActiveMs, renderMs);
            row.ImagesCompleted = Add(row.ImagesCompleted, images);
            row.VideoSecondsCompleted += FiniteNonNegative(videoSeconds);
            _dirty = true;
        }
    }

    /// <summary>A finished speech or transcription job. The real-time factor needs a positive audio length.</summary>
    public void RecordAudioJob(string? kind, string? modelId, long wallMs, double audioSeconds)
    {
        lock (_gate)
        {
            var row = Row(kind, modelId);
            row.Requests = Add(row.Requests, 1);
            var audio = FiniteNonNegative(audioSeconds);
            row.AudioSecondsTotal += audio;
            row.ActiveMs = Add(row.ActiveMs, wallMs);
            if (audio > 0)
            {
                row.RtfWallMs = Add(row.RtfWallMs, wallMs);
                row.RtfAudioMs = Add(row.RtfAudioMs, (long)Math.Round(audio * 1000));
            }

            _dirty = true;
        }
    }

    /// <summary>A memory reading of a loaded engine: the last value and the peak of the day.</summary>
    public void RecordMemory(string? kind, string? modelId, long ramBytes, long vramBytes)
    {
        lock (_gate)
        {
            var row = Row(kind, modelId);
            row.RamLastBytes = Math.Max(0, ramBytes);
            row.VramLastBytes = Math.Max(0, vramBytes);
            row.RamPeakBytes = Math.Max(row.RamPeakBytes, row.RamLastBytes);
            row.VramPeakBytes = Math.Max(row.VramPeakBytes, row.VramLastBytes);
            _dirty = true;
        }
    }

    /// <summary>Seconds a model stayed loaded (added as the engine is seen ready).</summary>
    public void RecordLoadedSeconds(string? kind, string? modelId, long seconds)
    {
        lock (_gate)
        {
            var row = Row(kind, modelId);
            row.LoadedSeconds = Add(row.LoadedSeconds, seconds);
            _dirty = true;
        }
    }

    /// <summary>An idle unload and how long the engine took to exit.</summary>
    public void RecordIdleUnload(string? kind, string? modelId, long exitLagMs)
    {
        lock (_gate)
        {
            var row = Row(kind, modelId);
            var lag = Math.Max(0, exitLagMs);
            row.IdleUnloads = Math.Min(row.IdleUnloads + 1, int.MaxValue - 1);
            row.IdleLagMaxMs = Math.Max(row.IdleLagMaxMs, lag);
            if (row.IdleLagSamples.Count >= _limits.MaxIdleLagSamples)
            {
                row.IdleLagSamples.RemoveAt(0);
            }

            row.IdleLagSamples.Add(lag);
            _dirty = true;
        }
    }

    public void RecordEngineCrash(string? kind, string? modelId) => Bump(kind, modelId, r => r.EngineCrashes = Add(r.EngineCrashes, 1));

    public void RecordEngineRetry(string? kind, string? modelId) => Bump(kind, modelId, r => r.EngineRetries = Add(r.EngineRetries, 1));

    public void RecordBackendFallback(string? kind, string? modelId) => Bump(kind, modelId, r => r.BackendFallbacks = Add(r.BackendFallbacks, 1));

    /// <summary>A GPU temperature reading while the model ran. Only plausible values (1 to 150 degrees C) count.</summary>
    public void RecordGpuTemperature(string? kind, string? modelId, int celsius)
    {
        if (celsius is < 1 or > 150)
        {
            return;
        }

        Bump(kind, modelId, r => r.GpuTempPeakC = Math.Max(r.GpuTempPeakC ?? 0, celsius));
    }

    // ---- reading ------------------------------------------------------------------------------

    /// <summary>
    /// The days from <paramref name="from"/> to <paramref name="to"/> (inclusive, local days), oldest first: days on disk
    /// plus today's in-memory numbers. The returned files are copies. Unreadable files are skipped.
    /// </summary>
    public IReadOnlyList<DashboardDayFile> ReadDays(DateOnly from, DateOnly to)
    {
        lock (_gate)
        {
            Roll();
            var result = new List<DashboardDayFile>();
            if (FolderUsable())
            {
                foreach (var (date, info) in OwnFiles())
                {
                    if (date < from || date > to || date == _todayKey)
                    {
                        continue;
                    }

                    if (ReadFile(info, date) is { } file)
                    {
                        result.Add(file);
                    }
                }
            }

            if (_todayKey >= from && _todayKey <= to)
            {
                result.Add(Copy(_today!));
            }

            result.Sort((a, b) => string.CompareOrdinal(a.Day, b.Day));
            return result;
        }
    }

    // ---- persistence --------------------------------------------------------------------------

    /// <summary>Writes the changes now (host shutdown, tests). A failed write keeps the changes for the next try.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            FlushLocked();
        }
    }

    /// <summary>Writes the changes when they have waited at least the flush interval.</summary>
    public void FlushIfDue()
    {
        lock (_gate)
        {
            FlushIfDueLocked();
        }
    }

    /// <summary>
    /// Clear history: deletes only the daily stats files of this folder (regular files directly in it, named
    /// yyyy-MM-dd.json, not links) and resets today's numbers. Nothing else is touched. Returns how many files went.
    /// </summary>
    public int Clear()
    {
        lock (_gate)
        {
            var removed = 0;
            if (FolderUsable())
            {
                foreach (var (_, info) in OwnFiles())
                {
                    if (TryDeleteOwn(info))
                    {
                        removed++;
                    }
                }
            }

            ResetToday();
            return removed;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            FlushLocked();
        }
    }

    // ---- internals ----------------------------------------------------------------------------

    private void Bump(string? kind, string? modelId, Action<DashboardModelDay> change)
    {
        lock (_gate)
        {
            change(Row(kind, modelId));
            _dirty = true;
        }
    }

    private static long Add(long a, long b)
    {
        b = Math.Max(0, b);
        return a > long.MaxValue - b ? long.MaxValue : a + b;
    }

    private static double FiniteNonNegative(double v) => double.IsFinite(v) && v > 0 ? Math.Min(v, 1e12) : 0;

    private void CountError(DashboardModelDay row, string? rawCode)
    {
        var code = DashboardRules.ErrorCode(rawCode);
        row.RequestErrors = Add(row.RequestErrors, 1);
        if (!row.ErrorCodes.ContainsKey(code) && row.ErrorCodes.Count >= _limits.MaxErrorCodesPerRow)
        {
            code = DashboardRules.OtherError;
        }

        row.ErrorCodes[code] = Add(row.ErrorCodes.GetValueOrDefault(code), 1);
    }

    private static string RowKey(string kind, string id) => kind + "\n" + id;

    private DashboardModelDay Row(string? rawKind, string? rawId)
    {
        Roll();
        var kind = DashboardRules.Kind(rawKind);
        var id = DashboardRules.ModelId(rawId);
        if (_index.TryGetValue(RowKey(kind, id), out var row))
        {
            return row;
        }

        if (id != DashboardRules.OtherModel && _namedRows >= _limits.MaxModelRowsPerDay)
        {
            id = DashboardRules.OtherModel;
            if (_index.TryGetValue(RowKey(kind, id), out row))
            {
                return row;
            }
        }

        row = new DashboardModelDay { ModelId = id, Kind = kind };
        _today!.Models.Add(row);
        _index[RowKey(kind, id)] = row;
        if (id != DashboardRules.OtherModel)
        {
            _namedRows++;
        }

        return row;
    }

    /// <summary>Makes today's in-memory day current (loads it from disk after a restart, writes the old day first).</summary>
    private void Roll()
    {
        var day = Today();
        if (_today is not null && day == _todayKey)
        {
            return;
        }

        if (_today is not null && _dirty)
        {
            WriteDay(_today, _todayKey);
        }

        _todayKey = day;
        _today = null;
        if (FolderUsable() && FileOf(day) is { } info && info.Exists && IsOwnFile(info))
        {
            _today = ReadFile(info, day);
        }

        _today ??= new DashboardDayFile { Day = DayKey(day) };
        _dirty = false;
        RebuildIndex();
        PruneLocked();
    }

    private void ResetToday()
    {
        _todayKey = Today();
        _today = new DashboardDayFile { Day = DayKey(_todayKey) };
        _dirty = false;
        _lastTick = null;
        _uptimeCarry = 0;
        RebuildIndex();
    }

    private void RebuildIndex()
    {
        _index.Clear();
        _namedRows = 0;
        foreach (var row in _today!.Models)
        {
            _index[RowKey(row.Kind, row.ModelId)] = row;
            if (row.ModelId != DashboardRules.OtherModel)
            {
                _namedRows++;
            }
        }
    }

    private void FlushIfDueLocked()
    {
        if (_dirty && _time.GetUtcNow() - _lastFlush >= _limits.FlushInterval)
        {
            FlushLocked();
        }
    }

    private void FlushLocked()
    {
        if (_today is null || !_dirty)
        {
            return;
        }

        if (WriteDay(_today, _todayKey))
        {
            _dirty = false;
            _lastFlush = _time.GetUtcNow();
            EnforceFolderCap();
        }
    }

    private FileInfo? FileOf(DateOnly day) => new(Path.Combine(_folder, DayKey(day) + ".json"));

    /// <summary>The folder exists as a real folder (not a link). A linked stats folder is never read, written or cleaned.</summary>
    private bool FolderUsable()
    {
        try
        {
            var dir = new DirectoryInfo(_folder);
            return dir.Exists && !dir.Attributes.HasFlag(FileAttributes.ReparsePoint) && dir.LinkTarget is null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool WriteDay(DashboardDayFile file, DateOnly day)
    {
        try
        {
            if (Directory.Exists(_folder) && !FolderUsable())
            {
                return false;
            }

            var path = Path.Combine(_folder, DayKey(day) + ".json");
            if (File.Exists(path) && !IsOwnFile(new FileInfo(path)))
            {
                return false;
            }

            var bytes = Serialize(file);
            AtomicFile.WriteAllBytes(path, bytes);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the numbers stay in memory and the next flush tries again.
            return false;
        }
    }

    /// <summary>Serialises the day; when it is over the byte cap, rows with the fewest requests go first.</summary>
    private byte[] Serialize(DashboardDayFile file)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(file, DashboardJsonContext.Default.DashboardDayFile);
        while (bytes.Length > _limits.MaxDayFileBytes && file.Models.Count > 0)
        {
            var drop = Math.Max(1, file.Models.Count / 10);
            foreach (var row in file.Models.OrderBy(m => m.ModelId == DashboardRules.OtherModel ? 1 : 0)
                         .ThenBy(m => m.Requests).Take(drop).ToList())
            {
                file.Models.Remove(row);
                _index.Remove(RowKey(row.Kind, row.ModelId));
            }

            _namedRows = file.Models.Count(m => m.ModelId != DashboardRules.OtherModel);
            bytes = JsonSerializer.SerializeToUtf8Bytes(file, DashboardJsonContext.Default.DashboardDayFile);
        }

        return bytes;
    }

    private DashboardDayFile? ReadFile(FileInfo info, DateOnly day)
    {
        try
        {
            if (!IsOwnFile(info) || info.Length > _limits.MaxReadBytes)
            {
                return null;
            }

            var file = JsonSerializer.Deserialize(File.ReadAllBytes(info.FullName), DashboardJsonContext.Default.DashboardDayFile);
            return file is null ? null : Sanitize(file, day);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Unreadable counts are disposable: skipped when reading; the next flush of that day replaces the file atomically.
            return null;
        }
    }

    /// <summary>Forces a file read from disk back inside the rules (ids, codes, bounds) so a hand-edited file cannot widen them.</summary>
    private DashboardDayFile Sanitize(DashboardDayFile file, DateOnly day)
    {
        var clean = new DashboardDayFile
        {
            Day = DayKey(day),
            UptimeSeconds = Math.Max(0, file.UptimeSeconds),
            ServiceStarts = Math.Max(0, file.ServiceStarts),
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var named = 0;
        foreach (var row in file.Models ?? [])
        {
            if (row is null)
            {
                continue;
            }

            row.Kind = DashboardRules.Kind(row.Kind);
            row.ModelId = DashboardRules.ModelId(row.ModelId);
            if (row.ModelId != DashboardRules.OtherModel && named >= _limits.MaxModelRowsPerDay)
            {
                continue;
            }

            if (!seen.Add(RowKey(row.Kind, row.ModelId)))
            {
                continue;
            }

            if (row.ModelId != DashboardRules.OtherModel)
            {
                named++;
            }

            row.IdleLagSamples = (row.IdleLagSamples ?? []).Where(v => v >= 0).TakeLast(_limits.MaxIdleLagSamples).ToList();
            var codes = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var (code, count) in row.ErrorCodes ?? [])
            {
                var c = DashboardRules.ErrorCode(code);
                if (!codes.ContainsKey(c) && codes.Count >= _limits.MaxErrorCodesPerRow)
                {
                    c = DashboardRules.OtherError;
                }

                codes[c] = Add(codes.GetValueOrDefault(c), count);
            }

            row.ErrorCodes = codes;
            NonNegative(row);
            clean.Models.Add(row);
        }

        return clean;
    }

    private static void NonNegative(DashboardModelDay r)
    {
        r.Requests = Math.Max(0, r.Requests);
        r.PromptTokens = Math.Max(0, r.PromptTokens);
        r.CompletionTokens = Math.Max(0, r.CompletionTokens);
        r.GenTokens = Math.Max(0, r.GenTokens);
        r.GenMs = Math.Max(0, r.GenMs);
        r.PromptEvalTokens = Math.Max(0, r.PromptEvalTokens);
        r.PromptEvalMs = Math.Max(0, r.PromptEvalMs);
        r.TtftMsSum = Math.Max(0, r.TtftMsSum);
        r.TtftCount = Math.Max(0, r.TtftCount);
        r.ActiveMs = Math.Max(0, r.ActiveMs);
        r.SamplingMs = Math.Max(0, r.SamplingMs);
        r.StepsDone = Math.Max(0, r.StepsDone);
        r.RenderMsSum = Math.Max(0, r.RenderMsSum);
        r.RenderJobs = Math.Max(0, r.RenderJobs);
        r.ImagesCompleted = Math.Max(0, r.ImagesCompleted);
        r.VideoSecondsCompleted = FiniteNonNegative(r.VideoSecondsCompleted);
        r.AudioSecondsTotal = FiniteNonNegative(r.AudioSecondsTotal);
        r.RtfWallMs = Math.Max(0, r.RtfWallMs);
        r.RtfAudioMs = Math.Max(0, r.RtfAudioMs);
        r.RamPeakBytes = Math.Max(0, r.RamPeakBytes);
        r.VramPeakBytes = Math.Max(0, r.VramPeakBytes);
        r.RamLastBytes = Math.Max(0, r.RamLastBytes);
        r.VramLastBytes = Math.Max(0, r.VramLastBytes);
        r.GpuTempPeakC = r.GpuTempPeakC is >= 1 and <= 150 ? r.GpuTempPeakC : null;
        r.LoadedSeconds = Math.Max(0, r.LoadedSeconds);
        r.IdleUnloads = Math.Max(0, r.IdleUnloads);
        r.IdleLagMaxMs = Math.Max(0, r.IdleLagMaxMs);
        r.RequestErrors = Math.Max(0, r.RequestErrors);
        r.EngineCrashes = Math.Max(0, r.EngineCrashes);
        r.EngineRetries = Math.Max(0, r.EngineRetries);
        r.BackendFallbacks = Math.Max(0, r.BackendFallbacks);
    }

    private static DashboardDayFile Copy(DashboardDayFile file) =>
        JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(file, DashboardJsonContext.Default.DashboardDayFile),
            DashboardJsonContext.Default.DashboardDayFile)!;

    // ---- own files: strict name, regular file, directly inside the folder ----------------------

    /// <summary>
    /// True for a regular file named yyyy-MM-dd.json that sits directly in the stats folder. Links, folders, other
    /// names and files anywhere else are never ours.
    /// </summary>
    private bool IsOwnFile(FileInfo info)
    {
        try
        {
            if (!DashboardRules.DayFileNamePattern().IsMatch(info.Name) ||
                !DateOnly.TryParseExact(info.Name[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                return false;
            }

            var parent = Path.GetFullPath(info.DirectoryName ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(parent, _folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return info.Exists
                && !info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                && !info.Attributes.HasFlag(FileAttributes.Directory)
                && info.LinkTarget is null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Own files of the folder with their dates, oldest first. Top level only, no recursion.</summary>
    private List<(DateOnly Date, FileInfo Info)> OwnFiles()
    {
        var list = new List<(DateOnly, FileInfo)>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(_folder, "*.json", SearchOption.TopDirectoryOnly))
            {
                var info = new FileInfo(path);
                if (IsOwnFile(info) &&
                    DateOnly.TryParseExact(info.Name[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    list.Add((date, info));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder vanished or is unreadable: nothing to list.
        }

        list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return list;
    }

    /// <summary>The only place a stats file is deleted. Re-checks that it is one of ours first.</summary>
    private bool TryDeleteOwn(FileInfo info)
    {
        try
        {
            if (!IsOwnFile(info))
            {
                return false;
            }

            File.Delete(info.FullName);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Retention: own files older than the window go. Called when the day changes and when retention changes.</summary>
    private void PruneLocked()
    {
        if (!FolderUsable())
        {
            return;
        }

        var oldest = _todayKey.AddDays(-(_retentionDays - 1));
        foreach (var (date, info) in OwnFiles())
        {
            if (date < oldest)
            {
                TryDeleteOwn(info);
            }
        }

        EnforceFolderCap();
    }

    /// <summary>The folder cap: the oldest days go until the own files fit. Today's file is never dropped here.</summary>
    private void EnforceFolderCap()
    {
        if (!FolderUsable())
        {
            return;
        }

        var files = OwnFiles();
        var total = files.Sum(f => f.Info.Length);
        foreach (var (date, info) in files)
        {
            if (total <= _limits.MaxFolderBytes || date >= _todayKey)
            {
                break;
            }

            var size = info.Length;
            if (TryDeleteOwn(info))
            {
                total -= size;
            }
        }
    }
}
