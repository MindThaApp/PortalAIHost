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

    private static readonly DateTimeOffset Start = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>A switchable gate, as the host's game / busy-GPU pause.</summary>
    private sealed class Pause
    {
        private volatile bool _on;

        public bool On { get => _on; set => _on = value; }

        public BatchScheduleDecision Decide()
        {
            return _on
                ? new BatchScheduleDecision(ShouldPause: true, Reason: "Paused while a game is running", ForGpu: true)
                : new BatchScheduleDecision(ShouldPause: false, Reason: null);
        }
    }

    private static SchedulingRequest Req(string app, RequestPriority priority, string kind = "chat", int minutes = 30) =>
        new() { Kind = kind, AppId = app, Priority = priority, Deadline = Start.AddMinutes(minutes) };

    private static (FairScheduler Scheduler, Pause Pause, ManualTimeProvider Time, List<string> Resumed) Create(
        int slots = 1, bool paused = true)
    {
        var time = new ManualTimeProvider(Start);
        var pause = new Pause { On = paused };
        var resumed = new List<string>();
        var scheduler = new FairScheduler(new FairSchedulerOptions
        {
            DefaultSlots = slots,
            BatchGate = pause.Decide,
            BatchResumed = kind => { lock (resumed) { resumed.Add(kind); } },
        }, time);
        return (scheduler, pause, time, resumed);
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("embedding")]
    [InlineData("rerank")]
    public async Task Paused_HoldsNewBatchWorkOfEveryKind_AndReleasesOnResume(string kind)
    {
        var (scheduler, pause, _, _) = Create();
        using var _s = scheduler;

        var held = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch, kind), null, CancellationToken.None);
        Assert.False(held.IsCompleted);
        Assert.Equal(1, scheduler.Snapshot().WaitingBatch);

        pause.On = false;
        scheduler.NotifyScheduleChanged();
        await using var lease = await held.WaitAsync(Wait);
        Assert.Equal(0, scheduler.Snapshot().Waiting);
    }

    [Fact]
    public async Task Paused_NeverHoldsInteractiveWork()
    {
        var (scheduler, _, _, resumed) = Create();
        using var _s = scheduler;

        await using (await scheduler.AcquireAsync(Req("app-a", RequestPriority.Interactive), null, CancellationToken.None)
                         .WaitAsync(Wait))
        {
        }

        await using (await scheduler.AcquireAsync(Req("app-b", RequestPriority.Interactive, "embedding"), null,
                         CancellationToken.None).WaitAsync(Wait))
        {
        }

        Assert.Empty(resumed);
    }

    [Fact]
    public async Task Pause_DoesNotInterruptRunningBatchRequest()
    {
        var (scheduler, pause, _, _) = Create(paused: false);
        using var _s = scheduler;

        var running = await scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch), null, CancellationToken.None)
            .WaitAsync(Wait);

        pause.On = true;
        scheduler.NotifyScheduleChanged();
        Assert.Equal(1, scheduler.Snapshot().Running); // still holds its slot

        // New batch work waits behind the pause, not behind the running request.
        var next = scheduler.AcquireAsync(Req("app-b", RequestPriority.Batch), null, CancellationToken.None);
        await running.DisposeAsync();
        Assert.False(next.IsCompleted);
        Assert.Equal(0, scheduler.Snapshot().Running);

        pause.On = false;
        scheduler.NotifyScheduleChanged();
        await using var lease = await next.WaitAsync(Wait);
    }

    [Fact]
    public async Task HeldBatch_CancelEndsItAndFreesTheQueue()
    {
        var (scheduler, pause, _, resumed) = Create();
        using var _s = scheduler;
        using var cts = new CancellationTokenSource();

        var held = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch), null, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => held.WaitAsync(Wait));
        Assert.Equal(0, scheduler.Snapshot().Waiting);

        // Nothing left to warm up for when the pause ends.
        pause.On = false;
        scheduler.NotifyScheduleChanged();
        Assert.Empty(resumed);
    }

    [Fact]
    public async Task HeldBatch_DeadlineAnswersWithQueuedDeadlineError()
    {
        var (scheduler, _, time, _) = Create();
        using var _s = scheduler;

        var held = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch, minutes: 2), null, CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(3));

        var ex = await Assert.ThrowsAsync<ApiException>(() => held.WaitAsync(Wait));
        Assert.Equal(ErrorCodes.DeadlineExceeded, ex.Code);
        Assert.Equal(DeadlinePhases.Queued, ex.Details!["phase"].GetString());
        Assert.Equal(0, scheduler.Snapshot().Waiting);
    }

    [Fact]
    public async Task HeldBatch_ShutdownAnswersHostStopping()
    {
        var (scheduler, _, _, _) = Create();
        var held = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch), null, CancellationToken.None);

        scheduler.Dispose();

        var ex = await Assert.ThrowsAsync<ApiException>(() => held.WaitAsync(Wait));
        Assert.Equal(ErrorCodes.HostStopping, ex.Code);
    }

    [Fact]
    public async Task Resume_KeepsRoundRobinAcrossApps()
    {
        var (scheduler, pause, _, _) = Create();
        using var _s = scheduler;

        var a1 = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch), null, CancellationToken.None);
        var a2 = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch), null, CancellationToken.None);
        var b1 = scheduler.AcquireAsync(Req("app-b", RequestPriority.Batch), null, CancellationToken.None);

        pause.On = false;
        scheduler.NotifyScheduleChanged();

        var first = await a1.WaitAsync(Wait);
        Assert.False(b1.IsCompleted);
        Assert.False(a2.IsCompleted);
        await first.DisposeAsync();

        var second = await b1.WaitAsync(Wait); // app-b's turn before app-a's second request
        Assert.False(a2.IsCompleted);
        await second.DisposeAsync();

        await using var third = await a2.WaitAsync(Wait);
    }

    [Fact]
    public async Task Resume_PromotedBatchStillWaitsWhilePaused_AndInteractiveGoesFirst()
    {
        var (scheduler, pause, time, _) = Create();
        using var _s = scheduler;

        var batch = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch, minutes: 60), null, CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(10)); // past the promotion age
        Assert.False(batch.IsCompleted);

        var interactive = await scheduler.AcquireAsync(Req("app-b", RequestPriority.Interactive, minutes: 60), null,
            CancellationToken.None).WaitAsync(Wait);
        pause.On = false;
        scheduler.NotifyScheduleChanged();
        Assert.False(batch.IsCompleted); // the one slot is still busy with interactive work
        await interactive.DisposeAsync();

        await using var lease = await batch.WaitAsync(Wait);
    }

    [Fact]
    public async Task Resume_WarmsUpOncePerResumeWithTheHeldKind()
    {
        var (scheduler, pause, _, resumed) = Create();
        using var _s = scheduler;

        var held = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch, "embedding"), null, CancellationToken.None);
        var held2 = scheduler.AcquireAsync(Req("app-b", RequestPriority.Batch, "embedding"), null, CancellationToken.None);
        scheduler.NotifyScheduleChanged(); // still paused: no warm-up
        Assert.Empty(resumed);

        pause.On = false;
        scheduler.NotifyScheduleChanged();
        scheduler.NotifyScheduleChanged(); // a second look does not warm up again
        var lease = await held.WaitAsync(Wait);
        await lease.DisposeAsync();
        await using var lease2 = await held2.WaitAsync(Wait);

        Assert.Equal(new[] { "embedding" }, resumed);

        // A later pause with nothing held does not warm up on release.
        pause.On = true;
        scheduler.NotifyScheduleChanged();
        pause.On = false;
        scheduler.NotifyScheduleChanged();
        Assert.Single(resumed);
    }

    [Fact]
    public async Task Gate_ThatThrows_NeverStrandsWork()
    {
        using var scheduler = new FairScheduler(new FairSchedulerOptions
        {
            BatchGate = () => throw new InvalidOperationException("sensor failed"),
        }, new ManualTimeProvider(Start));

        await using var lease = await scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch), null,
            CancellationToken.None).WaitAsync(Wait);
    }

    [Fact]
    public async Task Gate_WarmUpHandlerThatThrows_DoesNotBreakDispatch()
    {
        var time = new ManualTimeProvider(Start);
        var pause = new Pause { On = true };
        using var scheduler = new FairScheduler(new FairSchedulerOptions
        {
            BatchGate = pause.Decide,
            BatchResumed = _ => throw new InvalidOperationException("warm-up failed"),
        }, time);

        var held = scheduler.AcquireAsync(Req("app-a", RequestPriority.Batch), null, CancellationToken.None);
        pause.On = false;
        scheduler.NotifyScheduleChanged();
        await using var lease = await held.WaitAsync(Wait);
    }

    [Fact]
    public async Task RapidPauseResume_NoDeadlockAndEveryRequestFinishes()
    {
        var (scheduler, pause, _, _) = Create(slots: 2, paused: false);
        using var _s = scheduler;
        using var stop = new CancellationTokenSource();

        var toggler = Task.Run(() =>
        {
            var i = 0;
            while (!stop.IsCancellationRequested)
            {
                pause.On = (i++ & 1) == 0;
                scheduler.NotifyScheduleChanged();
            }
        });

        var workers = Enumerable.Range(0, 6).Select(w => Task.Run(async () =>
        {
            var app = $"app-{w % 3}";
            var kind = (w % 2) == 0 ? "chat" : "embedding";
            for (var n = 0; n < 40; n++)
            {
                var priority = n % 4 == 0 ? RequestPriority.Interactive : RequestPriority.Batch;
                await using var lease = await scheduler.AcquireAsync(Req(app, priority, kind), null, CancellationToken.None);
                await Task.Yield();
            }
        })).ToArray();

        // Let the toggling race the workers for a while, then end on "not paused" so held work drains.
        await Task.Delay(200);
        await stop.CancelAsync();
        await toggler.WaitAsync(Wait);
        pause.On = false;
        scheduler.NotifyScheduleChanged();

        await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(20));
        var snap = scheduler.Snapshot();
        Assert.Equal(0, snap.Running);
        Assert.Equal(0, snap.Waiting);
    }

    [Fact]
    public void Policy_GpuBusyDecisionIsMarkedForGpu_BatteryIsNot()
    {
        var settings = new BatchScheduleSettings();
        var night = new TimeOnly(23, 0);
        Assert.True(BatchSchedulePolicy.Evaluate(settings, new BatchRuntimeSignals(false, 100, night)).ForGpu);
        var battery = BatchSchedulePolicy.Evaluate(settings, new BatchRuntimeSignals(true, 0, night));
        Assert.True(battery.ShouldPause);
        Assert.False(battery.ForGpu);
        Assert.False(BatchSchedulePolicy.Evaluate(settings, new BatchRuntimeSignals(false, 0, night)).ShouldPause);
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
