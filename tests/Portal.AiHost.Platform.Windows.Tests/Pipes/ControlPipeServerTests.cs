using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Platform.Windows.Pipes;

namespace Portal.AiHost.Platform.Windows.Tests.Pipes;

public sealed class ControlPipeServerTests
{
    private static string NewName() => "PortalAIHost.Test." + Guid.NewGuid().ToString("N");

    private static Task<ControlEnvelope> Echo(ControlEnvelope r, CancellationToken ct) => Task.FromResult(ControlPipe.Ok(r.Id));

    private static async Task<NamedPipeClientStream> ConnectAsync(string name)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        return pipe;
    }

    private static async Task<string?> AskAsync(NamedPipeClientStream pipe, string id)
    {
        try
        {
            await pipe.WriteAsync(Encoding.UTF8.GetBytes("{\"id\":\"" + id + "\",\"type\":\"get_status\"}\n"));
            await pipe.FlushAsync();
            var reader = new StreamReader(pipe, leaveOpen: true);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await reader.ReadLineAsync(cts.Token);
        }
        catch (IOException)
        {
            return null; // The server closed this connection (over the cap).
        }
    }

    [Fact]
    public async Task Many_short_clients_never_free_the_name()
    {
        var name = NewName();
        await using var server = ControlPipeServer.TryStart(name, Echo);
        Assert.NotNull(server);

        // More than MaxConnections at once, and more than the old fixed instance limit in total.
        await Task.WhenAll(Enumerable.Range(0, 20).Select(async i =>
        {
            await using var pipe = await ConnectAsync(name);
            var line = await AskAsync(pipe, "r" + i);
            _ = line; // Extra connections over the cap are closed without an answer; both outcomes are fine here.
        }));

        await Task.Delay(200);
        Assert.Null(ControlPipeServer.TryStart(name, Echo));

        await using var after = await ConnectAsync(name);
        Assert.Contains("\"after\"", await AskAsync(after, "after"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Connections_over_the_cap_are_closed_and_the_server_keeps_answering()
    {
        var name = NewName();
        await using var server = ControlPipeServer.TryStart(name, Echo)!;
        var held = new List<NamedPipeClientStream>();
        try
        {
            for (var i = 0; i < ControlPipeServer.MaxConnections; i++)
            {
                var p = await ConnectAsync(name);
                held.Add(p);
                Assert.NotNull(await AskAsync(p, "h" + i));
            }

            await using var extra = await ConnectAsync(name);
            Assert.Null(await AskAsync(extra, "extra"));
            Assert.Equal(ControlPipeServer.MaxConnections, server.ConnectionCount);
        }
        finally
        {
            foreach (var p in held)
            {
                await p.DisposeAsync();
            }
        }

        await Task.Delay(300);
        await using var again = await ConnectAsync(name);
        Assert.NotNull(await AskAsync(again, "again"));
    }

    [Fact]
    public async Task Closing_a_connection_cancels_its_running_request()
    {
        var name = NewName();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = ControlPipeServer.TryStart(name, async (r, ct) =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                cancelled.TrySetResult();
                throw;
            }

            return ControlPipe.Ok(r.Id);
        })!;

        var pipe = await ConnectAsync(name);
        await pipe.WriteAsync("{\"id\":\"1\",\"type\":\"try_it_chat\"}\n"u8.ToArray());
        await pipe.FlushAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await pipe.DisposeAsync();
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_window_that_never_reads_is_dropped_and_broadcast_stays_quick()
    {
        var name = NewName();
        await using var server = ControlPipeServer.TryStart(name, Echo, acceptNow: false)!;
        server.WriteTimeout = TimeSpan.FromMilliseconds(300);
        server.Begin();
        await using var pipe = await ConnectAsync(name);
        for (var i = 0; i < 50 && server.ConnectionCount == 0; i++)
        {
            await Task.Delay(50);
        }

        var big = JsonSerializer.SerializeToElement(new string('x', 64 * 1024));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 500; i++)
        {
            await server.BroadcastAsync(ControlTypes.EventDownloadProgress, big);
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
        for (var i = 0; i < 200 && server.ConnectionCount > 0; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(0, server.ConnectionCount);
    }

    [Fact]
    public async Task Held_name_answers_queued_requests_after_begin()
    {
        var name = NewName();
        await using var server = ControlPipeServer.TryStart(name, Echo, acceptNow: false)!;
        Assert.Null(ControlPipeServer.TryStart(name, Echo));
        await using var pipe = await ConnectAsync(name);
        var ask = AskAsync(pipe, "early");
        await Task.Delay(200);
        Assert.False(ask.IsCompleted);
        server.Begin();
        Assert.Contains("\"early\"", await ask, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dispose_twice_never_throws()
    {
        var server = ControlPipeServer.TryStart(NewName(), Echo)!;
        await server.DisposeAsync();
        await server.DisposeAsync();
    }

    [Fact]
    public async Task Probe_reports_the_current_user_as_holder()
    {
        var name = NewName();
        await using var server = ControlPipeServer.TryStart(name, Echo)!;
        Assert.Equal(PipeHolder.CurrentUser, await ControlPipeServer.ProbeHolderAsync(name, TimeSpan.FromSeconds(3)));
        Assert.Equal(PipeHolder.None, await ControlPipeServer.ProbeHolderAsync(NewName(), TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public async Task Rejected_client_pid_is_disconnected_without_dispatching_commands()
    {
        var name = NewName();
        var handlerCalls = 0;
        var seenPid = 0;
        await using var server = ControlPipeServer.TryStart(name, (r, _) =>
        {
            Interlocked.Increment(ref handlerCalls);
            return Task.FromResult(ControlPipe.Ok(r.Id));
        }, allowClientPid: pid =>
        {
            Volatile.Write(ref seenPid, pid);
            return false;
        })!;

        await using var pipe = await ConnectAsync(name);
        Assert.Null(await AskAsync(pipe, "blocked"));
        Assert.Equal(0, Volatile.Read(ref handlerCalls));
        Assert.Equal(Environment.ProcessId, Volatile.Read(ref seenPid));
        Assert.Equal(1, server.RejectedConnectionCount);
    }

    [Fact]
    public void Client_policy_enforces_package_family_for_packaged_host()
    {
        var server = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            100, "MindtheApp.PortalAIHost_24e29cj9741rt", @"C:\Program Files\WindowsApps\Host\PortalAIHost.Service.exe",
            Verified: true, SameUser: true, PortalApp: true);

        var samePackage = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            200, "MindtheApp.PortalAIHost_24e29cj9741rt", @"C:\Program Files\WindowsApps\Host\PortalAIHost.App.exe",
            Verified: true, SameUser: true, PortalApp: true);
        var otherPackage = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            201, "Other.App_1234567890abc", @"C:\Program Files\WindowsApps\Other\Other.exe",
            Verified: true, SameUser: true);
        var unpackagedSameUser = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            202, null, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
            Verified: false, SameUser: true);
        var otherUserSamePackage = samePackage with { ProcessId = 203, SameUser = false };

        Assert.True(ControlPipeClientPolicy.IsAllowed(server, samePackage));
        Assert.False(ControlPipeClientPolicy.IsAllowed(server, otherPackage));
        Assert.False(ControlPipeClientPolicy.IsAllowed(server, unpackagedSameUser));
        Assert.False(ControlPipeClientPolicy.IsAllowed(server, otherUserSamePackage));
        Assert.False(ControlPipeClientPolicy.IsAllowed(server, null));
    }

    [Fact]
    public void Client_policy_enforces_sibling_exe_paths_for_unpackaged_host()
    {
        var server = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            100, null, @"C:\App\Service\PortalAIHost.Service.exe", Verified: false, SameUser: true);

        var siblingParentApp = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            200, null, @"C:\App\PortalAIHost.App.exe", Verified: false, SameUser: true);
        var siblingSameDirApp = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            201, null, @"C:\App\Service\PortalAIHost.exe", Verified: false, SameUser: true);
        var secondServiceInstance = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            202, null, @"C:\App\Service\PortalAIHost.Service.exe", Verified: false, SameUser: true);
        var spoofedNameOutsideDir = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            203, null, @"C:\Temp\PortalAIHost.App.exe", Verified: false, SameUser: true);
        var arbitrarySameUserExe = new Portal.AiHost.Core.Abstractions.CallerIdentity(
            204, null, @"C:\Windows\System32\cmd.exe", Verified: false, SameUser: true);
        var otherUser = siblingParentApp with { ProcessId = 205, SameUser = false };

        Assert.True(ControlPipeClientPolicy.IsAllowed(server, siblingParentApp));
        Assert.True(ControlPipeClientPolicy.IsAllowed(server, siblingSameDirApp));
        Assert.True(ControlPipeClientPolicy.IsAllowed(server, secondServiceInstance));
        Assert.False(ControlPipeClientPolicy.IsAllowed(server, spoofedNameOutsideDir));
        Assert.False(ControlPipeClientPolicy.IsAllowed(server, arbitrarySameUserExe));
        Assert.False(ControlPipeClientPolicy.IsAllowed(server, otherUser));
    }

    [Fact]
    public async Task Rejected_and_cancelled_exchanges_never_leak_unobserved_io_exceptions()
    {
        var pipeName = "PortalAIHost.Test." + Guid.NewGuid().ToString("N");
        await using var server = ControlPipeServer.TryStart(
            pipeName,
            (_, _) => Task.FromResult(ControlPipe.Ok("1")),
            allowClientPid: _ => false)!;
        Assert.NotNull(server);

        var unobserved = new List<Exception>();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            lock (unobserved)
            {
                unobserved.Add(e.Exception);
            }
            e.SetObserved();
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            await RunRejectedPipeBurstAsync(pipeName);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            lock (unobserved)
            {
                Assert.Empty(unobserved);
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static async Task RunRejectedPipeBurstAsync(string pipeName)
    {
        for (var i = 0; i < 20; i++)
        {
            await using var client = await ControlPipeClient.ConnectAsync(pipeName, TimeSpan.FromSeconds(2));
            using var cts = new CancellationTokenSource();
            if (i % 2 == 0)
            {
                cts.CancelAfter(1);
            }

            try
            {
                await client.ExchangeAsync(ControlTypes.GetStatus, null, cts.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
            }
        }

        // Also cover TryItStreamAsync cancellation after the server disconnects.
        await using var tryItClient = await ControlPipeClient.ConnectAsync(pipeName, TimeSpan.FromSeconds(2));
        using var tryItCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(5));
        try
        {
            await tryItClient.TryItStreamAsync(new ChatCompletionRequest(), (_, _) => { }, tryItCts.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }
}
