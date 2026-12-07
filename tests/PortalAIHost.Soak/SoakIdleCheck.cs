using System.Diagnostics;

namespace PortalAIHost.Soak;

/// <summary>
/// Computes the idle-unload verification deadline and tracks the observed exit time of an idle-unloaded engine.
/// </summary>
internal static class SoakIdleCheck
{
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan DefaultExitTime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Returns the deadline after the last request by which no engine may remain:
    /// <paramref name="idleSeconds"/> (60 s in real soak) + <paramref name="measuredExitTime"/> + 10 s.
    /// </summary>
    public static TimeSpan DeadlineAfterIdle(int idleSeconds, TimeSpan measuredExitTime)
    {
        var exit = measuredExitTime < TimeSpan.Zero ? TimeSpan.Zero : measuredExitTime;
        return TimeSpan.FromSeconds(idleSeconds) + exit + Margin;
    }
}

/// <summary>
/// Thread-safe tracker for the soak's quiet-phase idle-unload exit measurement and check deadline.
/// </summary>
internal sealed class SoakIdleTracker
{
    private readonly int _idleSeconds;
    private readonly Lock _sync = new();
    private readonly Dictionary<string, long> _stoppingAt = new(StringComparer.Ordinal);
    private TimeSpan? _lastMeasuredExitTime;
    private TimeSpan? _windowMeasuredExitTime;

    public SoakIdleTracker(int idleSeconds) => _idleSeconds = idleSeconds;

    public TimeSpan EffectiveExitTime
    {
        get
        {
            lock (_sync)
            {
                return _windowMeasuredExitTime ?? _lastMeasuredExitTime ?? SoakIdleCheck.DefaultExitTime;
            }
        }
    }

    public TimeSpan CurrentDeadline() => SoakIdleCheck.DeadlineAfterIdle(_idleSeconds, EffectiveExitTime);

    public void ClearPendingIfActive()
    {
        lock (_sync)
        {
            _stoppingAt.Clear();
            _windowMeasuredExitTime = null;
        }
    }

    public void MarkStopping(string kind, long timestamp)
    {
        lock (_sync)
        {
            _stoppingAt[kind] = timestamp;
        }
    }

    public TimeSpan? MarkStopped(string kind, long timestamp)
    {
        lock (_sync)
        {
            if (!_stoppingAt.Remove(kind, out var start))
            {
                return null;
            }

            var elapsed = Stopwatch.GetElapsedTime(start, timestamp);
            if (elapsed < TimeSpan.Zero)
            {
                elapsed = TimeSpan.Zero;
            }

            RecordWindowExitLocked(elapsed);
            return elapsed;
        }
    }

    public TimeSpan? RecordProcessExitIfPending(TimeSpan quiet)
    {
        lock (_sync)
        {
            if (_windowMeasuredExitTime is not null || _stoppingAt.Count > 0)
            {
                return null;
            }

            var elapsed = quiet - TimeSpan.FromSeconds(_idleSeconds);
            if (elapsed < TimeSpan.Zero)
            {
                elapsed = TimeSpan.Zero;
            }

            RecordWindowExitLocked(elapsed);
            return elapsed;
        }
    }

    private void RecordWindowExitLocked(TimeSpan elapsed)
    {
        _windowMeasuredExitTime = _windowMeasuredExitTime is { } current && current > elapsed ? current : elapsed;
        _lastMeasuredExitTime = _windowMeasuredExitTime;
    }
}
