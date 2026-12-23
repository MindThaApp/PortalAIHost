using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Backends.A1111;
using Portal.AiHost.Core.Backends.ComfyUi;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Generation;

/// <summary>An installed, complete image or video model with its files on disk.</summary>
public sealed record GenerationModel(
    string Id, string DisplayName, string Kind, string Family, IReadOnlyList<GenerationComponent> Components, CatalogueEntry? Entry = null);

/// <summary>Read-only view of the installed generation models. Nothing here writes, moves or deletes a model file.</summary>
public interface IGenerationModelSource
{
    /// <summary>Installed, complete models of a kind (image or video). The first one is the default.</summary>
    Task<IReadOnlyList<GenerationModel>> ListAsync(string kind, CancellationToken ct);

    /// <summary>Marks the model's files as in use while a job runs (so they cannot be removed under it).</summary>
    Task<IAsyncDisposable> UseAsync(string modelId, CancellationToken ct) => Task.FromResult<IAsyncDisposable>(NoUse.Instance);

    private sealed class NoUse : IAsyncDisposable
    {
        public static NoUse Instance { get; } = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class GenerationServiceOptions
{
    public required AiHostRuntime Runtime { get; init; }

    /// <summary>Local dashboard numbers (counts and times only). Null: none are collected.</summary>
    public Dashboard.DashboardStore? Dashboard { get; init; }
    public required IScheduler Scheduler { get; init; }
    public required IGenerationEngine Engine { get; init; }
    public required IGenerationModelSource Models { get; init; }

    /// <summary>The signed catalogue entries (all kinds); <c>GET /host/video/fit</c> lists its video models. Null: none.</summary>
    public Func<IReadOnlyList<CatalogueEntry>>? Catalogue { get; init; }
    public required GenerationOutputFolder Output { get; init; }

    /// <summary>ffmpeg tools (MP4 output, last picture, joins). Null: those features are off.</summary>
    public IMediaTools? Media { get; init; }

    /// <summary>The uploads of this PC's apps; a join clip may name one of the caller's own video uploads. Null: no uploads.</summary>
    public UploadService? Uploads { get; init; }

    /// <summary>The upscale helper client. Null: no helper (upscale reports no_engine).</summary>
    public IUpscaleHelper? Upscaler { get; init; }

    /// <summary>The Host-owned folder with the upscale models (ONNX files). Null: none.</summary>
    public string? UpscaleModelFolder { get; init; }

    /// <summary>The video upscale pipeline. Null: video upscales answer engine_missing.</summary>
    public IVideoUpscaler? VideoUpscaler { get; init; }

    /// <summary>
    /// Host-owned folder for video upscale jobs (jobs/upscale): one folder per job with its record and segments.
    /// Jobs found there at start resume. Null: no video upscales.
    /// </summary>
    public string? UpscaleJobsFolder { get; init; }

    /// <summary>True while the Best add-on is installed. Null: not installed.</summary>
    public Func<bool>? UpscaleBestInstalled { get; init; }

    /// <summary>Output megapixels per second for a tier on GPU (true) or CPU (false). Null: learned rates or built-in defaults.</summary>
    public Func<string, bool, double>? UpscaleRate { get; init; }

    /// <summary>Learned upscale throughput store persisted in the Host's data folder. Null: defaults only.</summary>
    public UpscaleRateStore? UpscaleRates { get; init; }

    /// <summary>The WAV bytes of a finished speech job of the app (the soundtrack of a join), or null. Null delegate: no speech source.</summary>
    public Func<string, string, byte[]?>? SpeechAudio { get; init; }

    /// <summary>Paired device: holds Model control now. Null: the runtime's own check.</summary>
    public Func<string, bool>? DeviceGranted { get; init; }

    /// <summary>Paired device: its allowed-models list lets it use the model. Null: every model.</summary>
    public Func<string, string, bool>? DeviceMayUse { get; set; }

    /// <summary>
    /// Holds video jobs while a game runs (the setting pause_media_jobs_while_gaming). Null: never. Image jobs, chat and
    /// embeddings never ask it.
    /// </summary>
    public IMediaPause? MediaPause { get; init; }

    /// <summary>Longest a job may wait in the queue.</summary>
    public TimeSpan QueueDeadline { get; init; } = TimeSpan.FromHours(12);

    /// <summary>How long DELETE waits for a running job to end before it answers.</summary>
    public TimeSpan CancelWait { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Optional ComfyUI generation backend. Null: no ComfyUI workflows.</summary>
    public ComfyUiBackend? ComfyUi { get; init; }

    /// <summary>Optional cloud video backend (personal build). Null: video jobs run on this PC only.</summary>
    public Portal.AiHost.Core.Cloud.CloudRenderService? Cloud { get; init; }

    /// <summary>Optional Automatic1111 / Forge generation backend. Null: no A1111/Forge engines.</summary>
    public A1111Backend? A1111 { get; init; }

    /// <summary>True when offline remote backends should fall back to this PC's local generation engine.</summary>
    public Func<bool>? FallbackToLocal { get; init; }

    /// <summary>Optional read-only LoRA folders (e.g. ComfyUI loras / watched folders) searched for Lightning LoRAs.</summary>
    public IReadOnlyList<string>? LoraFolders { get; init; }

    /// <summary>True when running as a Store build: non-commercial Lightning presets (e.g. Qwen-Image) are excluded.</summary>
    public bool IsStoreBuild { get; init; }

    /// <summary>Host log sink (never prompt text).</summary>
    public Action<string>? Log { get; init; }

    /// <summary>
    /// The record of image, video and image upscale jobs that outlives a restart. Null: jobs are kept in memory only.
    /// </summary>
    public GenerationJobStore? JobStore { get; init; }

    /// <summary>How often the provider is asked about a cloud job a crash left behind.</summary>
    public TimeSpan LostJobPoll { get; init; } = TimeSpan.FromSeconds(10);

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>How long a cloud job waits for the owner's confirmation before it expires (nothing was sent, nothing is charged).</summary>
    public TimeSpan CloudConfirmationWindow { get; init; } = TimeSpan.FromMinutes(15);
}

/// <summary>
/// Image and video jobs (docs/api-v1.md, "Image and video jobs"). A job is created by POST, waits in the fair queue
/// under the generation slot (one job at a time on the one engine), is planned against the memory left when it starts,
/// and runs the engine as its own process. The result goes to a new unique file in the host-owned output folder.
/// Jobs belong to the app and device that created them; another caller sees not_found.
/// </summary>
public sealed partial class GenerationService : IAsyncDisposable
{
    /// <summary>Scheduler kind: image and video share one engine and one GPU, so one queue.</summary>
    public const string SchedulerKind = AiHostRuntime.GenerationSlot;

    private readonly GenerationServiceOptions _o;
    private readonly ConcurrentDictionary<string, Job> _jobs = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _lifetime = new();
    private int _disposed;

    private int _availableBits; // 1: image, 2: video, 4: engine installed, 8: i2v, 16: flf2v, 32: reference (of an installed video model)
    private long _availableAt = long.MinValue;
    private int _refreshing;

    /// <summary>How long the cached "engine and model present" answer of <see cref="Availability"/> is reused.</summary>
    public static readonly TimeSpan AvailabilityMaxAge = TimeSpan.FromSeconds(5);

    public GenerationService(GenerationServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _o = options;
        _o.Runtime.GenerationInfo = Availability;
        if (_o.Cloud is { } cloudBackend)
        {
            _o.Runtime.VideoInfo = () => new VideoCapabilities
            {
                Backends = cloudBackend.Backends(Availability().Video, GenerationLimits.MaxFrames, GenerationLimits.MaxSide),
                SpentThisMonthUsd = cloudBackend.PersonalBuild ? cloudBackend.SpentThisMonth().Usd : null,
                MonthStart = cloudBackend.PersonalBuild ? cloudBackend.SpentThisMonth().MonthStart : null,
            };
        }
        Pause.Changed += OnMediaPauseChanged;
        if (_o.A1111 is not null)
        {
            _o.A1111.Changed += OnA1111Changed;
        }

        _ = RefreshAvailabilityAsync();
        if (!RestoreJobs())
        {
            var stop = _lifetime.Token;
            _ = Task.Run(() => RestoreLaterAsync(stop), CancellationToken.None);
        }

        if (_o.Cloud is { } cloud)
        {
            cloud.UnresolvedJobsChecked += OnCloudJobsChecked;
        }
    }

    private void OnA1111Changed(object? sender, EventArgs e) => _ = RefreshAvailabilityAsync();

    private IMediaPause Pause => _o.MediaPause ?? NoMediaPause.Instance;

    /// <summary>
    /// The generation section of status and capabilities. Engine and model presence is cached (it needs a store
    /// listing) and refreshed in the background when older than <see cref="AvailabilityMaxAge"/>; the job counts are live.
    /// </summary>
    public GenerationAvailability Availability()
    {
        var age = System.Diagnostics.Stopwatch.GetElapsedTime(Interlocked.Read(ref _availableAt));
        if (age > AvailabilityMaxAge)
        {
            _ = RefreshAvailabilityAsync();
        }

        var bits = Volatile.Read(ref _availableBits);
        var (image, video, engine) = ((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0);
        var videoFeatures = video ? FeaturesFromBits(bits >> 3, MediaAvailable) : null;
        var states = _jobs.Values.Select(j => j.SnapshotState()).ToList();
        var running = states.Count(s => s == GenerationJobStates.Running);
        string Detail(bool ready) => !engine ? GenerationDetailStates.NoEngine
            : !ready ? GenerationDetailStates.NoModel
            : running > 0 ? GenerationDetailStates.Busy : GenerationDetailStates.Ready;
        return new GenerationAvailability
        {
            Image = image,
            Video = video,
            VideoContainers = VideoContainersNow(video),
            VideoJoins = MediaAvailable,
            VideoFeatures = videoFeatures,
            MediaEncoders = MediaAvailable,
            InitUpload = image,
            Inpaint = image,
            InpaintFill = false,
            ClientRef = _o.JobStore is not null,
            ClientRefHours = _o.JobStore is { } store ? (int)store.Retention.TotalHours : null,
            ClientRefDays = _o.JobStore is { } refs ? (int)refs.RefRetention.TotalDays : null,
            Queued = states.Count(s => s == GenerationJobStates.Queued),
            Running = running,
            Detail = new GenerationDetail { Image = Detail(image), Video = Detail(video) },
            Upscale = UpscaleAvailabilityNow(),
        };
    }

    /// <summary>Checks now whether the engine binary and an available model of each kind are installed.</summary>
    public async Task RefreshAvailabilityAsync()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) != 0)
        {
            return;
        }

        try
        {
            var present = _o.Engine.Check().Present;
            var comfyImage = _o.ComfyUi?.HasWorkflows(ModelKinds.Image) == true;
            var comfyVideo = _o.ComfyUi?.HasWorkflows(ModelKinds.Video) == true;
            var a1111Image = _o.A1111 is { } a1111 &&
                (await a1111.EnsureModelsAsync(_lifetime.Token).ConfigureAwait(false)).Count > 0;
            var image = (present && await HasModelAsync(ModelKinds.Image).ConfigureAwait(false)) || comfyImage || a1111Image;
            var videoBits = present ? await VideoFeatureBitsAsync().ConfigureAwait(false) : -1;
            var video = videoBits >= 0 || comfyVideo;
            var hasEngine = present || comfyImage || comfyVideo || a1111Image;
            var next = (image ? 1 : 0) | (video ? 2 : 0) | (hasEngine ? 4 : 0) | (video && videoBits >= 0 ? videoBits << 3 : 0);
            if (Interlocked.Exchange(ref _availableBits, next) != next)
            {
                _o.Runtime.NoteGenerationChanged();
            }

            Interlocked.Exchange(ref _availableAt, System.Diagnostics.Stopwatch.GetTimestamp());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("Generation availability check failed: " + e.GetType().Name);
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }
    }

    /// <summary>The union of the features of the installed, runnable video models (bit 0 i2v, 1 flf2v, 2 reference), or -1 when there is none.</summary>
    private async Task<int> VideoFeatureBitsAsync()
    {
        var bits = -1;
        foreach (var m in await _o.Models.ListAsync(ModelKinds.Video, _lifetime.Token).ConfigureAwait(false))
        {
            if (GenerationFamilies.Normalize(m.Entry?.Family ?? m.Family, m.Id + " " + m.DisplayName) is { } f &&
                _o.Engine.SupportsFamily(f, ModelKinds.Video))
            {
                var caps = VideoCapsOf(m);
                bits = Math.Max(bits, 0) | (caps.I2v ? 1 : 0) | (caps.Flf2v ? 2 : 0) | (caps.References > 0 ? 4 : 0);
            }
        }

        return bits;
    }

