using System.Globalization;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Core.Overnight;

/// <summary>How long the user has not touched the keyboard or mouse (Windows: GetLastInputInfo, a read-only query).</summary>
public interface IIdleTimeProvider
{
    TimeSpan GetIdleTime();
}

/// <summary>The ease-off readings the overnight queue looks at. Each call must be quick; the queue asks every few seconds.</summary>
public interface IOvernightSensors
{
    /// <summary>A full-screen program (game, video, presentation) is in front.</summary>
    bool IsFullscreen();

    /// <summary>Another program uses the graphics card heavily (GpuPressureTracker busy).</summary>
    bool IsGpuBusy();

    /// <summary>Another Portal app asked the host to ease off (an ease-off lease is active).</summary>
    bool IsAppBusy();

    bool IsOnBattery();
}

/// <summary>Sensors made of delegates (the host wires its existing readings in); a null delegate reads false.</summary>
public sealed class DelegateOvernightSensors(Func<bool>? fullscreen, Func<bool>? gpuBusy, Func<bool>? appBusy, Func<bool>? onBattery)
    : IOvernightSensors
{
    public bool IsFullscreen() => fullscreen?.Invoke() == true;
    public bool IsGpuBusy() => gpuBusy?.Invoke() == true;
    public bool IsAppBusy() => appBusy?.Invoke() == true;
    public bool IsOnBattery() => onBattery?.Invoke() == true;
}

/// <summary>An idle reading that never reports idle (no reading available).</summary>
public sealed class NeverIdleTimeProvider : IIdleTimeProvider
{
    public TimeSpan GetIdleTime() => TimeSpan.Zero;
}

/// <summary>Whether a job may start now, and the status to show.</summary>
public sealed record OvernightDecision(bool CanStart, string State, string? PauseReason);

/// <summary>
/// Decides when the overnight queue may start a job: the schedule (quiet hours, idle time, Run now, Paused) and the
/// ease-off rules (full-screen program, busy graphics card, another app's ease-off request, battery). Once every ease-off
/// rule has cleared, the queue waits a cooldown (60 seconds by default) so alt-tabbing in a game does not flap it.
/// Clock, sensors and idle time are injected, so every decision can be tested exactly. Thread-safe.
/// </summary>
public sealed class OvernightScheduleEvaluator
{
    public static readonly TimeSpan DefaultCooldown = TimeSpan.FromSeconds(60);
    public const int MinIdleMinutes = 5;
    public const int MaxIdleMinutes = 60;

    private readonly TimeProvider _time;
    private readonly IOvernightSensors _sensors;
    private readonly IIdleTimeProvider _idle;
    private readonly TimeZoneInfo? _zone;
    private readonly Lock _gate = new();
    private DateTimeOffset? _lastEaseOffAt;
    private string? _lastEaseOffReason;

