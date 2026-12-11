namespace Portal.AiHost.Core.Scheduling;

/// <summary>User preferences controlling when background/batch inference jobs should pause.</summary>
public sealed record BatchScheduleSettings(
    bool PauseOnBattery = true,
    bool PauseDuringHighGpuLoad = true,
    bool OvernightOnly = false,
    TimeOnly? OvernightStart = null,
    TimeOnly? OvernightEnd = null,
    int HighGpuLoadThresholdPercent = 70);

/// <summary>Live power, GPU utilization, and local wall-clock signals evaluated before dispatching batch work.</summary>
public readonly record struct BatchRuntimeSignals(
    bool OnBattery,
    int GpuLoadPercent,
    TimeOnly LocalTime);

/// <summary>
/// Decision telling the host scheduler whether to defer background batch work. <paramref name="ForGpu"/> is true when
/// the pause is because the PC's graphics card is busy (a game or another heavy program), shown to apps as
/// <c>paused_for_gpu</c>.
/// </summary>
public sealed record BatchScheduleDecision(
    bool ShouldPause,
    string? Reason,
    bool ForGpu = false);

/// <summary>Evaluates battery, GPU contention, and overnight quiet-window rules for batch AI workloads.</summary>
public static class BatchSchedulePolicy
{
    public static readonly TimeOnly DefaultOvernightStart = new(22, 0);
    public static readonly TimeOnly DefaultOvernightEnd = new(7, 0);

    public static bool IsWithinWindow(TimeOnly time, TimeOnly start, TimeOnly end)
    {
        if (start == end)
        {
            return true;
        }

        return start < end
            ? time >= start && time < end
            : time >= start || time < end;
    }

    public static BatchScheduleDecision Evaluate(BatchScheduleSettings settings, BatchRuntimeSignals signals)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.PauseOnBattery && signals.OnBattery)
        {
            return new BatchScheduleDecision(ShouldPause: true, Reason: "Paused on battery power");
        }

        var threshold = Math.Clamp(settings.HighGpuLoadThresholdPercent, 10, 100);
        if (settings.PauseDuringHighGpuLoad && signals.GpuLoadPercent >= threshold)
        {
            return new BatchScheduleDecision(ShouldPause: true, Reason: "Paused while GPU is busy", ForGpu: true);
        }

        if (settings.OvernightOnly)
        {
            var start = settings.OvernightStart ?? DefaultOvernightStart;
            var end = settings.OvernightEnd ?? DefaultOvernightEnd;
            if (!IsWithinWindow(signals.LocalTime, start, end))
            {
                return new BatchScheduleDecision(ShouldPause: true, Reason: "Waiting for overnight batch window");
            }
        }

        return new BatchScheduleDecision(ShouldPause: false, Reason: null);
    }
}
