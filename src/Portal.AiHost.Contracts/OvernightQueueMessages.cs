namespace Portal.AiHost.Contracts.Control;

// Overnight queue (docs/specs/host-overnight-queue.md): the persisted queue file and the admin pipe messages.
// Wire names are snake_case. Every string enumeration is open: clients ignore values they do not know.
// Prompts and other inputs live only in OvernightJobPayload, which is never part of a report or the events feed.

/// <summary>Values of <see cref="OvernightQueueItem.Kind"/>.</summary>
public static class OvernightJobKinds
{
    public const string ImageRender = "image_render";
    public const string VideoRender = "video_render";
    public const string ImageUpscale = "image_upscale";
    public const string VideoUpscale = "video_upscale";

    /// <summary>Part of the schema; the runner does not run it yet (the item ends skipped with not_supported_yet).</summary>
    public const string Transcription = "transcription";

    public static readonly IReadOnlyList<string> All = [ImageRender, VideoRender, ImageUpscale, VideoUpscale, Transcription];

    public static bool IsKnown(string? kind) => kind is not null && All.Contains(kind);
}

/// <summary>Values of <see cref="OvernightQueueItem.Status"/>.</summary>
public static class OvernightItemStatuses
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
    public const string Cancelled = "cancelled";

    /// <summary>True for a status that never changes again.</summary>
    public static bool IsTerminal(string? status) => status is Completed or Failed or Skipped or Cancelled;
}

/// <summary>Values of <see cref="OvernightSchedule.Mode"/>.</summary>
public static class OvernightScheduleModes
{
    /// <summary>Start in quiet hours or once the PC has been idle long enough (the default).</summary>
    public const string QuietOrIdle = "quiet_or_idle";
    public const string QuietOnly = "quiet_only";
    public const string IdleOnly = "idle_only";

    /// <summary>Drain the queue now (ease-off rules still apply); returns to the saved trigger mode once the queue is empty.</summary>
    public const string RunNow = "run_now";

    /// <summary>No new job starts.</summary>
    public const string Paused = "paused";

    public static bool IsTrigger(string? mode) => mode is QuietOrIdle or QuietOnly or IdleOnly;

    public static bool IsKnown(string? mode) => IsTrigger(mode) || mode is RunNow or Paused;
}

/// <summary>Values of <see cref="OvernightQueueReport.State"/> (the status chip).</summary>
public static class OvernightQueueStates
{
    public const string Idle = "idle";
    public const string WaitingQuietHours = "waiting_quiet_hours";
    public const string WaitingIdle = "waiting_idle";
    public const string WaitingQuietOrIdle = "waiting_quiet_or_idle";
    public const string Ready = "ready";
    public const string Running = "running";
    public const string PausedGpu = "paused_gpu";
    public const string PausedBattery = "paused_battery";
    public const string PausedUser = "paused_user";

    /// <summary>The ease-off rules cleared a moment ago; the queue waits out the cooldown before it starts again.</summary>
    public const string Cooldown = "cooldown";
}

/// <summary>Values of <see cref="OvernightQueueReport.PauseReason"/>.</summary>
public static class OvernightPauseReasons
{
    public const string GpuBusy = "gpu_busy";
    public const string Fullscreen = "fullscreen";
    public const string AppBusy = "app_busy";
    public const string Battery = "battery";
    public const string UserPaused = "user_paused";
}

/// <summary>Stable codes in <see cref="OvernightQueueItem.ErrorCode"/> set by the queue itself.</summary>
public static class OvernightErrorCodes
{
    public const string NotSupportedYet = "not_supported_yet";
    public const string InterruptedByCrash = "interrupted_by_crash";
    public const string JobLost = "job_lost";
    public const string EngineError = "engine_error";
    public const string NotAllowedInBuild = "not_allowed_in_build";
}

/// <summary>When the queue runs and which ease-off rules hold it.</summary>
public sealed class OvernightSchedule
{
    /// <summary>See <see cref="OvernightScheduleModes"/>.</summary>
    public string Mode { get; set; } = OvernightScheduleModes.QuietOrIdle;

    /// <summary>The trigger mode to go back to after Run now or a resume (one of the three trigger modes).</summary>
    public string? ResumeMode { get; set; }

    /// <summary>Local time "HH:mm". A start later than the end spans midnight.</summary>
    public string QuietStartLocal { get; set; } = "23:00";

    public string QuietEndLocal { get; set; } = "07:00";

    /// <summary>Minutes without keyboard or mouse input, 5 to 60.</summary>
    public int IdleMinutes { get; set; } = 10;

    public bool PauseOnBattery { get; set; } = true;
    public bool PauseOnFullscreen { get; set; } = true;
    public bool PauseOnGpuBusy { get; set; } = true;
}

