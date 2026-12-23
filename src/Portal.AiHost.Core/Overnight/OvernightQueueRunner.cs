using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Download;
using Portal.AiHost.Core.Services;

namespace Portal.AiHost.Core.Overnight;

public sealed class OvernightRunnerOptions
{
    /// <summary>How often the schedule and ease-off rules are looked at (the host's ease-off tick, 3 seconds).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(3);

    public int MaxAutoRetries { get; init; } = OvernightQueueService.MaxAutoRetries;

    public Action<string>? Log { get; init; }
}

/// <summary>
/// Runs the overnight queue one job at a time. Before each job, and on every tick while one runs, it asks
/// <see cref="OvernightScheduleEvaluator"/>; an ease-off rule (game, busy graphics card, app request, battery) stops the
/// running job cleanly and puts it back at the front. The PC is kept awake only while a job's engine run is in progress:
/// the wake lock is taken right before the run and released in <c>finally</c> on success, failure, cancel, preemption and
/// shutdown, and never held while the queue is empty, waiting or paused. Events go to the titles-only feed with the
/// item's user label only.
/// </summary>
public sealed class OvernightQueueRunner : IAsyncDisposable
{
    private enum StopKind
    {
        None,
        Preempt,
        UserCancel,
        UserPause,
        Shutdown,
    }

    private readonly OvernightQueueService _queue;
    private readonly OvernightScheduleEvaluator _evaluator;
    private readonly IOvernightJobExecutor _executor;
    private readonly ISleepBlocker _sleep;
    private readonly UnattendedBatchScheduler _feed;
    private readonly TimeProvider _time;
    private readonly OvernightRunnerOptions _o;
    private readonly SemaphoreSlim _stepGate = new(1, 1);
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _gate = new();
    private readonly List<string> _runIds = [];
    private Task? _loop;
    private CancellationTokenSource? _current;
    private string? _currentId;
    private StopKind _stopKind;
    private string? _preemptReason;
    private int _wakeLocks;
    private DateTimeOffset? _runStartedAt;
    private string _state = OvernightQueueStates.Idle;
    private string? _pauseReason;
    private int _disposed;

