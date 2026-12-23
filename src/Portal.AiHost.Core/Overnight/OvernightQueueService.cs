using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Overnight;

/// <summary>Where the queue lives and what it accepts.</summary>
public sealed class OvernightQueueOptions
{
    public const string FileName = "overnight-queue.json";

    /// <summary>Full path of overnight-queue.json in the host's data folder.</summary>
    public required string Path { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Items in the list at most (finished ones included).</summary>
    public int MaxItems { get; init; } = 200;

    /// <summary>
    /// Job kinds this build may queue (Store vs Personal gating). Null: every kind. Model-level gating stays in the generation
    /// service, which already knows the build flavour.
    /// </summary>
    public Func<string, bool>? KindAllowed { get; init; }

    public Action<string>? Log { get; init; }
}

/// <summary>What the generation service says about an earlier job of an item (crash recovery and re-attach).</summary>
public sealed record OvernightJobProbe(string State, string? OutputPath, string? ErrorCode = null);

/// <summary>
/// The persisted overnight queue (overnight-queue.json, schema_version 1). Every change is saved at once, only through
/// <see cref="AtomicFile"/>, so a crash or a failed write keeps the previous file. A file that cannot be read is set aside
/// under a new unique name (never deleted or overwritten) and the queue starts empty. Thread-safe.
/// Prompts and other inputs stay in the private payloads of the file; they are never in a report and are cleared as soon
/// as an item ends.
/// </summary>
public sealed class OvernightQueueService
{
    public const int SchemaVersion = 1;
    public const int MaxTitleLength = 80;
    public const int MaxAutoRetries = 2;

    private readonly OvernightQueueOptions _o;
    private readonly Lock _gate = new();
    private OvernightQueueFile _file;

    public OvernightQueueService(OvernightQueueOptions options)
    {
        _o = options ?? throw new ArgumentNullException(nameof(options));
        _file = Load();
    }

    /// <summary>Raised after any change (outside the lock).</summary>
    public event Action? Changed;

    /// <summary>Where a corrupt file was set aside at load, or null.</summary>
    public string? SetAsidePath { get; private set; }

    /// <summary>The last save error (the in-memory queue is kept and saved again at the next change), or null.</summary>
    public string? LastSaveError { get; private set; }

    // ---- reading ---------------------------------------------------------------------------------

    /// <summary>Copies of every item in run order (waiting and running first by position, then finished ones).</summary>
    public IReadOnlyList<OvernightQueueItem> Items()
    {
        lock (_gate)
        {
            return [.. Ordered(_file.Items).Select(Clone)];
        }
    }

    public OvernightQueueItem? Find(string id)
    {
        lock (_gate)
        {
            return _file.Items.FirstOrDefault(i => i.Id == id) is { } item ? Clone(item) : null;
        }
    }

    public OvernightSchedule Schedule()
    {
        lock (_gate)
        {
            return Clone(_file.Schedule);
        }
    }

    public OvernightMorningReport? MorningReport()
    {
        lock (_gate)
        {
            return _file.LastMorningReport is { } r ? Clone(r) : null;
        }
    }

    /// <summary>The next waiting item, or null.</summary>
    public OvernightQueueItem? NextQueued()
    {
        lock (_gate)
        {
            return Ordered(_file.Items).FirstOrDefault(i => i.Status == OvernightItemStatuses.Queued) is { } item ? Clone(item) : null;
        }
    }

    public bool HasQueued()
    {
        lock (_gate)
        {
            return _file.Items.Any(i => i.Status == OvernightItemStatuses.Queued);
        }
    }

    /// <summary>The private inputs of an item, or null once purged.</summary>
    public OvernightJobPayload? PayloadOf(string id)
    {
        lock (_gate)
        {
            return _file.Items.FirstOrDefault(i => i.Id == id) is { PayloadRef: { } key } && _file.Payloads.TryGetValue(key, out var p)
                ? ClonePayload(p)
                : null;
        }
    }

    // ---- user changes ----------------------------------------------------------------------------

