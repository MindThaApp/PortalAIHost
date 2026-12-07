using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using PortalAIHost.Soak;

namespace Portal.AiHost.Engine.Tests;

public class IdleUnloadLagTests
{
    [Fact]
    public void FormatIdleUnloadLogEmitsOneClearLineInMs()
    {
        var line = EngineSupervisor.FormatIdleUnloadLog(ModelKinds.Chat, TimeSpan.FromMilliseconds(1234.6));
        Assert.Equal("idle unload chat: engine exited in 1235 ms", line);
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);

        Assert.Equal("idle unload embedding: engine exited in 0 ms",
            EngineSupervisor.FormatIdleUnloadLog(ModelKinds.Embedding, TimeSpan.FromMilliseconds(-5)));
    }

    [Fact]
    public async Task IdleUnloadLogsOneLineWithElapsedMsPerUnload()
    {
        var logs = new ConcurrentQueue<string>();
        var opts = new EngineSupervisorOptions
        {
            ResolveBinary = (_, _) => new EngineBinary("cpu", Stub.Exe),
            HealthPollInterval = TimeSpan.FromMilliseconds(50),
            LoadTimeout = TimeSpan.FromSeconds(20),
            HeartbeatInterval = TimeSpan.FromMilliseconds(200),
            HeartbeatTimeout = TimeSpan.FromSeconds(1),
            RestartBackoff = [TimeSpan.FromMilliseconds(50)],
            MaxCrashes = 3,
            IdleUnloadAfter = TimeSpan.FromMilliseconds(350),
            KillWait = TimeSpan.FromSeconds(5),
            Log = logs.Enqueue,
        };

        await using var supervisor = new EngineSupervisor(ModelKinds.Chat, new StubAdapter(), opts);
        await supervisor.StartAsync(Stub.Spec(), CancellationToken.None);
        await Stub.WaitFor(() => supervisor.State == EngineState.Stopped && logs.Count == 1, 10000);

        // Start a second time and verify manual StopAsync does NOT emit an idle-unload line.
        await supervisor.StartAsync(Stub.Spec(), CancellationToken.None);
        await supervisor.StopAsync(CancellationToken.None);
        Assert.Single(logs);

        // Start a third time and let idle unload fire again -> exactly 2 lines total.
        await supervisor.StartAsync(Stub.Spec(), CancellationToken.None);
        await Stub.WaitFor(() => supervisor.State == EngineState.Stopped && logs.Count == 2, 10000);

        var lines = logs.ToArray();
        Assert.Equal(2, lines.Length);
        foreach (var line in lines)
        {
            var m = Regex.Match(line, @"^idle unload chat: engine exited in (\d+) ms$");
            Assert.True(m.Success, $"Unexpected log line: {line}");
            var ms = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.InRange(ms, 0, 10000);
        }
    }

    [Fact]
    public async Task IdleUnloadPolicyAlsoEmitsOneLogLine()
    {
        var logs = new ConcurrentQueue<string>();
        var opts = new EngineSupervisorOptions
        {
            ResolveBinary = (_, _) => new EngineBinary("cpu", Stub.Exe),
            HealthPollInterval = TimeSpan.FromMilliseconds(50),
            LoadTimeout = TimeSpan.FromSeconds(20),
            HeartbeatInterval = TimeSpan.FromMilliseconds(200),
            HeartbeatTimeout = TimeSpan.FromSeconds(1),
            RestartBackoff = [TimeSpan.FromMilliseconds(50)],
            MaxCrashes = 3,
            IdleUnloadPolicy = () => TimeSpan.FromMilliseconds(200),
            KillWait = TimeSpan.FromSeconds(5),
            Log = logs.Enqueue,
        };

        await using var supervisor = new EngineSupervisor(ModelKinds.Embedding, new StubAdapter(), opts);
        await supervisor.StartAsync(Stub.Spec(), CancellationToken.None);
        await Stub.WaitFor(() => supervisor.State == EngineState.Stopped && logs.Count == 1, 10000);

        var line = Assert.Single(logs);
        Assert.Matches(@"^idle unload embedding: engine exited in \d+ ms$", line);
    }

    [Fact]
    public void SoakDeadlineUses60sPlusMeasuredExitTimePlus10s()
    {
        Assert.Equal(TimeSpan.FromSeconds(75), SoakIdleCheck.DeadlineAfterIdle(60, TimeSpan.FromSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(72.5), SoakIdleCheck.DeadlineAfterIdle(60, TimeSpan.FromMilliseconds(2500)));
        Assert.Equal(TimeSpan.FromSeconds(70), SoakIdleCheck.DeadlineAfterIdle(60, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(70), SoakIdleCheck.DeadlineAfterIdle(60, TimeSpan.FromSeconds(-3)));
    }

    [Fact]
    public void SoakIdleTrackerUpdatesDeadlineFromMeasuredExitTime()
    {
        var tracker = new SoakIdleTracker(idleSeconds: 60);
        // Before any exit has been measured, default exit budget (10 s) gives 60 + 10 + 10 = 80 s.
        Assert.Equal(TimeSpan.FromSeconds(80), tracker.CurrentDeadline());

        // Synthetic Stopwatch ticks: 3.5 seconds between stopping and stopped.
        var t0 = 1_000_000L;
        var t1 = t0 + (long)(Stopwatch.Frequency * 3.5);
        tracker.MarkStopping(ModelKinds.Chat, t0);
        var measured = tracker.MarkStopped(ModelKinds.Chat, t1);

        Assert.NotNull(measured);
        Assert.InRange(measured.Value.TotalMilliseconds, 3499, 3501);
        Assert.Equal(TimeSpan.FromSeconds(60) + measured.Value + TimeSpan.FromSeconds(10), tracker.CurrentDeadline());

        // New active phase clears the window, keeping the last measured exit time until a new exit is measured.
        tracker.ClearPendingIfActive();
        Assert.Equal(TimeSpan.FromSeconds(60) + measured.Value + TimeSpan.FromSeconds(10), tracker.CurrentDeadline());

        // Next idle window measures a 1.25 s exit.
        var t2 = t1 + Stopwatch.Frequency;
        var t3 = t2 + (long)(Stopwatch.Frequency * 1.25);
        tracker.MarkStopping(ModelKinds.Chat, t2);
        var second = tracker.MarkStopped(ModelKinds.Chat, t3);
        Assert.NotNull(second);
        Assert.Equal(TimeSpan.FromSeconds(60) + second.Value + TimeSpan.FromSeconds(10), tracker.CurrentDeadline());
    }

    [Fact]
    public void SoakIdleTrackerFallbackUsesQuietMinusIdleSecondsWhenNoStoppingEvent()
    {
        var tracker = new SoakIdleTracker(idleSeconds: 60);

        var observed = tracker.RecordProcessExitIfPending(TimeSpan.FromSeconds(64));
        Assert.Equal(TimeSpan.FromSeconds(4), observed);
        Assert.Equal(TimeSpan.FromSeconds(74), tracker.CurrentDeadline());

        // Second call in the same window is a no-op.
        Assert.Null(tracker.RecordProcessExitIfPending(TimeSpan.FromSeconds(68)));
    }
}
