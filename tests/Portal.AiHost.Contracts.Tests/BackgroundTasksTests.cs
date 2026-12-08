using Portal.AiHost.Contracts;

namespace Portal.AiHost.Contracts.Tests;

public sealed class BackgroundTasksTests
{
    [Fact]
    public async Task Observe_PreventsUnobservedTaskExceptionAndRecordsOperationBreadcrumb()
    {
        var breadcrumbs = new List<string>();
        var faults = new List<(string Op, Exception Ex)>();
        var unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, e) =>
        {
            Interlocked.Increment(ref unobserved);
            e.SetObserved();
        };

        var prevBreadcrumb = BackgroundTasks.OnBreadcrumb;
        var prevFault = BackgroundTasks.OnFault;
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            BackgroundTasks.OnBreadcrumb = op => breadcrumbs.Add(op);
            BackgroundTasks.OnFault = (op, ex) => faults.Add((op, ex));

            var faulted = Task.Run(() => throw new IOException("simulated transient pipe break"));
            faulted.Observe("model.test_io");
            await Task.Delay(50);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.Equal(0, unobserved);
            Assert.Contains("model.test_io", breadcrumbs);
            Assert.Contains(faults, f => f.Op == "model.test_io" && f.Ex is IOException);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
            BackgroundTasks.OnBreadcrumb = prevBreadcrumb;
            BackgroundTasks.OnFault = prevFault;
        }
    }
}
