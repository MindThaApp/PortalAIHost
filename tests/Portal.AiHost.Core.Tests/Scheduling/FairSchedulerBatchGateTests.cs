using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Scheduling;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Scheduling;

public sealed class FairSchedulerBatchGateTests
{
    [Fact]
    public async Task BatchGate_PausesBatchWithoutBlockingInteractiveAndResumesOnNotify()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero));
        var pauseBatch = true;
        using var scheduler = new FairScheduler(
            new FairSchedulerOptions
            {
                DefaultSlots = 2,
                BatchGate = () => pauseBatch
                    ? new BatchScheduleDecision(ShouldPause: true, Reason: "Paused on battery")
                    : new BatchScheduleDecision(ShouldPause: false, Reason: null),
            },
            time);

        var now = time.GetUtcNow();
        var batchTask = scheduler.AcquireAsync(
            new SchedulingRequest { Kind = "embed", AppId = "app-a", Priority = RequestPriority.Batch, Deadline = now.AddMinutes(30) },
            progress: null,
            CancellationToken.None);
        Assert.False(batchTask.IsCompleted);

        var interactiveLease = await scheduler.AcquireAsync(
            new SchedulingRequest { Kind = "embed", AppId = "app-b", Priority = RequestPriority.Interactive, Deadline = now.AddMinutes(30) },
            progress: null,
            CancellationToken.None);
        await interactiveLease.DisposeAsync();
        Assert.False(batchTask.IsCompleted);

        // Even past promotion age, BatchGate keeps batch deferred while paused.
        time.Advance(TimeSpan.FromMinutes(10));
        scheduler.NotifyScheduleChanged();
        Assert.False(batchTask.IsCompleted);

        pauseBatch = false;
        scheduler.NotifyScheduleChanged();
        var batchLease = await batchTask.WaitAsync(TimeSpan.FromSeconds(2));
        await batchLease.DisposeAsync();
    }

    [Fact]
    public void HostSettings_BatchScheduleProperties_RoundTripWithLegacyDefaults()
    {
        var legacy = JsonSerializer.Deserialize("{}", AiHostJsonContext.Default.HostSettings)!;
        Assert.True(legacy.BatchPauseOnBattery);
        Assert.True(legacy.BatchPauseWhenGpuBusy);
        Assert.False(legacy.BatchOvernightOnly);
        Assert.Equal(22, legacy.BatchOvernightStartHour);
        Assert.Equal(7, legacy.BatchOvernightEndHour);

        var custom = new HostSettings
        {
            BatchPauseOnBattery = false,
            BatchPauseWhenGpuBusy = false,
            BatchOvernightOnly = true,
            BatchOvernightStartHour = 23,
            BatchOvernightEndHour = 6,
        };
        var json = JsonSerializer.Serialize(custom, AiHostJsonContext.Default.HostSettings);
        var roundTrip = JsonSerializer.Deserialize(json, AiHostJsonContext.Default.HostSettings)!;
        Assert.False(roundTrip.BatchPauseOnBattery);
        Assert.False(roundTrip.BatchPauseWhenGpuBusy);
        Assert.True(roundTrip.BatchOvernightOnly);
        Assert.Equal(23, roundTrip.BatchOvernightStartHour);
        Assert.Equal(6, roundTrip.BatchOvernightEndHour);
    }
}