    /// <summary>Checks and adds a job at the end of the queue. Throws invalid_request or queue_full.</summary>
    public OvernightQueueItem Enqueue(OvernightEnqueueCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Validate(command);
        OvernightQueueItem added;
        lock (_gate)
        {
            if (_file.Items.Count >= _o.MaxItems)
            {
                throw new ApiException(ErrorCodes.QueueFull, "The overnight queue is full. Clear finished jobs first.");
            }

            var id = "ovn_" + Guid.NewGuid().ToString("N")[..16];
            var key = "pl_" + Guid.NewGuid().ToString("N")[..16];
            _file.Payloads[key] = ClonePayload(command.Payload);
            added = new OvernightQueueItem
            {
                Id = id,
                Kind = command.Kind,
                Title = command.Title.Trim(),
                CreatedAt = _o.Time.GetUtcNow(),
                Status = OvernightItemStatuses.Queued,
                OrderIndex = _file.Items.Count == 0 ? 0 : _file.Items.Max(i => i.OrderIndex) + 1,
                PayloadRef = key,
            };
            _file.Items.Add(added);
            SaveLocked();
        }

        RaiseChanged();
        return Clone(added);
    }

    /// <summary>Moves a waiting item to <paramref name="toIndex"/> among the waiting items (0 is next).</summary>
    public void Reorder(string id, int toIndex)
    {
        lock (_gate)
        {
            var item = FindLocked(id);
            if (item.Status != OvernightItemStatuses.Queued)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "Only a waiting job can be moved.", "id");
            }

            var waiting = Ordered(_file.Items).Where(i => i.Status == OvernightItemStatuses.Queued).ToList();
            waiting.Remove(item);
            waiting.Insert(Math.Clamp(toIndex, 0, waiting.Count), item);
            var slots = waiting.Select(i => i.OrderIndex).Order().ToList();
            for (var n = 0; n < waiting.Count; n++)
            {
                waiting[n].OrderIndex = slots[n];
            }

            // Equal positions (older files) are spread out so the new order sticks.
            for (var n = 1; n < waiting.Count; n++)
            {
                if (waiting[n].OrderIndex <= waiting[n - 1].OrderIndex)
                {
                    waiting[n].OrderIndex = waiting[n - 1].OrderIndex + 1;
                }
            }

            SaveLocked();
        }

