using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Cloud;

namespace Portal.AiHost.Core.Generation;

// Protection against paying twice (docs/api-v1.md, "client_ref"). An app names its job; the name is saved before the job
// starts, so a repeat after a lost answer finds the job instead of making a second one. A cloud job is marked on disk before
// it is sent, so a Host that crashed never sends it again: it asks the provider what became of it.
public sealed partial class GenerationService
{
    /// <summary>How long a lost job that the provider still runs is watched: the longest the provider keeps a job.</summary>
    private static readonly TimeSpan LostJobWatch = TimeSpan.FromHours(2);

    /// <summary>Looks that fail in a row before the end is called unknown: half an hour, as long as the provider keeps a result.</summary>
    private const int LostJobMisses = 180;
    private const string LostJobMessage = "Portal AI Host stopped while this job was at the cloud provider, and it could not learn how the job ended. " +
        "It may have run and been charged. Check the provider before you start it again.";

    // One creation at a time per ref. Refs share a few gates: two different refs may wait for each other, never the same one pass twice.
    private readonly SemaphoreSlim[] _refGates = [.. Enumerable.Range(0, 16).Select(_ => new SemaphoreSlim(1, 1))];

    /// <summary>Held for each change of a lost job's record, so the look-up, the owner and the app never undo each other.</summary>
    private readonly Lock _lookUpLock = new();

