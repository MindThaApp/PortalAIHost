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

    private const int LostJobMisses = 30;
    private const string LostJobMessage = "Portal AI Host stopped while this job was at the cloud provider, and it could not learn how the job ended. " +
        "It may have run and been charged. Check the provider before you start it again.";

    // One creation at a time per ref. Refs share a few gates: two different refs may wait for each other, never the same one pass twice.
    private readonly SemaphoreSlim[] _refGates = [.. Enumerable.Range(0, 16).Select(_ => new SemaphoreSlim(1, 1))];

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
        var gate = _refGates[(uint)clientRef.GetHashCode(StringComparison.Ordinal) % (uint)_refGates.Length];
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (store.FindByClientRef(owner.AppId, owner.DeviceId, clientRef) is { } known)
            {
                return string.Equals(known.ClientRefHash, hash, StringComparison.Ordinal)
                    ? (KnownJob(known), true)
                    : throw new ApiException(ErrorCodes.ClientRefConflict, "This client_ref already belongs to a different job. Nothing was started.", "client_ref");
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

        if (!GenerationJobStates.IsFinal(known.State))
        {
            // Its file could not be read when the Host started, so nothing runs this job: it ended with the last run.
            if (known.Cloud is null)
            {
                FailRestored(known, ErrorCodes.InterruptedByRestart, InterruptedMessage);
            }
            else
            {
                FailRestored(known, ErrorCodes.CloudJobUnknown, LostJobMessage, CloudFailureReasons.UnknownAtProvider);
            }
        }

        _restored[known.Id] = known; // readable by its id as well
        return SnapshotOf(known);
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
            var until = _o.Time.GetUtcNow() + LostJobWatch;
            for (var misses = 0; !string.IsNullOrEmpty(remote) && _o.Cloud?.ProviderForLookUp(backend) is { } provider;)
            {
                CloudRenderStatus? st = null;
                Backends.ComfyUi.ComfyUiOutputFile? file = null;
                try
                {
                    st = await provider.GetStatusAsync(remote, stop).ConfigureAwait(false);
                    if (st is { State: CloudJobState.Completed, Output: { } output })
                    {
                        file = await provider.FetchOutputAsync(output, stop).ConfigureAwait(false);
                    }

                    misses = 0;
                }
                catch (CloudProviderException)
                {
                    st = null;
                    misses++; // the network may not be up yet after a start
                }

                if (file is not null)
                {
                    PublishLost(lost.Clone(), file);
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

                if (misses >= LostJobMisses || _o.Time.GetUtcNow() >= until)
                {
                    break;
                }

                if (st is not null)
                {
                    lost = lost.Clone(); // a reader may hold the old one
                    lost.Snapshot!["cloud_state"] = st.RawState;
                    _restored[lost.Id] = lost;
                }

                await Task.Delay(_o.LostJobPoll, _o.Time, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return; // The Host is quitting: the record still says running, so the next start asks again.
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("A lost cloud job could not be looked up: " + e.GetType().Name);
        }

        FailRestored(lost.Clone(), code, message, reason);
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
        _restored[r.Id] = r;
        Persist(r);
    }
}