    /// <summary>What a video model can do with input pictures, from its catalogue entry.</summary>
    internal readonly record struct VideoCaps(bool I2v, bool Flf2v, int References);

    internal static VideoCaps VideoCapsOf(GenerationModel model)
    {
        var g = model.Entry?.Generation;
        var refs = Math.Max(0, g?.ReferenceImages ?? 0);
        var flf2v = g?.FirstLastFrame == true;
        // An old entry without the flags that ships an image encoder (Wan 2.1 image to video) starts from a picture.
        var i2v = g?.ImageToVideo == true || (!flf2v && refs == 0 && model.Components.Any(c => c.Role == GenerationFileRoles.ClipVision));
        return new VideoCaps(i2v, flf2v, refs);
    }

    /// <summary>The <see cref="VideoFeatureNames"/> ids of a set of capabilities; extend needs image to video and ffmpeg.</summary>
    internal static List<string> FeaturesOf(VideoCaps caps, bool ffmpeg)
    {
        var list = new List<string>(4);
        if (caps.I2v)
        {
            list.Add(VideoFeatureNames.ImageToVideo);
        }

        if (caps.Flf2v)
        {
            list.Add(VideoFeatureNames.FirstLastFrame);
        }

        if (caps.I2v && ffmpeg)
        {
            list.Add(VideoFeatureNames.Extend);
        }

        if (caps.References > 0)
        {
            list.Add(VideoFeatureNames.Reference);
        }

        return list;
    }

    private static List<string> FeaturesFromBits(int bits, bool ffmpeg) =>
        FeaturesOf(new VideoCaps((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0 ? 1 : 0), ffmpeg);

    private async Task<bool> HasModelAsync(string kind)
    {
        foreach (var m in await _o.Models.ListAsync(kind, _lifetime.Token).ConfigureAwait(false))
        {
            if (GenerationFamilies.Normalize(m.Entry?.Family ?? m.Family, m.Id + " " + m.DisplayName) is { } f &&
                _o.Engine.SupportsFamily(f, kind))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Paired device: its allowed-models list lets it use the model (set once the device store exists).</summary>
    public Func<string, string, bool>? DeviceMayUse
    {
        get => _o.DeviceMayUse;
        set => _o.DeviceMayUse = value;
    }

    /// <summary>Raised after a job changed state (queued, running, finished).</summary>
    public event Action<GenerationJob>? JobChanged;

    // ---- routes ------------------------------------------------------------------------------------

    /// <summary>Adds the job routes of both kinds. They need a token, from this PC or from a paired device.</summary>
    public void MapRoutes(ApiPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var json = AiHostJsonContext.Default;
        foreach (var kind in new[] { ModelKinds.Image, ModelKinds.Video })
        {
            var root = Routes.JobsFor(kind)!;
            pipeline.Map("POST", root, async c =>
            {
                var body = c.ReadJson(json.GenerationJobRequest);
                if (c.Request.Query.TryGetValue("dry_run", out var dry) && string.Equals(dry, "true", StringComparison.OrdinalIgnoreCase))
                {
                    await c.WriteJsonAsync(200, await EstimateAsync(kind, Owner(c), body, c.Aborted).ConfigureAwait(false),
                        json.GenerationEstimate).ConfigureAwait(false);
                    return;
                }

                var (job, existing) = await CreateOrFindAsync(kind, Owner(c), body, c.Aborted).ConfigureAwait(false);
                c.ResponseHeaders["Location"] = root + "/" + job.Id;
                await c.WriteJsonAsync(existing ? 200 : 202, job, json.GenerationJob).ConfigureAwait(false);
            });
            pipeline.Map("GET", root, c => c.WriteJsonAsync(200, List(kind, Owner(c)), json.GenerationJobList));
            if (kind == ModelKinds.Video)
            {
                pipeline.Map("GET", Routes.VideoFit, async c =>
                {
                    _ = Owner(c);
                    await c.WriteJsonAsync(200, await VideoFitAsync(c.Aborted).ConfigureAwait(false), json.VideoFitReport).ConfigureAwait(false);
                });
            }

            pipeline.Map("GET", "/host/" + kind + "/models", async c =>
            {
                _ = Owner(c);
                await c.WriteJsonAsync(200, await ListModelsAsync(kind, c.Aborted).ConfigureAwait(false), json.GenerationModelList)
                    .ConfigureAwait(false);
            });
            pipeline.Map("GET", root + "/{id}", c =>
                c.WriteJsonAsync(200, Get(kind, Owner(c), c.RouteValues["id"]), json.GenerationJob));
            pipeline.Map("DELETE", root + "/{id}", async c =>
            {
                var job = await CancelAsync(kind, Owner(c), c.RouteValues["id"]).ConfigureAwait(false);
                await c.WriteJsonAsync(200, job, json.GenerationJob).ConfigureAwait(false);
            });
            if (kind == ModelKinds.Video)
            {
                // Confirming spends money, so it is a Host window action (control pipe), never an API call: any token gets 403.
                pipeline.Map("POST", root + "/{id}/confirm", _ => throw new ApiException(ErrorCodes.ConfirmationRequiredInHost,
                    "A cloud job is confirmed in the AI Host window by its owner; an app cannot confirm it."));
            }

            pipeline.Map("GET", root + "/{id}/result", c => WriteResultAsync(c, kind));
            pipeline.Map("GET", root + "/{id}/preview", c => WritePreviewAsync(c, kind));
            MapMediaRoutes(pipeline, kind, root);
            if (kind == ModelKinds.Image)
            {
                MapUpscaleRoutes(pipeline);
                MapVideoUpscaleRoutes(pipeline);
            }
        }

        MapInboxRoute(pipeline);
    }

    // ---- cloud confirmation (the owner's rule: the price is shown before every cloud job, and nothing is sent or
    // charged until the owner confirms it in the Host window) -----------------------------------------------------

    private async Task WaitForConfirmationAsync(Job job, CancellationToken ct)
    {
        var expires = _o.Time.GetUtcNow() + _o.CloudConfirmationWindow;
        job.Update(j =>
        {
            j.State = GenerationJobStates.AwaitingConfirmation;
            j.ConfirmExpiresAt = expires;
        });
        Raise(job);
        CloudConfirmationNeeded?.Invoke(ToConfirmRequest(job));
        using var timeout = new CancellationTokenSource(_o.CloudConfirmationWindow, _o.Time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            await job.Confirmation.Task.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // A confirmation that landed just before the timer is honoured: the owner was told it was accepted. Closing the
            // wait is done under the same lock as a confirm, so a confirm either lands first or is refused afterwards.
            lock (job.ConfirmLock)
            {
                if (!job.Confirmation.Task.IsCompletedSuccessfully)
                {
                    job.ConfirmClosed = true;
                    job.Update(j => j.CloudReason = CloudFailureReasons.ConfirmationExpired);
                    throw new ApiException(ErrorCodes.BackendUnavailable,
                        "The cloud job was not confirmed in time, so nothing was sent and nothing was charged.")
                    { Details = new() { ["reason"] = JsonSerializer.SerializeToElement(CloudFailureReasons.ConfirmationExpired, AiHostJsonContext.Default.String) } };
                }
            }
        }
        finally
        {
            // Any way out other than a confirmation (shutdown, cancel, timeout) closes the wait for good.
            lock (job.ConfirmLock)
            {
                if (!job.Confirmation.Task.IsCompletedSuccessfully)
                {
                    job.ConfirmClosed = true;
                }
            }
        }

        job.Update(j =>
        {
            j.State = GenerationJobStates.Queued;
            j.ConfirmExpiresAt = null;
        });
        Raise(job);
    }

    /// <summary>Raised when a cloud job starts waiting for the owner; the Host window shows the price and asks.</summary>
    public event Action<CloudConfirmRequest>? CloudConfirmationNeeded;

    private CloudConfirmRequest ToConfirmRequest(Job job) => new()
    {
        JobId = job.Id,
        AppId = job.AppId,
        Backend = job.CloudBackend ?? "",
        EstimateUsd = job.EstimateUsd ?? 0,
        MaxCostUsd = _o.Cloud?.EffectiveJobCapUsd(job.CloudMaxCostUsd) ?? job.CloudMaxCostUsd,
        ExpiresAt = job.ConfirmExpiresAt ?? default,
    };

    /// <summary>The cloud jobs waiting for the owner now (for a window that opens after the job was made).</summary>
    public IReadOnlyList<CloudConfirmRequest> PendingCloudConfirmations() =>
        _jobs.Values.Where(j => j.StateNow == GenerationJobStates.AwaitingConfirmation).OrderBy(j => j.CreatedAt).Select(ToConfirmRequest).ToList();

    /// <summary>The owner declines a waiting cloud job: it is cancelled and nothing is sent or charged.</summary>
    public GenerationJob DeclineCloudJob(string id)
    {
        var job = _jobs.Values.FirstOrDefault(j => string.Equals(j.Id, id, StringComparison.Ordinal))
            ?? throw new ApiException(ErrorCodes.NotFound, "No such job.");
        lock (job.ConfirmLock)
        {
            if (job.StateNow != GenerationJobStates.AwaitingConfirmation)
            {
                throw new ApiException(ErrorCodes.JobNotAwaitingConfirmation, "This job is not waiting for a confirmation.");
            }

            job.Cancel.Cancel();
        }

        return job.Snapshot(Routes.JobsFor(job.Kind)!);
    }

    /// <summary>
    /// The owner confirms the price of a cloud job. Called by the Host window only (the control pipe); no HTTP route reaches
    /// it. The price must be the one the owner was shown: a changed price answers <c>price_changed</c> with the new
    /// figure and the job keeps waiting. The caps are checked again at this moment.
    /// </summary>
    public GenerationJob ConfirmCloudJob(string id, double shownUsd, double? shownCapUsd = null, string? shownBackend = null)
    {
        var job = _jobs.Values.FirstOrDefault(j => string.Equals(j.Id, id, StringComparison.Ordinal))
            ?? throw new ApiException(ErrorCodes.NotFound, "No such job.");
        var cloud = _o.Cloud;
        if (job.CloudBackend is null || cloud is null || job.EstimateSeconds is not { } seconds)
        {
            throw new ApiException(ErrorCodes.JobNotAwaitingConfirmation, "This job does not run in the cloud.");
        }

        lock (job.ConfirmLock)
        {
            if (job.StateNow != GenerationJobStates.AwaitingConfirmation)
            {
                throw new ApiException(ErrorCodes.JobNotAwaitingConfirmation, "This job is not waiting for a confirmation.");
            }

            if (job.ConfirmClosed)
            {
                throw new ApiException(ErrorCodes.JobNotAwaitingConfirmation, "This job is not waiting for a confirmation.");
            }

            // Every value is read once; those exact values are compared with what was shown and recorded as confirmed.
            var backendNow = cloud.ActiveId;
            var priceNow = cloud.ActiveProviderPrice();
            var capNow = cloud.EffectiveJobCapUsd(job.CloudMaxCostUsd);
            var now = cloud.EstimateCostUsd(seconds) ?? 0;
            if (shownBackend is not null && (shownBackend != job.CloudBackend || shownBackend != backendNow))
            {
                throw new ApiException(ErrorCodes.PriceChanged, "The provider changed. Confirm again if that is fine.")
                { Details = new() { ["estimate_usd"] = JsonSerializer.SerializeToElement(now, AiHostJsonContext.Default.Double) } };
            }

            if (Math.Abs(now - shownUsd) >= 0.00005)
            {
                job.Update(j => j.EstimateUsd = now);
                throw new ApiException(ErrorCodes.PriceChanged,
                    $"The price changed to about {Portal.AiHost.Core.Cloud.CloudBackendStateModel.Usd(now)}. Confirm again if that is fine.")
                { Details = new() { ["estimate_usd"] = JsonSerializer.SerializeToElement(now, AiHostJsonContext.Default.Double) } };
            }

            if (shownCapUsd is { } shownCap && Math.Abs(capNow - shownCap) >= 0.00005)
            {
                throw new ApiException(ErrorCodes.PriceChanged,
                    "The most this job can cost changed. Confirm again if that is fine.")
                { Details = new() { ["estimate_usd"] = JsonSerializer.SerializeToElement(now, AiHostJsonContext.Default.Double) } };
            }

            cloud.RequireReady();
            cloud.CheckCaps(now, job.CloudMaxCostUsd);
            if (cloud.ActiveId != backendNow || cloud.ActiveProviderPrice() != priceNow || cloud.EffectiveJobCapUsd(job.CloudMaxCostUsd) != capNow)
            {
                // A setting changed while this confirmation was being checked: nothing is recorded; ask again.
                throw new ApiException(ErrorCodes.PriceChanged, "The settings changed. Confirm again if that is fine.")
                { Details = new() { ["estimate_usd"] = JsonSerializer.SerializeToElement(now, AiHostJsonContext.Default.Double) } };
            }

            var confirmed = false;
            job.Update(j =>
            {
                // Atomic with the run loop's own final state: a job already cancelled, declined or failed is never revived.
                if (j.State != GenerationJobStates.AwaitingConfirmation || job.Cancel.IsCancellationRequested) return;
                j.State = GenerationJobStates.Queued; // At once, so a second confirm cannot pass.
                j.ConfirmExpiresAt = null;
                confirmed = true;
            });
            if (!confirmed)
            {
                throw new ApiException(ErrorCodes.JobNotAwaitingConfirmation, "This job is not waiting for a confirmation.");
            }

            job.ConfirmedUsd = now;
            job.ConfirmedBackend = backendNow;
            job.ConfirmedCapUsd = capNow;
            job.ConfirmedPricePerSecondUsd = priceNow;
            job.Confirmation.TrySetResult(true);
        }

        return job.Snapshot(Routes.JobsFor(job.Kind)!);
    }

    private static (string AppId, string DeviceId) Owner(ApiContext c) =>
        c.Principal is { } p ? (p.AppId, p.DeviceId) : throw new ApiException(ErrorCodes.AuthRequired, "Authorization: Bearer <token> is required.");

    // ---- create ------------------------------------------------------------------------------------

    /// <summary>Checks the request, engine, model, device rights and memory, then queues the job.</summary>
    public async Task<GenerationJob> CreateAsync(string kind, (string AppId, string DeviceId) owner, GenerationJobRequest request,
        CancellationToken ct) => (await CreateOrFindAsync(kind, owner, request, ct).ConfigureAwait(false)).Job;

    /// <summary>Creates a job; after a restart, a queued job from before is created again under its own id and time.</summary>
    private async Task<GenerationJob> CreateCoreAsync(string kind, (string AppId, string DeviceId) owner, GenerationJobRequest request,
        CancellationToken ct, string? restoredId, DateTimeOffset? restoredCreatedAt, bool dryRun = false, string? refHash = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateClientRef(request.ClientRef);
        if (_o.Runtime.IsStopping || Volatile.Read(ref _disposed) != 0)
        {
            throw new ApiException(ErrorCodes.HostStopping, "Portal AI Host is quitting.");
        }

        var video = kind == ModelKinds.Video;
        VideoQueuePlan.Validate(request, video);
        VideoQueuePlan.ApplyDraft(request);
        ValidateShape(request, video);
        ValidateContainer(request, video);
        ValidateEncode(request, video);
        CheckContainer(request);

        var comfyWorkflow = ResolveComfyUiWorkflow(request.Model, kind);
        var (a1111Model, a1111FellBackToLocal) = await ResolveA1111ModelAsync(request.Model, kind, ct).ConfigureAwait(false);
        string? fallbackFromModel = null;
        string? fallbackReason = null;
        var check = _o.Engine.Check();
        GenerationModel? model = null;
        string? family = null;
        var choice = ParseBackendChoice(request.Backend, video);
        var cloud = _o.Cloud;
        if (choice == VideoBackendChoices.Cloud && cloud is null)
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "Cloud rendering is not part of this version.", "backend");
        }

        var autoCloud = choice == VideoBackendChoices.Auto && cloud is not null;
        string? cloudBackend = choice == VideoBackendChoices.Cloud ? cloud!.Choose(choice, false) : null;
        if (cloudBackend is null)
        {
            try
            {
        if (comfyWorkflow is not null)
        {
            model = new GenerationModel(ComfyUiWorkflowHelper.ModelIdFor(comfyWorkflow.Id), comfyWorkflow.Name, kind, "comfyui", []);
            family = "comfyui";
        }
        else if (a1111Model is not null)
        {
            model = new GenerationModel(a1111Model.EngineId, a1111Model.ModelName, kind, "a1111", []);
            family = "a1111";
        }
        else
        {
            var installed = await _o.Models.ListAsync(kind, ct).ConfigureAwait(false);
            if (!check.Present && request.Model is null && _o.ComfyUi?.ListWorkflows(kind).FirstOrDefault() is { } fallbackComfy)
            {
                comfyWorkflow = fallbackComfy;
                model = new GenerationModel(ComfyUiWorkflowHelper.ModelIdFor(comfyWorkflow.Id), comfyWorkflow.Name, kind, "comfyui", []);
                family = "comfyui";
            }
            else if (!check.Present && request.Model is null && kind == ModelKinds.Image &&
                     _o.A1111 is { } a1111Default &&
                     (await a1111Default.EnsureModelsAsync(ct).ConfigureAwait(false)).FirstOrDefault() is { } defaultA1111)
            {
                a1111Model = defaultA1111;
                model = new GenerationModel(a1111Model.EngineId, a1111Model.ModelName, kind, "a1111", []);
                family = "a1111";
            }
            else
            {
                if (!check.Present)
                {
                    throw new ApiException(ErrorCodes.EngineMissing,
                        check.Reason ?? "The image and video engine is not installed on this PC.") { Details = KindDetails(kind) };
                }

                if (a1111FellBackToLocal)
                {
                    if (await TryPickLocalImageFallbackAsync(ct).ConfigureAwait(false) is not { } localFallback)
                    {
                        throw new ApiException(ErrorCodes.ModelNotInstalled, "That model is not installed on this PC.", "model") { Details = KindDetails(kind) };
                    }

                    model = localFallback.Model;
                    family = localFallback.Family;
                    fallbackFromModel = request.Model;
                    fallbackReason = ErrorCodes.BackendUnavailable;
                }
                else
                {
                    model = request.Model is { Length: > 0 } wanted
                        ? installed.FirstOrDefault(m => string.Equals(m.Id, wanted, StringComparison.Ordinal))
                        : installed.FirstOrDefault();
                    if (model is null && request.Model is null && _o.ComfyUi?.ListWorkflows(kind).FirstOrDefault() is { } defaultComfy)
                    {
                        comfyWorkflow = defaultComfy;
                        model = new GenerationModel(ComfyUiWorkflowHelper.ModelIdFor(comfyWorkflow.Id), comfyWorkflow.Name, kind, "comfyui", []);
                        family = "comfyui";
                    }
                    else if (model is null && request.Model is null && kind == ModelKinds.Image &&
                             _o.A1111 is { } a1111Fallback &&
                             (await a1111Fallback.EnsureModelsAsync(ct).ConfigureAwait(false)).FirstOrDefault() is { } fallbackA1111)
                    {
                        a1111Model = fallbackA1111;
                        model = new GenerationModel(a1111Model.EngineId, a1111Model.ModelName, kind, "a1111", []);
                        family = "a1111";
                    }
                    else
                    {
                        if (model is null)
                        {
                            throw new ApiException(ErrorCodes.ModelNotInstalled, request.Model is { Length: > 0 }
                                ? "That model is not installed on this PC."
                                : $"No {kind} model is installed on this PC.", request.Model is { Length: > 0 } ? "model" : null) { Details = KindDetails(kind) };
                        }

                        family = GenerationFamilies.Normalize(model.Entry?.Family ?? model.Family, model.Id + " " + model.DisplayName);
                        if (family is null || !_o.Engine.SupportsFamily(family, kind))
                        {
                            throw new ApiException(ErrorCodes.UnsupportedParameter, "The image and video engine cannot run this model.", "model");
                        }
                    }
                }
            }
        }

            }
            catch (ApiException e) when (autoCloud && string.IsNullOrEmpty(request.Model) &&
                                         e.Code is ErrorCodes.EngineMissing or ErrorCodes.ModelNotInstalled &&
                                         cloud!.State().Available)
            {
                cloudBackend = cloud.Choose(VideoBackendChoices.Cloud, false);
                model = null;
            }
        }

        if (cloudBackend is not null && model is null)
        {
            comfyWorkflow ??= ResolveComfyUiWorkflow(request.Model, kind);
            if (string.IsNullOrEmpty(request.Model))
            {
                comfyWorkflow ??= _o.ComfyUi?.ListWorkflows(kind).FirstOrDefault();
            }
            else if (comfyWorkflow is null &&
                     !(cloudBackend == Portal.AiHost.Core.Cloud.CloudBackendIds.Fake &&
                       string.Equals(request.Model, "cloud-test-clip", StringComparison.Ordinal)))
            {
                throw new ApiException(ErrorCodes.ModelNotInstalled,
                    "That model is not available for cloud rendering.", "model") { Details = KindDetails(kind) };
            }

            if (comfyWorkflow is null && cloudBackend != Portal.AiHost.Core.Cloud.CloudBackendIds.Fake)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable,
                    "Cloud rendering needs a ComfyUI video workflow. Import one in the ComfyUI settings first.", "model")
                { Details = new() { ["reason"] = JsonSerializer.SerializeToElement(CloudFailureReasons.NoWorkflow, AiHostJsonContext.Default.String) } };
            }

            model = comfyWorkflow is not null
                ? new GenerationModel(ComfyUiWorkflowHelper.ModelIdFor(comfyWorkflow.Id), comfyWorkflow.Name, kind, "comfyui", [])
                : new GenerationModel("cloud-test-clip", "Test clip", kind, "comfyui", []);
            family = "comfyui";
        }