        RaiseChanged();
    }

    /// <summary>Removes a waiting or finished item. A running item must be stopped first (the runner does that).</summary>
    public OvernightQueueItem Remove(string id)
    {
        OvernightQueueItem item;
        lock (_gate)
        {
            item = FindLocked(id);
            if (item.Status == OvernightItemStatuses.Running)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "The job is running; cancel it first.", "id");
            }

            PurgePayloadLocked(item);
            _file.Items.Remove(item);
            SaveLocked();
        }

        RaiseChanged();
        return Clone(item);
    }

    /// <summary>Removes every finished item from the list (the morning report keeps its own copy). Returns how many.</summary>
    public int ClearFinished()
    {
        int removed;
        lock (_gate)
        {
            var done = _file.Items.Where(i => OvernightItemStatuses.IsTerminal(i.Status)).ToList();
            foreach (var item in done)
            {
                PurgePayloadLocked(item);
                _file.Items.Remove(item);
            }

            removed = done.Count;
            if (removed > 0)
            {
                SaveLocked();
            }
        }

        if (removed > 0)
        {
            RaiseChanged();
        }

        return removed;
    }

    /// <summary>Saves the schedule after checking it. Throws invalid_request.</summary>
    public void SaveSchedule(OvernightSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (!OvernightScheduleModes.IsKnown(schedule.Mode))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "mode must be quiet_or_idle, quiet_only, idle_only, run_now or paused.", "mode");
        }

        if (!OvernightScheduleEvaluator.TryParseTime(schedule.QuietStartLocal, out _) ||
            !OvernightScheduleEvaluator.TryParseTime(schedule.QuietEndLocal, out _))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Quiet hours must be HH:mm (24-hour).", "quiet_start_local");
        }

        if (schedule.IdleMinutes is < OvernightScheduleEvaluator.MinIdleMinutes or > OvernightScheduleEvaluator.MaxIdleMinutes)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "idle_minutes must be 5 to 60.", "idle_minutes");
        }

        if (schedule.ResumeMode is not null && !OvernightScheduleModes.IsTrigger(schedule.ResumeMode))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "resume_mode must be quiet_or_idle, quiet_only or idle_only.", "resume_mode");
        }

        lock (_gate)
        {
            var copy = Clone(schedule);
            if (OvernightScheduleModes.IsTrigger(copy.Mode))
            {
                copy.ResumeMode = copy.Mode;
            }
            else
            {
                copy.ResumeMode ??= _file.Schedule.ResumeMode
                    ?? (OvernightScheduleModes.IsTrigger(_file.Schedule.Mode) ? _file.Schedule.Mode : OvernightScheduleModes.QuietOrIdle);
            }

            _file.Schedule = copy;
            SaveLocked();
        }

        RaiseChanged();
    }

    /// <summary>Pause, resume (back to the saved trigger mode) or run now.</summary>
    public void SetMode(string mode)
    {
        lock (_gate)
        {
            var s = _file.Schedule;
            if (OvernightScheduleModes.IsTrigger(s.Mode))
            {
                s.ResumeMode = s.Mode;
            }

            s.Mode = mode switch
            {
                OvernightScheduleModes.Paused or OvernightScheduleModes.RunNow => mode,
                _ => OvernightScheduleModes.IsTrigger(s.ResumeMode) ? s.ResumeMode! : OvernightScheduleModes.QuietOrIdle,
            };
            SaveLocked();
        }

        RaiseChanged();
    }

    public void MarkReportRead()
    {
        lock (_gate)
        {
            if (_file.LastMorningReport is not { Read: false } report)
            {
                return;
            }

            report.Read = true;
            SaveLocked();
        }

        RaiseChanged();
    }

    // ---- runner changes --------------------------------------------------------------------------

    /// <summary>The item starts: running, one more attempt.</summary>
    public OvernightQueueItem MarkRunning(string id)
    {
        return Mutate(id, item =>
        {
            item.Status = OvernightItemStatuses.Running;
            item.AttemptCount++;
            item.StartedAt = _o.Time.GetUtcNow();
            item.FinishedAt = null;
            item.ErrorCode = null;
        });
    }

    public void SetServiceJobId(string id, string serviceJobId) => Mutate(id, item => item.ServiceJobId = serviceJobId);

    /// <summary>
    /// Ends an item (completed, failed, skipped or cancelled) and purges its private inputs.
    /// </summary>
    public OvernightQueueItem Finish(string id, string status, string? outputPath, string? errorCode)
    {
        if (!OvernightItemStatuses.IsTerminal(status))
        {
            throw new ArgumentException("Not a final status.", nameof(status));
        }

        return Mutate(id, item =>
        {
            item.Status = status;
            item.OutputPath = outputPath;
            item.ErrorCode = errorCode;
            item.FinishedAt = _o.Time.GetUtcNow();
            PurgePayloadLocked(item);
        });
    }

    /// <summary>
    /// Puts a stopped item back at the front of the queue. <paramref name="preempted"/>: stopped for a game, the graphics card,
    /// an app or the battery (resume_count + 1). <paramref name="undoAttempt"/>: the stop was not the job's fault (shutdown,
    /// pause), so it does not count against the retries. <paramref name="keepJob"/>: the run was stopped before it had a job of
    /// its own, so an earlier job may still be there and the next run must look for it first.
    /// </summary>
    public OvernightQueueItem Requeue(string id, bool preempted, bool undoAttempt, bool keepJob = false)
    {
        return Mutate(id, item =>
        {
            item.Status = OvernightItemStatuses.Queued;
            item.StartedAt = null;
            if (!keepJob)
            {
                item.ServiceJobId = null;
            }

            if (preempted)
            {
                item.ResumeCount++;
            }

            if (undoAttempt && item.AttemptCount > 0)
            {
                item.AttemptCount--;
            }

            var others = _file.Items.Where(i => i != item && !OvernightItemStatuses.IsTerminal(i.Status)).ToList();
            item.OrderIndex = others.Count == 0 ? item.OrderIndex : Math.Min(item.OrderIndex, others.Min(i => i.OrderIndex) - 1);
        });
    }

    public void SetMorningReport(OvernightMorningReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_gate)
        {
            _file.LastMorningReport = Clone(report);
            SaveLocked();
        }

        RaiseChanged();
    }

    /// <summary>Run now ends once the queue is empty: back to the saved trigger mode.</summary>
    public void EndRunNow()
    {
        lock (_gate)
        {
            if (_file.Schedule.Mode != OvernightScheduleModes.RunNow)
            {
                return;
            }

            _file.Schedule.Mode = OvernightScheduleModes.IsTrigger(_file.Schedule.ResumeMode)
                ? _file.Schedule.ResumeMode!
                : OvernightScheduleModes.QuietOrIdle;
            SaveLocked();
        }

        RaiseChanged();
    }

    /// <summary>
    /// Start-up crash recovery for items left "running" (spec 5.1). In order: an output the crash sweep published for the
    /// item's job marks it completed; a job the generation service still has as succeeded marks it completed with its file;
    /// one the service still has queued or running is put back to be re-attached (not submitted twice); anything else is
    /// queued again (except a cloud job that is unknown at the provider, which fails) while attempt_count &lt; <paramref name="maxAutoRetries"/>, else skipped with interrupted_by_crash.
    /// Returns the items changed.
    /// </summary>
    public async Task<IReadOnlyList<OvernightQueueItem>> RecoverAfterCrashAsync(IReadOnlyCollection<string> sweptPublished,
        Func<OvernightQueueItem, Task<OvernightJobProbe?>> probe, int maxAutoRetries = MaxAutoRetries)
    {
        ArgumentNullException.ThrowIfNull(sweptPublished);
        ArgumentNullException.ThrowIfNull(probe);
        var running = Items().Where(i => i.Status == OvernightItemStatuses.Running).ToList();
        var changed = new List<OvernightQueueItem>();
        foreach (var item in running)
        {
            OvernightJobProbe? found = null;
            string? published = null;
            if (item.ServiceJobId is { Length: > 0 } jobId)
            {
                published = sweptPublished.FirstOrDefault(p => PublishedFor(p, jobId));
                if (published is null)
                {
                    try
                    {
                        found = await probe(item).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        _o.Log?.Invoke("overnight: recovery probe failed: " + ex.GetType().Name);
                    }
                }
            }

            if (published is not null || (found is { State: GenerationJobStates.Succeeded, OutputPath: { } } ))
            {
                changed.Add(Finish(item.Id, OvernightItemStatuses.Completed, published ?? found!.OutputPath, null));
            }
            else if (found is { State: GenerationJobStates.Queued or GenerationJobStates.Running or GenerationJobStates.Paused })
            {
                // The service kept the job across the restart: wait for it rather than run it twice.
                changed.Add(Mutate(item.Id, i =>
                {
                    i.Status = OvernightItemStatuses.Queued;
                    i.StartedAt = null;
                }));
            }
            else if (found is { ErrorCode: ErrorCodes.CloudJobUnknown })
            {
                // It may have run and cost money at the provider: never start it again by itself.
                changed.Add(Finish(item.Id, OvernightItemStatuses.Failed, null, ErrorCodes.CloudJobUnknown));
            }
            else if (item.AttemptCount < maxAutoRetries)
            {
                changed.Add(Requeue(item.Id, preempted: false, undoAttempt: false));
            }
            else
            {
                changed.Add(Finish(item.Id, OvernightItemStatuses.Skipped, null, OvernightErrorCodes.InterruptedByCrash));
            }
        }

        return changed;
    }

    /// <summary>True when a published file name ends in "-&lt;jobId&gt;" (GenerationOutputFolder.Publish naming, also " (n)").</summary>
    public static bool PublishedFor(string path, string jobId)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(path);
        var cut = stem.LastIndexOf(" (", StringComparison.Ordinal);
        if (cut > 0 && stem.EndsWith(')'))
        {
            stem = stem[..cut];
        }

        return stem.EndsWith("-" + jobId, StringComparison.Ordinal);
    }

    // ---- validation ------------------------------------------------------------------------------

    private void Validate(OvernightEnqueueCommand c)
    {
        if (!OvernightJobKinds.IsKnown(c.Kind))
        {
            throw new ApiException(ErrorCodes.InvalidRequest,
                "kind must be image_render, video_render, image_upscale, video_upscale or transcription.", "kind");
        }

        if (_o.KindAllowed is { } allowed && !allowed(c.Kind))
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "This kind of job is not available in this edition.", "kind");
        }

        var title = c.Title?.Trim() ?? "";
        if (title.Length == 0 || title.Length > MaxTitleLength || title.Any(char.IsControl))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "title must be a short label of 1 to 80 characters.", "title");
        }

        var p = c.Payload ?? throw new ApiException(ErrorCodes.InvalidRequest, "payload is required.", "payload");
        switch (c.Kind)
        {
            case OvernightJobKinds.ImageRender or OvernightJobKinds.VideoRender:
                if (p.Generation is not { } g || string.IsNullOrWhiteSpace(g.Prompt))
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "A render needs payload.generation with a prompt.", "payload.generation");
                }

                if (LooksLikePrompt(title, g.Prompt) || (g.NegativePrompt is { } neg && LooksLikePrompt(title, neg)))
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "title must be a short label, not the prompt.", "title");
                }

                break;
            case OvernightJobKinds.ImageUpscale:
                if (p.Upscale?.Source is not { } us || (string.IsNullOrEmpty(us.Upload) == string.IsNullOrEmpty(us.Job)))
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "An upscale needs payload.upscale with one source.", "payload.upscale");
                }

                break;
            case OvernightJobKinds.VideoUpscale:
                if (p.VideoUpscale?.Source is not { } vs || (string.IsNullOrEmpty(vs.Upload) == string.IsNullOrEmpty(vs.Job)))
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "A video upscale needs payload.video_upscale with one source.",
                        "payload.video_upscale");
                }

                break;
            case OvernightJobKinds.Transcription:
                if (string.IsNullOrWhiteSpace(p.AudioPath))
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "A transcription needs payload.audio_path.", "payload.audio_path");
                }

                break;
        }
    }

    /// <summary>A title that is the prompt, or a long stretch of it, would leak the prompt into lists and the events feed.</summary>
    internal static bool LooksLikePrompt(string title, string prompt)
    {
        var t = title.Trim();
        var p = prompt.Trim();
        return t.Equals(p, StringComparison.OrdinalIgnoreCase) || (t.Length >= 16 && p.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    // ---- persistence -----------------------------------------------------------------------------

    private OvernightQueueFile Load()
    {
        var path = _o.Path;
        if (!File.Exists(path))
        {
            return new OvernightQueueFile();
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            var file = JsonSerializer.Deserialize(bytes, AiHostJsonContext.Default.OvernightQueueFile);
            if (file is { SchemaVersion: SchemaVersion })
            {
                file.Schedule ??= new OvernightSchedule();
                file.Items ??= [];
                file.Payloads ??= new Dictionary<string, OvernightJobPayload>(StringComparer.Ordinal);
                file.Items.RemoveAll(i => i is null || string.IsNullOrEmpty(i.Id) || !OvernightJobKinds.IsKnown(i.Kind));
                return file;
            }

            _o.Log?.Invoke("overnight: queue file has an unknown schema version; set aside.");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            _o.Log?.Invoke("overnight: queue file could not be read (" + ex.GetType().Name + "); set aside.");
        }

        SetAside(path);
        return new OvernightQueueFile();
    }

    /// <summary>Renames an unreadable queue file to a new unique name beside it (never deletes or overwrites anything).</summary>
    private void SetAside(string path)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
            var stamp = _o.Time.GetUtcNow().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            var target = AtomicFile.UniquePath(dir, $"overnight-queue.unreadable-{stamp}.json");
            File.Move(path, target, overwrite: false);
            SetAsidePath = target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Could not rename: the file stays as it is; the first save will replace it atomically.
            _o.Log?.Invoke("overnight: unreadable queue file could not be set aside (" + ex.GetType().Name + ").");
        }
    }

    private void SaveLocked()
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(_file, AiHostJsonContext.Default.OvernightQueueFile);
            AtomicFile.WriteAllBytes(_o.Path, bytes);
            LastSaveError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // AtomicFile keeps the previous or the new version on disk; the in-memory queue is saved again at the next change.
            LastSaveError = ex.GetType().Name;
            _o.Log?.Invoke("overnight: queue could not be saved (" + ex.GetType().Name + ").");
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------

    private OvernightQueueItem Mutate(string id, Action<OvernightQueueItem> change)
    {
        OvernightQueueItem copy;
        lock (_gate)
        {
            var item = FindLocked(id);
            change(item);
            SaveLocked();
            copy = Clone(item);
        }

        RaiseChanged();
        return copy;
    }

    private OvernightQueueItem FindLocked(string id) =>
        _file.Items.FirstOrDefault(i => i.Id == id) ?? throw new ApiException(ErrorCodes.NotFound, "No such overnight job.", "id");

    private void PurgePayloadLocked(OvernightQueueItem item)
    {
        if (item.PayloadRef is { } key)
        {
            _file.Payloads.Remove(key);
            item.PayloadRef = null;
        }
    }

    private static IEnumerable<OvernightQueueItem> Ordered(IEnumerable<OvernightQueueItem> items) =>
        items.OrderBy(i => OvernightItemStatuses.IsTerminal(i.Status) ? 1 : 0)
            .ThenBy(i => OvernightItemStatuses.IsTerminal(i.Status) ? 0 : i.OrderIndex)
            .ThenBy(i => i.CreatedAt);

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _o.Log?.Invoke("overnight: change handler failed: " + ex.GetType().Name);
        }
    }

    private static OvernightQueueItem Clone(OvernightQueueItem i) => new()
    {
        Id = i.Id,
        Kind = i.Kind,
        Title = i.Title,
        CreatedAt = i.CreatedAt,
        Status = i.Status,
        OrderIndex = i.OrderIndex,
        PayloadRef = i.PayloadRef,
        AttemptCount = i.AttemptCount,
        ResumeCount = i.ResumeCount,
        ServiceJobId = i.ServiceJobId,
        OutputPath = i.OutputPath,
        ErrorCode = i.ErrorCode,
        StartedAt = i.StartedAt,
        FinishedAt = i.FinishedAt,
    };

    private static OvernightSchedule Clone(OvernightSchedule s) => new()
    {
        Mode = s.Mode,
        ResumeMode = s.ResumeMode,
        QuietStartLocal = s.QuietStartLocal,
        QuietEndLocal = s.QuietEndLocal,
        IdleMinutes = s.IdleMinutes,
        PauseOnBattery = s.PauseOnBattery,
        PauseOnFullscreen = s.PauseOnFullscreen,
        PauseOnGpuBusy = s.PauseOnGpuBusy,
    };

    private static OvernightMorningReport Clone(OvernightMorningReport r) =>
        JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(r, AiHostJsonContext.Default.OvernightMorningReport),
            AiHostJsonContext.Default.OvernightMorningReport)!;

    private static OvernightJobPayload ClonePayload(OvernightJobPayload p) =>
        JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(p, AiHostJsonContext.Default.OvernightJobPayload),
            AiHostJsonContext.Default.OvernightJobPayload)!;
}
