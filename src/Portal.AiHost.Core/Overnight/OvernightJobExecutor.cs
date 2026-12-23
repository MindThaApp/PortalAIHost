using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;

namespace Portal.AiHost.Core.Overnight;

/// <summary>How one run of an item ended (a cancel is an OperationCanceledException instead).</summary>
public sealed record OvernightJobResult(string Status, string? OutputPath, string? ErrorCode)
{
    public static OvernightJobResult Completed(string? path) => new(OvernightItemStatuses.Completed, path, null);
    public static OvernightJobResult Failed(string code) => new(OvernightItemStatuses.Failed, null, code);
    public static OvernightJobResult Skipped(string code) => new(OvernightItemStatuses.Skipped, null, code);
}

/// <summary>Runs one overnight item on the host's engines. The runner owns scheduling, wake lock and the queue file.</summary>
public interface IOvernightJobExecutor
{
    /// <summary>False for a kind this build cannot run yet (the runner skips it without waking the PC).</summary>
    bool CanRun(string kind);

    /// <summary>
    /// Runs the item to the end. <paramref name="submitted"/> is called with the id of a new service job as soon as there is one, so a
    /// crash can be reconciled. Cancelling <paramref name="ct"/> stops the engine run (its partial files are removed by the
    /// service, inside the host's own work folder only) and throws OperationCanceledException.
    /// </summary>
    Task<OvernightJobResult> RunAsync(OvernightQueueItem item, OvernightJobPayload payload, Action<string> submitted, CancellationToken ct);

    /// <summary>What the service knows about the item's earlier job (<see cref="OvernightQueueItem.ServiceJobId"/>), or null.</summary>
    Task<OvernightJobProbe?> ProbeAsync(OvernightQueueItem item, string? ownerAppId, CancellationToken ct);
}

