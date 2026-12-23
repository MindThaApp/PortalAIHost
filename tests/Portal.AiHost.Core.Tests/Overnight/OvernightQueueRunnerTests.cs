using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Overnight;
using Portal.AiHost.Core.Services;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Overnight;

public sealed class OvernightQueueRunnerTests : IAsyncDisposable
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly TempDir _dir = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 11, 2, 0, 0, TimeSpan.Zero)); // in quiet hours
    private readonly FakeSensors _sensors = new();
    private readonly FakeIdleTime _idle = new();
    private readonly FakeSleepBlocker _sleep = new();
    private readonly UnattendedBatchScheduler _feed = new();
    private readonly OvernightQueueService _queue;
    private readonly FakeExecutor _exec;
    private readonly OvernightQueueRunner _runner;

    public OvernightQueueRunnerTests()
    {
        _queue = new OvernightQueueService(new OvernightQueueOptions { Path = _dir.File(OvernightQueueOptions.FileName), Time = _time });
        _exec = new FakeExecutor(_sleep);
        _runner = new OvernightQueueRunner(_queue,
            new OvernightScheduleEvaluator(_time, _sensors, _idle, zone: TimeZoneInfo.Utc), _exec, _sleep, _feed, _time,
            new OvernightRunnerOptions { PollInterval = Poll });
    }

    public async ValueTask DisposeAsync()
    {
        await _runner.DisposeAsync();
        Assert.Equal(0, _sleep.Active);
        Assert.Equal(_sleep.Acquired, _sleep.Released);
        _dir.Dispose();
    }

    private OvernightQueueItem Add(string title) => _queue.Enqueue(OvernightQueueServiceTests.Render(title));

    [Fact]
    public async Task RunsInOrder_OneAtATime_WakeLockOnlyDuringEachRun()
    {
        Add("A");
        var b = Add("B");
        Add("C");
        _queue.Reorder(b.Id, 0);

        Assert.Equal(0, _sleep.Active);
        while (await _runner.StepAsync())
        {
            Assert.Equal(0, _sleep.Active); // between jobs
        }

        Assert.Equal(["B", "A", "C"], _exec.Order);
        Assert.Equal(1, _exec.MaxConcurrent);
        Assert.All(_exec.WakeLocksDuringRun, n => Assert.Equal(1, n));
        Assert.Equal(3, _sleep.Acquired);
        Assert.Equal(3, _sleep.Released);
        Assert.All(_queue.Items(), i => Assert.Equal(OvernightItemStatuses.Completed, i.Status));
        Assert.Equal(OvernightQueueStates.Idle, _runner.State);
    }

    [Fact]
    public async Task EmptyQueue_OrWaitingForTheSchedule_NeverTakesTheWakeLock()
    {
        Assert.False(await _runner.StepAsync());
        Assert.Equal(OvernightQueueStates.Idle, _runner.State);

        _queue.SaveSchedule(new OvernightSchedule { Mode = OvernightScheduleModes.QuietOnly, QuietStartLocal = "23:00", QuietEndLocal = "01:00" });
        Add("A");
        Assert.False(await _runner.StepAsync());
        Assert.Equal(OvernightQueueStates.WaitingQuietHours, _runner.State);

        _runner.Pause(stopCurrent: false);
        Assert.False(await _runner.StepAsync());
        Assert.Equal(OvernightQueueStates.PausedUser, _runner.State);
        Assert.Equal(0, _sleep.Acquired);
    }

    [Fact]
    public async Task EngineException_FailsTheItem_AndReleasesTheWakeLock()
    {
        var a = Add("A");
        _exec.Behavior = (_, _) => throw new ApiException(ErrorCodes.InsufficientMemory, "no room");
        Assert.True(await _runner.StepAsync());

        var item = _queue.Find(a.Id)!;
        Assert.Equal(OvernightItemStatuses.Failed, item.Status);
        Assert.Equal(ErrorCodes.InsufficientMemory, item.ErrorCode);
        Assert.Equal(0, _sleep.Active);
        Assert.Equal(1, _sleep.Released);
        Assert.Contains(_feed.GetReadOnlyFeed(), e => e.JobId == a.Id && e.Status == "failed");
    }

    [Fact]
    public async Task FailedResult_IsRecorded()
    {
        var a = Add("A");
        _exec.Behavior = (_, _) => Task.FromResult(OvernightJobResult.Failed(OvernightErrorCodes.EngineError));
        await _runner.StepAsync();
        Assert.Equal(OvernightErrorCodes.EngineError, _queue.Find(a.Id)!.ErrorCode);
        Assert.Equal(0, _sleep.Active);
    }

    [Fact]
    public async Task UserCancel_ViaRemove_StopsTheRun_ReleasesTheWakeLock_AndRemovesTheItem()
    {
        var a = Add("A");
        Add("B");
        _exec.BlockUntilCancelled = true;
        var step = _runner.StepAsync();
        await _exec.Started.Task.WaitAsync(Wait);
        Assert.Equal(1, _sleep.Active);
        Assert.Equal(a.Id, _runner.CurrentItemId);

        await _runner.RemoveAsync(a.Id).WaitAsync(Wait);
        Assert.True(await step.WaitAsync(Wait));
        Assert.Equal(0, _sleep.Active);
        Assert.Null(_queue.Find(a.Id));
        Assert.Contains(_feed.GetReadOnlyFeed(), e => e.JobId == a.Id && e.Status == "cancelled");
        Assert.Single(_queue.Items());
    }

    [Fact]
    public async Task GamingPreemption_CancelsCleanly_RequeuesAtTheFront_AndResumesAfterCooldown()
    {
        var a = Add("A");
        Add("B");
        _exec.BlockUntilCancelled = true;
        var step = _runner.StepAsync();
        await _exec.Started.Task.WaitAsync(Wait);

        // The game starts; the next monitor tick stops the job.
        _sensors.Fullscreen = true;
        _time.Advance(Poll);
        Assert.True(await step.WaitAsync(Wait));

        var item = _queue.Find(a.Id)!;
        Assert.Equal(OvernightItemStatuses.Queued, item.Status);
        Assert.Equal(1, item.ResumeCount);
        Assert.Equal(0, item.AttemptCount); // not the job's fault
        Assert.Equal(a.Id, _queue.NextQueued()!.Id);
        Assert.Equal(0, _sleep.Active);
        Assert.Equal(OvernightQueueStates.PausedGpu, _runner.State);
        Assert.Contains(_feed.GetReadOnlyFeed(), e => e.JobId == a.Id && e.Status == "paused_gpu");

        // Still gaming: nothing starts and the PC may sleep.
        Assert.False(await _runner.StepAsync());
        _sensors.Fullscreen = false;
        Assert.False(await _runner.StepAsync());
        Assert.Equal(OvernightQueueStates.Cooldown, _runner.State);
        _time.Advance(TimeSpan.FromSeconds(59));
        Assert.False(await _runner.StepAsync());
        Assert.Equal(1, _sleep.Acquired);

        _exec.BlockUntilCancelled = false;
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await _runner.StepAsync());
        Assert.Equal(["A", "A"], _exec.Order);
        Assert.Equal(OvernightItemStatuses.Completed, _queue.Find(a.Id)!.Status);
        Assert.Equal(0, _sleep.Active);
    }

    [Fact]
    public async Task BatteryPreemption_IsReportedAsPausedBattery()
    {
        var a = Add("A");
        _exec.BlockUntilCancelled = true;
        var step = _runner.StepAsync();
        await _exec.Started.Task.WaitAsync(Wait);
        _sensors.OnBattery = true;
        Assert.True(_runner.CheckPreemption());
        await step.WaitAsync(Wait);
        Assert.Equal(OvernightQueueStates.PausedBattery, _runner.State);
        Assert.Contains(_feed.GetReadOnlyFeed(), e => e.JobId == a.Id && e.Status == "paused_battery");
        Assert.Equal(0, _sleep.Active);
    }

    [Fact]
    public async Task PauseAndStopCurrent_PutsTheJobBack_WithoutCountingAnAttempt()
    {
        var a = Add("A");
        _exec.BlockUntilCancelled = true;
        var step = _runner.StepAsync();
        await _exec.Started.Task.WaitAsync(Wait);
        _runner.Pause(stopCurrent: true);
        await step.WaitAsync(Wait);
        var item = _queue.Find(a.Id)!;
        Assert.Equal(OvernightItemStatuses.Queued, item.Status);
        Assert.Equal(0, item.AttemptCount);
        Assert.Null(item.ServiceJobId); // this run's own job was cancelled
        Assert.Equal(0, _sleep.Active);
        Assert.False(await _runner.StepAsync());
        Assert.Equal(OvernightQueueStates.PausedUser, _runner.State);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("shutdown")]
    [InlineData("game")]
    public async Task AStopBeforeTheRunHasAJob_KeepsTheEarlierJob(string stop)
    {
        var a = Add("A");
        _queue.SetServiceJobId(a.Id, "job_earlier");
        _exec.BlockBeforeSubmit = true;
        var step = _runner.StepAsync();
        await _exec.Started.Task.WaitAsync(Wait);
        switch (stop)
        {
            case "pause":
                _runner.Pause(stopCurrent: true);
                break;
            case "shutdown":
                await _runner.DisposeAsync().AsTask().WaitAsync(Wait);
                break;
            default:
                _sensors.Fullscreen = true;
                _time.Advance(Poll);
                break;
        }

        await step.WaitAsync(Wait);
        var item = _queue.Find(a.Id)!;
        Assert.Equal(OvernightItemStatuses.Queued, item.Status);
        Assert.Equal("job_earlier", item.ServiceJobId); // else the next run would start a second one
        Assert.Equal(0, item.AttemptCount);
    }

    [Fact]
    public async Task Recovery_DoesNotStartACloudJobAgainThatIsUnknownAtTheProvider()
    {
        var a = Add("A");
        _queue.MarkRunning(a.Id);
        _queue.SetServiceJobId(a.Id, "job_unknown");
        _exec.Probes["job_unknown"] = new OvernightJobProbe(GenerationJobStates.Failed, null, ErrorCodes.CloudJobUnknown);

        await _runner.RecoverAsync([]);
        var item = _queue.Find(a.Id)!;
        Assert.Equal(OvernightItemStatuses.Failed, item.Status);
        Assert.Equal(ErrorCodes.CloudJobUnknown, item.ErrorCode);
        Assert.False(await _runner.StepAsync());
        Assert.Empty(_exec.Order);
    }

    [Fact]
    public async Task Shutdown_DuringARun_ReleasesTheWakeLock_AndKeepsTheItemQueued()
    {
        var a = Add("A");
        _exec.BlockUntilCancelled = true;
        var step = _runner.StepAsync();
        await _exec.Started.Task.WaitAsync(Wait);
        await _runner.DisposeAsync().AsTask().WaitAsync(Wait);
        await step.WaitAsync(Wait);
        Assert.Equal(0, _sleep.Active);
        var item = new OvernightQueueService(new OvernightQueueOptions { Path = _dir.File(OvernightQueueOptions.FileName) }).Find(a.Id)!;
        Assert.Equal(OvernightItemStatuses.Queued, item.Status);
        Assert.Equal(0, item.AttemptCount);
    }

    [Fact]
    public async Task MorningReport_CountsAndLinks_AfterTheQueueDrains_AndRunNowEnds()
    {
        _queue.SaveSchedule(new OvernightSchedule { Mode = OvernightScheduleModes.IdleOnly });
        _runner.RunNow();
        var ok = Add("Good");
        var bad = Add("Bad");
        var transcript = _queue.Enqueue(new OvernightEnqueueCommand
        {
            Kind = OvernightJobKinds.Transcription,
            Title = "Lecture",
            Payload = new OvernightJobPayload { AudioPath = @"C:\audio\lecture.wav" },
        });
        _exec.Behavior = (item, _) =>
        {
            _time.Advance(TimeSpan.FromMinutes(10));
            return Task.FromResult(item.Title == "Bad"
                ? OvernightJobResult.Failed(OvernightErrorCodes.EngineError)
                : OvernightJobResult.Completed(@"C:\gen\images\good.png"));
        };
        OvernightMorningReport? raised = null;
        _runner.MorningReportReady += r => raised = r;

        while (await _runner.StepAsync())
        {
        }

        var report = _queue.MorningReport()!;
        Assert.Equal(report.RunId, raised!.RunId);
        Assert.Equal(1, report.CompletedCount);
        Assert.Equal(1, report.FailedCount);
        Assert.Equal(1, report.SkippedCount);
        Assert.Equal(1200, report.TotalRuntimeSeconds);
        Assert.False(report.Read);
        Assert.Equal([@"C:\gen\images"], report.OutputFolders);
        Assert.Equal(OvernightErrorCodes.NotSupportedYet, report.Items.Single(i => i.Id == transcript.Id).ErrorCode);
        Assert.Equal(@"C:\gen\images\good.png", report.Items.Single(i => i.Id == ok.Id).OutputPath);
        Assert.Equal(OvernightItemStatuses.Failed, report.Items.Single(i => i.Id == bad.Id).Status);
        Assert.Equal(2, _sleep.Acquired); // the transcription was skipped without waking the PC
        Assert.Equal(OvernightScheduleModes.IdleOnly, _queue.Schedule().Mode);

        _queue.MarkReportRead();
        Assert.True(_queue.MorningReport()!.Read);
        Assert.False(await _runner.StepAsync()); // no second report for an idle queue
        Assert.Equal(report.RunId, _queue.MorningReport()!.RunId);
    }

    [Fact]
    public async Task NoPromptText_InEventsFeed_Report_OrQueueFileAfterwards()
    {
        _runner.Enqueue(OvernightQueueServiceTests.Render("Render #3"));
        _exec.BlockUntilCancelled = true;
        var step = _runner.StepAsync();
        await _exec.Started.Task.WaitAsync(Wait);
        Assert.Equal(OvernightQueueServiceTests.SecretPrompt, _exec.Payloads.Single().Generation!.Prompt); // the engine gets it

        var live = JsonSerializer.Serialize(_runner.Report(), AiHostJsonContext.Default.OvernightQueueReport);
        Assert.DoesNotContain("violet", live);
        Assert.True(_runner.Report().KeepingAwake);

        _sensors.GpuBusy = true;
        _runner.CheckPreemption();
        await step.WaitAsync(Wait);
        _sensors.GpuBusy = false;
        _time.Advance(TimeSpan.FromMinutes(2));
        _exec.BlockUntilCancelled = false;
        Assert.True(await _runner.StepAsync());

        var feed = _feed.GetReadOnlyFeed(200);
        Assert.Equal(["queued", "running", "paused_gpu", "running", "done"], feed.Reverse().Select(e => e.Status));
        Assert.All(feed, e => Assert.Equal("Render #3", e.Title));
        Assert.All(feed, e => Assert.DoesNotContain("violet", e.Title));
        var report = JsonSerializer.Serialize(_runner.Report(), AiHostJsonContext.Default.OvernightQueueReport);
        Assert.DoesNotContain("violet", report);
        Assert.DoesNotContain("violet", File.ReadAllText(_dir.File(OvernightQueueOptions.FileName)));
        Assert.False(_runner.Report().KeepingAwake);
    }

    [Fact]
    public async Task Recovery_ReattachesToAJobTheServiceKept()
    {
        var a = Add("A");
        _queue.MarkRunning(a.Id);
        _queue.SetServiceJobId(a.Id, "job_kept");
        _exec.Probes["job_kept"] = new OvernightJobProbe(GenerationJobStates.Running, null);

        await _runner.RecoverAsync([]);
        Assert.Equal("job_kept", _queue.Find(a.Id)!.ServiceJobId);
        Assert.True(await _runner.StepAsync());
        Assert.Equal(OvernightItemStatuses.Completed, _queue.Find(a.Id)!.Status);
    }

    [Fact]
    public async Task BackgroundLoop_RunsQueuedWork_AndStopsCleanly()
    {
        var a = Add("A");
        _runner.Start();
        _runner.Wake();
        await _exec.Started.Task.WaitAsync(Wait);
        for (var i = 0; i < 200 && _queue.Find(a.Id)!.Status != OvernightItemStatuses.Completed; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(OvernightItemStatuses.Completed, _queue.Find(a.Id)!.Status);
        await _runner.DisposeAsync();
        Assert.Equal(0, _sleep.Active);
    }
}
