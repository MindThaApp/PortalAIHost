using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Overnight;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Overnight;

public sealed class OvernightScheduleEvaluatorTests
{
    private static DateTimeOffset At(int h, int m) => new(2026, 12, 10, h, m, 0, TimeSpan.Zero);

    private static (OvernightScheduleEvaluator Eval, ManualTimeProvider Time, FakeSensors Sensors, FakeIdleTime Idle) Make(DateTimeOffset now)
    {
        var time = new ManualTimeProvider(now);
        var sensors = new FakeSensors();
        var idle = new FakeIdleTime();
        return (new OvernightScheduleEvaluator(time, sensors, idle, zone: TimeZoneInfo.Utc), time, sensors, idle);
    }

    [Theory]
    [InlineData(22, 59, false)]
    [InlineData(23, 0, true)]
    [InlineData(0, 0, true)]
    [InlineData(2, 30, true)]
    [InlineData(6, 59, true)]
    [InlineData(7, 0, false)]
    [InlineData(12, 0, false)]
    public void QuietHours_SpanningMidnight(int h, int m, bool expected) =>
        Assert.Equal(expected, OvernightScheduleEvaluator.InQuietHours(new TimeOnly(h, m), new TimeOnly(23, 0), new TimeOnly(7, 0)));

    [Theory]
    [InlineData(8, 59, false)]
    [InlineData(9, 0, true)]
    [InlineData(16, 59, true)]
    [InlineData(17, 0, false)]
    [InlineData(23, 30, false)]
    public void QuietHours_DaytimeWindow(int h, int m, bool expected) =>
        Assert.Equal(expected, OvernightScheduleEvaluator.InQuietHours(new TimeOnly(h, m), new TimeOnly(9, 0), new TimeOnly(17, 0)));

    [Fact]
    public void QuietHours_EqualStartAndEnd_IsEmpty() =>
        Assert.False(OvernightScheduleEvaluator.InQuietHours(new TimeOnly(3, 0), new TimeOnly(3, 0), new TimeOnly(3, 0)));

    [Theory]
    // mode, hour, idle minutes, can start, state
    [InlineData(OvernightScheduleModes.QuietOrIdle, 2, 0, true, OvernightQueueStates.Ready)]
    [InlineData(OvernightScheduleModes.QuietOrIdle, 14, 0, false, OvernightQueueStates.WaitingQuietOrIdle)]
    [InlineData(OvernightScheduleModes.QuietOrIdle, 14, 10, true, OvernightQueueStates.Ready)]
    [InlineData(OvernightScheduleModes.QuietOrIdle, 14, 9, false, OvernightQueueStates.WaitingQuietOrIdle)]
    [InlineData(OvernightScheduleModes.QuietOnly, 14, 30, false, OvernightQueueStates.WaitingQuietHours)]
    [InlineData(OvernightScheduleModes.QuietOnly, 23, 0, true, OvernightQueueStates.Ready)]
    [InlineData(OvernightScheduleModes.IdleOnly, 2, 0, false, OvernightQueueStates.WaitingIdle)]
    [InlineData(OvernightScheduleModes.IdleOnly, 14, 10, true, OvernightQueueStates.Ready)]
    [InlineData(OvernightScheduleModes.RunNow, 14, 0, true, OvernightQueueStates.Ready)]
    [InlineData(OvernightScheduleModes.Paused, 2, 60, false, OvernightQueueStates.PausedUser)]
    public void Modes(string mode, int hour, int idleMinutes, bool canStart, string state)
    {
        var (eval, _, _, idle) = Make(At(hour, 0));
        idle.Idle = TimeSpan.FromMinutes(idleMinutes);
        var d = eval.Evaluate(new OvernightSchedule { Mode = mode, IdleMinutes = 10 }, hasWork: true);
        Assert.Equal(canStart, d.CanStart);
        Assert.Equal(state, d.State);
    }

    [Fact]
    public void EmptyQueue_IsIdle_AndNeverStarts()
    {
        var (eval, _, _, _) = Make(At(2, 0));
        var d = eval.Evaluate(new OvernightSchedule { Mode = OvernightScheduleModes.RunNow }, hasWork: false);
        Assert.False(d.CanStart);
        Assert.Equal(OvernightQueueStates.Idle, d.State);
    }

