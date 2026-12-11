using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Portal.AiHost.Core.Services;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class UnattendedBatchSchedulerTests
{
    [Fact]
    public void GpuPause_BlocksAndResumesBatchExecution()
    {
        var scheduler = new UnattendedBatchScheduler();
        Assert.True(scheduler.CanRunNextBatchJob());

        scheduler.UpdateInteractiveGpuState(true);
        Assert.True(scheduler.IsPausedForInteractiveGpu);
        Assert.False(scheduler.CanRunNextBatchJob());

        scheduler.UpdateInteractiveGpuState(false);
        Assert.True(scheduler.CanRunNextBatchJob());
    }

    [Fact]
    public void Changed_RaisedOnlyWhenThePauseFlips()
    {
        var scheduler = new UnattendedBatchScheduler();
        var seen = new List<bool>();
        scheduler.Changed += () => seen.Add(scheduler.IsPausedForInteractiveGpu);

        scheduler.UpdateInteractiveGpuState(false); // no change
        scheduler.UpdateInteractiveGpuState(true);
        scheduler.UpdateInteractiveGpuState(true); // no change
        scheduler.UpdateInteractiveGpuState(false);

        // The handler sees the new value (raised after the flag is set, outside the lock).
        Assert.Equal(new[] { true, false }, seen);
    }

    [Fact]
    public async Task Changed_HandlerMayReadStateWithoutDeadlock()
    {
        var scheduler = new UnattendedBatchScheduler();
        var reads = 0;
        scheduler.Changed += () =>
        {
            _ = scheduler.CanRunNextBatchJob();
            _ = scheduler.GetReadOnlyFeed();
            reads++;
        };

        var done = Task.Run(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                scheduler.UpdateInteractiveGpuState(i % 2 == 0);
            }
        });

        await done.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(100, reads);
        Assert.True(scheduler.CanRunNextBatchJob());
    }

    [Fact]
    public async Task RecordJobEvent_IsThreadSafeAndBounded()
    {
        var scheduler = new UnattendedBatchScheduler();
        var tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 40; i++)
            {
                scheduler.RecordJobEvent($"job-{worker}-{i}", $"Batch Task {i}", "Completed");
            }
        }));

        await Task.WhenAll(tasks);

        var feed = scheduler.GetReadOnlyFeed(200);
        Assert.Equal(200, feed.Count);
    }
}
