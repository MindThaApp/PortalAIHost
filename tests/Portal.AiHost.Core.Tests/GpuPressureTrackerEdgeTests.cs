using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Runtime;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class GpuPressureTrackerEdgeTests
{
    private static GpuPressureReading LoadReading(int pid, double percent, long otherVram = 0, long freeVram = 8_000_000_000, long totalVram = 12_000_000_000) =>
        new([new GpuProcessLoad(pid, percent)], new Dictionary<int, long> { [pid] = otherVram }, freeVram, totalVram);

    [Fact]
    public void InitialState_IsUnknownWithNoSample()
    {
        var tracker = new GpuPressureTracker();
        Assert.Equal(GpuPressureStates.Unknown, tracker.Current.State);
        Assert.Equal(GpuPressureReasons.NoSample, tracker.Current.Reason);
    }

    [Fact]
    public void NullReading_StaysUnknownWithNoCounters()
    {
        var tracker = new GpuPressureTracker(new GpuPressureOptions { EnterSamples = 1 });
        tracker.Update(null);
        Assert.Equal(GpuPressureStates.Unknown, tracker.Current.State);
        Assert.Equal(GpuPressureReasons.NoCounters, tracker.Current.Reason);
    }

    [Fact]
    public void Hysteresis_RequiresEnterSamplesToBecomeBusyAndClearSamplesToClear()
    {
        var tracker = new GpuPressureTracker(new GpuPressureOptions { EnterSamples = 3, ClearSamples = 4 });
        var busy = LoadReading(99999, 80);
        var quiet = LoadReading(99999, 5);

        tracker.Update(busy);
        tracker.Update(busy);
        Assert.NotEqual(GpuPressureStates.Busy, tracker.Current.State);

        tracker.Update(busy);
        Assert.Equal(GpuPressureStates.Busy, tracker.Current.State);
        Assert.Equal(GpuPressureReasons.OtherAppLoad, tracker.Current.Reason);

        // 3 quiet samples are not enough to clear
        tracker.Update(quiet);
        tracker.Update(quiet);
        tracker.Update(quiet);
        Assert.Equal(GpuPressureStates.Busy, tracker.Current.State);

        // 4th quiet sample clears
        tracker.Update(quiet);
        Assert.Equal(GpuPressureStates.None, tracker.Current.State);
    }

    [Fact]
    public void BriefSpike_DoesNotTriggerBusy()
    {
        var tracker = new GpuPressureTracker(new GpuPressureOptions { EnterSamples = 3 });
        var busy = LoadReading(99999, 90);
        var quiet = LoadReading(99999, 0);

        tracker.Update(busy);
        tracker.Update(busy);
        tracker.Update(quiet);
        tracker.Update(busy);
        Assert.NotEqual(GpuPressureStates.Busy, tracker.Current.State);
    }

    [Fact]
    public void OwnProcessEngineAndHelper_AreSubtractedFromOtherLoad()
    {
        var tracker = new GpuPressureTracker(new GpuPressureOptions { EnterSamples = 1 })
        {
            EngineOwn = pid => pid == 2001,
            HelperOwn = pid => pid == 3001,
        };

        tracker.Update(LoadReading(Environment.ProcessId, 95));
        Assert.Equal(GpuPressureStates.None, tracker.Current.State);

        tracker.Update(LoadReading(2001, 95));
        Assert.Equal(GpuPressureStates.None, tracker.Current.State);

        tracker.Update(LoadReading(3001, 95));
        Assert.Equal(GpuPressureStates.None, tracker.Current.State);
    }

    [Fact]
    public void LowFreeVramWithOtherAppMemory_TriggersBusyOtherAppMemory()
    {
        var tracker = new GpuPressureTracker(new GpuPressureOptions { EnterSamples = 1 });
        // Total 10 GB, free 1 GB (10% < 15%), other app holds 3 GB (30% >= 20%)
        var reading = LoadReading(99999, 10, otherVram: 3_000_000_000, freeVram: 1_000_000_000, totalVram: 10_000_000_000);
        tracker.Update(reading);

        Assert.Equal(GpuPressureStates.Busy, tracker.Current.State);
        Assert.Equal(GpuPressureReasons.OtherAppMemory, tracker.Current.Reason);
    }

    [Fact]
    public void LowFreeVramHeldByOwnEngine_DoesNotTriggerBusy()
    {
        var tracker = new GpuPressureTracker(new GpuPressureOptions { EnterSamples = 1 })
        {
            EngineOwn = pid => pid == 2001,
        };
        var reading = LoadReading(2001, 10, otherVram: 8_000_000_000, freeVram: 1_000_000_000, totalVram: 10_000_000_000);
        tracker.Update(reading);

        Assert.Equal(GpuPressureStates.None, tracker.Current.State);
    }

    [Theory]
    [InlineData(0, GpuPressureStates.None)]
    [InlineData(25, GpuPressureStates.None)]
    [InlineData(49, GpuPressureStates.None)]
    [InlineData(50, GpuPressureStates.Busy)]
    [InlineData(75, GpuPressureStates.Busy)]
    [InlineData(100, GpuPressureStates.Busy)]
    [InlineData(120, GpuPressureStates.Busy)]
    public void BusyUtilisationThreshold_ClassifiesBoundaryCorrectly(double percent, string expectedState)
    {
        var tracker = new GpuPressureTracker(new GpuPressureOptions { EnterSamples = 1, BusyUtilisationPercent = 50 });
        tracker.Update(LoadReading(99999, percent));
        Assert.Equal(expectedState, tracker.Current.State);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void EnterSamples_ExactCountRequiredBeforeTransition(int enterSamples)
    {
        var tracker = new GpuPressureTracker(new GpuPressureOptions { EnterSamples = enterSamples });
        var busy = LoadReading(99999, 80);

        for (int i = 0; i < enterSamples - 1; i++)
        {
            tracker.Update(busy);
            Assert.NotEqual(GpuPressureStates.Busy, tracker.Current.State);
        }

        tracker.Update(busy);
        Assert.Equal(GpuPressureStates.Busy, tracker.Current.State);
    }
}
