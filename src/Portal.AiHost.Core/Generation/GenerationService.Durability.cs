using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Generation;

// Jobs across a Host restart (docs/api-v1.md, "Jobs across a restart"). Image, video and image upscale jobs are written
// to the job store at each state change. At start: a job that was running is failed with interrupted_by_restart (its
// partial output was moved to recovered\ by the start sweep); a queued job is queued again from its stored request; a
// finished job stays readable for the store's retention. A cloud job that was sent is looked up, never sent again (ClientRef). Video upscales keep their own records and resume (UpscaleVideo).
public sealed partial class GenerationService
{
    /// <summary>Jobs read from the store at start that are not live jobs (finished, failed at start, or waiting to be queued again).</summary>
    private readonly ConcurrentDictionary<string, StoredJob> _restored = new(StringComparer.Ordinal);

    /// <summary>The last state written per live job, so a repeated change of the same state is not written again.</summary>
    private readonly ConcurrentDictionary<string, string> _trackedState = new(StringComparer.Ordinal);

    private readonly Lock _trackLock = new();

    /// <summary>Done once every job from before the restart has been queued again or failed (tests wait on it).</summary>
    public Task RestoreCompletion { get; private set; } = Task.CompletedTask;

    private const string InterruptedMessage = "Portal AI Host stopped before the job finished. Start it again.";

    private readonly Lock _restoreLock = new();
    private volatile bool _restoreDone;
    private readonly TaskCompletionSource _restoreRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Done once the jobs of the last run are really known, also when the store could only be read late. Whoever would start a
    /// job again because it is missing waits for this. It never ends while the store cannot be read.
    /// </summary>
    public async Task WhenRestoredAsync()
    {
        await _restoreRead.Task.ConfigureAwait(false);
        await RestoreCompletion.ConfigureAwait(false);
    }

    /// <summary>Takes over the jobs of the last run, once. False while the job store cannot be read; it is tried again then.</summary>
    private bool RestoreJobs()
    {
        if (_o.JobStore is not { } store || _restoreDone)
        {
            _restoreRead.TrySetResult();
            return true;
        }

        lock (_restoreLock)
        {
            if (!_restoreDone)
            {
                RestoreJobsLocked(store);
            }

            return _restoreDone;
        }
    }

    private async Task RestoreLaterAsync(CancellationToken stop)
    {
        try
        {
            while (!RestoreJobs())
            {
                await Task.Delay(_o.LostJobPoll, _o.Time, stop).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The Host is quitting.
        }
    }

    private void RestoreJobsLocked(GenerationJobStore store)
    {
        List<StoredJob> loaded;
        try
        {
            loaded = [.. store.Load()];
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("Job store skipped at start: " + e.GetType().Name);
            return;
        }

        if (!store.IsLoaded)
        {
            return;
        }

        // Read late, the store also holds jobs of this run: they are not left over.
        loaded.RemoveAll(r => _trackedState.ContainsKey(r.Id) || _jobs.ContainsKey(r.Id) || _upscales.ContainsKey(r.Id));

        var now = _o.Time.GetUtcNow();
        var requeue = new List<StoredJob>();
        var lost = new List<StoredJob>();
        foreach (var r in loaded)
        {
            if (GenerationJobStates.IsFinal(r.State))
            {
                if (r.State == GenerationJobStates.Succeeded && (r.ResultPath is null || !File.Exists(r.ResultPath)))
                {
                    r.Snapshot?.Remove("result"); // The file is gone (moved or removed by the owner): no result to offer.
                }
            }
            else if (r.Cloud is null && r.State == GenerationJobStates.Queued && r.Rerun is not null)
            {
                requeue.Add(r);
            }
            else if (r.Cloud is not null)
            {
                MarkLost(r);
                lost.Add(r);
            }
            else
            {
                MarkInterrupted(r, now);
            }

            _restored[r.Id] = r;
        }

        try
        {
            store.PutAll(loaded);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("Job store not updated at start: " + e.GetType().Name);
        }

        if (requeue.Count > 0)
        {
            RestoreCompletion = Task.Run(() => RequeueAsync(requeue));
        }

        lost.ForEach(StartLookUp);
        foreach (var r in loaded.Where(r => r.ErrorCode == ErrorCodes.CloudJobUnknown && !r.Settled))
        {
            _o.Cloud?.HoldForCheck((string?)r.Cloud?["remote_id"]); // in case the last run ended before the owner was asked
        }

        _restoreDone = true;
        _restoreRead.TrySetResult();
    }

    private static void MarkInterrupted(StoredJob r, DateTimeOffset now)
    {
        r.State = GenerationJobStates.Failed;
        r.ErrorCode = ErrorCodes.InterruptedByRestart;
        r.UpdatedAt = now;
        r.Rerun = null;
        var s = r.Snapshot ?? new JsonObject();
        s["id"] = r.Id;
        s["state"] = GenerationJobStates.Failed;
        s["finished_at"] = now.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var key in new[] { "stage", "step", "steps", "queue_position", "paused_reason", "preview_url", "result" })
        {
            s.Remove(key);
        }

        s["error"] = JsonSerializer.SerializeToNode(Error(ErrorCodes.InterruptedByRestart, InterruptedMessage), AiHostJsonContext.Default.ApiErrorBody);
        r.Snapshot = s;
    }

