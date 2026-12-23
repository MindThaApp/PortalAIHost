using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Generation;

// Video upscales: POST/GET/DELETE /host/video/upscales, resume, estimate and result. Every job has a folder under
// UpscaleJobsFolder with a small record (job.json) and the pipeline's own run folder (segments and state file). The
// records are how a job survives a restart: a job that was queued or running when the Host stopped is resumed at the
// next start from its last finished segment.

public sealed partial class GenerationService
{
    private readonly ConcurrentDictionary<string, VideoUpscaleJob> _videoUpscales = new(StringComparer.Ordinal);
    private const string UpscaleRecordName = "job.json";
    private const string UpscaleRunFolder = "run";
    private const double MaxVideoSourceSeconds = 30 * 60;
    private const double MaxVideoFps = 120;
    private const int MaxVideoOutputHeight = 4320;
    private const int MinVideoTargetHeight = 720;
    private const string VideoStageProbing = "probing";

    private string? VideoUpscaleBlocker(string tier) =>
        _o.VideoUpscaler is null || _o.UpscaleJobsFolder is null ? "no_engine" : _o.VideoUpscaler.Blocker(tier);

    private sealed record VideoUpscaleParams(string Tier, int Scale, int? TargetHeight, bool Steady, double Start, double? End, string Audio, bool Gpu, string Device);