/// <summary>
/// Submits overnight items in-process to the host's own <see cref="GenerationService"/> (the same code POST /host/image/jobs,
/// /host/video/jobs, /host/image/upscales and /host/video/upscales use), then follows the job until it ends. Outputs are
/// published by the service through GenerationOutputFolder (unique names, never an overwrite). Build-flavour gating of
/// models stays in the service.
/// </summary>
public sealed class GenerationOvernightExecutor(GenerationService generation, TimeProvider? time = null, TimeSpan? pollInterval = null)
    : IOvernightJobExecutor
{
    /// <summary>The app id the queue submits under when an item names no owner.</summary>
    public const string OwnerAppId = "portal.overnight";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _poll = pollInterval ?? TimeSpan.FromSeconds(1);

    public bool CanRun(string kind) => kind is OvernightJobKinds.ImageRender or OvernightJobKinds.VideoRender
        or OvernightJobKinds.ImageUpscale or OvernightJobKinds.VideoUpscale;

    public async Task<OvernightJobResult> RunAsync(OvernightQueueItem item, OvernightJobPayload payload, Action<string> submitted,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(payload);
        if (!CanRun(item.Kind))
        {
            return OvernightJobResult.Skipped(OvernightErrorCodes.NotSupportedYet);
        }

        var owner = (payload.OwnerAppId ?? OwnerAppId, ClientPrincipal.LocalDevice);
        string? jobId = null;

        // Re-attach to a job the service kept across a restart instead of running it twice. It is only known to be gone once the
        // service has read its job store.
        if (item.ServiceJobId is { Length: > 0 })
        {
            await generation.WhenRestoredAsync().WaitAsync(ct).ConfigureAwait(false);
        }

        if (item.ServiceJobId is { Length: > 0 } earlier && Snapshot(item.Kind, owner, earlier) is { } kept)
        {
            // Unknown at the provider: it may have run and cost money, so it is never started again by itself.
            if (kept.State == GenerationJobStates.Succeeded || kept.Error?.Code == ErrorCodes.CloudJobUnknown)
            {
                return ResultOf(item.Kind, owner, earlier, kept);
            }

            if (!GenerationJobStates.IsFinal(kept.State))
            {
                jobId = earlier;
            }
        }

        if (jobId is null)
        {
            var job = item.Kind switch
            {
                OvernightJobKinds.ImageRender => await generation.CreateAsync(ModelKinds.Image, owner, WithoutRef(Required(payload.Generation)), ct)
                    .ConfigureAwait(false),
                OvernightJobKinds.VideoRender => await generation.CreateAsync(ModelKinds.Video, owner, WithoutRef(Required(payload.Generation)), ct)
                    .ConfigureAwait(false),
                OvernightJobKinds.ImageUpscale => generation.CreateUpscale(owner, Required(payload.Upscale)),
                _ => await generation.CreateVideoUpscaleAsync(owner, Required(payload.VideoUpscale), ct).ConfigureAwait(false),
            };
            jobId = job.Id;
        }

        // An earlier job that is taken up again is not reported: when the run is stopped, the item keeps it. A cancel of a job that is
        // still looked up at the provider ends later, and until then a new one could be paid for twice.
        if (jobId != item.ServiceJobId)
        {
            submitted(jobId);
        }

        while (true)
        {
            var snap = Snapshot(item.Kind, owner, jobId);
            if (snap is null)
            {
                return OvernightJobResult.Failed(OvernightErrorCodes.JobLost);
            }

            if (GenerationJobStates.IsFinal(snap.State))
            {
                return ResultOf(item.Kind, owner, jobId, snap);
            }

            try
            {
                await Task.Delay(_poll, _time, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await CancelQuietlyAsync(item.Kind, owner, jobId).ConfigureAwait(false);
                throw;
            }
        }
    }

    public Task<OvernightJobProbe?> ProbeAsync(OvernightQueueItem item, string? ownerAppId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ProbeCoreAsync(item, ownerAppId, ct);
    }

    private async Task<OvernightJobProbe?> ProbeCoreAsync(OvernightQueueItem item, string? ownerAppId, CancellationToken ct)
    {
        // Jobs from before the restart are back once the service has read its job store.
        await generation.WhenRestoredAsync().WaitAsync(ct).ConfigureAwait(false);
        if (item.ServiceJobId is not { Length: > 0 } id)
        {
            return null;
        }

        var owner = (ownerAppId ?? OwnerAppId, ClientPrincipal.LocalDevice);
        return Snapshot(item.Kind, owner, id) is { } snap
            ? new OvernightJobProbe(snap.State, snap.State == GenerationJobStates.Succeeded ? ResultPath(item.Kind, owner, id) : null, snap.Error?.Code)
            : null;
    }

    private OvernightJobResult ResultOf(string kind, (string, string) owner, string id, GenerationJob snap) => snap.State switch
    {
        GenerationJobStates.Succeeded => ResultPath(kind, owner, id) is { } path
            ? OvernightJobResult.Completed(path)
            : OvernightJobResult.Failed(OvernightErrorCodes.JobLost),
        GenerationJobStates.Cancelled => OvernightJobResult.Failed(snap.Error?.Code ?? GenerationJobStates.Cancelled),
        _ => OvernightJobResult.Failed(snap.Error?.Code ?? OvernightErrorCodes.EngineError),
    };

    private GenerationJob? Snapshot(string kind, (string AppId, string DeviceId) owner, string id)
    {
        try
        {
            return kind switch
            {
                OvernightJobKinds.ImageRender => generation.Get(ModelKinds.Image, owner, id),
                OvernightJobKinds.VideoRender => generation.Get(ModelKinds.Video, owner, id),
                OvernightJobKinds.ImageUpscale => generation.GetUpscale(owner, id),
                OvernightJobKinds.VideoUpscale => generation.GetVideoUpscale(owner, id),
                _ => null,
            };
        }
        catch (ApiException e) when (e.Code == ErrorCodes.NotFound)
        {
            return null;
        }
    }

    private string? ResultPath(string kind, (string AppId, string DeviceId) owner, string id) => kind switch
    {
        OvernightJobKinds.ImageRender => generation.ResultPathOf(ModelKinds.Image, owner, id),
        OvernightJobKinds.VideoRender => generation.ResultPathOf(ModelKinds.Video, owner, id),
        OvernightJobKinds.ImageUpscale => generation.UpscaleResultPathOf(owner, id),
        OvernightJobKinds.VideoUpscale => generation.VideoUpscaleResultPathOf(owner, id),
        _ => null,
    };

    private async Task CancelQuietlyAsync(string kind, (string AppId, string DeviceId) owner, string id)
    {
        try
        {
            _ = kind switch
            {
                OvernightJobKinds.ImageRender => await generation.CancelAsync(ModelKinds.Image, owner, id).ConfigureAwait(false),
                OvernightJobKinds.VideoRender => await generation.CancelAsync(ModelKinds.Video, owner, id).ConfigureAwait(false),
                OvernightJobKinds.ImageUpscale => await generation.CancelUpscaleAsync(owner, id).ConfigureAwait(false),
                _ => await generation.CancelVideoUpscaleAsync(owner, id).ConfigureAwait(false),
            };
        }
        catch (Exception ex) when (ex is ApiException or ObjectDisposedException or InvalidOperationException)
        {
            // Already gone or the host is stopping (which ends every job anyway).
        }
    }

    // The queue has its own way to find a job again. A ref would give a run that starts over its old, cancelled job back.
    private static GenerationJobRequest WithoutRef(GenerationJobRequest request)
    {
        request.ClientRef = null;
        return request;
    }

    private static T Required<T>(T? value) where T : class =>
        value ?? throw new ApiException(ErrorCodes.InvalidRequest, "The job's inputs are missing.");
}