    [Fact]
    public void IdleThreshold_IsClampedTo5To60Minutes()
    {
        var (eval, _, _, idle) = Make(At(14, 0));
        idle.Idle = TimeSpan.FromMinutes(5);
        Assert.True(eval.Evaluate(new OvernightSchedule { Mode = OvernightScheduleModes.IdleOnly, IdleMinutes = 1 }, true).CanStart);
        idle.Idle = TimeSpan.FromMinutes(59);
        Assert.False(eval.Evaluate(new OvernightSchedule { Mode = OvernightScheduleModes.IdleOnly, IdleMinutes = 500 }, true).CanStart);
    }

    [Theory]
    [InlineData("fullscreen", OvernightPauseReasons.Fullscreen, OvernightQueueStates.PausedGpu)]
    [InlineData("gpu", OvernightPauseReasons.GpuBusy, OvernightQueueStates.PausedGpu)]
    [InlineData("app", OvernightPauseReasons.AppBusy, OvernightQueueStates.PausedGpu)]
    [InlineData("battery", OvernightPauseReasons.Battery, OvernightQueueStates.PausedBattery)]
    public void EaseOff_BlocksEvenRunNow(string sensor, string reason, string state)
    {
        var (eval, _, sensors, _) = Make(At(2, 0));
        Set(sensors, sensor, true);
        var d = eval.Evaluate(new OvernightSchedule { Mode = OvernightScheduleModes.RunNow }, true);
        Assert.False(d.CanStart);
        Assert.Equal(reason, d.PauseReason);
        Assert.Equal(state, d.State);
    }

    [Theory]
    [InlineData("fullscreen")]
    [InlineData("gpu")]
    [InlineData("battery")]
    public void EaseOff_RuleTurnedOff_IsIgnored(string sensor)
    {
        var (eval, _, sensors, _) = Make(At(2, 0));
        Set(sensors, sensor, true);
        var schedule = new OvernightSchedule { PauseOnBattery = false, PauseOnFullscreen = false, PauseOnGpuBusy = false };
        Assert.True(eval.Evaluate(schedule, true).CanStart);
    }

    [Fact]
    public void Cooldown_WaitsSixtySecondsAfterTheLastEaseOffReading()
    {
        var (eval, time, sensors, _) = Make(At(2, 0));
        var schedule = new OvernightSchedule();
        sensors.Fullscreen = true;
        Assert.Equal(OvernightQueueStates.PausedGpu, eval.Evaluate(schedule, true).State);

        sensors.Fullscreen = false;
        var d = eval.Evaluate(schedule, true);
        Assert.False(d.CanStart);
        Assert.Equal(OvernightQueueStates.Cooldown, d.State);
        Assert.Equal(OvernightPauseReasons.Fullscreen, d.PauseReason);

        time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(OvernightQueueStates.Cooldown, eval.Evaluate(schedule, true).State);

        // Alt-tab back into the game restarts the cooldown.
        sensors.Fullscreen = true;
        eval.Evaluate(schedule, true);
        sensors.Fullscreen = false;
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(OvernightQueueStates.Cooldown, eval.Evaluate(schedule, true).State);

        time.Advance(TimeSpan.FromSeconds(30));
        Assert.True(eval.Evaluate(schedule, true).CanStart);
    }

    [Fact]
    public void ThrowingSensor_ReadsFalse()
    {
        var time = new ManualTimeProvider(At(2, 0));
        var eval = new OvernightScheduleEvaluator(time,
            new DelegateOvernightSensors(() => throw new InvalidOperationException(), null, null, null), new FakeIdleTime(),
            zone: TimeZoneInfo.Utc);
        Assert.True(eval.Evaluate(new OvernightSchedule(), true).CanStart);
    }

    private static void Set(FakeSensors s, string sensor, bool value)
    {
        switch (sensor)
        {
            case "fullscreen": s.Fullscreen = value; break;
            case "gpu": s.GpuBusy = value; break;
            case "app": s.AppBusy = value; break;
            default: s.OnBattery = value; break;
        }
    }
}
