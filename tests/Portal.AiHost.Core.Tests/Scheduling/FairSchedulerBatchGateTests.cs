using Portal.AiHost.Contracts;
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
}