/// <summary>The private inputs of one item. Stored only in the queue file, never reported; cleared once the item ends.</summary>
public sealed class OvernightJobPayload
{
    /// <summary>The app that owns the uploads or jobs the request refers to. Omitted: the queue's own id.</summary>
    public string? OwnerAppId { get; set; }

    /// <summary>image_render and video_render.</summary>
    public GenerationJobRequest? Generation { get; set; }

    /// <summary>image_upscale.</summary>
    public UpscaleRequest? Upscale { get; set; }

    /// <summary>video_upscale.</summary>
    public VideoUpscaleRequest? VideoUpscale { get; set; }

    /// <summary>transcription: the audio file to read (read only).</summary>
    public string? AudioPath { get; set; }
}

/// <summary>One queued piece of work. Titles only: no prompt text.</summary>
public sealed class OvernightQueueItem
{
    public string Id { get; set; } = "";

    /// <summary>See <see cref="OvernightJobKinds"/>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>A short label chosen by the user, for example "Render #3". Never the prompt.</summary>
    public string Title { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>See <see cref="OvernightItemStatuses"/>.</summary>
    public string Status { get; set; } = OvernightItemStatuses.Queued;

    /// <summary>Position in the queue; lower runs first.</summary>
    public int OrderIndex { get; set; }

    /// <summary>Key of the private payload in the queue file, or null once it has been purged.</summary>
    public string? PayloadRef { get; set; }

    public int AttemptCount { get; set; }

    /// <summary>How often the item was stopped for a game, the graphics card, an app or the battery and put back.</summary>
    public int ResumeCount { get; set; }

    /// <summary>The job id the host's generation service gave the current attempt.</summary>
    public string? ServiceJobId { get; set; }

    public string? OutputPath { get; set; }
    public string? ErrorCode { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>One line of the Morning Report.</summary>
public sealed class OvernightReportItem
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "";
    public string? OutputPath { get; set; }
    public string? ErrorCode { get; set; }
    public double DurationSeconds { get; set; }
}

/// <summary>Summary of the last overnight run.</summary>
public sealed class OvernightMorningReport
{
    public string RunId { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public int CompletedCount { get; set; }
    public int FailedCount { get; set; }
    public int SkippedCount { get; set; }
    public double TotalRuntimeSeconds { get; set; }

    /// <summary>The finished output folders the items wrote to (for the folder links).</summary>
    public List<string> OutputFolders { get; set; } = new();

    public List<OvernightReportItem> Items { get; set; } = new();

    /// <summary>False until the user dismisses the report.</summary>
    public bool Read { get; set; }
}

/// <summary>The queue file (overnight-queue.json), written only with AtomicFile.</summary>
public sealed class OvernightQueueFile
{
    public int SchemaVersion { get; set; } = 1;
    public OvernightSchedule Schedule { get; set; } = new();
    public List<OvernightQueueItem> Items { get; set; } = new();
    public OvernightMorningReport? LastMorningReport { get; set; }

    /// <summary>Private inputs by <see cref="OvernightQueueItem.PayloadRef"/>.</summary>
    public Dictionary<string, OvernightJobPayload> Payloads { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Answer to overnight.get and to every overnight change. Never carries payloads.</summary>
public sealed class OvernightQueueReport
{
    public OvernightSchedule Schedule { get; set; } = new();
    public List<OvernightQueueItem> Items { get; set; } = new();
    public OvernightMorningReport? LastMorningReport { get; set; }

    /// <summary>See <see cref="OvernightQueueStates"/>.</summary>
    public string State { get; set; } = OvernightQueueStates.Idle;

    /// <summary>See <see cref="OvernightPauseReasons"/>; null when nothing holds the queue.</summary>
    public string? PauseReason { get; set; }

    /// <summary>True only while a job runs and keeps the PC awake.</summary>
    public bool KeepingAwake { get; set; }
}

/// <summary>Payload of overnight.enqueue.</summary>
public sealed class OvernightEnqueueCommand
{
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public OvernightJobPayload Payload { get; set; } = new();
}

/// <summary>Payload of overnight.remove (and other one-item commands).</summary>
public sealed class OvernightItemCommand
{
    public string Id { get; set; } = "";
}

/// <summary>Payload of overnight.reorder: moves one item to a new position among the waiting items (0 is next).</summary>
public sealed class OvernightReorderCommand
{
    public string Id { get; set; } = "";
    public int ToIndex { get; set; }
}

/// <summary>Payload of overnight.pause.</summary>
public sealed class OvernightPauseCommand
{
    /// <summary>True: the running job is stopped too and goes back to the front of the queue.</summary>
    public bool StopCurrent { get; set; }
}
