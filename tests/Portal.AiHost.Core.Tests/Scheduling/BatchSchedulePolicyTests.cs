using Portal.AiHost.Core.Scheduling;
using Xunit;

namespace Portal.AiHost.Core.Tests.Scheduling;

public sealed class BatchSchedulePolicyTests
{
    [Fact]
    public void Evaluate_PausesOnBatteryOnlyWhenEnabled()
    {
        var signals = new BatchRuntimeSignals(OnBattery: true, GpuLoadPercent: 10, LocalTime: new TimeOnly(23, 0));

        var paused = BatchSchedulePolicy.Evaluate(new BatchScheduleSettings(PauseOnBattery: true), signals);
        var allowed = BatchSchedulePolicy.Evaluate(new BatchScheduleSettings(PauseOnBattery: false), signals);

        Assert.True(paused.ShouldPause);
        Assert.Equal("Paused on battery power", paused.Reason);
        Assert.False(allowed.ShouldPause);
        Assert.Null(allowed.Reason);
    }

    [Theory]
    [InlineData(69, false)]
    [InlineData(70, true)]
    [InlineData(95, true)]
    public void Evaluate_RespectsHighGpuLoadThreshold(int gpuLoad, bool expectedPause)
    {
        var settings = new BatchScheduleSettings(PauseOnBattery: false, PauseDuringHighGpuLoad: true, HighGpuLoadThresholdPercent: 70);
        var signals = new BatchRuntimeSignals(OnBattery: false, GpuLoadPercent: gpuLoad, LocalTime: new TimeOnly(12, 0));

        var decision = BatchSchedulePolicy.Evaluate(settings, signals);

        Assert.Equal(expectedPause, decision.ShouldPause);
    }

    [Theory]
    [InlineData(22, 0, true)]
    [InlineData(23, 30, true)]
    [InlineData(3, 15, true)]
    [InlineData(7, 0, false)]
    [InlineData(14, 0, false)]
    public void Evaluate_HandlesOvernightWrapAroundWindow(int hour, int minute, bool expectedAllowed)
    {
        var settings = new BatchScheduleSettings(
            PauseOnBattery: false,
            PauseDuringHighGpuLoad: false,
            OvernightOnly: true,
            OvernightStart: new TimeOnly(22, 0),
            OvernightEnd: new TimeOnly(7, 0));

        var decision = BatchSchedulePolicy.Evaluate(
            settings,
            new BatchRuntimeSignals(OnBattery: false, GpuLoadPercent: 0, LocalTime: new TimeOnly(hour, minute)));

        Assert.Equal(!expectedAllowed, decision.ShouldPause);
    }

    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(23, 0, false)]
    public void Evaluate_HandlesSameDayWindow(int hour, int minute, bool expectedAllowed)
    {
        var settings = new BatchScheduleSettings(
            PauseOnBattery: false,
            PauseDuringHighGpuLoad: false,
            OvernightOnly: true,
            OvernightStart: new TimeOnly(1, 0),
            OvernightEnd: new TimeOnly(5, 0));

        var decision = BatchSchedulePolicy.Evaluate(
            settings,
            new BatchRuntimeSignals(OnBattery: false, GpuLoadPercent: 0, LocalTime: new TimeOnly(hour, minute)));

        Assert.Equal(!expectedAllowed, decision.ShouldPause);
    }
}
