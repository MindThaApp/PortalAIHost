using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Platform.Windows.Pipes;

namespace Portal.AiHost.Platform.Windows.Tests.Pipes;

/// <summary>Regression tests for the pipe-ended paths that used to surface as UnobservedTaskException / IOException bursts.</summary>
public sealed class ControlPipeClientTests
{
    private static string NewName() => "PortalAIHost.Test." + Guid.NewGuid().ToString("N");

    private static Task<ControlEnvelope> Echo(ControlEnvelope r, CancellationToken ct) => Task.FromResult(ControlPipe.Ok(r.Id));

    [Fact]
    public async Task Exchange_round_trips_against_a_live_server()
    {
        var name = NewName();
        await using var server = ControlPipeServer.TryStart(name, Echo)!;
        await using var client = await ControlPipeClient.ConnectAsync(name, TimeSpan.FromSeconds(10));

        var answer = await client.ExchangeAsync(ControlTypes.GetStatus, null).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(answer);
    }

    [Fact]
    public async Task Server_going_away_fails_a_pending_exchange_with_IOException_and_raises_Disconnected()
    {
        var name = NewName();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = ControlPipeServer.TryStart(name, async (r, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return ControlPipe.Ok(r.Id);
        })!;
        await using var client = await ControlPipeClient.ConnectAsync(name, TimeSpan.FromSeconds(10));
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Disconnected += (_, _) => disconnected.TrySetResult();

        var pending = client.ExchangeAsync(ControlTypes.GetStatus, null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await server.DisposeAsync();

        await Assert.ThrowsAsync<IOException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Exchange_after_the_connection_ended_throws_IOException_without_writing()
    {
        var name = NewName();
        var server = ControlPipeServer.TryStart(name, Echo)!;
        await using var client = await ControlPipeClient.ConnectAsync(name, TimeSpan.FromSeconds(10));
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Disconnected += (_, _) => disconnected.TrySetResult();

        await server.DisposeAsync();
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.ThrowsAsync<IOException>(() => client.ExchangeAsync(ControlTypes.GetStatus, null));
    }

    [Fact]
    public async Task DisposeAsync_is_idempotent_and_safe_after_the_server_is_gone()
    {
        var name = NewName();
        var server = ControlPipeServer.TryStart(name, Echo)!;
        var client = await ControlPipeClient.ConnectAsync(name, TimeSpan.FromSeconds(10));

        await server.DisposeAsync();
        await client.DisposeAsync();
        await client.DisposeAsync();
    }

    [Fact]
    public async Task Unobserved_task_exceptions_are_not_raised_when_the_connection_drops_mid_exchange()
    {
        var unobserved = new List<Exception>();
        void Handler(object? s, UnobservedTaskExceptionEventArgs e) { lock (unobserved) { unobserved.Add(e.Exception); } }
        TaskScheduler.UnobservedTaskException += Handler;
        try
        {
            for (var i = 0; i < 5; i++)
            {
                var name = NewName();
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var server = ControlPipeServer.TryStart(name, async (r, ct) =>
                {
                    started.TrySetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                    return ControlPipe.Ok(r.Id);
                })!;
                await using var client = await ControlPipeClient.ConnectAsync(name, TimeSpan.FromSeconds(10));
                var pending = client.ExchangeAsync(ControlTypes.GetStatus, null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await server.DisposeAsync();
                await Assert.ThrowsAsync<IOException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Handler;
        }

        lock (unobserved)
        {
            Assert.DoesNotContain(unobserved, e => e.ToString().Contains("ControlPipe", StringComparison.Ordinal));
        }
    }
}
