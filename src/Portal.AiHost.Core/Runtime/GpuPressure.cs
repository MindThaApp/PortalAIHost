using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Remote;

namespace Portal.AiHost.Core.Runtime;

/// <summary>Graphics memory held per process (dedicated usage). Null means the counters are unavailable.</summary>
public interface IGpuMemorySource
{
    /// <summary>Process id to dedicated graphics memory in bytes, or null.</summary>
    IReadOnlyDictionary<int, long>? Sample();
}

/// <summary>
/// One look at the graphics card: per-process engine load and graphics memory (null where the counters are missing)
/// and the card's own free and total memory (null where not known). Process ids stay inside the host; nothing here
/// ever carries a name or a path.
/// </summary>
public sealed record GpuPressureReading(
    IReadOnlyList<GpuProcessLoad>? Loads,
    IReadOnlyDictionary<int, long>? VramByProcess,
    long? FreeVramBytes,
    long? TotalVramBytes);

public sealed record GpuPressureOptions
{
    /// <summary>Engine load of other programs (summed, capped at 100) at or above which the card counts as busy.</summary>
    public double BusyUtilisationPercent { get; init; } = 50;

    /// <summary>Free share of the card's memory below which memory counts as short.</summary>
    public double LowFreeVramFraction { get; init; } = 0.15;

    /// <summary>Memory short counts only when other programs hold at least this share of the card (so the host's own models do not count).</summary>
    public double OtherVramFraction { get; init; } = 0.20;

    /// <summary>Consecutive samples a new state must hold before it replaces <c>none</c> or <c>unknown</c>, and before busy starts.</summary>
    public int EnterSamples { get; init; } = 3;

    /// <summary>Consecutive samples without pressure before <c>busy</c> clears.</summary>
    public int ClearSamples { get; init; } = 5;
}

/// <summary>
/// Whether another program is using the graphics card, as the <c>gpu_pressure</c> of GET /host/performance. Information
/// only: the host never unloads a model or changes anything because of it. Fed by the existing graphics sampler's
/// timer (no timer of its own); thread-safe. Own use (the host and its engine processes) is subtracted before deciding.
/// </summary>
public sealed class GpuPressureTracker
{
    private readonly GpuPressureOptions _o;
    private readonly Lock _gate = new();
    private string _state = GpuPressureStates.Unknown;
    private GpuPressureInfo _info = new() { State = GpuPressureStates.Unknown, Reason = GpuPressureReasons.NoSample };
    private string? _reason = GpuPressureReasons.NoSample;
    private string _candidate = GpuPressureStates.Unknown;
    private int _held;

    /// <summary>Own-process test set by the runtime: the engine processes it supervises. The host's own process always counts.</summary>
    public Func<int, bool>? EngineOwn { get; set; }

    /// <summary>Own-process test set by the sampler: the host's helper programs by file name (no name leaves the host).</summary>
    public Func<int, bool>? HelperOwn { get; set; }

    public GpuPressureTracker(GpuPressureOptions? options = null) => _o = options ?? new GpuPressureOptions();

    private bool IsOwn(int pid) => pid == Environment.ProcessId || EngineOwn?.Invoke(pid) == true || HelperOwn?.Invoke(pid) == true;

    /// <summary>
    /// The graphics memory to compare against: that of the one card with real dedicated memory. Null with several such
    /// cards (the per-process counters add up all adapters), with none, or on unified memory.
    /// </summary>
    public static long? SingleGpuTotal(Portal.AiHost.Core.Abstractions.HardwareProfile hw, long minUsableBytes = 2L << 30)
    {
        var usable = hw.Gpus.Where(g => g.VramBytes >= minUsableBytes && !g.Vendor.Equals("apple", StringComparison.OrdinalIgnoreCase)).ToList();
        return usable.Count == 1 ? usable[0].VramBytes : null;
    }

    /// <summary>The state to report now. Before the first sample it is <c>unknown</c>.</summary>
    public GpuPressureInfo Current
    {
        get
        {
            lock (_gate)
            {
                return new GpuPressureInfo
                {
                    State = _state,
                    OtherProcessesVramBytes = _info.OtherProcessesVramBytes,
                    GpuUtilisationPercent = _info.GpuUtilisationPercent,
                    Reason = _reason,
                };
            }
        }
    }

    public event Action<string>? StateChanged;

    /// <summary>Feeds one sample; null when the source has nothing yet (counts as no data, not as quiet).</summary>
    public void Update(GpuPressureReading? reading)
    {
        var (raw, info) = Evaluate(reading);
        string? transitioned = null;
        lock (_gate)
        {
            _info = info;
            if (raw == _candidate)
            {
                _held++;
            }
            else
            {
                _candidate = raw;
                _held = 1;
            }

            if (raw == _state)
            {
                _reason = info.Reason;
                return;
            }

            // Busy is slow to start and slower to clear, so a short load spike or a brief dip does not make it flap.
            var need = _state == GpuPressureStates.Busy ? _o.ClearSamples : _o.EnterSamples;
            if (_held >= need)
            {
                _state = raw;
                _reason = info.Reason;
                transitioned = raw;
            }
        }
        if (transitioned is not null) StateChanged?.Invoke(transitioned);
    }

    private (string Raw, GpuPressureInfo Info) Evaluate(GpuPressureReading? r)
    {
        if (r?.Loads is null)
        {
            return (GpuPressureStates.Unknown, new GpuPressureInfo { State = GpuPressureStates.Unknown, Reason = GpuPressureReasons.NoCounters });
        }

        double total = 0, other = 0;
        foreach (var l in r.Loads)
        {
            total += l.Percent;
            if (!IsOwn(l.Pid))
            {
                other += l.Percent;
            }
        }

        var totalPercent = (int)Math.Clamp(Math.Round(total), 0, 100);
        var otherPercent = Math.Clamp(other, 0, 100);

        long? otherVram = null;
        if (r.VramByProcess is { } byPid)
        {
            long sum = 0;
            foreach (var (pid, bytes) in byPid)
            {
                if (!IsOwn(pid))
                {
                    sum += bytes;
                }
            }

            otherVram = sum;
        }

        var memoryShort = otherVram is { } ov && r is { FreeVramBytes: { } free, TotalVramBytes: > 0 and var cap }
            && free < cap * _o.LowFreeVramFraction && ov >= cap * _o.OtherVramFraction;
        var busy = otherPercent >= _o.BusyUtilisationPercent || memoryShort;

        var info = new GpuPressureInfo { OtherProcessesVramBytes = otherVram, GpuUtilisationPercent = totalPercent };
        if (busy)
        {
            info.State = GpuPressureStates.Busy;
            info.Reason = otherPercent >= _o.BusyUtilisationPercent ? GpuPressureReasons.OtherAppLoad : GpuPressureReasons.OtherAppMemory;
            return (GpuPressureStates.Busy, info);
        }

        // Without per-process memory the quiet answer cannot be proved: never "none" from half the data.
        if (otherVram is null || r.TotalVramBytes is not > 0 || r.FreeVramBytes is null)
        {
            info.State = GpuPressureStates.Unknown;
            info.Reason = GpuPressureReasons.NoPerProcessMemory;
            return (GpuPressureStates.Unknown, info);
        }

        info.State = GpuPressureStates.None;
        return (GpuPressureStates.None, info);
    }
}
