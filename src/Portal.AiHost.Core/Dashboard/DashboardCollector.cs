using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Dashboard;

/// <summary>
/// Hooks for the request paths. Cheap and non-throwing: a failure in the dashboard never fails a request. Times come from
/// the injected clock, token counts from the engine's own usage numbers; no text of any request passes through here.
/// </summary>
public sealed class DashboardCollector(DashboardStore store, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public DashboardStore Store { get; } = store;

    public DashboardRequestScope BeginRequest(string kind, string modelId, bool streaming) =>
        new(this, kind, modelId, streaming);

    internal long Now() => Math.Max(1, _time.GetUtcNow().UtcTicks);

    internal static long ElapsedMs(long from, long to) => Math.Max(0, (to - from) / TimeSpan.TicksPerMillisecond);
}

/// <summary>
/// One request. Call <see cref="StartGeneration"/> once the engine starts (after queue wait and model load),
/// <see cref="FirstToken"/> on the first streamed token, <see cref="SetTokens"/> with the engine's counts, and dispose.
/// Speeds come from the measured times: streamed requests give time to first token, prompt speed and generation speed;
/// requests that are not streamed give generation speed over the whole call (prompt speed and first token stay unknown).
/// </summary>
public sealed class DashboardRequestScope : IDisposable
{
    private readonly DashboardCollector _owner;
    private readonly string _kind;
    private readonly string _modelId;
    private readonly bool _streaming;
    private long _start;
    private long _first;
    private long _promptTokens;
    private long _completionTokens;
    private string? _errorCode;
    private int _disposed;

    internal DashboardRequestScope(DashboardCollector owner, string kind, string modelId, bool streaming)
    {
        _owner = owner;
        _kind = kind;
        _modelId = modelId;
        _streaming = streaming;
    }

    public void StartGeneration() => Interlocked.CompareExchange(ref _start, _owner.Now(), 0);

    public void FirstToken() => Interlocked.CompareExchange(ref _first, _owner.Now(), 0);

    public void SetTokens(long promptTokens, long completionTokens)
    {
        Interlocked.Exchange(ref _promptTokens, Math.Max(0, promptTokens));
        Interlocked.Exchange(ref _completionTokens, Math.Max(0, completionTokens));
    }

    /// <summary>The request failed with a fixed error code (the code of the API error, never its message).</summary>
    public void Fail(string? errorCode) => Volatile.Write(ref _errorCode, errorCode ?? DashboardRules.UnknownError);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            var start = Interlocked.Read(ref _start);
            var error = Volatile.Read(ref _errorCode);
            if (start == 0 && error is null)
            {
                return; // never reached the engine and did not fail (for example cancelled while waiting): nothing to record
            }

            var end = _owner.Now();
            var first = Interlocked.Read(ref _first);
            long? genMs = null, promptMs = null, ttft = null;
            if (start != 0)
            {
                if (_streaming && first != 0)
                {
                    ttft = DashboardCollector.ElapsedMs(start, first);
                    promptMs = ttft;
                    genMs = DashboardCollector.ElapsedMs(first, end);
                }
                else if (!_streaming)
                {
                    genMs = DashboardCollector.ElapsedMs(start, end);
                }
            }

            var active = start != 0 ? DashboardCollector.ElapsedMs(start, end) : 0;
            _owner.Store.RecordRequest(_kind, _modelId, Interlocked.Read(ref _promptTokens), Interlocked.Read(ref _completionTokens),
                genMs, promptMs, ttft, active, error);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Metrics never fail a request.
        }
    }
}

/// <summary>An engine that is ready right now: its slot kind, model id and process.</summary>
public sealed record DashboardLoadedEngine(string Kind, string ModelId, int? ProcessId);

/// <summary>
/// Reads memory of the loaded engines (the existing <see cref="IProcessUsageProbe"/>: working set and dedicated graphics
/// memory per process) and adds loaded time. The host calls <see cref="Sample"/> from a timer, about every 5 seconds,
/// only while an engine is ready. Per model: the current reading, and the peak while loaded.
/// </summary>
public sealed class DashboardSampler
{
    private readonly DashboardStore _store;
    private readonly IProcessUsageProbe? _probe;
    private readonly Func<IReadOnlyList<DashboardLoadedEngine>> _loaded;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (long Ram, long Vram)> _peaks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _carry = new(StringComparer.Ordinal);
    private List<DashboardLiveModel> _live = [];
    private DateTimeOffset? _last;

    public DashboardSampler(DashboardStore store, IProcessUsageProbe? probe, Func<IReadOnlyList<DashboardLoadedEngine>> loaded,
        TimeProvider? time = null)
    {
        _store = store;
        _probe = probe;
        _loaded = loaded;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The last readings (copies), one per loaded model.</summary>
    public IReadOnlyList<DashboardLiveModel> Live
    {
        get
        {
            lock (_gate)
            {
                return _live.Select(m => new DashboardLiveModel
                {
                    ModelId = m.ModelId, Kind = m.Kind, RamBytes = m.RamBytes, VramBytes = m.VramBytes,
                    RamPeakBytes = m.RamPeakBytes, VramPeakBytes = m.VramPeakBytes,
                }).ToList();
            }
        }
    }

    public void Sample()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            var seconds = _last is { } l ? Math.Clamp((now - l).TotalSeconds, 0, 60) : 0;
            _last = now;
            var engines = _loaded();
            var live = new List<DashboardLiveModel>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in engines)
            {
                var kind = DashboardRules.Kind(e.Kind);
                var id = DashboardRules.ModelId(e.ModelId);
                var key = kind + "\n" + id;
                keys.Add(key);
                var carry = _carry.GetValueOrDefault(key) + seconds;
                var whole = (long)Math.Floor(carry);
                _carry[key] = carry - whole;
                if (whole > 0)
                {
                    _store.RecordLoadedSeconds(kind, id, whole);
                }

                ProcessUsage? usage = null;
                if (_probe is not null && e.ProcessId is { } pid)
                {
                    try
                    {
                        usage = _probe.Read(pid);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        usage = null;
                    }
                }

                if (usage is not { } u)
                {
                    continue;
                }

                var ram = Math.Max(0, u.RamBytes);
                var vram = Math.Max(0, u.VramBytes);
                _store.RecordMemory(kind, id, ram, vram);
                var peak = _peaks.GetValueOrDefault(key);
                peak = (Math.Max(peak.Ram, ram), Math.Max(peak.Vram, vram));
                _peaks[key] = peak;
                live.Add(new DashboardLiveModel
                {
                    ModelId = id, Kind = kind, RamBytes = ram, VramBytes = vram, RamPeakBytes = peak.Ram, VramPeakBytes = peak.Vram,
                });
            }

            // A model that is no longer loaded starts its next load with a fresh live peak (the day's peak stays in the store).
            foreach (var gone in _peaks.Keys.Where(k => !keys.Contains(k)).ToList())
            {
                _peaks.Remove(gone);
            }

            foreach (var gone in _carry.Keys.Where(k => !keys.Contains(k)).ToList())
            {
                _carry.Remove(gone);
            }

            _live = live;
        }
    }
}
