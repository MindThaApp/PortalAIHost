using PortalAIHost.App.Services;

namespace PortalAIHost.App.Tests;

public sealed class StartupDeferralTests
{
    [Fact]
    public async Task Runs_deferred_work_once_and_ignores_duplicate_calls()
    {
        var runs = 0;
        using var deferral = new StartupDeferral(work => work(CancellationToken.None));

        await deferral.ScheduleOnceAsync(_ =>
        {
            Interlocked.Increment(ref runs);
            return Task.CompletedTask;
        });
        await deferral.ScheduleOnceAsync(_ =>
        {
            Interlocked.Increment(ref runs);
            return Task.CompletedTask;
        });

        Assert.True(deferral.IsStarted);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task Disposed_deferral_does_not_run_scheduled_work()
    {
        var ran = false;
        var deferral = new StartupDeferral(work => work(CancellationToken.None));
        deferral.Dispose();

        await deferral.ScheduleOnceAsync(_ =>
        {
            ran = true;
            return Task.CompletedTask;
        });

        Assert.False(deferral.IsStarted);
        Assert.False(ran);
    }

    [Fact]
    public async Task Disposing_cancels_in_flight_work_cleanly()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deferral = new StartupDeferral();

        var task = deferral.ScheduleOnceAsync(async ct =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                throw;
            }
        });

        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        deferral.Dispose();
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await task;
    }
}