    public OvernightScheduleEvaluator(TimeProvider time, IOvernightSensors sensors, IIdleTimeProvider idle, TimeSpan? cooldown = null,
        TimeZoneInfo? zone = null)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _sensors = sensors ?? throw new ArgumentNullException(nameof(sensors));
        _idle = idle ?? throw new ArgumentNullException(nameof(idle));
        Cooldown = cooldown ?? DefaultCooldown;
        _zone = zone;
    }

    public TimeSpan Cooldown { get; }

    /// <summary>Local wall-clock time now (the injected zone, else the clock's local zone).</summary>
    public DateTimeOffset LocalNow() => TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _zone ?? _time.LocalTimeZone);

    /// <summary>The decision for the next job. <paramref name="hasWork"/> false: the queue is idle (and the PC free to sleep).</summary>
    public OvernightDecision Evaluate(OvernightSchedule schedule, bool hasWork)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (schedule.Mode == OvernightScheduleModes.Paused)
        {
            return new OvernightDecision(false, OvernightQueueStates.PausedUser, OvernightPauseReasons.UserPaused);
        }

        var ease = EaseOffNow(schedule);
        if (!hasWork)
        {
            return new OvernightDecision(false, OvernightQueueStates.Idle, null);
        }

        if (ease is not null)
        {
            return new OvernightDecision(false, StateFor(ease), ease);
        }

        lock (_gate)
        {
            if (_lastEaseOffAt is { } at)
            {
                if (_time.GetUtcNow() - at < Cooldown)
                {
                    return new OvernightDecision(false, OvernightQueueStates.Cooldown, _lastEaseOffReason);
                }

                _lastEaseOffAt = null;
                _lastEaseOffReason = null;
            }
        }

        if (schedule.Mode == OvernightScheduleModes.RunNow)
        {
            return new OvernightDecision(true, OvernightQueueStates.Ready, null);
        }

        var quiet = InQuietHours(TimeOnly.FromTimeSpan(LocalNow().TimeOfDay), ParseTime(schedule.QuietStartLocal, new TimeOnly(23, 0)),
            ParseTime(schedule.QuietEndLocal, new TimeOnly(7, 0)));
        var idle = IsIdle(schedule);
        return schedule.Mode switch
        {
            OvernightScheduleModes.QuietOnly => quiet
                ? new OvernightDecision(true, OvernightQueueStates.Ready, null)
                : new OvernightDecision(false, OvernightQueueStates.WaitingQuietHours, null),
            OvernightScheduleModes.IdleOnly => idle
                ? new OvernightDecision(true, OvernightQueueStates.Ready, null)
                : new OvernightDecision(false, OvernightQueueStates.WaitingIdle, null),
            _ => quiet || idle
                ? new OvernightDecision(true, OvernightQueueStates.Ready, null)
                : new OvernightDecision(false, OvernightQueueStates.WaitingQuietOrIdle, null),
        };
    }

    /// <summary>
    /// The first ease-off rule that is on and true now (app_busy, fullscreen, gpu_busy, battery), or null. A true reading also
    /// restarts the cooldown. Used before a job starts and on every tick while one runs (preemption).
    /// </summary>
    public string? EaseOffNow(OvernightSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        string? reason = null;
        if (Safe(_sensors.IsAppBusy))
        {
            reason = OvernightPauseReasons.AppBusy;
        }
        else if (schedule.PauseOnFullscreen && Safe(_sensors.IsFullscreen))
        {
            reason = OvernightPauseReasons.Fullscreen;
        }
        else if (schedule.PauseOnGpuBusy && Safe(_sensors.IsGpuBusy))
        {
            reason = OvernightPauseReasons.GpuBusy;
        }
        else if (schedule.PauseOnBattery && Safe(_sensors.IsOnBattery))
        {
            reason = OvernightPauseReasons.Battery;
        }

        if (reason is not null)
        {
            lock (_gate)
            {
                _lastEaseOffAt = _time.GetUtcNow();
                _lastEaseOffReason = reason;
            }
        }

        return reason;
    }

    /// <summary>The status chip for an ease-off reason: battery has its own, everything else is "gaming / GPU".</summary>
    public static string StateFor(string reason) =>
        reason == OvernightPauseReasons.Battery ? OvernightQueueStates.PausedBattery : OvernightQueueStates.PausedGpu;

    /// <summary>
    /// True when <paramref name="now"/> is inside [start, end). A start later than the end spans midnight (23:00 to 07:00);
    /// a start equal to the end is an empty window.
    /// </summary>
    public static bool InQuietHours(TimeOnly now, TimeOnly start, TimeOnly end)
    {
        if (start == end)
        {
            return false;
        }

        return start < end ? now >= start && now < end : now >= start || now < end;
    }

    /// <summary>Reads "HH:mm" (24-hour). Anything else gives <paramref name="fallback"/>.</summary>
    public static TimeOnly ParseTime(string? text, TimeOnly fallback) =>
        TryParseTime(text, out var t) ? t : fallback;

    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private bool IsIdle(OvernightSchedule schedule)
    {
        var minutes = Math.Clamp(schedule.IdleMinutes, MinIdleMinutes, MaxIdleMinutes);
        TimeSpan idle;
        try
        {
            idle = _idle.GetIdleTime();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }

        return idle >= TimeSpan.FromMinutes(minutes);
    }

    private static bool Safe(Func<bool> check)
    {
        try
        {
            return check();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}