    public OvernightQueueRunner(OvernightQueueService queue, OvernightScheduleEvaluator evaluator, IOvernightJobExecutor executor,
        ISleepBlocker sleep, UnattendedBatchScheduler feed, TimeProvider? time = null, OvernightRunnerOptions? options = null)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _sleep = sleep ?? throw new ArgumentNullException(nameof(sleep));
        _feed = feed ?? throw new ArgumentNullException(nameof(feed));
        _time = time ?? TimeProvider.System;
        _o = options ?? new OvernightRunnerOptions();
    }

    /// <summary>Raised when a run ends with a new morning report (the later UI shows the toast and card).</summary>
    public event Action<OvernightMorningReport>? MorningReportReady;

    /// <summary>Raised when the status chip changes.</summary>
    public event Action? StatusChanged;

    /// <summary>Wake locks held now: 1 only while a job's engine run is in progress, else 0.</summary>
    public int ActiveWakeLocks => Volatile.Read(ref _wakeLocks);

    public string State
    {
        get { lock (_gate) { return _state; } }
    }

    public string? PauseReason
    {
        get { lock (_gate) { return _pauseReason; } }
    }

    /// <summary>The item running now, or null.</summary>
    public string? CurrentItemId
    {
        get { lock (_gate) { return _currentId; } }
    }

    /// <summary>The queue, schedule, morning report and status. Never payloads.</summary>
    public OvernightQueueReport Report()
    {
        lock (_gate)
        {
            return new OvernightQueueReport
            {
                Schedule = _queue.Schedule(),
                Items = [.. _queue.Items().Select(i => { i.PayloadRef = null; return i; })],
                LastMorningReport = _queue.MorningReport(),
                State = _state,
                PauseReason = _pauseReason,
                KeepingAwake = _wakeLocks > 0,
            };
        }
    }

    // ---- lifetime --------------------------------------------------------------------------------

    /// <summary>Starts the background loop (one step per tick, or at once after <see cref="Wake"/>).</summary>
    public void Start()
    {
        lock (_gate)
        {
            _loop ??= Task.Run(LoopAsync);
        }
    }

    /// <summary>Looks at the queue again now (after a change by the user or an ease-off state change).</summary>
    public void Wake()
    {
        try
        {
            if (_signal.CurrentCount == 0)
            {
                _signal.Release();
            }
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Start-up crash recovery (spec 5.1), before the loop starts. <paramref name="sweptPublished"/>: the files the generation
    /// output sweep published at this start.
    /// </summary>
    public Task<IReadOnlyList<OvernightQueueItem>> RecoverAsync(IReadOnlyCollection<string> sweptPublished, CancellationToken ct = default) =>
        _queue.RecoverAfterCrashAsync(sweptPublished,
            item => _executor.ProbeAsync(item, _queue.PayloadOf(item.Id)?.OwnerAppId, ct), _o.MaxAutoRetries);

    private async Task LoopAsync()
    {
        var token = _lifetime.Token;
        while (!token.IsCancellationRequested)
        {
            var ran = false;
            try
            {
                ran = await StepAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _o.Log?.Invoke("overnight: step failed: " + ex.GetType().Name);
            }

            if (ran)
            {
                continue;
            }

            using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
            var delay = Task.Delay(_o.PollInterval, _time, wait.Token);
            var signal = _signal.WaitAsync(wait.Token);
            await Task.WhenAny(delay, signal).ConfigureAwait(false);
            await wait.CancelAsync().ConfigureAwait(false);
            await Quiet(delay).ConfigureAwait(false);
            await Quiet(signal).ConfigureAwait(false);
        }
    }

    private static async Task Quiet(Task t)
    {
        try
        {
            await t.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Stops the loop; a running job is stopped and put back to run again at the next start (not counted as an attempt).</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        StopCurrent(StopKind.Shutdown);
        await _lifetime.CancelAsync().ConfigureAwait(false);
        Task? loop;
        lock (_gate)
        {
            loop = _loop;
        }

        if (loop is not null)
        {
            await Quiet(loop).ConfigureAwait(false);
        }

        // A step started outside the loop (tests, run-now) finishes its cleanup before the runner goes.
        await _stepGate.WaitAsync().ConfigureAwait(false);
        _stepGate.Release();
        _lifetime.Dispose();
    }

    // ---- user actions ----------------------------------------------------------------------------

    /// <summary>Checks and adds a job (see <see cref="OvernightQueueService.Enqueue"/>), records "queued" and looks at the queue.</summary>
    public OvernightQueueItem Enqueue(OvernightEnqueueCommand command)
    {
        var item = _queue.Enqueue(command);
        Record(item, "queued");
        Wake();
        return item;
    }

    /// <summary>Pauses the queue; <paramref name="stopCurrent"/> also stops the running job (it goes back to the front).</summary>
    public void Pause(bool stopCurrent)
    {
        _queue.SetMode(OvernightScheduleModes.Paused);
        if (stopCurrent)
        {
            StopCurrent(StopKind.UserPause);
        }

        Wake();
    }

    public void Resume()
    {
        _queue.SetMode(OvernightScheduleModes.QuietOrIdle); // back to the saved trigger mode
        Wake();
    }

    public void RunNow()
    {
        _queue.SetMode(OvernightScheduleModes.RunNow);
        Wake();
    }

    /// <summary>Removes an item; a running one is cancelled first and removed once its run has ended.</summary>
    public async Task RemoveAsync(string id)
    {
        if (CurrentItemId == id)
        {
            StopCurrent(StopKind.UserCancel);

            // The step ends the run (wake lock released, item cancelled) before the item goes.
            await _stepGate.WaitAsync().ConfigureAwait(false);
            _stepGate.Release();
        }

        _queue.Remove(id);
        Wake();
    }

    private void StopCurrent(StopKind kind)
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _current;
            if (cts is null || _stopKind != StopKind.None)
            {
                return;
            }

            _stopKind = kind;
        }

        CancelQuietly(cts);
    }

    private static void CancelQuietly(CancellationTokenSource cts)
    {
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // ---- one step --------------------------------------------------------------------------------

    /// <summary>
    /// Looks at the schedule once and, when allowed, runs the next job to its end. Returns true when a job ran (or was
    /// skipped). The background loop calls this; tests call it directly.
    /// </summary>
    public async Task<bool> StepAsync(CancellationToken ct = default)
    {
        await _stepGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var hasWork = _queue.HasQueued();
            var decision = _evaluator.Evaluate(_queue.Schedule(), hasWork);
            SetStatus(decision.State, decision.PauseReason);
            if (!hasWork || !decision.CanStart || _queue.NextQueued() is not { } next)
            {
                FinishRunIfDone();
                return false;
            }

            await ExecuteAsync(next).ConfigureAwait(false);
            FinishRunIfDone();
            return true;
        }
        finally
        {
            _stepGate.Release();
        }
    }

    /// <summary>
    /// Called on every tick while a job runs: an ease-off rule that is on now stops the job and puts it back at the front.
    /// Returns true when it stopped the job.
    /// </summary>
    public bool CheckPreemption()
    {
        lock (_gate)
        {
            if (_current is null || _stopKind != StopKind.None)
            {
                return false;
            }
        }

        if (_evaluator.EaseOffNow(_queue.Schedule()) is not { } reason)
        {
            return false;
        }

        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _current;
            if (cts is null || _stopKind != StopKind.None)
            {
                return false;
            }

            _stopKind = StopKind.Preempt;
            _preemptReason = reason;
        }

        CancelQuietly(cts);
        return true;
    }

    private async Task ExecuteAsync(OvernightQueueItem item)
    {
        BeginRunIfNeeded(item.Id);
        if (!_executor.CanRun(item.Kind))
        {
            // Nothing to run: no wake lock, no engine.
            var skipped = _queue.Finish(item.Id, OvernightItemStatuses.Skipped, null, OvernightErrorCodes.NotSupportedYet);
            Record(skipped, "skipped");
            return;
        }

        if (_queue.PayloadOf(item.Id) is not { } payload)
        {
            var failed = _queue.Finish(item.Id, OvernightItemStatuses.Failed, null, ErrorCodes.InvalidRequest);
            Record(failed, "failed");
            return;
        }

        var running = _queue.MarkRunning(item.Id);
        Record(running, "running");
        SetStatus(OvernightQueueStates.Running, null);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        lock (_gate)
        {
            _current = cts;
            _currentId = item.Id;
            _stopKind = StopKind.None;
            _preemptReason = null;
        }

        OvernightJobResult? result = null;
        Exception? error = null;
        var cancelled = false;
        var hasJob = false;
        IDisposable? wakeLock = null;
        ITimer? monitor = null;
        try
        {
            // The PC stays awake only from here to the finally below.
            wakeLock = _sleep.Acquire("Portal AI Host overnight job");
            Interlocked.Increment(ref _wakeLocks);
            monitor = _time.CreateTimer(_ => CheckPreemption(), null, _o.PollInterval, _o.PollInterval);
            result = await _executor.RunAsync(running, payload, jobId =>
            {
                hasJob = true;
                _queue.SetServiceJobId(item.Id, jobId);
            }, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = ex;
        }
        finally
        {
            monitor?.Dispose();
            if (wakeLock is not null)
            {
                Interlocked.Decrement(ref _wakeLocks);
                try
                {
                    wakeLock.Dispose();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _o.Log?.Invoke("overnight: wake lock release failed: " + ex.GetType().Name);
                }
            }
        }

        StopKind stop;
        string? reason;
        lock (_gate)
        {
            stop = _stopKind;
            reason = _preemptReason;
            _current = null;
            _currentId = null;
            _stopKind = StopKind.None;
            _preemptReason = null;
        }

        if (cancelled)
        {
            switch (stop)
            {
                case StopKind.Preempt:
                    Record(_queue.Requeue(item.Id, preempted: true, undoAttempt: true, keepJob: !hasJob),
                        reason == OvernightPauseReasons.Battery ? "paused_battery" : "paused_gpu");
                    SetStatus(OvernightScheduleEvaluator.StateFor(reason ?? OvernightPauseReasons.GpuBusy), reason);
                    break;
                case StopKind.UserPause:
                    Record(_queue.Requeue(item.Id, preempted: false, undoAttempt: true, keepJob: !hasJob), "queued");
                    SetStatus(OvernightQueueStates.PausedUser, OvernightPauseReasons.UserPaused);
                    break;
                case StopKind.Shutdown:
                    _queue.Requeue(item.Id, preempted: false, undoAttempt: true, keepJob: !hasJob);
                    break;
                default:
                    Record(_queue.Finish(item.Id, OvernightItemStatuses.Cancelled, null, null), "cancelled");
                    break;
            }

            return;
        }

        if (error is not null)
        {
            _o.Log?.Invoke("overnight: job failed: " + error.GetType().Name);
            var code = error is ApiException api ? api.Code : OvernightErrorCodes.EngineError;
            Record(_queue.Finish(item.Id, OvernightItemStatuses.Failed, null, code), "failed");
            return;
        }

        var r = result!;
        var finished = _queue.Finish(item.Id, r.Status, r.Status == OvernightItemStatuses.Completed ? r.OutputPath : null, r.ErrorCode);
        Record(finished, r.Status switch
        {
            OvernightItemStatuses.Completed => "done",
            OvernightItemStatuses.Skipped => "skipped",
            _ => "failed",
        });
    }

    // ---- run and morning report ------------------------------------------------------------------

    private void BeginRunIfNeeded(string id)
    {
        lock (_gate)
        {
            _runStartedAt ??= _time.GetUtcNow();
            if (!_runIds.Contains(id))
            {
                _runIds.Add(id);
            }
        }
    }

    /// <summary>When nothing is left to run and at least one item ran: the morning report; Run now goes back to the schedule.</summary>
    private void FinishRunIfDone()
    {
        if (_queue.HasQueued())
        {
            return;
        }

        List<string> ids;
        DateTimeOffset started;
        lock (_gate)
        {
            if (_currentId is not null || _runStartedAt is not { } s || _runIds.Count == 0)
            {
                ids = [];
                started = default;
            }
            else
            {
                ids = [.. _runIds];
                started = s;
                _runIds.Clear();
                _runStartedAt = null;
            }
        }

        _queue.EndRunNow();
        if (ids.Count == 0)
        {
            return;
        }

        var items = ids.Select(_queue.Find).Where(i => i is not null).Select(i => i!).ToList();
        var report = new OvernightMorningReport
        {
            RunId = "run_" + Guid.NewGuid().ToString("N")[..16],
            StartedAt = started,
            FinishedAt = _time.GetUtcNow(),
            CompletedCount = items.Count(i => i.Status == OvernightItemStatuses.Completed),
            FailedCount = items.Count(i => i.Status == OvernightItemStatuses.Failed),
            SkippedCount = items.Count(i => i.Status == OvernightItemStatuses.Skipped),
            Items = [.. items.Select(i => new OvernightReportItem
            {
                Id = i.Id,
                Kind = i.Kind,
                Title = i.Title,
                Status = i.Status,
                OutputPath = i.OutputPath,
                ErrorCode = i.ErrorCode,
                DurationSeconds = i is { StartedAt: { } a, FinishedAt: { } b } && b > a ? (b - a).TotalSeconds : 0,
            })],
            OutputFolders = [.. items.Where(i => i.OutputPath is not null)
                .Select(i => Path.GetDirectoryName(i.OutputPath!)).Where(d => d is not null).Select(d => d!)
                .Distinct(StringComparer.OrdinalIgnoreCase)],
        };
        report.TotalRuntimeSeconds = report.Items.Sum(i => i.DurationSeconds);
        _queue.SetMorningReport(report);
        try
        {
            MorningReportReady?.Invoke(report);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _o.Log?.Invoke("overnight: morning report handler failed: " + ex.GetType().Name);
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------

    /// <summary>Titles-only event: the item's user label and a status word. Never prompt text.</summary>
    private void Record(OvernightQueueItem item, string status)
    {
        try
        {
            _feed.RecordJobEvent(item.Id, item.Title, status);
        }
        catch (ArgumentException)
        {
        }
    }

    private void SetStatus(string state, string? reason)
    {
        bool changed;
        lock (_gate)
        {
            changed = _state != state || _pauseReason != reason;
            _state = state;
            _pauseReason = reason;
        }

        if (changed)
        {
            try
            {
                StatusChanged?.Invoke();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _o.Log?.Invoke("overnight: status handler failed: " + ex.GetType().Name);
            }
        }
    }
}