        if (model is null || family is null)
        {
            throw new ApiException(ErrorCodes.InternalError, "No model could be chosen for the job.");
        }

        if (owner.DeviceId != ClientPrincipal.LocalDevice)
        {
            var granted = _o.DeviceGranted ?? _o.Runtime.DeviceModelControl;
            if (granted?.Invoke(owner.DeviceId) != true)
            {
                throw new ApiException(ErrorCodes.ModelControlRequired,
                    "This device does not have Model control. Ask the owner of this PC to turn it on.");
            }

            if (_o.DeviceMayUse is { } mayUse && !mayUse(owner.DeviceId, model.Id))
            {
                throw new ApiException(ErrorCodes.ModelNotFound, "This device may not use that model.");
            }
        }

        var open = _jobs.Values.Count(j => j.AppId == owner.AppId && j.DeviceId == owner.DeviceId && !j.IsFinal);
        if (open >= GenerationLimits.MaxOpenJobsPerApp)
        {
            throw new ApiException(ErrorCodes.QueueFull, "This app has too many image and video jobs waiting. Try again later.",
                retryAfterMs: 10_000);
        }

        // Image jobs (edit and inpaint) read the start picture with its size; video jobs go through the director inputs.
        var init = video ? null : request.InitUpload is not null
            ? ReadInput(request.InitUpload, "init_upload", owner)
            : ReadInput(request.InitImage, "init_image", owner);
        var mask = video ? null : ReadInput(request.MaskImage, "mask_image", owner);
        if (mask is not null)
        {
            if (!mask.IsPng)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "mask_image must be a PNG picture.", "mask_image");
            }