    private async Task RequeueAsync(List<StoredJob> jobs)
    {
        foreach (var r in jobs.OrderBy(j => j.CreatedAt))
        {
            if (!_restored.TryGetValue(r.Id, out var now) || now.State != GenerationJobStates.Queued)
            {
                continue; // Cancelled by its app in the meantime.
            }

            var owner = (r.AppId, r.DeviceId);
            try
            {
                if (r.Kind == GenerationJobStore.KindImageUpscale)
                {
                    var request = r.Rerun!.Deserialize(AiHostJsonContext.Default.UpscaleRequest)
                        ?? throw new JsonException("No request.");
                    CreateUpscaleCore(owner, request, r.Id, r.CreatedAt);
                }
                else
                {
                    var request = r.Rerun!.Deserialize(AiHostJsonContext.Default.GenerationJobRequest)
                        ?? throw new JsonException("No request.");
                    await CreateCoreAsync(r.Kind, owner, request, _lifetime.Token, r.Id, r.CreatedAt).ConfigureAwait(false);
                }

                _restored.TryRemove(r.Id, out _);
            }
            catch (ApiException e)
            {
                FailRestored(r, e.Code, e.Message);
            }
            catch (JsonException)
            {
                FailRestored(r, ErrorCodes.InterruptedByRestart, InterruptedMessage);
            }
            catch (OperationCanceledException)
            {
                return; // The Host is quitting again: the records still say queued.
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                _o.Log?.Invoke("A job was not queued again: " + e.GetType().Name);
                FailRestored(r, ErrorCodes.InterruptedByRestart, InterruptedMessage);
            }
        }
    }

    private void FailRestored(StoredJob r, string code, string message, string? reason = null)
    {
        var now = _o.Time.GetUtcNow();
        MarkInterrupted(r, now);
        r.ErrorCode = code;
        r.Snapshot!["error"] = JsonSerializer.SerializeToNode(Error(code, message), AiHostJsonContext.Default.ApiErrorBody);
        if (reason is not null)
        {
            r.Snapshot["reason"] = reason;
        }

        _restored[r.Id] = r;
        Persist(r);
    }

    /// <summary>False when the record did not reach the disk.</summary>
    private bool Persist(StoredJob r)
    {
        try
        {
            return _o.JobStore?.Put(r) == true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("Job store not updated: " + e.GetType().Name);
            return false;
        }
    }

    /// <summary>Writes a live job's state when it changed. A queued job ended by the Host quitting stays queued in the store.</summary>
    private bool Track(string storeKind, string id, string appId, string deviceId, DateTimeOffset createdAt, GenerationJob snapshot,
        string? resultPath, JsonNode? rerun = null, Job? job = null, bool force = false)
    {
        if (_o.JobStore is not { } store)
        {
            return true;
        }

        if (snapshot.State == GenerationJobStates.Cancelled && snapshot.Error?.Code == ErrorCodes.HostStopping && snapshot.StartedAt is null)
        {
            return true; // Queued when the Host quit: the record still says queued, so the next start queues it again.
        }

        if (!force && rerun is null && _trackedState.TryGetValue(id, out var last) && last == snapshot.State)
        {
            return true;
        }

        _trackedState[id] = snapshot.State;
        var record = new StoredJob
        {
            Id = id,
            Kind = storeKind,
            AppId = appId,
            DeviceId = deviceId,
            State = snapshot.State,
            CreatedAt = createdAt,
            UpdatedAt = _o.Time.GetUtcNow(),
            ErrorCode = snapshot.Error?.Code,
            Snapshot = JsonSerializer.SerializeToNode(snapshot, AiHostJsonContext.Default.GenerationJob) as JsonObject,
            ResultPath = snapshot.State == GenerationJobStates.Succeeded ? resultPath : null,
            Rerun = rerun ?? (snapshot.State == GenerationJobStates.Queued ? store.Get(id)?.Rerun : null),
            ClientRef = job?.ClientRef,
            ClientRefHash = job?.ClientRefHash,
            Cloud = job?.CloudSent?.DeepClone() as JsonObject,
        };
        var saved = Persist(record);
        if (GenerationJobStates.IsFinal(snapshot.State))
        {
            _trackedState.TryRemove(id, out _);
        }

        return saved;
    }