    /// <summary>Done once the provider was asked about every cloud job a crash left behind (tests and the quit wait on it).</summary>
    internal Task LookUpCompletion { get; private set; } = Task.CompletedTask;

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{16,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ClientRefText();

    private static void ValidateClientRef(string? clientRef)
    {
        if (clientRef is not null && !ClientRefText().IsMatch(clientRef))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "client_ref must have 16 to 64 letters, digits, - or _.", "client_ref");
        }
    }

    /// <summary>Creates the job, or returns the one this app and device already made with the same <c>client_ref</c>.</summary>
    public async Task<(GenerationJob Job, bool Existing)> CreateOrFindAsync(string kind, (string AppId, string DeviceId) owner,
        GenerationJobRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateClientRef(request.ClientRef);
        if (request.ClientRef is not { } clientRef)
        {
            return (await CreateCoreAsync(kind, owner, request, ct, null, null).ConfigureAwait(false), false);
        }

        if (_o.JobStore is not { } store)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "This host cannot remember client_ref.", "client_ref");
        }

        var hash = HashOf(kind, request); // before the checks change the request
        if (!RestoreJobs())
        {
            throw new ApiException(ErrorCodes.JobNotSaved, "The list of earlier jobs cannot be read on this PC now, so the job was not started. Send it again with the same client_ref.");
        }

        await RestoreCompletion.WaitAsync(ct).ConfigureAwait(false); // a job that is just being queued again is in neither list for a moment
        var gate = _refGates[(uint)clientRef.GetHashCode(StringComparison.Ordinal) % (uint)_refGates.Length];
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (store.FindClientRef(owner.AppId, owner.DeviceId, clientRef) is { } used)
            {
                if (!string.Equals(used.Hash, hash, StringComparison.Ordinal))
                {
                    throw new ApiException(ErrorCodes.ClientRefConflict, "This client_ref already belongs to a different job. Nothing was started.", "client_ref");
                }

                return store.Get(used.JobId) is { } known && !(known.Settled && known.ErrorCode == ErrorCodes.CloudJobUnknown)
                    ? (KnownJob(known), true)
                    : throw new ApiException(ErrorCodes.ClientRefExpired, "This client_ref was used for an earlier job. Nothing was started.", "client_ref")
                    {
                        Details = new() { ["job_id"] = JsonSerializer.SerializeToElement(used.JobId, AiHostJsonContext.Default.String) },
                    };
            }

            if (!store.HasRoomForClientRef(owner.AppId, owner.DeviceId))
            {
                throw new ApiException(ErrorCodes.ClientRefLimit, "This PC cannot remember another client_ref of this app, so the job was not started.", "client_ref");
            }

            return (await CreateCoreAsync(kind, owner, request, ct, null, null, refHash: hash).ConfigureAwait(false), false);
        }
        finally
        {
            gate.Release();
        }
    }

    private static string HashOf(string kind, GenerationJobRequest request)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(request, AiHostJsonContext.Default.GenerationJobRequest); // holds the ref, so equal prompts differ
        return Convert.ToHexString(SHA256.HashData([.. Encoding.UTF8.GetBytes(kind + "\n"), .. body]));
    }

    private GenerationJob KnownJob(StoredJob known)
    {
        if (_jobs.TryGetValue(known.Id, out var live))
        {
            return live.Snapshot(Routes.JobsFor(live.Kind)!);
        }

        if (_restored.TryGetValue(known.Id, out var old))
        {
            return SnapshotOf(old);
        }

        _restored[known.Id] = known; // readable by its id as well
        return SnapshotOf(known);
    }

    /// <summary>It was at the provider, or on its way: never sent again. The provider is asked how it ended.</summary>
    private static void MarkLost(StoredJob r)
    {
        r.Snapshot ??= new JsonObject { ["id"] = r.Id };
        r.Snapshot["state"] = r.State = GenerationJobStates.Running;
        r.Snapshot["reason"] = CloudFailureReasons.UnknownAtProvider;
    }

    private void StartLookUp(StoredJob lost)
    {
        var stop = _lifetime.Token;
        lock (_lookUpLock)
        {
            LookUpCompletion = Task.WhenAll(LookUpCompletion, Task.Run(() => LookUpLostAsync(lost, stop), CancellationToken.None));
        }
    }

    /// <summary>Somebody has dealt with a job whose end is not known: it goes the way of other finished jobs, and its ref is refused.</summary>
    private StoredJob Settle(StoredJob r)
    {
        var done = r.Clone();
        done.Settled = true;
        done.UpdatedAt = _o.Time.GetUtcNow();
        _restored[done.Id] = done;
        Persist(done);
        return done;
    }

    /// <summary>The owner has checked these jobs at the provider (the cloud card in the Host window).</summary>
    private void OnCloudJobsChecked(IReadOnlyCollection<string> ids)
    {
        lock (_lookUpLock)
        {
            foreach (var r in _restored.Values.Where(r => r.Cloud is not null && !r.Settled).ToList())
            {
                // Without the provider's id the owner was shown a stand-in for it. Cloud jobs run one at a time, so it is this one.
                if ((string?)r.Cloud!["remote_id"] is { } remote && !ids.Contains(remote))
                {
                    continue;
                }

                // One that is still being looked up keeps the mark for the case that its end stays unknown.
                if (r.ErrorCode == ErrorCodes.CloudJobUnknown || !GenerationJobStates.IsFinal(r.State))
                {
                    Settle(r);
                }
            }
        }
    }

    /// <summary>
    /// Writes down that the job goes to the provider now, or under which id the provider took it. False when that did not reach the
    /// disk: before the job is sent, it must not be sent then.
    /// </summary>
    private bool SaveSent(Job job, string? remoteId)
    {
        var s = job.Settings;
        job.Update(j => j.CloudSent = new JsonObject
        {
            ["backend"] = j.ConfirmedBackend,
            ["remote_id"] = remoteId,
            ["width"] = s.Width,
            ["height"] = s.Height,
            ["frames"] = s.Frames,
            ["seed"] = s.Seed,
        });
        return Track(job, force: true);
    }

    /// <summary>Asks the provider how a job ended that a crash left behind. It only reads: nothing is sent again.</summary>
    private async Task LookUpLostAsync(StoredJob lost, CancellationToken stop)
    {
        var (code, message, reason) = (ErrorCodes.CloudJobUnknown, LostJobMessage, CloudFailureReasons.UnknownAtProvider);
        try
        {
            var remote = (string?)lost.Cloud?["remote_id"];
            var backend = (string?)lost.Cloud?["backend"];
            var began = _o.Time.GetTimestamp(); // not the clock on the wall: that one can jump
            var cancelSent = false;
            Backends.ComfyUi.ComfyUiOutputFile? file = null; // kept when only the saving failed: it is not fetched again
            for (var misses = 0; !string.IsNullOrEmpty(remote) && _o.Cloud?.ProviderForLookUp(backend) is { } provider;)
            {
                CloudRenderStatus? st = null;
                try
                {
                    if (file is null)
                    {
                        cancelSent = cancelSent || await CancelLostAtProviderAsync(provider, lost.Id, remote, stop).ConfigureAwait(false);
                        st = await provider.GetStatusAsync(remote, stop).ConfigureAwait(false);
                        if (st is { State: CloudJobState.Completed, Output: { } output })
                        {
                            file = await provider.FetchOutputAsync(output, stop).ConfigureAwait(false);
                        }
                    }

                    if (file is not null)
                    {
                        PublishLost(lost.Clone(), file);
                        return;
                    }

                    misses = 0;
                }
                catch (Exception e) when (e is not OutOfMemoryException && !stop.IsCancellationRequested)
                {
                    if (file is not null || st is { State: CloudJobState.Completed })
                    {
                        message = "The provider finished this job, but its result could not be fetched or saved on this PC. It was probably charged.";
                    }

                    st = null;
                    misses++; // the network may not be up yet after a start, or the download broke off: the result is still there
                }

                if (cancelSent && st is { State: CloudJobState.Cancelled })
                {
                    CancelLost(lost.Clone());
                    return;
                }

                if (st is not null && st.State is not (CloudJobState.Queued or CloudJobState.Running))
                {
                    (code, message) = (ErrorCodes.BackendUnavailable, "The provider ended this job without a result while Portal AI Host was stopped. It may have been charged.");
                    reason = st.State switch
                    {
                        CloudJobState.Cancelled => CloudFailureReasons.Cancelled,
                        CloudJobState.TimedOut => CloudFailureReasons.TimedOut,
                        _ => CloudFailureReasons.ProviderFailed,
                    };
                    break;
                }

                if (misses >= LostJobMisses || _o.Time.GetElapsedTime(began) >= LostJobWatch)
                {
                    break;
                }

                if (st is not null)
                {
                    lock (_lookUpLock)
                    {
                        lost = (_restored.GetValueOrDefault(lost.Id) ?? lost).Clone(); // a reader may hold the old one
                        lost.Snapshot!["cloud_state"] = st.RawState;
                        _restored[lost.Id] = lost;
                    }
                }

                await Task.Delay(_o.LostJobPoll, _o.Time, stop).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException && stop.IsCancellationRequested)
        {
            return; // The Host is quitting: the record still says running, so the next start asks again.
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("A lost cloud job could not be looked up: " + e.GetType().Name);
        }

        lock (_lookUpLock)
        {
            var ended = (_restored.GetValueOrDefault(lost.Id) ?? lost).Clone();
            ended.Settled &= code == ErrorCodes.CloudJobUnknown;
            FailRestored(ended, code, message, reason);
            if (code == ErrorCodes.CloudJobUnknown && !ended.Settled)
            {
                _o.Cloud?.HoldForCheck((string?)ended.Cloud?["remote_id"]); // the owner is asked to check it, whatever the spend record knew
            }
        }
    }

    /// <summary>Passes the app's delete on. A provider that refuses it (the job may have ended) does not stop the look-up.</summary>
    private async Task<bool> CancelLostAtProviderAsync(ICloudRenderProvider provider, string id, string remote, CancellationToken stop)
    {
        if (_restored.GetValueOrDefault(id)?.Cloud?["cancel_asked"] is null)
        {
            return false;
        }

        try
        {
            await provider.CancelAsync(remote, stop).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException && !stop.IsCancellationRequested)
        {
            _o.Log?.Invoke("A lost cloud job could not be cancelled yet: " + e.GetType().Name);
            return false;
        }
    }

    private void CancelLost(StoredJob r)
    {
        MarkInterrupted(r, _o.Time.GetUtcNow());
        r.ErrorCode = null;
        r.Snapshot!["state"] = r.State = GenerationJobStates.Cancelled;
        r.Snapshot["reason"] = CloudFailureReasons.Cancelled;
        r.Snapshot.Remove("error");
        lock (_lookUpLock)
        {
            _restored[r.Id] = r;
            Persist(r);
        }
    }

    private void PublishLost(StoredJob r, Backends.ComfyUi.ComfyUiOutputFile file)
    {
        var work = Path.Combine(_o.Output.WorkRoot, r.Id);
        if (!Directory.Exists(work))
        {
            _o.Output.CreateWorkFolder(r.Id);
        }

        var partial = GenerationOutputFolder.PartialPath(work, file.Extension);
        File.WriteAllBytes(partial, file.Bytes); // this job's own work folder
        _o.Output.MarkState(work, GenerationOutputFolder.StateFinished);
        var path = _o.Output.Publish(partial, r.Kind, r.Id, r.CreatedAt);
        Guard(() => _o.Output.CleanWorkFolder(work));

        var now = _o.Time.GetUtcNow();
        r.State = GenerationJobStates.Succeeded;
        r.UpdatedAt = now;
        r.ResultPath = path;
        var s = r.Snapshot!;
        s["state"] = r.State;
        s["progress"] = 1;
        s["finished_at"] = now.ToString("O", CultureInfo.InvariantCulture);
        s["cloud_state"] = "COMPLETED";
        s.Remove("reason");
        s.Remove("stage");
        s["result"] = JsonSerializer.SerializeToNode(new GenerationResultInfo
        {
            Url = $"{Routes.JobsFor(r.Kind)}/{r.Id}/result",
            ContentType = ContentTypeOf(path),
            FileName = Path.GetFileName(path),
            Bytes = file.Bytes.Length,
            Width = (int?)r.Cloud!["width"] ?? 0,
            Height = (int?)r.Cloud["height"] ?? 0,
            Frames = (int?)r.Cloud["frames"],
            Seed = (long?)r.Cloud["seed"] ?? 0,
        }, AiHostJsonContext.Default.GenerationResultInfo);
        lock (_lookUpLock)
        {
            _restored[r.Id] = r;
            Persist(r);
        }
    }
}