            if (mask.Width != init!.Width || mask.Height != init.Height)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "mask_image must have the same size as init_image.", "mask_image");
            }
        }

        var inputs = video
            ? await ResolveInputsAsync(owner, request, model, video, ct).ConfigureAwait(false)
            : new JobInputs(init is null ? null : (init.Bytes, init.Extension), null, [], null, null, false);
        var settings = Resolve(request, model, family, video, init, _o.LoraFolders, _o.IsStoreBuild) with
        {
            Encode = await ResolveEncodeAsync(request.Encode, ct).ConfigureAwait(false),
            Draft = video && VideoQueuePlan.IsDraft(request.Priority),
            TrimStartSeconds = video && request.TrimStartSeconds is > 0 ? request.TrimStartSeconds : null,
        };
        async Task<GenerationPlan> PlanLocalAsync()
        {
            var needsNow = Needs(model, family, video, settings);
            return await _o.Runtime.PlanGenerationAsync(needsNow, check.GpuBuild, (long)settings.Width * settings.Height, ct,
                ignoreGenerationJobs: true, minVramBytes: MinVram(model),
                ignoreSlot: video && _o.Runtime.DirectorCanYield ? ModelSlots.Second(ModelKinds.Chat) : null).ConfigureAwait(false);
        }

        // auto: this PC when the job fits, else the cloud when it is ready (and has a workflow to send), unless the caller pinned a specific local model.
        if (autoCloud && string.IsNullOrEmpty(request.Model) && cloudBackend is null && comfyWorkflow is null && a1111Model is null && cloud!.State().Available &&
            (_o.ComfyUi?.ListWorkflows(kind).Count > 0 || cloud.ActiveId == Portal.AiHost.Core.Cloud.CloudBackendIds.Fake) &&
            !(await PlanLocalAsync().ConfigureAwait(false)).Fits)
        {
            fallbackFromModel ??= model.Id;
            fallbackReason ??= UnavailableReasons.InsufficientMemory;
            cloudBackend = cloud.ActiveId;
            comfyWorkflow = _o.ComfyUi?.ListWorkflows(kind).FirstOrDefault();
            model = comfyWorkflow is not null
                ? new GenerationModel(ComfyUiWorkflowHelper.ModelIdFor(comfyWorkflow.Id), comfyWorkflow.Name, kind, "comfyui", [])
                : new GenerationModel("cloud-test-clip", "Test clip", kind, "comfyui", []);
            family = "comfyui";
            if (owner.DeviceId != ClientPrincipal.LocalDevice && _o.DeviceMayUse is { } mayUseCloud && !mayUseCloud(owner.DeviceId, model.Id))
            {
                throw new ApiException(ErrorCodes.ModelNotFound, "This device may not use that model.");
            }
        }

        if (cloudBackend is not null)
        {
            cloud!.CheckLimits(settings.Width, settings.Height, settings.Frames);
        }

        if (dryRun)
        {
            var backendId = cloudBackend ?? Portal.AiHost.Core.Cloud.CloudBackendIds.Local;
            throw new DryRunEstimate(VideoQueuePlan.Estimate(model.Id, request.Priority, settings.Width, settings.Height, settings.Steps,
                settings.Frames, settings.Fps, settings.TrimStartSeconds, video ? backendId : null,
                cloudBackend is null ? null : cloud!.EstimateCostUsd));
        }

        double? cloudSeconds = null;
        double? cloudEstimate = null;
        if (cloudBackend is not null)
        {
            var seconds = VideoQueuePlan.Estimate(model.Id, request.Priority, settings.Width, settings.Height, settings.Steps,
                settings.Frames, settings.Fps, null).SecondsTotal;
            cloudSeconds = seconds;
            cloudEstimate = cloud!.EstimateCostUsd(seconds);
            cloud.CheckCaps(cloudEstimate, request.MaxCostUsd);
        }

        if (comfyWorkflow is null && a1111Model is null && cloudBackend is null)
        {
            // Refuse at once when the run cannot fit even with no other image or video job running.
            var needs = Needs(model, family, video, settings);
            // A video job may count the RAM of a processor-only director (chat.2) as free: the director yields while it runs.
            var plan = await _o.Runtime.PlanGenerationAsync(needs, check.GpuBuild, (long)settings.Width * settings.Height, ct,
                ignoreGenerationJobs: true, minVramBytes: MinVram(model),
                ignoreSlot: video && _o.Runtime.DirectorCanYield ? ModelSlots.Second(ModelKinds.Chat) : null).ConfigureAwait(false);
            if (!plan.Fits)
            {
                throw InsufficientMemory(plan, needs);
            }
        }

        var now = restoredCreatedAt ?? _o.Time.GetUtcNow();
        var job = new Job(restoredId ?? NewJobId(), kind, owner.AppId, owner.DeviceId, model, family, settings, now)
        {
            ComfyUiWorkflow = comfyWorkflow,
            A1111Model = a1111Model,
            ExplicitSampler = request.Sampler,
            CloudBackend = cloudBackend,
            CloudMaxCostUsd = request.MaxCostUsd,
            EstimateSeconds = cloudSeconds,
            EstimateUsd = cloudEstimate,
            FallbackFromModel = fallbackFromModel,
            FallbackReason = fallbackReason,
            ClientRef = request.ClientRef,
            ClientRefHash = refHash ?? (restoredId is null ? null : _o.JobStore?.Get(restoredId)?.ClientRefHash),
        };
        var work = _o.Output.CreateWorkFolder(job.Id);
        job.WorkDir = work;
        try
        {
            // The caller's pictures are only ever read: the engine gets copies in the job's own work folder.
            WriteInputs(job, inputs);
            if (mask is not null)
            {
                job.MaskPath = _o.Output.WriteMaskImage(work, mask.Bytes);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Guard(() => _o.Output.CleanWorkFolder(work));
            throw new ApiException(ErrorCodes.InternalError, "The input pictures could not be stored on this PC.");
        }

        request.Seed = settings.Seed; // Queued again after a restart, the job makes the same picture.
        if (!Track(job, request) && job.ClientRef is not null && restoredId is null)
        {
            // A repeat after a restart would not find this job and start a second one: it is not started at all.
            _trackedState.TryRemove(job.Id, out _);
            _o.JobStore!.Forget(job.Id);
            Guard(() => _o.Output.CleanWorkFolder(work));
            throw new ApiException(ErrorCodes.JobNotSaved, "The job could not be saved on this PC, so it was not started. Send it again with the same client_ref.");
        }

        _jobs[job.Id] = job;
        Prune();
        job.Task = Task.Run(() => RunAsync(job));
        Raise(job);
        return job.Snapshot(Routes.JobsFor(kind)!);
    }

    /// <summary>Which catalogue video models fit this PC (<c>GET /host/video/fit</c>). Read-only; uses the same fit check as the model list.</summary>
    public async Task<VideoFitReport> VideoFitAsync(CancellationToken ct)
    {
        var installed = (await _o.Models.ListAsync(ModelKinds.Video, ct).ConfigureAwait(false)).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var (gpu, vram) = _o.Runtime.BestGpuSummary();
        return VideoFit.Build(new VideoFit.Input(
            _o.Catalogue?.Invoke() ?? [],
            installed,
            _o.Engine.Check(),
            e => GenerationFamilies.Normalize(e.Family, e.Id + " " + e.DisplayName) is { } fam && _o.Engine.SupportsFamily(fam, ModelKinds.Video),
            e => _o.Runtime.FitOf(new FitModel(e.Kind, e.Files.Sum(f => f.Size), e, e.MinVramGb)),
            gpu,
            vram));
    }

    /// <summary>
    /// The installed models of a kind with their size and whether a job with the model's default settings fits this PC's
    /// memory now (the same plan a job runs, ignoring other image and video jobs). Read-only.
    /// </summary>
    public async Task<GenerationModelList> ListModelsAsync(string kind, CancellationToken ct)
    {
        var present = _o.Engine.Check();
        var video = kind == ModelKinds.Video;
        var list = new GenerationModelList();
        foreach (var m in await _o.Models.ListAsync(kind, ct).ConfigureAwait(false))
        {
            var family = GenerationFamilies.Normalize(m.Entry?.Family ?? m.Family, m.Id + " " + m.DisplayName);
            var runnable = family is not null && _o.Engine.SupportsFamily(family, kind);
            var fits = false;
            var fit = FitResult.Unknown(FitReasons.NotRunnable);
            if (runnable && present.Present)
            {
                try
                {
                    var s = Resolve(new GenerationJobRequest { Prompt = "-" }, m, family!, video);
                    var needs = Needs(m, family!, video, s);
                    var plan = await _o.Runtime.PlanGenerationAsync(needs, present.GpuBuild, (long)s.Width * s.Height, ct,
                        ignoreGenerationJobs: true, minVramBytes: MinVram(m),
                        ignoreSlot: video && _o.Runtime.DirectorCanYield ? ModelSlots.Second(ModelKinds.Chat) : null).ConfigureAwait(false);
                    fits = plan.Fits;
                    fit = GenerationFit(plan.Fits, m, kind);
                }
                catch (ApiException)
                {
                    fits = false;
                    fit = new FitResult(FitLevels.No, FitReasons.RamShort);
                }
            }

            list.Data.Add(new GenerationModelInfo
            {
                Id = m.Id,
                DisplayName = m.DisplayName,
                Category = m.Entry?.EffectiveCategory ?? ModelCategories.FromKind(kind),
                Kind = kind,
                Family = family ?? m.Family,
                SizeBytes = m.Components.Sum(c => c.Bytes),
                FitsThisPc = fits,
                FitsThisPcLevel = fit.Level,
                FitsThisPcReason = fit.Reason,
                Runnable = runnable,
                Default = list.Data.Count == 0,
                Features = video && runnable ? FeaturesOf(VideoCapsOf(m), MediaAvailable) : video ? [] : null,
                MaxReferenceImages = video ? VideoCapsOf(m).References : null,
            });
        }

        if (_o.ComfyUi is { } comfy)
        {
            foreach (var w in comfy.ListWorkflows(kind))
            {
                list.Data.Add(new GenerationModelInfo
                {
                    Id = ComfyUiWorkflowHelper.ModelIdFor(w.Id),
                    DisplayName = w.Name,
                    Category = ModelCategories.FromKind(kind),
                    Kind = kind,
                    Family = "comfyui",
                    SizeBytes = 0,
                    FitsThisPc = true,
                    FitsThisPcLevel = FitLevels.Yes,
                    Runnable = true,
                    Default = list.Data.Count == 0,
                    Features = video ? [] : null,
                });
            }
        }

        if (kind == ModelKinds.Image && _o.A1111 is { } a1111)
        {
            foreach (var m in await a1111.EnsureModelsAsync(ct).ConfigureAwait(false))
            {
                list.Data.Add(new GenerationModelInfo
                {
                    Id = m.EngineId,
                    DisplayName = m.ModelName,
                    Category = ModelCategories.FromKind(kind),
                    Kind = kind,
                    Family = "a1111",
                    SizeBytes = 0,
                    FitsThisPc = true,
                    FitsThisPcLevel = FitLevels.Yes,
                    Runnable = true,
                    Default = list.Data.Count == 0,
                    Features = null,
                });
            }
        }

        return list;
    }

    private async Task<(A1111Model? Model, bool FellBackToLocal)> ResolveA1111ModelAsync(string? modelId, string kind, CancellationToken ct)
    {
        if (!A1111Backend.IsA1111ModelId(modelId))
        {
            return (null, false);
        }

        if (kind != ModelKinds.Image)
        {
            throw new ApiException(ErrorCodes.ModelNotInstalled, "That model is not installed on this PC.", "model") { Details = KindDetails(kind) };
        }

        var a1111 = _o.A1111 ?? throw new ApiException(ErrorCodes.ModelNotInstalled,
            "Automatic1111 / Forge is not configured on this PC.", "model") { Details = KindDetails(kind) };
        try
        {
            return (await a1111.ResolveModelForJobAsync(modelId!, ct).ConfigureAwait(false), false);
        }
        catch (ApiException ex) when (ex.Code == ErrorCodes.BackendUnavailable && _o.FallbackToLocal?.Invoke() == true)
        {
            if (await CanFallbackToLocalImageAsync(ct).ConfigureAwait(false))
            {
                return (null, true);
            }

            throw;
        }
    }

    private async Task<bool> CanFallbackToLocalImageAsync(CancellationToken ct) =>
        await TryPickLocalImageFallbackAsync(ct).ConfigureAwait(false) is not null;

    private StoredComfyUiWorkflow? ResolveComfyUiWorkflow(string? modelId, string kind)
    {
        if (string.IsNullOrEmpty(modelId) || !modelId.StartsWith(ComfyUiWorkflowHelper.ModelPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        return _o.ComfyUi?.FindWorkflow(modelId, kind)
            ?? throw new ApiException(ErrorCodes.ModelNotInstalled, "That ComfyUI workflow is not configured on this PC.", "model") { Details = KindDetails(kind) };
    }

    /// <summary>
    /// The level for an image or video model. The job planner's refusal decides <c>no</c>; when it accepts, the size
    /// check only separates <c>yes</c> from <c>tight</c> (it never overrules the planner with a <c>no</c>).
    /// </summary>
    private FitResult GenerationFit(bool plannerFits, GenerationModel m, string kind)
    {
        var bySize = _o.Runtime.FitOf(new FitModel(kind, m.Components.Sum(c => c.Bytes), null, m.Entry?.MinVramGb));
        if (!plannerFits)
        {
            return new FitResult(FitLevels.No, bySize.Level == FitLevels.Unknown ? FitReasons.NoHardwareInfo : bySize.Reason ?? FitReasons.RamShort);
        }

        return bySize.Level == FitLevels.No ? new FitResult(FitLevels.Tight, bySize.Reason) : bySize;
    }

    /// <summary>The catalogue's min_vram_gb in bytes, or 0 when the entry gives none.</summary>
    private static long MinVram(GenerationModel model) =>
        model.Entry?.MinVramGb is { } gb && gb > 0 ? (long)(gb * (1L << 30)) : 0;

    private static Dictionary<string, JsonElement> KindDetails(string kind) =>
        new() { ["kind"] = JsonSerializer.SerializeToElement(kind, AiHostJsonContext.Default.String) };

    private static ApiException InsufficientMemory(GenerationPlan plan, GenerationNeeds needs) =>
        new(ErrorCodes.InsufficientMemory, plan.Reason.Length > 0 ? plan.Reason : "The model cannot run in the memory available now.")
        {
            Details = new()
            {
                ["needed_bytes"] = JsonSerializer.SerializeToElement(needs.WeightsBytes + needs.ComputeBytes, AiHostJsonContext.Default.Int64),
            },
        };

    [GeneratedRegex("^[a-z0-9_+.-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex SamplerPattern();

    private static void ValidateShape(GenerationJobRequest r, bool video)
    {
        static ApiException Bad(string param, string message) => new(ErrorCodes.InvalidRequest, message, param);
        if (r.InitUpload is not null)
        {
            if (r.InitImage is not null)
            {
                throw Bad("init_upload", "Send init_image or init_upload, not both.");
            }

            if (!UploadService.IsUploadId(r.InitUpload.Trim()))
            {
                throw Bad("init_upload", "init_upload is the id of one of this app's picture uploads (upl_...).");
            }

            if (video)
            {
                r.InitImage = r.InitUpload.Trim(); // Video start frames already take an upload id.
                r.InitUpload = null;
            }
        }

        if (string.IsNullOrWhiteSpace(r.Prompt))
        {
            throw Bad("prompt", "prompt is required.");
        }

        if (r.Prompt.Length > GenerationLimits.MaxPromptChars || (r.NegativePrompt?.Length ?? 0) > GenerationLimits.MaxPromptChars)
        {
            throw Bad("prompt", $"prompt and negative_prompt may have at most {GenerationLimits.MaxPromptChars} characters.");
        }

        foreach (var (name, side) in new[] { ("width", r.Width), ("height", r.Height) })
        {
            if (side is { } s && (s < GenerationLimits.MinSide || s > GenerationLimits.MaxSide || s % GenerationLimits.SideMultiple != 0))
            {
                throw Bad(name, $"{name} must be {GenerationLimits.MinSide}-{GenerationLimits.MaxSide} and a multiple of {GenerationLimits.SideMultiple}.");
            }
        }

        if (r.Steps is { } steps && (steps < 1 || steps > GenerationLimits.MaxSteps))
        {
            throw Bad("steps", $"steps must be 1-{GenerationLimits.MaxSteps}.");
        }

        if (r.CfgScale is { } cfg && (cfg < 0 || cfg > GenerationLimits.MaxCfgScale || double.IsNaN(cfg)))
        {
            throw Bad("cfg_scale", $"cfg_scale must be 0-{GenerationLimits.MaxCfgScale}.");
        }

        if (r.Sampler is { } sampler && !SamplerPattern().IsMatch(sampler))
        {
            throw Bad("sampler", "sampler is not a valid sampler name.");
        }

        if (!video && (r.Frames is > 1 || r.Fps is not null))
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "frames and fps are for video jobs.", r.Frames is > 1 ? "frames" : "fps");
        }

        if (r.Frames is { } frames && (frames < 1 || frames > GenerationLimits.MaxFrames))
        {
            throw Bad("frames", $"frames must be 1-{GenerationLimits.MaxFrames}.");
        }

        if (r.Fps is { } fps && (fps < 1 || fps > GenerationLimits.MaxFps))
        {
            throw Bad("fps", $"fps must be 1-{GenerationLimits.MaxFps}.");
        }

        if (r.MaskImage is not null && video)
        {
            throw Bad("mask_image", "mask_image (inpaint) is for image jobs only.");
        }

        if (r.MaskImage is not null && r.InitImage is null && r.InitUpload is null)
        {
            throw Bad("mask_image", "mask_image requires init_image or init_upload.");
        }

        if (r.InpaintMode is not null && r.InpaintMode != "original")
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "inpaint_mode: this host supports original only.", "inpaint_mode");
        }

        ValidateDirectorInputs(r, video);
        if (r.Strength is { } strength && (video || (r.InitImage is null && r.InitUpload is null) || strength < 0 || strength > 1 || double.IsNaN(strength)))
        {
            throw Bad("strength", "strength (0-1) is for image jobs with an init_image.");
        }

        if (r.SpeedPreset is { Length: > 0 } preset &&
            preset is not (GenerationSpeedPresets.Default or GenerationSpeedPresets.FastLightning))
        {
            throw Bad("speed_preset", $"speed_preset must be '{GenerationSpeedPresets.Default}' or '{GenerationSpeedPresets.FastLightning}'.");
        }

        if (r.Loras is { Count: > 0 } loras)
        {
            if (loras.Count > GenerationLimits.MaxLorasPerJob)
            {
                throw Bad("loras", $"At most {GenerationLimits.MaxLorasPerJob} LoRAs may be used in one job.");
            }

            foreach (var lora in loras)
            {
                if (lora is null || string.IsNullOrWhiteSpace(lora.Path) || !Path.IsPathFullyQualified(lora.Path))
                {
                    throw Bad("loras", "Each LoRA must specify a full local file path.");
                }

                var s = lora.Strength ?? GenerationLimits.DefaultLoraStrength;
                if (!LoraValidation.IsValidStrength(s))
                {
                    throw Bad("loras",
                        $"LoRA strength must be between {GenerationLimits.MinLoraStrength.ToString("0.0", CultureInfo.InvariantCulture)} and {GenerationLimits.MaxLoraStrength.ToString("0.0", CultureInfo.InvariantCulture)}.");
                }
            }
        }
    }

    /// <summary>Request values, then the catalogue's defaults, then the engine's per-family defaults.</summary>
    internal sealed record JobSettings(string Prompt, string? NegativePrompt, int Width, int Height, int Steps, long Seed,
        double CfgScale, string? Sampler, double? FlowShift, int Frames, int Fps, double? Strength, string Container = GenerationContainers.Avi,
        MediaEncodeSettings? Encode = null, string? BaseModelFamily = null, IReadOnlyList<GenerationLora>? Loras = null,
        bool Draft = false, double? TrimStartSeconds = null);

    /// <summary>Reads <c>backend</c> of a request: auto (default), local or cloud. Only video jobs take it.</summary>
    private static string ParseBackendChoice(string? backend, bool video)
    {
        if (string.IsNullOrWhiteSpace(backend))
        {
            return video ? VideoBackendChoices.Auto : VideoBackendChoices.Local;
        }

        if (!video)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "backend applies to video jobs only.", "backend");
        }

        var value = backend.Trim().ToLowerInvariant();
        return value is VideoBackendChoices.Auto or VideoBackendChoices.Local or VideoBackendChoices.Cloud
            ? value
            : throw new ApiException(ErrorCodes.InvalidRequest, "backend must be auto, local or cloud.", "backend");
    }

    /// <summary>
    /// Renders a video job on the cloud provider with the same patched ComfyUI workflow a local ComfyUI would get. The
    /// start picture is sent with the request and only ever read. The result is returned to the caller, which writes it
    /// to the job's own work folder under a unique name.
    /// </summary>
    private async Task<ComfyUiOutputFile> RunCloudAsync(Job job, StoredComfyUiWorkflow? workflow, CancellationToken ct)
    {
        var cloud = _o.Cloud ?? throw new ApiException(ErrorCodes.FeatureDisabled, "Cloud rendering is not part of this version.");
        var s = job.Settings;

        // The owner confirmed one provider, one price and one ceiling. The job may have waited in the queue since: if any
        // of the three is different now, nothing is sent and the job fails; submitting again asks for a new confirmation.
        var estimateNow = cloud.EstimateCostUsd(VideoQueuePlan.Estimate(job.Model.Id, null, s.Width, s.Height, s.Steps, s.Frames, s.Fps, null).SecondsTotal) ?? 0;
        if (job.ConfirmedUsd is not { } confirmedUsd || job.ConfirmedBackend != cloud.ActiveId ||
            Math.Abs(estimateNow - confirmedUsd) >= 0.00005 || cloud.EffectiveJobCapUsd(job.CloudMaxCostUsd) > (job.ConfirmedCapUsd ?? 0) + 0.00005)
        {
            job.Update(j => j.CloudReason = CloudFailureReasons.ConfirmationStale);
            throw new ApiException(ErrorCodes.BackendUnavailable,
                "The provider, the price or the cap changed after you confirmed, so nothing was sent and nothing was charged. Submit the job again to confirm the new price.")
            { Details = new() { ["reason"] = JsonSerializer.SerializeToElement(CloudFailureReasons.ConfirmationStale, AiHostJsonContext.Default.String) } };
        }

        cloud.CheckCaps(estimateNow, job.CloudMaxCostUsd);
        System.Text.Json.Nodes.JsonObject? patched = null;
        var images = new List<Portal.AiHost.Core.Cloud.CloudInputImage>();
        if (workflow is not null)
        {
            string? uploaded = null;
            if (!string.IsNullOrWhiteSpace(job.InitPath) && !string.IsNullOrWhiteSpace(workflow.Mapping.InputImageNodeId) &&
                File.Exists(job.InitPath))
            {
                uploaded = Path.GetFileName(job.InitPath);
                images.Add(new Portal.AiHost.Core.Cloud.CloudInputImage(uploaded, await File.ReadAllBytesAsync(job.InitPath, ct).ConfigureAwait(false)));
            }

            patched = ComfyUiWorkflowHelper.PatchWorkflow(workflow, s.Prompt, s.NegativePrompt, s.Seed, s.Width, s.Height, s.Steps, uploaded);
        }

        var seconds = VideoQueuePlan.Estimate(job.Model.Id, null, s.Width, s.Height, s.Steps, s.Frames, s.Fps, null).SecondsTotal;
        var input = new Portal.AiHost.Core.Cloud.CloudRunInput(
            new Portal.AiHost.Core.Cloud.CloudRenderRequest(patched, images, s.Prompt, s.Width, s.Height, s.Frames, s.Fps, s.Steps),
            cloud.EstimateCostUsd(seconds) ?? 0, job.ConfirmedCapUsd)
        {
            ExpectedBackend = job.ConfirmedBackend,
            ExpectedPricePerGpuSecondUsd = job.ConfirmedPricePerSecondUsd,
            OnAccepted = id => SaveSent(job, id),
        };
        if (!SaveSent(job, null))
        {
            // After a crash the Host would not know that this job was sent, and could send it again.
            job.Update(j => j.CloudReason = CloudFailureReasons.LedgerUnavailable);
            throw new ApiException(ErrorCodes.BackendUnavailable, "The job could not be saved on this PC, so it was not sent and nothing was charged.");
        }

        try
        {
            return await cloud.RunAsync(input, u => job.Update(j =>
            {
                j.CloudState = u.RawState;
                j.CostSoFarUsd = u.CostSoFarUsd;
                j.Fraction = Math.Max(j.Fraction, u.RawState.Equals("IN_QUEUE", StringComparison.OrdinalIgnoreCase) ? 0.05 : 0.5);
            }), ct).ConfigureAwait(false);
        }
        catch (Portal.AiHost.Core.Cloud.CloudProviderException ex)
        {
            job.Update(j => j.CloudReason = ex.Reason);
            throw new ApiException(ex.Reason == CloudFailureReasons.Cap ? ErrorCodes.CloudCapReached : ErrorCodes.BackendUnavailable, ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            job.Update(j => j.CloudReason = CloudFailureReasons.Cancelled);
            throw;
        }
    }

    /// <summary>Carries the estimate of a dry run out of the shared creation path; no job exists.</summary>
    private sealed class DryRunEstimate(GenerationEstimate estimate) : Exception("dry run")
    {
        public GenerationEstimate Estimate { get; } = estimate;
    }

    /// <summary>What a video job would do and roughly how long it takes, without queueing it (<c>POST .../jobs?dry_run=true</c>).</summary>
    public async Task<GenerationEstimate> EstimateAsync(string kind, (string AppId, string DeviceId) owner, GenerationJobRequest request,
        CancellationToken ct)
    {
        try
        {
            await CreateCoreAsync(kind, owner, request, ct, null, null, dryRun: true).ConfigureAwait(false);
        }
        catch (DryRunEstimate done)
        {
            return done.Estimate;
        }

        throw new InvalidOperationException("A dry run must not create a job.");
    }

    private static JobSettings Resolve(GenerationJobRequest r, GenerationModel model, string family, bool video, ImageInput? init = null,
        IReadOnlyList<string>? loraFolders = null, bool isStoreBuild = false)
    {
        var g = model.Entry?.Generation;
        var d = FamilyDefaults(family);
        var width = r.Width ?? (!video ? FitSide(init?.Width) : null) ?? g?.DefaultWidth ?? d.Width;
        var height = r.Height ?? (!video ? FitSide(init?.Height) : null) ?? g?.DefaultHeight ?? d.Height;
        if (g?.MaxSide is { } maxSide && (width > maxSide || height > maxSide))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, $"This model accepts at most {maxSide} pixels per side.", width > maxSide ? "width" : "height");
        }

        var frames = video ? r.Frames ?? g?.DefaultFrames ?? d.Frames : 1;
        if (video && g?.MaxFrames is { } maxFrames && frames > maxFrames)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, $"This model makes at most {maxFrames} frames.", "frames");
        }

        var baseModelFamily = LoraBaseFamilies.Normalize(model.Entry?.Family ?? model.Family, model.Id + " " + model.DisplayName)
            ?? LoraBaseFamilies.Normalize(family, model.Id + " " + model.DisplayName)
            ?? family;

        var resolvedLoras = new List<GenerationLora>();
        if (r.Loras is { Count: > 0 })
        {
            foreach (var reqLora in r.Loras)
            {
                var loraFamily = LoraBaseFamilies.Normalize(reqLora.BaseFamily, reqLora.Name ?? reqLora.Path);
                if (!LoraValidation.AreCompatible(baseModelFamily, loraFamily))
                {
                    throw new ApiException(
                        ErrorCodes.InvalidRequest,
                        LoraValidation.MismatchMessage(reqLora.Name ?? Path.GetFileNameWithoutExtension(reqLora.Path), loraFamily ?? reqLora.BaseFamily, baseModelFamily),
                        "loras");
                }

                resolvedLoras.Add(new GenerationLora(
                    reqLora.Path,
                    reqLora.Strength ?? GenerationLimits.DefaultLoraStrength,
                    loraFamily!,
                    reqLora.Name));
            }
        }

        var steps = r.Steps ?? g?.DefaultSteps ?? d.Steps;
        var cfgScale = r.CfgScale ?? g?.DefaultCfgScale ?? d.CfgScale;
        var sampler = r.Sampler ?? g?.Sampler ?? d.Sampler;

        if (string.Equals(r.SpeedPreset, GenerationSpeedPresets.FastLightning, StringComparison.Ordinal))
        {
            if (!LightningPresets.TryGet(baseModelFamily, out var preset, isStoreBuild) || preset is null)
            {
                throw new ApiException(
                    ErrorCodes.UnsupportedParameter,
                    $"No Fast (Lightning) preset is available for {LoraBaseFamilies.DisplayName(baseModelFamily)}.",
                    "speed_preset");
            }

            steps = preset.Steps;
            cfgScale = preset.CfgScale;
            sampler = r.Sampler ?? preset.Sampler;

            var alreadyHasLightning = resolvedLoras.Any(l =>
                l.Path.Contains("lightning", StringComparison.OrdinalIgnoreCase)
                || (l.Name?.Contains("lightning", StringComparison.OrdinalIgnoreCase) ?? false));
            if (!alreadyHasLightning && loraFolders is { Count: > 0 } &&
                LoraFolderScanner.FindLightningLora(loraFolders, preset) is { } found)
            {
                resolvedLoras.Add(new GenerationLora(found.FullPath, preset.DefaultStrength, preset.BaseFamily, found.DisplayName));
            }
        }

        var seed = r.Seed is { } s && s >= 0 ? s : RandomNumberGenerator.GetInt32(int.MaxValue);
        return new JobSettings(r.Prompt, r.NegativePrompt, width, height, steps, seed,
            cfgScale, sampler, g?.FlowShift ?? d.FlowShift,
            frames, r.Fps ?? g?.Fps ?? d.Fps, r.Strength, r.Container ?? GenerationContainers.Avi,
            BaseModelFamily: baseModelFamily,
            Loras: resolvedLoras);
    }

    /// <summary>Defaults per family (kept here so the host does not depend on one engine's adapter for them).</summary>
    private static (int Width, int Height, int Steps, double CfgScale, string Sampler, double? FlowShift, int Frames, int Fps) FamilyDefaults(string family) =>
        family switch
        {
            GenerationFamilies.Sdxl => (1024, 1024, 25, 7, "euler_a", null, 1, 16),
            GenerationFamilies.Sd3 => (1024, 1024, 28, 4.5, "euler", null, 1, 16),
            GenerationFamilies.Flux => (1024, 1024, 20, 1, "euler", null, 1, 16),
            GenerationFamilies.ZImage => (1024, 1024, 9, 1, "euler", null, 1, 16),
            GenerationFamilies.Wan => (832, 480, 20, 6, "euler", 3.0, 33, 16),
            GenerationFamilies.Wan22_5B => (1280, 704, 20, 5, "euler", 5.0, 49, 24),
            GenerationFamilies.Ltx => (768, 512, 20, 3, "euler", null, 49, 24),
            GenerationFamilies.Sd2 => (768, 768, 20, 7, "euler_a", null, 1, 16),
            _ => (512, 512, 20, 7, "euler_a", null, 1, 16),
        };

    private static GenerationNeeds Needs(GenerationModel model, string family, bool video, JobSettings s)
    {
        var g = model.Entry?.Generation;
        var compute = g?.ComputeBytes ?? (model.Entry?.Memory.ComputeOverheadBytes is > 0 ? model.Entry.Memory.ComputeOverheadBytes : null);
        var defaultPixels = (long)(g?.DefaultWidth ?? s.Width) * (g?.DefaultHeight ?? s.Height);
        return GenerationPlanner.Estimate(model.Components, family, video, s.Width, s.Height, s.Frames, compute, defaultPixels);
    }

    /// <summary>An edited picture keeps its own size: rounded down to the multiple of 16 the engine needs, within the side limits.</summary>
    private static int? FitSide(int? side) =>
        side is { } s ? Math.Clamp(s / GenerationLimits.SideMultiple * GenerationLimits.SideMultiple, GenerationLimits.MinSide, GenerationLimits.MaxSide) : null;

    /// <summary>
    /// A start picture or mask of a request: base64 PNG/JPEG, or the id of this app's own picture upload. Checked by
    /// header and limits; null when the request has none.
    /// </summary>
    private ImageInput? ReadInput(string? text, string param, (string AppId, string DeviceId) owner)
    {
        if (text is null)
        {
            return null;
        }

        var id = text.Trim();
        if (UploadService.IsUploadId(id))
        {
            var path = _o.Uploads?.ResolveImage(owner, id)
                ?? throw new ApiException(ErrorCodes.NotFound, $"No picture upload with the id given in {param}.", param);
            return ImageInput.FromFile(path, param);
        }

        return ImageInput.FromBase64(text, param);
    }

    private static string NewJobId() => "gen_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    // ---- run ---------------------------------------------------------------------------------------

    private async Task RunAsync(Job job)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(job.Cancel.Token, _lifetime.Token);
        var ct = cts.Token;
        string? partial = null;
        var yielded = false;
        Action? publish = null; // The final state: shown only after the job's own files are cleaned up.
        var cancelledRun = false;
        try
        {
            var queued = new Progress<QueueEvent>(e =>
            {
                if (e.Kind == QueueEventKind.Queued)
                {
                    job.Update(j => j.QueuePosition = e.Position);
                }
            });
            // A cloud job costs money: it waits here, with nothing sent to the provider, until the owner confirms the price.
            if (job.CloudBackend is not null)
            {
                await WaitForConfirmationAsync(job, ct).ConfigureAwait(false);
            }

            // A video job does not start while a game runs. A running job is never stopped (the engine has no safe
            // point inside one clip); only queued jobs wait, and the slot is given back if a game began during the wait.
            var holdsForGame = job.Kind == ModelKinds.Video;
            ISchedulerLease lease;
            while (true)
            {
                if (holdsForGame)
                {
                    await HoldForGameAsync(job, ct).ConfigureAwait(false);
                }

                lease = await _o.Scheduler.AcquireAsync(new SchedulingRequest
                {
                    AppId = job.AppId,
                    Kind = SchedulerKind,
                    Priority = job.Settings.Draft ? RequestPriority.Interactive : RequestPriority.Batch, // A draft preview goes ahead of final jobs.
                    Deadline = job.CreatedAt + _o.QueueDeadline,
                }, queued, ct).ConfigureAwait(false);
                if (!holdsForGame || !Pause.IsPaused)
                {
                    break;
                }

                await lease.DisposeAsync().ConfigureAwait(false);
            }

            await using var held = lease;

            if (job.CloudBackend is not null || job.ComfyUiWorkflow is not null)
            {
                var comfyWorkflow = job.ComfyUiWorkflow;
                job.Update(j =>
                {
                    j.State = GenerationJobStates.Running;
                    j.Stage = GenerationStages.Sampling;
                    j.StartedAt = _o.Time.GetUtcNow();
                    j.QueuePosition = null;
                });
                Raise(job);

                var progressComfy = new SyncProgress<GenerationProgress>(p => job.Update(j =>
                {
                    j.Stage = p.Stage;
                    j.Fraction = Math.Max(j.Fraction, p.Fraction);
                    j.Step = p.Steps > 0 ? p.Step : null;
                    j.Steps = p.Steps > 0 ? p.Steps : null;
                }));
                _o.Output.MarkState(job.WorkDir!, GenerationOutputFolder.StateRunning);
                var sComfy = job.Settings;
                var outputFile = job.CloudBackend is not null
                    ? await RunCloudAsync(job, comfyWorkflow, ct).ConfigureAwait(false)
                    : await (_o.ComfyUi ?? throw new ApiException(ErrorCodes.BackendUnavailable, "ComfyUI is not configured.")).RunWorkflowAsync(
                        comfyWorkflow!, job.Id, sComfy.Prompt, sComfy.NegativePrompt, sComfy.Seed,
                        sComfy.Width, sComfy.Height, sComfy.Steps, job.InitPath, ct, progressComfy).ConfigureAwait(false);
                partial = GenerationOutputFolder.PartialPath(job.WorkDir!, outputFile.Extension);
                await File.WriteAllBytesAsync(partial, outputFile.Bytes, ct).ConfigureAwait(false);
                _o.Output.MarkState(job.WorkDir!, GenerationOutputFolder.StateFinished);
                var finalComfy = _o.Output.Publish(partial, job.Kind, job.Id, job.CreatedAt);
                partial = null;
                publish = () => job.Update(j =>
                {
                    j.State = GenerationJobStates.Succeeded;
                    j.Stage = null;
                    j.Fraction = 1;
                    j.ResultPath = finalComfy;
                    j.FinishedAt = _o.Time.GetUtcNow();
                });
                return;
            }

            var activeModel = job.Model;
            var activeFamily = job.Family;

            if (job.A1111Model is { } a1111Model)
            {
                var a1111 = _o.A1111 ?? throw new ApiException(ErrorCodes.BackendUnavailable, "Automatic1111 / Forge is not configured.");
                job.Update(j =>
                {
                    j.State = GenerationJobStates.Running;
                    j.Stage = GenerationStages.Sampling;
                    j.StartedAt = _o.Time.GetUtcNow();
                    j.QueuePosition = null;
                });
                Raise(job);

                var progressA1111 = new SyncProgress<GenerationProgress>(p => job.Update(j =>
                {
                    j.Stage = p.Stage;
                    j.Fraction = Math.Max(j.Fraction, p.Fraction);
                    j.Step = p.Steps > 0 ? p.Step : null;
                    j.Steps = p.Steps > 0 ? p.Steps : null;
                }));
                _o.Output.MarkState(job.WorkDir!, GenerationOutputFolder.StateRunning);
                var sA1111 = job.Settings;
                try
                {
                    var outputFile = await a1111.RunGenerationAsync(
                        a1111Model, sA1111.Prompt, sA1111.NegativePrompt, sA1111.Seed,
                        sA1111.Width, sA1111.Height, sA1111.Steps, sA1111.CfgScale,
                        job.ExplicitSampler, sA1111.Strength, job.InitPath, job.MaskPath,
                        progressA1111, ct).ConfigureAwait(false);
                    partial = GenerationOutputFolder.PartialPath(job.WorkDir!, outputFile.Extension);
                    await File.WriteAllBytesAsync(partial, outputFile.Bytes, ct).ConfigureAwait(false);
                    _o.Output.MarkState(job.WorkDir!, GenerationOutputFolder.StateFinished);
                    var finalA1111 = _o.Output.Publish(partial, job.Kind, job.Id, job.CreatedAt);
                    partial = null;
                    publish = () => job.Update(j =>
                    {
                        j.State = GenerationJobStates.Succeeded;
                        j.Stage = null;
                        j.Fraction = 1;
                        j.ResultPath = finalA1111;
                        j.FinishedAt = _o.Time.GetUtcNow();
                    });
                    return;
                }
                catch (ApiException ex) when (ex.Code == ErrorCodes.BackendUnavailable && _o.FallbackToLocal?.Invoke() == true)
                {
                    if (await TryPickLocalImageFallbackAsync(ct).ConfigureAwait(false) is not { } localFallback)
                    {
                        throw;
                    }

                    activeModel = localFallback.Model;
                    activeFamily = localFallback.Family;
                    var requestedModelId = job.Model.Id;
                    job.Update(j =>
                    {
                        j.Model = localFallback.Model;
                        j.Family = localFallback.Family;
                        j.A1111Model = null;
                        j.FallbackFromModel ??= requestedModelId;
                        j.FallbackReason = ErrorCodes.BackendUnavailable;
                    });
                    Raise(job);
                }
            }

            var check = _o.Engine.Check();
            if (!check.Present)
            {
                throw new ApiException(ErrorCodes.EngineMissing, check.Reason ?? "The image and video engine is not installed on this PC.");
            }

            // The model may have been removed while the job waited.
            var stillThere = await _o.Models.ListAsync(job.Kind, ct).ConfigureAwait(false);
            if (!stillThere.Any(m => m.Id == activeModel.Id))
            {
                throw new ApiException(ErrorCodes.ModelNotInstalled, "That model is not installed on this PC any more.");
            }

            await using var inUse = await _o.Models.UseAsync(activeModel.Id, ct).ConfigureAwait(false);
            var video = job.Kind == ModelKinds.Video;
            var needs = Needs(activeModel, activeFamily, video, job.Settings);
            var pixels = (long)job.Settings.Width * job.Settings.Height;
            var minVram = MinVram(activeModel);
            var plan = await _o.Runtime.PlanGenerationAsync(needs, check.GpuBuild, pixels, ct, minVramBytes: minVram).ConfigureAwait(false);
            if (!plan.Fits && video && _o.Runtime.DirectorCanYield)
            {
                // Plan section 6.4: when the clip does not fit next to a processor-only director, the director yields
                // (engine stop of chat.2 only) and is loaded again after the clip.
                var second = ModelSlots.Second(ModelKinds.Chat);
                var without = await _o.Runtime.PlanGenerationAsync(needs, check.GpuBuild, pixels, ct, minVramBytes: minVram, ignoreSlot: second)
                    .ConfigureAwait(false);
                if (without.Fits && await _o.Runtime.YieldDirectorAsync(ct).ConfigureAwait(false))
                {
                    yielded = true;
                    plan = await _o.Runtime.PlanGenerationAsync(needs, check.GpuBuild, pixels, ct, minVramBytes: minVram).ConfigureAwait(false);
                    plan = plan.Fits ? plan : without;
                }
            }

            if (!plan.Fits || plan.Placement is null)
            {
                throw InsufficientMemory(plan, needs);
            }

            using var reservation = _o.Runtime.ReserveGeneration(job.Id, plan, activeModel.Id);
            partial = GenerationOutputFolder.PartialPath(job.WorkDir!, video ? ".avi" : ".png");
            job.Update(j =>
            {
                j.State = GenerationJobStates.Running;
                j.Stage = GenerationStages.Loading;
                j.StartedAt = _o.Time.GetUtcNow();
                j.QueuePosition = null;
                j.Plan = plan;
            });
            Raise(job);

            var s = job.Settings;
            var launchBaseFamily = ReferenceEquals(activeModel, job.Model)
                ? s.BaseModelFamily
                : LoraBaseFamilies.Normalize(activeModel.Entry?.Family ?? activeFamily, activeModel.Id + " " + activeModel.DisplayName) ?? activeFamily;
            var launch = new GenerationLaunch
            {
                Kind = job.Kind,
                Family = activeFamily,
                BaseModelFamily = launchBaseFamily,
                Components = activeModel.Components,
                Loras = s.Loras ?? [],
                Prompt = s.Prompt,
                NegativePrompt = s.NegativePrompt,
                Width = s.Width,
                Height = s.Height,
                Steps = s.Steps,
                Seed = s.Seed,
                CfgScale = s.CfgScale,
                Sampler = s.Sampler,
                FlowShift = s.FlowShift,
                Frames = s.Frames,
                Fps = s.Fps,
                InitImagePath = job.InitPath,
                MaskImagePath = job.MaskPath,
                EndImagePath = job.EndPath,
                ReferenceImagePaths = job.ReferencePaths,
                Strength = s.Strength,
                OutputPath = partial,
                PreviewPath = GenerationOutputFolder.PreviewPath(job.WorkDir!),
                Placement = plan.Placement,
                Threads = _o.Runtime.EngineThreads,
                MemoryLimitBytes = _o.Runtime.EngineMemoryCap,
            };
            DateTimeOffset? samplingFrom = null;
            var progress = new SyncProgress<GenerationProgress>(p =>
            {
                if (p.Stage == GenerationStages.Sampling && samplingFrom is null)
                {
                    samplingFrom = _o.Time.GetUtcNow();
                }

                job.Update(j =>
                {
                    j.Stage = p.Stage;
                    j.Fraction = Math.Max(j.Fraction, p.Fraction);
                    j.Step = p.Steps > 0 ? p.Step : null;
                    j.Steps = p.Steps > 0 ? p.Steps : null;
                });
            });
            _o.Output.MarkState(job.WorkDir!, GenerationOutputFolder.StateRunning);
            var renderStarted = _o.Time.GetUtcNow();
            await _o.Engine.RunAsync(launch, progress, ct).ConfigureAwait(false);
            var renderEnded = _o.Time.GetUtcNow();
            // Dashboard numbers: counts and times only. Sampling time runs from the first sampling progress to the end of the run.
            _o.Dashboard?.RecordGenerationJob(job.Kind, activeModel.Id, s.Steps,
                samplingFrom is { } from ? (long)(renderEnded - from).TotalMilliseconds : null,
                (long)(renderEnded - renderStarted).TotalMilliseconds, video ? 0 : 1, video ? (s.Fps > 0 ? s.Frames / (double)s.Fps : 0) : 0);

            // From here the output is complete: a crash before the move leaves it to the start sweep to publish.
            _o.Output.MarkState(job.WorkDir!, GenerationOutputFolder.StateFinished);
            partial = job.ExtendClipPath is not null && job.JoinPrevious
                ? await JoinExtendedAsync(job, partial, ct).ConfigureAwait(false)
                : await ConvertIfAskedAsync(job, partial, ct).ConfigureAwait(false);
            var final = _o.Output.Publish(partial, job.Kind, job.Id, job.CreatedAt);
            partial = null;
            publish = () => job.Update(j =>
            {
                j.State = GenerationJobStates.Succeeded;
                j.Stage = null;
                j.Fraction = 1;
                j.ResultPath = final;
                j.FinishedAt = _o.Time.GetUtcNow();
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            var byHost = !job.Cancel.IsCancellationRequested;
            cancelledRun = true;
            publish = () => job.Update(j =>
            {
                j.State = GenerationJobStates.Cancelled;
                j.FinishedAt = _o.Time.GetUtcNow();
                j.Error = byHost ? Error(ErrorCodes.HostStopping, "Portal AI Host is quitting.") : null;
            });
        }
        catch (ApiException e)
        {
            _o.Dashboard?.RecordError(job.Kind, job.Model.Id, e.Code);
            publish = () => Fail(job, e.Code, e.Message);
        }
        catch (EngineException e)
        {
            _o.Dashboard?.RecordError(job.Kind, job.Model.Id, e.ErrorCode);
            publish = () => Fail(job, e.ErrorCode, e.Message);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("Generation job failed: " + e.GetType().Name);
            _o.Dashboard?.RecordError(job.Kind, job.Model.Id, ErrorCodes.InternalError);
            publish = () => Fail(job, ErrorCodes.InternalError, "The job failed on this PC.");
        }
        finally
        {
            if (partial is not null)
            {
                // Cancel or failure: only this job's own partial output goes. The marker first, so a crash in between
                // leaves the sweep a clear answer (cancelled: delete; failed: keep in recovered).
                var cancelled = cancelledRun || job.SnapshotState() == GenerationJobStates.Cancelled;
                Guard(() => _o.Output.MarkState(job.WorkDir!,
                    cancelled ? GenerationOutputFolder.StateCancelled : GenerationOutputFolder.StateFailed));
                Guard(() => _o.Output.DeletePartial(partial));
            }

            if (job.WorkDir is { } work)
            {
                Guard(() => _o.Output.CleanWorkFolder(work));
            }

            publish?.Invoke();
            if (yielded)
            {
                await ResumeDirectorQuietlyAsync().ConfigureAwait(false);
            }

            Raise(job);
        }
    }

    /// <summary>Waits while a game runs; the job stays queued and says why in <c>paused_reason</c>.</summary>
    private async Task HoldForGameAsync(Job job, CancellationToken ct)
    {
        while (Pause.IsPaused)
        {
            job.Update(j => j.WaitReason = GenerationPausedReasons.PausedForGame);
            Raise(job);
            try
            {
                await Pause.WaitUntilClearAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                job.Update(j => j.WaitReason = null);
            }
        }
    }

    private async Task ResumeDirectorQuietlyAsync()
    {
        try
        {
            await _o.Runtime.ResumeDirectorAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The next chat.2 request loads it again.
            _o.Log?.Invoke("Director did not resume after a clip: " + e.GetType().Name);
        }
    }

    private void Fail(Job job, string code, string message) => job.Update(j =>
    {
        j.State = GenerationJobStates.Failed;
        j.FinishedAt = _o.Time.GetUtcNow();
        j.Error = Error(code, message);
    });

    private static ApiErrorBody Error(string code, string message) =>
        new() { Code = code, Message = message, Type = ErrorCatalog.Get(code).Type };

    private void Guard(Action a)
    {
        try
        {
            a();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _o.Log?.Invoke("Generation clean-up skipped: " + e.GetType().Name);
        }
    }

    private void Raise(Job job)
    {
        Track(job);
        try
        {
            JobChanged?.Invoke(job.Snapshot(Routes.JobsFor(job.Kind)!));
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    // ---- read and cancel ---------------------------------------------------------------------------

    private Job Find(string kind, (string AppId, string DeviceId) owner, string id) =>
        _jobs.TryGetValue(id, out var job) && job.Kind == kind && job.AppId == owner.AppId && job.DeviceId == owner.DeviceId
            ? job
            : throw new ApiException(ErrorCodes.NotFound, "No such job.");

    public GenerationJob Get(string kind, (string AppId, string DeviceId) owner, string id) =>
        !_jobs.ContainsKey(id) && Restored(StoreKindOf(kind), owner, id) is { } restored
            ? SnapshotOf(restored)
            : Find(kind, owner, id).Snapshot(Routes.JobsFor(kind)!);

    public GenerationJobList List(string kind, (string AppId, string DeviceId) owner) => new()
    {
        Data = [.. _jobs.Values.Where(j => j.Kind == kind && j.AppId == owner.AppId && j.DeviceId == owner.DeviceId)
            .Select(j => j.Snapshot(Routes.JobsFor(kind)!)).Concat(RestoredOf(StoreKindOf(kind), owner).Select(SnapshotOf))
            .OrderByDescending(j => j.CreatedAt)],
    };

    /// <summary>Cancels a queued or running job and waits (bounded) for it to end. A finished job is returned as it is.</summary>
    public async Task<GenerationJob> CancelAsync(string kind, (string AppId, string DeviceId) owner, string id)
    {
        if (!_jobs.ContainsKey(id) && Restored(StoreKindOf(kind), owner, id) is { } restored)
        {
            return CancelRestored(restored);
        }

        var job = Find(kind, owner, id);
        if (!job.IsFinal)
        {
            await job.Cancel.CancelAsync().ConfigureAwait(false);
            if (job.Task is { } t)
            {
                await Task.WhenAny(t, Task.Delay(_o.CancelWait)).ConfigureAwait(false);
            }
        }

        return job.Snapshot(Routes.JobsFor(kind)!);
    }

    private async Task WriteResultAsync(ApiContext c, string kind)
    {
        var id = c.RouteValues["id"];
        if (!_jobs.ContainsKey(id) && Restored(StoreKindOf(kind), Owner(c), id) is not null)
        {
            var restored = RestoredResult(StoreKindOf(kind), Owner(c), id)
                ?? throw new ApiException(ErrorCodes.NotFound, "The job has no result (yet).");
            await WriteFileAsync(c, restored, ContentTypeOf(restored)).ConfigureAwait(false);
            return;
        }

        var job = Find(kind, Owner(c), id);
        if (job.ResultPath is not { } path || job.SnapshotState() != GenerationJobStates.Succeeded)
        {
            throw new ApiException(ErrorCodes.NotFound, "The job has no result (yet).");
        }

        await WriteFileAsync(c, path, ContentTypeOf(path)).ConfigureAwait(false);
    }

    private async Task WritePreviewAsync(ApiContext c, string kind)
    {
        var job = Find(kind, Owner(c), c.RouteValues["id"]);
        var path = job.WorkDir is { } w && !job.IsFinal ? GenerationOutputFolder.PreviewPath(w) : null;
        byte[]? bytes = null;
        if (path is not null)
        {
            try
            {
                // The engine may be rewriting it: read a copy, sharing everything.
                await using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                bytes = new byte[s.Length];
                await s.ReadExactlyAsync(bytes, c.Aborted).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                bytes = null;
            }
        }

        if (bytes is not { Length: > 0 })
        {
            throw new ApiException(ErrorCodes.NotFound, "No preview yet.");
        }

        await c.StartRawAsync(200, "image/png", c.ResponseHeaders).ConfigureAwait(false);
        await c.WriteRawAsync(bytes).ConfigureAwait(false);
        await c.CompleteAsync().ConfigureAwait(false);
    }

    private static string ContentTypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".avi" => "video/x-msvideo",
        ".mp4" => "video/mp4",
        ".jpg" => "image/jpeg",
        _ => "image/png",
    };

    private static async Task WriteFileAsync(ApiContext c, string path, string contentType)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ApiException(ErrorCodes.NotFound, "The result file is no longer on this PC.");
        }

        await using (stream.ConfigureAwait(false))
        {
            c.ResponseHeaders["Content-Length"] = stream.Length.ToString(CultureInfo.InvariantCulture);
            c.ResponseHeaders["Content-Disposition"] = "attachment; filename=\"" + Path.GetFileName(path) + "\"";
            await c.StartRawAsync(200, contentType, c.ResponseHeaders).ConfigureAwait(false);
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, c.Aborted).ConfigureAwait(false)) > 0)
            {
                await c.WriteRawAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
            }

            await c.CompleteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Forgets the oldest finished jobs beyond the limit (their files stay where they are).</summary>
    private void Prune()
    {
        var finished = _jobs.Values.Where(j => j.IsFinal).OrderBy(j => j.CreatedAt).ToList();
        for (var i = 0; i < finished.Count - GenerationLimits.MaxRememberedJobs; i++)
        {
            _jobs.TryRemove(finished[i].Id, out _);
        }
    }

    private async Task<(GenerationModel Model, string Family)?> TryPickLocalImageFallbackAsync(CancellationToken ct)
    {
        var check = _o.Engine.Check();
        if (!check.Present)
        {
            return null;
        }

        foreach (var m in await _o.Models.ListAsync(ModelKinds.Image, ct).ConfigureAwait(false))
        {
            if (GenerationFamilies.Normalize(m.Entry?.Family ?? m.Family, m.Id + " " + m.DisplayName) is { } family &&
                _o.Engine.SupportsFamily(family, ModelKinds.Image))
            {
                return (m, family);
            }
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Pause.Changed -= OnMediaPauseChanged;
        if (_o.Cloud is { } cloud)
        {
            cloud.UnresolvedJobsChecked -= OnCloudJobsChecked;
        }

        if (_o.A1111 is not null)
        {
            _o.A1111.Changed -= OnA1111Changed;
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        var running = _jobs.Values.Select(j => j.Task).Where(t => t is not null).Select(t => t!).Concat(RunningJoinTasks()).Concat(RunningUpscaleTasks()).Concat(RunningVideoUpscaleTasks()).Append(LookUpCompletion).ToArray();
        await Task.WhenAny(Task.WhenAll(running), Task.Delay(_o.CancelWait)).ConfigureAwait(false);
        _lifetime.Dispose();
    }

    /// <summary>Reports on the calling thread (no synchronisation context hop), so progress is never stale or reordered.</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class Job(string id, string kind, string appId, string deviceId, GenerationModel model, string family,
        JobSettings settings, DateTimeOffset createdAt)
    {
        private readonly Lock _lock = new();

        public string Id { get; } = id;
        public string Kind { get; } = kind;
        public string AppId { get; } = appId;
        public string DeviceId { get; } = deviceId;
        public GenerationModel Model { get; set; } = model;
        public string Family { get; set; } = family;
        public JobSettings Settings { get; } = settings;
        public DateTimeOffset CreatedAt { get; } = createdAt;
        public CancellationTokenSource Cancel { get; } = new();
        public Task? Task { get; set; }
        public string? WorkDir { get; set; }
        public string? InitPath { get; set; }
        public string? MaskPath { get; set; }

        public string? EndPath { get; set; }
        public List<string> ReferencePaths { get; } = [];
        public StoredComfyUiWorkflow? ComfyUiWorkflow { get; init; }
        public A1111Model? A1111Model { get; set; }
        public string? FallbackFromModel { get; set; }
        public string? FallbackReason { get; set; }
        public string? ExplicitSampler { get; init; }

        /// <summary>The cloud backend id when the job renders in the cloud, else null.</summary>
        public string? CloudBackend { get; init; }
        public double? CloudMaxCostUsd { get; init; }

        /// <summary>Cloud jobs: the rough run time the price is based on, and the price shown to the owner (US dollars).</summary>
        public double? EstimateSeconds { get; init; }
        public double? EstimateUsd { get; set; }
        public DateTimeOffset? ConfirmExpiresAt { get; set; }

        /// <summary>What the owner confirmed: the price, the provider and the most the job may cost. Checked again when the job is sent.</summary>
        public double? ConfirmedUsd { get; set; }
        public string? ConfirmedBackend { get; set; }
        public double? ConfirmedCapUsd { get; set; }
        public double? ConfirmedPricePerSecondUsd { get; set; }

        /// <summary>Set under <see cref="ConfirmLock"/> when the wait ended without a confirmation; a later confirm is refused.</summary>
        public bool ConfirmClosed { get; set; }

        /// <summary>Completed by the owner's confirmation; a cloud job sends nothing before it.</summary>
        public TaskCompletionSource<bool> Confirmation { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public object ConfirmLock { get; } = new();
        public string StateNow { get { lock (_lock) { return State; } } }
        public string? CloudState { get; set; }
        public double? CostSoFarUsd { get; set; }
        public string? CloudReason { get; set; }

        /// <summary>Set once the job is about to be sent to the provider, see <see cref="StoredJob.Cloud"/>.</summary>
        public System.Text.Json.Nodes.JsonObject? CloudSent { get; set; }

        public string? ClientRef { get; init; }
        public string? ClientRefHash { get; init; }

        /// <summary>extend_from: the id given, and the file of that clip (read only; the new part is joined after it).</summary>
        public string? ExtendFromId { get; set; }
        public string? ExtendClipPath { get; set; }
        public bool JoinPrevious { get; set; }

        /// <summary>Guarded by the lock: true once the result is the old clip plus the new part.</summary>
        public bool Joined { get; set; }

        // Guarded by _lock.
        public string State { get; set; } = GenerationJobStates.Queued;
        public string? Stage { get; set; }
        public double Fraction { get; set; }
        public int? Step { get; set; }
        public int? Steps { get; set; }
        public int? QueuePosition { get; set; }

        /// <summary>While queued: why the job is held (a <see cref="GenerationPausedReasons"/> word), else null.</summary>
        public string? WaitReason { get; set; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? FinishedAt { get; set; }
        public GenerationPlan? Plan { get; set; }
        public string? ResultPath { get; set; }
        public ApiErrorBody? Error { get; set; }

        public bool IsFinal => GenerationJobStates.IsFinal(SnapshotState());

        public string SnapshotState()
        {
            lock (_lock)
            {
                return State;
            }
        }

        public void Update(Action<Job> change)
        {
            lock (_lock)
            {
                if (!GenerationJobStates.IsFinal(State))
                {
                    change(this);
                }
            }
        }

        public GenerationJob Snapshot(string root)
        {
            lock (_lock)
            {
                var preview = State == GenerationJobStates.Running && WorkDir is { } w && File.Exists(GenerationOutputFolder.PreviewPath(w));
                long bytes = 0;
                if (ResultPath is { } r)
                {
                    try
                    {
                        bytes = new FileInfo(r).Length;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                return new GenerationJob
                {
                    Id = Id,
                    Kind = Kind,
                    Model = Model.Id,
                    ExtendFrom = ExtendFromId,
                    State = State,
                    Stage = State == GenerationJobStates.Running ? Stage : null,
                    Progress = Math.Round(Fraction, 4),
                    Step = State == GenerationJobStates.Running ? Step : null,
                    Steps = State == GenerationJobStates.Running ? Steps : null,
                    QueuePosition = State == GenerationJobStates.Queued ? QueuePosition ?? 1 : null,
                    PausedReason = State == GenerationJobStates.Queued ? WaitReason : null,
                    CreatedAt = CreatedAt,
                    StartedAt = StartedAt,
                    FinishedAt = FinishedAt,
                    PreviewUrl = preview ? $"{root}/{Id}/preview" : null,
                    Plan = Plan is { Placement: { } p } plan ? new GenerationPlanInfo
                    {
                        Backend = p.Backend, GpuBytes = plan.GpuBytes, CpuBytes = plan.CpuBytes, OnCpu = [.. plan.OnCpu],
                    } : null,
                    Result = State == GenerationJobStates.Succeeded && ResultPath is { } path ? new GenerationResultInfo
                    {
                        Url = $"{root}/{Id}/result",
                        ContentType = ContentTypeOf(path),
                        FileName = Path.GetFileName(path),
                        Bytes = bytes,
                        Width = Settings.Width,
                        Height = Settings.Height,
                        Frames = Kind == ModelKinds.Video ? Settings.Frames : null,
                        Seed = Settings.Seed,
                        Joined = ExtendClipPath is not null && JoinPrevious ? Joined : null,
                    } : null,
                    Error = Error,
                    Backend = Kind == ModelKinds.Video ? CloudBackend ?? Portal.AiHost.Core.Cloud.CloudBackendIds.Local : null,
                    CloudState = CloudBackend is null ? null : CloudState,
                    CostSoFarUsd = CloudBackend is null ? null : CostSoFarUsd ?? 0,
                    CostIsEstimate = CloudBackend is null ? null : true,
                    EstimateUsd = CloudBackend is null ? null : EstimateUsd,
                    ConfirmExpiresAt = CloudBackend is null ? null : ConfirmExpiresAt,
                    Reason = CloudBackend is null ? null : CloudReason,
                    FallbackFromModel = FallbackFromModel,
                    FallbackReason = FallbackReason,
                    ClientRef = ClientRef,
                };
            }
        }
    }
}