    // The snapshot is taken under the lock, so an older state can never be written after a newer one.
    private bool Track(Job job, GenerationJobRequest? request = null, bool force = false)
    {
        if (_o.JobStore is null)
        {
            return true;
        }

        lock (_trackLock)
        {
            return Track(job.Kind == ModelKinds.Video ? GenerationJobStore.KindVideo : GenerationJobStore.KindImage, job.Id, job.AppId, job.DeviceId,
                job.CreatedAt, job.Snapshot(Routes.JobsFor(job.Kind)!), JobResults.ResultIfSucceeded(job),
                request is null ? null : JsonSerializer.SerializeToNode(request, AiHostJsonContext.Default.GenerationJobRequest), job, force);
        }
    }

    private void Track(UpscaleJob job, UpscaleRequest? request = null)
    {
        if (_o.JobStore is null)
        {
            return;
        }

        lock (_trackLock)
        {
            Track(GenerationJobStore.KindImageUpscale, job.Id, job.AppId, job.DeviceId, job.CreatedAt, job.Snapshot(), job.ResultPathIfSucceeded(),
                request is null ? null : JsonSerializer.SerializeToNode(request, AiHostJsonContext.Default.UpscaleRequest));
        }
    }

    private static string StoreKindOf(string kind) => kind == ModelKinds.Video ? GenerationJobStore.KindVideo : GenerationJobStore.KindImage;

    /// <summary>A job from before the restart that belongs to the caller, or null.</summary>
    private StoredJob? Restored(string storeKind, (string AppId, string DeviceId) owner, string id) =>
        _restored.TryGetValue(id, out var r) && r.Kind == storeKind && r.AppId == owner.AppId && r.DeviceId == owner.DeviceId ? r : null;

    private IEnumerable<StoredJob> RestoredOf(string storeKind, (string AppId, string DeviceId) owner) =>
        _restored.Values.Where(r => r.Kind == storeKind && r.AppId == owner.AppId && r.DeviceId == owner.DeviceId && !_jobs.ContainsKey(r.Id)
            && !_upscales.ContainsKey(r.Id));

    private static GenerationJob SnapshotOf(StoredJob r) =>
        r.Snapshot?.Deserialize(AiHostJsonContext.Default.GenerationJob) ?? new GenerationJob { Id = r.Id, State = r.State };

    /// <summary>The finished file of a succeeded job from before the restart, if it is still there.</summary>
    private string? RestoredResult(string storeKind, (string AppId, string DeviceId) owner, string id) =>
        Restored(storeKind, owner, id) is { State: GenerationJobStates.Succeeded, ResultPath: { } path } && File.Exists(path) ? path : null;

    /// <summary>Cancel of a job from before the restart: a queued one (not yet queued again) is cancelled; others are shown as they are.</summary>
    private GenerationJob CancelRestored(StoredJob r)
    {
        lock (_lookUpLock)
        {
            r = _restored.GetValueOrDefault(r.Id) ?? r;
            if (r.Cloud is not null && !GenerationJobStates.IsFinal(r.State))
            {
                r = r.Clone();
                r.Cloud!["cancel_asked"] = true; // the look-up that runs passes it on to the provider, also after a restart
                _restored[r.Id] = r;
                Persist(r);
            }
            else if (r.ErrorCode == ErrorCodes.CloudJobUnknown && !r.Settled)
            {
                r = Settle(r);
            }
        }

        if (r.State == GenerationJobStates.Queued)
        {
            var now = _o.Time.GetUtcNow();
            r.State = GenerationJobStates.Cancelled;
            r.UpdatedAt = now;
            r.Rerun = null;
            var s = r.Snapshot ?? new JsonObject();
            s["state"] = GenerationJobStates.Cancelled;
            s["finished_at"] = now.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            s.Remove("queue_position");
            s.Remove("paused_reason");
            r.Snapshot = s;
            Persist(r);
        }

        return SnapshotOf(r);
    }
}