    private static VideoUpscaleParams CheckVideoUpscale(VideoUpscaleRequest r)
    {
        var tier = (r.Tier ?? "balanced").Trim().ToLowerInvariant();
        if (tier is not ("fast" or "balanced"))
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "tier is fast or balanced for video.", "tier");
        }

        var scale = r.Scale ?? 2;
        if (scale is < 2 or > 4)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "scale is 2, 3 or 4.", "scale");
        }

        if (r.TargetHeight is { } th && (th < MinVideoTargetHeight || th > MaxVideoOutputHeight))
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "target_height is 720 to 4320.", "target_height");
        }

        var audio = (r.Audio ?? "copy").Trim().ToLowerInvariant();
        if (audio is not ("copy" or "aac" or "none"))
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "audio is copy, aac or none.", "audio");
        }

        var device = (r.Device ?? "auto").Trim().ToLowerInvariant();
        if (device is not ("auto" or "gpu" or "cpu"))
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "device is auto, gpu or cpu.", "device");
        }

        var start = r.Range?.StartSeconds ?? 0;
        var end = r.Range?.EndSeconds;
        if (start < 0 || double.IsNaN(start) || (end is { } e && (double.IsNaN(e) || e <= start)))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "range needs start_seconds of 0 or more and end_seconds after it.", "range");
        }

        var gpu = device != "cpu";
        return new VideoUpscaleParams(tier, scale, r.TargetHeight, r.Steady ?? true, start, end, audio, gpu, gpu ? "dml" : "cpu");
    }

    /// <summary>The input clip of a video upscale: the caller's own video upload or finished video job. Never a path.</summary>
    internal string ResolveVideoUpscaleInput((string AppId, string DeviceId) owner, VideoUpscaleSource? source)
    {
        var given = new[] { source?.Job, source?.Upload }.Count(s => !string.IsNullOrWhiteSpace(s));
        if (given != 1)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "source needs exactly one of job or upload (an id, never a path).", "source");
        }

        if (!string.IsNullOrWhiteSpace(source!.Upload))
        {
            var id = source.Upload.Trim();
            if (!UploadService.IsUploadId(id))
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "source.upload is an upload id.", "source.upload");
            }

            return _o.Uploads?.ResolveVideo(owner, id)
                ?? throw new ApiException(ErrorCodes.NotFound, "No video upload with that id.", "source.upload");
        }

        var jobId = source.Job!.Trim();
        if (!IsJobId(jobId))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "source.job is the id of a finished video job.", "source.job");
        }

        var path = _jobs.TryGetValue(jobId, out var j) && j.Kind == ModelKinds.Video && j.AppId == owner.AppId && j.DeviceId == owner.DeviceId
            ? JobResults.ResultIfSucceeded(j)
            : RestoredResult(GenerationJobStore.KindVideo, owner, jobId);
        return path is not null && File.Exists(path)
            ? path
            : throw new ApiException(ErrorCodes.NotFound, "No finished video job with that id.", "source.job");
    }

    private async Task<(VideoUpscaleParams P, string Input, VideoClipInfo Info)> PrepareVideoUpscaleAsync(
        (string AppId, string DeviceId) owner, VideoUpscaleRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var p = CheckVideoUpscale(request);
        var input = ResolveVideoUpscaleInput(owner, request.Source);
        if (VideoUpscaleBlocker(p.Tier) is { } blocker)
        {
            throw blocker switch
            {
                "no_model" => new ApiException(ErrorCodes.ModelNotInstalled, "No upscale model is installed for this tier."),
                "no_ffmpeg" => new ApiException(ErrorCodes.EngineMissing, "ffmpeg is not installed on this PC."),
                "tier_unavailable" => new ApiException(ErrorCodes.TierUnavailable, "This tier cannot run on this PC."),
                _ => new ApiException(ErrorCodes.EngineMissing, "The upscale helper is not installed on this PC."),
            };
        }

        var info = await _o.VideoUpscaler!.ProbeAsync(input, ct).ConfigureAwait(false)
            ?? throw new ApiException(ErrorCodes.InvalidRequest, "The video could not be read.", "source");
        if (info.Fps > MaxVideoFps)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "The video has more than 120 frames per second.", "source");
        }

        var start = Math.Min(p.Start, info.DurationSeconds);
        var end = Math.Min(p.End ?? info.DurationSeconds, info.DurationSeconds);
        if (end - start <= 0)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The range holds no pictures.", "range");
        }

        if (end - start > MaxVideoSourceSeconds)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "The video is longer than 30 minutes.", "range");
        }

        if ((p.TargetHeight ?? info.Height * p.Scale) > MaxVideoOutputHeight)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "The result would be taller than 4320 lines.", p.TargetHeight is null ? "scale" : "target_height");
        }

        return (p, input, info);
    }

    /// <summary>Estimate without queueing: frames, seconds in all and the warning level.</summary>
    public async Task<UpscaleEstimate> EstimateVideoUpscaleAsync((string AppId, string DeviceId) owner, VideoUpscaleRequest request, CancellationToken ct = default)
    {
        var (p, _, info) = await PrepareVideoUpscaleAsync(owner, request, ct).ConfigureAwait(false);
        var start = Math.Min(p.Start, info.DurationSeconds);
        var end = Math.Min(p.End ?? info.DurationSeconds, info.DurationSeconds);
        var frames = (long)Math.Ceiling((end - start) * info.Fps);
        var outHeight = p.TargetHeight ?? info.Height * p.Scale;
        var outWidth = (double)info.Width * outHeight / Math.Max(info.Height, 1);
        var megapixels = outWidth * outHeight / 1_000_000d;
        var rate = _o.UpscaleRate?.Invoke(p.Tier, p.Gpu) ?? _o.UpscaleRates?.Median(p.Tier, p.Gpu) ?? DefaultRate(p.Tier, p.Gpu);
        var perFrame = Math.Round(megapixels / Math.Max(rate, 0.0001), 2);
        return new UpscaleEstimate
        {
            Tier = p.Tier,
            Device = p.Gpu ? "gpu" : "cpu",
            Available = true,
            SecondsPerImage = perFrame,
            Frames = frames,
            SecondsTotal = Math.Round(perFrame * frames, 1),
            Warning = UpscaleWarnings.For(perFrame),
        };
    }

    public async Task<GenerationJob> CreateVideoUpscaleAsync((string AppId, string DeviceId) owner, VideoUpscaleRequest request, CancellationToken ct = default)
    {
        if (_o.Runtime.IsStopping || Volatile.Read(ref _disposed) != 0)
        {
            throw new ApiException(ErrorCodes.HostStopping, "Portal AI Host is quitting.");
        }

        var (p, input, _) = await PrepareVideoUpscaleAsync(owner, request, ct).ConfigureAwait(false);
        if (owner.DeviceId != ClientPrincipal.LocalDevice)
        {
            var granted = _o.DeviceGranted ?? _o.Runtime.DeviceModelControl;
            if (granted?.Invoke(owner.DeviceId) != true)
            {
                throw new ApiException(ErrorCodes.ModelControlRequired,
                    "This device does not have Model control. Ask the owner of this PC to turn it on.");
            }
        }

        if (_videoUpscales.Values.Count(j => j.AppId == owner.AppId && j.DeviceId == owner.DeviceId && !j.IsFinal) >= MaxOpenUpscalesPerApp)
        {
            throw new ApiException(ErrorCodes.QueueFull, "This app has too many upscales waiting. Try again later.", retryAfterMs: 10_000);
        }

        var id = NewJobId();
        var dir = Path.Combine(_o.UpscaleJobsFolder!, id);
        Directory.CreateDirectory(dir);
        var job = new VideoUpscaleJob(id, owner.AppId, owner.DeviceId, _o.Time.GetUtcNow(), input, p, dir);
        _videoUpscales[id] = job;
        PersistVideoUpscale(job);
        PruneVideoUpscales();
        StartVideoUpscale(job);
        return job.Snapshot();
    }

    private void StartVideoUpscale(VideoUpscaleJob job)
    {
        job.ResetCancel();
        job.Update(j =>
        {
            j.State = GenerationJobStates.Queued;
            j.PausedReason = null;
            j.Error = null;
        });
        job.Task = Task.Run(() => RunVideoUpscaleAsync(job));
    }

    // A game running (setting pause_media_jobs_while_gaming): a job that has not started waits, a running one stops at the
    // end of its current segment. The finished segments stay on disk, so the run continues from where it paused.
    private async Task RunVideoUpscaleAsync(VideoUpscaleJob job)
    {
        while (await RunVideoUpscaleOnceAsync(job).ConfigureAwait(false))
        {
            try
            {
                using var wake = CancellationTokenSource.CreateLinkedTokenSource(job.Cancel.Token, _lifetime.Token);
                await Pause.WaitUntilClearAsync(wake.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return; // Cancelled by the owner, or the Host is quitting: the record says paused_for_game, the next start continues it.
            }

            if (!job.TryLeaveGamePause())
            {
                return; // Resumed by hand, or ended, in the meantime.
            }

            PersistVideoUpscale(job);
        }
    }

    private void OnMediaPauseChanged()
    {
        var paused = Pause.IsPaused;
        foreach (var job in _videoUpscales.Values)
        {
            job.SetGamePauseRequested(paused);
        }
    }

    private void PauseVideoUpscaleForGame(VideoUpscaleJob job) => PauseVideoUpscale(job, GenerationPausedReasons.PausedForGame);

    /// <summary>One run of the pipeline. True when it stopped because of a game: the job is paused and waits for the game to end.</summary>
    private async Task<bool> RunVideoUpscaleOnceAsync(VideoUpscaleJob job)
    {
        var cancel = job.Cancel;
        var gameStop = job.BeginRun();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token, _lifetime.Token, gameStop.Token);
        var ct = cts.Token;
        SemaphoreSlim? held = null;
        try
        {
            if (Pause.IsPaused)
            {
                PauseVideoUpscaleForGame(job);
                return true;
            }

            var gate = job.Params.Gpu ? _upscaleGpuGate : _upscaleCpuGate;
            await gate.WaitAsync(ct).ConfigureAwait(false);
            held = gate;
            if (Pause.IsPaused)
            {
                PauseVideoUpscaleForGame(job); // A game began while the job waited for its turn.
                return true;
            }

            var runner = _o.VideoUpscaler ?? throw new ApiException(ErrorCodes.EngineMissing, "The upscale helper is not installed on this PC.");
            if (!File.Exists(job.Input))
            {
                throw new ApiException(ErrorCodes.NotFound, "The source clip is gone, so the upscale cannot continue.");
            }

            job.Update(j =>
            {
                j.State = GenerationJobStates.Running;
                j.Stage = VideoStageProbing;
                j.StartedAt ??= _o.Time.GetUtcNow();
            });
            PersistVideoUpscale(job);
            Directory.CreateDirectory(_o.Output.FinishedFolder(ModelKinds.Video));
            var output = AtomicFile.UniquePath(_o.Output.FinishedFolder(ModelKinds.Video),
                $"{job.CreatedAt.ToLocalTime():yyyyMMdd-HHmmss}-{job.Id}-upscaled.mp4");
            var p = job.Params;
            var wall = System.Diagnostics.Stopwatch.StartNew();
            var progress = new SyncProgress<VideoUpscaleProgressInfo>(i => job.UpdateAtSegment(j =>
            {
                j.Stage = i.Stage;
                j.SegmentsDone = i.SegmentsDone;
                j.SegmentsTotal = i.SegmentsTotal;
                j.FramesDone = i.FramesDone;
                j.FramesTotal = i.FramesTotal;
            }, i.SegmentsDone));
            await runner.RunAsync(new VideoUpscaleRun(job.Input, Path.Combine(job.Dir, UpscaleRunFolder), output, p.Tier, p.Scale,
                p.TargetHeight, p.Steady, p.Start, p.End, p.Audio, p.Device), progress, ct).ConfigureAwait(false);
            if (!File.Exists(output))
            {
                throw new EngineException(ErrorCodes.EngineError, "The upscaler wrote no video.");
            }

            // Dashboard: one finished video upscale; the time covers this run only (a resumed job counts each run).
            _o.Dashboard?.RecordGenerationJob(DashboardUpscaleKind, DashboardVideoUpscaleModel(job.Params.Tier), 0, null, wall.ElapsedMilliseconds, 0, 0);
            Guard(() => DeleteVideoUpscaleRun(job)); // The segments are only needed until the result exists.
            job.Update(j =>
            {
                j.State = GenerationJobStates.Succeeded;
                j.Stage = null;
                j.ResultPath = output;
                j.FinishedAt = _o.Time.GetUtcNow();
            });
            PersistVideoUpscale(job);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (cancel.IsCancellationRequested)
            {
                job.Update(j =>
                {
                    j.State = GenerationJobStates.Cancelled;
                    j.FinishedAt = _o.Time.GetUtcNow();
                });
                Guard(() => RemoveVideoUpscaleFolder(job)); // The job's own folder, with its segments.
            }
            else if (gameStop.IsCancellationRequested && !_lifetime.IsCancellationRequested)
            {
                PauseVideoUpscaleForGame(job);
                return true;
            }

            // Stopped by the Host quitting: the record still says queued or running, so the next start resumes it.
        }
        catch (Exception) when (gameStop.IsCancellationRequested && !cancel.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            // The pipeline reported the stop for a game as a failure: the segments are kept, so this is a pause too.
            PauseVideoUpscaleForGame(job);
            return true;
        }
        catch (ApiException e)
        {
            _o.Dashboard?.RecordError(DashboardUpscaleKind, DashboardVideoUpscaleModel(job.Params.Tier), e.Code);
            FailVideoUpscale(job, e.Code, e.Message);
        }
        catch (EngineException e)
        {
            _o.Dashboard?.RecordError(DashboardUpscaleKind, DashboardVideoUpscaleModel(job.Params.Tier), e.ErrorCode);
            FailVideoUpscale(job, e.ErrorCode, e.Message);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("Video upscale stopped: " + e.GetType().Name);
            _o.Dashboard?.RecordError(DashboardUpscaleKind, DashboardVideoUpscaleModel(job.Params.Tier), ErrorCodes.EngineError);
            PauseVideoUpscale(job, ErrorCodes.EngineError);
        }
        finally
        {
            held?.Release();
        }

        return false;
    }

    // The video upscaler has no model file id: its tier names it on the dashboard ("video-fast", "video-balanced").
    private static string DashboardVideoUpscaleModel(string tier) => "video-" + tier;

    private static readonly string[] HardUpscaleFailures =
    [
        ErrorCodes.InvalidRequest, ErrorCodes.UnsupportedParameter, ErrorCodes.TierUnavailable, ErrorCodes.NotFound, ErrorCodes.ModelNotInstalled,
    ];

    // A failure the person cannot fix by trying again ends the job; anything else keeps the work and pauses it.
    private void FailVideoUpscale(VideoUpscaleJob job, string code, string message)
    {
        if (!HardUpscaleFailures.Contains(code))
        {
            PauseVideoUpscale(job, code);
            return;
        }

        job.Update(j =>
        {
            j.State = GenerationJobStates.Failed;
            j.FinishedAt = _o.Time.GetUtcNow();
            j.Error = Error(code, message);
        });
        PersistVideoUpscale(job);
        Guard(() => DeleteVideoUpscaleRun(job));
    }

    private void PauseVideoUpscale(VideoUpscaleJob job, string reason)
    {
        job.Update(j =>
        {
            j.State = GenerationJobStates.Paused;
            j.PausedReason = reason;
            j.Stage = null;
        });
        PersistVideoUpscale(job);
    }

    // ---- the record on disk --------------------------------------------------------------------

    private void PersistVideoUpscale(VideoUpscaleJob job)
    {
        Guard(() =>
        {
            var node = job.ToRecord();
            var path = Path.Combine(job.Dir, UpscaleRecordName);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, node.ToJsonString());
            File.Move(tmp, path, overwrite: true); // The job's own record file, written whole beside itself first.
        });
    }

    // Only a folder this service created: directly under the jobs folder, named as a job id, holding a job record.
    private bool IsOwnVideoUpscaleFolder(string dir)
    {
        var root = _o.UpscaleJobsFolder;
        if (root is null)
        {
            return false;
        }

        var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
        var parent = Path.GetDirectoryName(full);
        return parent is not null
            && string.Equals(parent, Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
            && IsJobId(Path.GetFileName(full))
            && File.Exists(Path.Combine(full, UpscaleRecordName));
    }

    private void RemoveVideoUpscaleFolder(VideoUpscaleJob job)
    {
        if (IsOwnVideoUpscaleFolder(job.Dir))
        {
            Directory.Delete(job.Dir, recursive: true);
        }
    }

    private void DeleteVideoUpscaleRun(VideoUpscaleJob job)
    {
        var run = Path.Combine(job.Dir, UpscaleRunFolder);
        if (IsOwnVideoUpscaleFolder(job.Dir) && Directory.Exists(run))
        {
            Directory.Delete(run, recursive: true);
        }
    }

    /// <summary>Reads the job records at start. Queued or running jobs continue; paused ones wait for resume.</summary>
    private void ResumeVideoUpscales()
    {
        var root = _o.UpscaleJobsFolder;
        if (root is null || !Directory.Exists(root))
        {
            return;
        }

        var loaded = new List<VideoUpscaleJob>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var record = Path.Combine(dir, UpscaleRecordName);
                if (!IsJobId(Path.GetFileName(dir)) || !File.Exists(record))
                {
                    continue;
                }

                try
                {
                    if (VideoUpscaleJob.FromRecord(JsonNode.Parse(File.ReadAllText(record)) as JsonObject, dir) is { } job)
                    {
                        loaded.Add(job);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException
                    or InvalidCastException or InvalidOperationException or ArgumentException)
                {
                    _o.Log?.Invoke("A video upscale record was skipped: " + e.GetType().Name);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var job in loaded.OrderBy(j => j.CreatedAt))
        {
            _videoUpscales[job.Id] = job;
            // A job paused for a game is the Host's own pause, not the owner's: it is back in the queue like a running one.
            if (job.IsFinal || (job.SnapshotState() == GenerationJobStates.Paused && job.SnapshotPausedReason() != GenerationPausedReasons.PausedForGame))
            {
                continue;
            }

            if (VideoUpscaleBlocker(job.Params.Tier) is { } blocker)
            {
                PauseVideoUpscale(job, blocker);
            }
            else
            {
                StartVideoUpscale(job); // It was running when the Host stopped: continue from its last finished segment.
            }
        }

        PruneVideoUpscales();
    }

    private void PruneVideoUpscales()
    {
        var finished = _videoUpscales.Values.Where(j => j.IsFinal).OrderBy(j => j.CreatedAt).ToList();
        for (var i = 0; i < finished.Count - GenerationLimits.MaxRememberedJobs; i++)
        {
            _videoUpscales.TryRemove(finished[i].Id, out _);
        }
    }

    /// <summary>Cancels a video upscale (a paused one ends at once) and waits (bounded) for a running one to end.</summary>
    public async Task<GenerationJob> CancelVideoUpscaleAsync((string AppId, string DeviceId) owner, string id)
    {
        var job = FindVideoUpscale(owner, id);
        if (!job.IsFinal)
        {
            var paused = job.SnapshotState() == GenerationJobStates.Paused;
            await job.Cancel.CancelAsync().ConfigureAwait(false);
            if (!paused && job.Task is { } t)
            {
                await Task.WhenAny(t, Task.Delay(_o.CancelWait)).ConfigureAwait(false);
            }
            else if (paused)
            {
                // Nothing is running; end it here.
                job.Update(j =>
                {
                    j.State = GenerationJobStates.Cancelled;
                    j.FinishedAt = _o.Time.GetUtcNow();
                });
                Guard(() => RemoveVideoUpscaleFolder(job));
            }
        }

        return job.Snapshot();
    }

    /// <summary>A video upscale of the caller (not_found otherwise).</summary>
    public GenerationJob GetVideoUpscale((string AppId, string DeviceId) owner, string id) => FindVideoUpscale(owner, id).Snapshot();

    private VideoUpscaleJob FindVideoUpscale((string AppId, string DeviceId) owner, string id) =>
        _videoUpscales.TryGetValue(id, out var job) && job.AppId == owner.AppId && job.DeviceId == owner.DeviceId
            ? job
            : throw new ApiException(ErrorCodes.NotFound, "No such upscale.");

    private IEnumerable<Task> RunningVideoUpscaleTasks() => _videoUpscales.Values.Select(j => j.Task).Where(t => t is not null).Select(t => t!);

    private void MapVideoUpscaleRoutes(ApiPipeline pipeline)
    {
        var json = AiHostJsonContext.Default;
        var root = Routes.VideoUpscales;
        pipeline.Map("POST", root, async c =>
        {
            var job = await CreateVideoUpscaleAsync(Owner(c), c.ReadJson(json.VideoUpscaleRequest), c.Aborted).ConfigureAwait(false);
            c.ResponseHeaders["Location"] = root + "/" + job.Id;
            await c.WriteJsonAsync(202, job, json.GenerationJob).ConfigureAwait(false);
        });
        pipeline.Map("POST", root + "/estimate", async c =>
            await c.WriteJsonAsync(200, await EstimateVideoUpscaleAsync(Owner(c), c.ReadJson(json.VideoUpscaleRequest), c.Aborted).ConfigureAwait(false),
                json.UpscaleEstimate).ConfigureAwait(false));
        pipeline.Map("GET", root, c =>
        {
            var owner = Owner(c);
            return c.WriteJsonAsync(200, new GenerationJobList
            {
                Data = [.. _videoUpscales.Values.Where(j => j.AppId == owner.AppId && j.DeviceId == owner.DeviceId)
                    .OrderByDescending(j => j.CreatedAt).Select(j => j.Snapshot())],
            }, json.GenerationJobList);
        });
        pipeline.Map("GET", root + "/{id}", c => c.WriteJsonAsync(200, FindVideoUpscale(Owner(c), c.RouteValues["id"]).Snapshot(), json.GenerationJob));
        pipeline.Map("POST", root + "/{id}/resume", async c =>
        {
            var job = FindVideoUpscale(Owner(c), c.RouteValues["id"]);
            if (job.SnapshotState() != GenerationJobStates.Paused)
            {
                throw new ApiException(ErrorCodes.NotPaused, "Only a paused upscale can be resumed.");
            }

            if (VideoUpscaleBlocker(job.Params.Tier) is not null)
            {
                throw new ApiException(ErrorCodes.EngineMissing, "The upscaler is not ready on this PC.");
            }

            StartVideoUpscale(job);
            await c.WriteJsonAsync(202, job.Snapshot(), json.GenerationJob).ConfigureAwait(false);
        });
        pipeline.Map("DELETE", root + "/{id}", async c =>
            await c.WriteJsonAsync(200, await CancelVideoUpscaleAsync(Owner(c), c.RouteValues["id"]).ConfigureAwait(false), json.GenerationJob)
                .ConfigureAwait(false));
        pipeline.Map("GET", root + "/{id}/result", c =>
            FindVideoUpscale(Owner(c), c.RouteValues["id"]).ResultPathIfSucceeded() is { } path && File.Exists(path)
                ? WriteFileAsync(c, path, ContentTypeOf(path))
                : throw new ApiException(ErrorCodes.NotFound, "The upscale has no result (yet)."));
        ResumeVideoUpscales();
    }

    private sealed class VideoUpscaleJob
    {
        private readonly Lock _lock = new();

        public VideoUpscaleJob(string id, string appId, string deviceId, DateTimeOffset createdAt, string input, VideoUpscaleParams p, string dir)
        {
            Id = id;
            AppId = appId;
            DeviceId = deviceId;
            CreatedAt = createdAt;
            Input = input;
            Params = p;
            Dir = dir;
        }

        public string Id { get; }
        public string AppId { get; }
        public string DeviceId { get; }
        public DateTimeOffset CreatedAt { get; }
        public string Input { get; }
        public VideoUpscaleParams Params { get; }
        public string Dir { get; }
        public CancellationTokenSource Cancel { get; private set; } = new();

        // Guarded by _lock: the stop for a game of the current run, and the last segment count seen.
        private CancellationTokenSource? _gameStop;
        private bool _gamePauseRequested;
        private int _lastSegments = -1;

        /// <summary>Starts a run: a fresh stop-for-game source, with the request that is open now.</summary>
        public CancellationTokenSource BeginRun()
        {
            lock (_lock)
            {
                _gameStop = new CancellationTokenSource();
                _lastSegments = -1;
                return _gameStop;
            }
        }

        /// <summary>A game started (true) or ended (false). While true, the run stops when its next segment is done.</summary>
        public void SetGamePauseRequested(bool requested)
        {
            lock (_lock)
            {
                _gamePauseRequested = requested;
            }
        }

        /// <summary>Applies the change like <see cref="Update"/>; a finished segment ends the run when a game is running.</summary>
        public void UpdateAtSegment(Action<VideoUpscaleJob> change, int segmentsDone)
        {
            lock (_lock)
            {
                if (!GenerationJobStates.IsFinal(State))
                {
                    change(this);
                }

                var advanced = segmentsDone > _lastSegments;
                _lastSegments = Math.Max(_lastSegments, segmentsDone);
                if (_gamePauseRequested && advanced && _gameStop is { IsCancellationRequested: false } stop)
                {
                    stop.Cancel();
                }
            }
        }

        /// <summary>Back to queued after a pause for a game. False when the job is not paused for a game any more.</summary>
        public bool TryLeaveGamePause()
        {
            lock (_lock)
            {
                if (State != GenerationJobStates.Paused || PausedReason != GenerationPausedReasons.PausedForGame)
                {
                    return false;
                }

                State = GenerationJobStates.Queued;
                PausedReason = null;
                Error = null;
                return true;
            }
        }

        public string? SnapshotPausedReason()
        {
            lock (_lock)
            {
                return PausedReason;
            }
        }
        public Task? Task { get; set; }
        public string State { get; set; } = GenerationJobStates.Queued;
        public string? PausedReason { get; set; }
        public string? Stage { get; set; }
        public int SegmentsDone { get; set; }
        public int SegmentsTotal { get; set; }
        public long FramesDone { get; set; }
        public long FramesTotal { get; set; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? FinishedAt { get; set; }
        public string? ResultPath { get; set; }
        public ApiErrorBody? Error { get; set; }

        public bool IsFinal => GenerationJobStates.IsFinal(SnapshotState());

        public void ResetCancel()
        {
            lock (_lock)
            {
                Cancel = new CancellationTokenSource();
            }
        }

        public string SnapshotState()
        {
            lock (_lock)
            {
                return State;
            }
        }

        public string? ResultPathIfSucceeded()
        {
            lock (_lock)
            {
                return State == GenerationJobStates.Succeeded ? ResultPath : null;
            }
        }

        public void Update(Action<VideoUpscaleJob> change)
        {
            lock (_lock)
            {
                if (!GenerationJobStates.IsFinal(State))
                {
                    change(this);
                }
            }
        }

        public JsonObject ToRecord()
        {
            lock (_lock)
            {
                var inv = CultureInfo.InvariantCulture;
                return new JsonObject
                {
                    ["version"] = 1,
                    ["id"] = Id,
                    ["app_id"] = AppId,
                    ["device_id"] = DeviceId,
                    ["created_at"] = CreatedAt.ToString("O", inv),
                    ["input"] = Input,
                    ["tier"] = Params.Tier,
                    ["scale"] = Params.Scale,
                    ["target_height"] = Params.TargetHeight,
                    ["steady"] = Params.Steady,
                    ["start"] = Params.Start,
                    ["end"] = Params.End,
                    ["audio"] = Params.Audio,
                    ["gpu"] = Params.Gpu,
                    ["state"] = State,
                    ["paused_reason"] = PausedReason,
                    ["result"] = ResultPath,
                    ["finished_at"] = FinishedAt?.ToString("O", inv),
                };
            }
        }

        public static VideoUpscaleJob? FromRecord(JsonObject? o, string dir)
        {
            if (o is null || (int?)o["version"] != 1)
            {
                return null;
            }

            var inv = CultureInfo.InvariantCulture;
            var gpu = (bool?)o["gpu"] ?? true;
            var p = new VideoUpscaleParams((string?)o["tier"] ?? "balanced", (int?)o["scale"] ?? 2, (int?)o["target_height"], (bool?)o["steady"] ?? true,
                (double?)o["start"] ?? 0, (double?)o["end"], (string?)o["audio"] ?? "copy", gpu, gpu ? "dml" : "cpu");
            var id = (string?)o["id"];
            if (id is null || !string.Equals(id, Path.GetFileName(dir), StringComparison.Ordinal) || (string?)o["input"] is not { } input)
            {
                return null;
            }

            var state = (string?)o["state"] ?? GenerationJobStates.Queued;
            var result = (string?)o["result"];
            if (state == GenerationJobStates.Succeeded && (result is null || !File.Exists(result)))
            {
                return null; // The finished file is gone; nothing to show.
            }

            return new VideoUpscaleJob(id, (string?)o["app_id"] ?? "", (string?)o["device_id"] ?? "",
                DateTimeOffset.Parse((string?)o["created_at"] ?? "", inv, DateTimeStyles.RoundtripKind), input, p, dir)
            {
                State = state,
                PausedReason = (string?)o["paused_reason"],
                ResultPath = result,
                FinishedAt = o["finished_at"] is { } f ? DateTimeOffset.Parse((string)f!, inv, DateTimeStyles.RoundtripKind) : null,
            };
        }

        public GenerationJob Snapshot()
        {
            lock (_lock)
            {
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

                var fraction = FramesTotal > 0 ? Math.Min((double)FramesDone / FramesTotal, 0.99) : 0;
                return new GenerationJob
                {
                    Id = Id,
                    Object = "generation.upscale",
                    Kind = ModelKinds.Video,
                    Model = Params.Tier,
                    State = State,
                    Stage = State == GenerationJobStates.Running ? Stage : null,
                    Progress = State == GenerationJobStates.Succeeded ? 1 : Math.Round(fraction, 4),
                    QueuePosition = State == GenerationJobStates.Queued ? 1 : null,
                    PausedReason = State == GenerationJobStates.Paused ? PausedReason : null,
                    FramesDone = FramesTotal > 0 ? FramesDone : null,
                    FramesTotal = FramesTotal > 0 ? FramesTotal : null,
                    SegmentsDone = SegmentsTotal > 0 ? SegmentsDone : null,
                    SegmentsTotal = SegmentsTotal > 0 ? SegmentsTotal : null,
                    CreatedAt = CreatedAt,
                    StartedAt = StartedAt,
                    FinishedAt = FinishedAt,
                    Result = State == GenerationJobStates.Succeeded && ResultPath is { } path ? new GenerationResultInfo
                    {
                        Url = $"{Routes.VideoUpscales}/{Id}/result",
                        ContentType = "video/mp4",
                        FileName = Path.GetFileName(path),
                        Bytes = bytes,
                    } : null,
                    Error = Error,
                };
            }
        }
    }
}
