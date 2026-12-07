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
