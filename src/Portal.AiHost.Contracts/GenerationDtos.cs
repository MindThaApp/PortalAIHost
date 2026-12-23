namespace Portal.AiHost.Contracts;

// DTOs for the image and video job routes (api-v1.md section 6, "Image and video jobs"). Wire names are snake_case.
// Every string enumeration is open: clients ignore values they do not know.

/// <summary>Values of the job <c>state</c> field.</summary>
public static class GenerationJobStates
{
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";

    /// <summary>
    /// A cloud video job that waits for the owner: nothing has been sent to the provider and nothing is charged. Only the
    /// Host window can confirm it (an API token cannot); an unconfirmed job expires. Not final.
    /// </summary>
    public const string AwaitingConfirmation = "awaiting_confirmation";

    /// <summary>A video upscale that stopped with its work kept; POST .../resume continues it. Not final.</summary>
    public const string Paused = "paused";

    /// <summary>True for a state that never changes again.</summary>
    public static bool IsFinal(string state) => state is Succeeded or Failed or Cancelled;
}

/// <summary>Values of the job <c>stage</c> field while it runs.</summary>
public static class GenerationStages
{
    public const string Loading = "loading";
    public const string Encoding = "encoding";
    public const string Sampling = "sampling";
    public const string Decoding = "decoding";
    public const string Saving = "saving";
    public const string Converting = "converting";
}

/// <summary>Values of the job <c>paused_reason</c> field (open set: clients show unknown values as a plain pause).</summary>
public static class GenerationPausedReasons
{
    /// <summary>A video job is held while a game or another full-screen program runs (the setting <c>pause_media_jobs_while_gaming</c>).</summary>
    public const string PausedForGame = "paused_for_game";
}

/// <summary>Limits of the job routes (api-v1.md).</summary>
public static class GenerationLimits
{
    public const int MaxPromptChars = 4000;
    public const int MinSide = 64;
    public const int MaxSide = 2048;

    /// <summary>Width and height must be multiples of this.</summary>
    public const int SideMultiple = 16;

    public const int MaxSteps = 150;
    public const int MaxFrames = 241;
    public const int MaxFps = 60;
    public const double MaxCfgScale = 30;

    /// <summary>Any input picture (start, end, mask or reference): file size, side and pixel limits.</summary>
    public const int MaxInputImageBytes = 32 * 1024 * 1024;
    public const int MaxInputSide = 4096;
    public const long MaxInputPixels = 16_000_000;

    /// <summary>Jobs one app may have queued or running at once (all kinds together).</summary>
    public const int MaxOpenJobsPerApp = 8;

    /// <summary>Finished jobs remembered per host; older ones are forgotten (their files stay).</summary>
    public const int MaxRememberedJobs = 200;

    /// <summary>Most reference pictures a request may list (a model's own limit may be lower).</summary>
    public const int MaxReferenceImages = 4;

    /// <summary>Minimum allowed LoRA strength multiplier (0.0 disables the LoRA).</summary>
    public const double MinLoraStrength = 0.0;

    /// <summary>Maximum allowed LoRA strength multiplier.</summary>
    public const double MaxLoraStrength = 2.0;

    /// <summary>Default LoRA strength multiplier when omitted.</summary>
    public const double DefaultLoraStrength = 1.0;

    /// <summary>Most LoRAs a single generation job may apply at once.</summary>
    public const int MaxLorasPerJob = 8;
}

/// <summary>Speed presets for image and video generation jobs (open set).</summary>
public static class GenerationSpeedPresets
{
    /// <summary>Model's default steps, CFG, and no automatic distillation LoRA.</summary>
    public const string Default = "default";

    /// <summary>Adds the matching Lightning distillation LoRA and sets steps and CFG to its documented values.</summary>
    public const string FastLightning = "fast_lightning";
}

/// <summary>One LoRA adapter requested on top of a base image or video model.</summary>
public sealed class GenerationLoraRequest
{
    /// <summary>Full path to a local LoRA file (.safetensors, .ckpt, or .pt).</summary>
    public string Path { get; set; } = "";

    /// <summary>Strength multiplier in [0.0, 2.0]. Omitted: 1.0.</summary>
    public double? Strength { get; set; }

    /// <summary>Base-model family the LoRA targets (e.g. sdxl, qwen-image, wan2.1, wan2.2).</summary>
    public string? BaseFamily { get; set; }

    /// <summary>Optional display label for diagnostics.</summary>
    public string? Name { get; set; }
}

/// <summary>Ids in <c>generation.video_features</c> and in the <c>features</c> of a video model (an open set).</summary>
public static class VideoFeatureNames
{
    /// <summary>Start a clip from a picture (<c>init_image</c>).</summary>
    public const string ImageToVideo = "video.i2v";

    /// <summary>Start and end the clip on given pictures (<c>init_image</c> and <c>end_image</c>).</summary>
    public const string FirstLastFrame = "video.flf2v";

    /// <summary>Continue a finished clip (<c>extend_from</c>); needs an image-to-video model and ffmpeg.</summary>
    public const string Extend = "video.extend";

    /// <summary>Keep a subject from reference pictures (<c>reference_images</c>).</summary>
    public const string Reference = "video.reference";
}

/// <summary>POST /host/image/jobs and POST /host/video/jobs.</summary>
public sealed class GenerationJobRequest
{
    /// <summary>Installed model id. Omitted: the first installed model of the route's kind.</summary>
    public string? Model { get; set; }

    public string Prompt { get; set; } = "";
    public string? NegativePrompt { get; set; }

    /// <summary>Pixels; multiples of 16. Omitted: the model's default.</summary>
    public int? Width { get; set; }
    public int? Height { get; set; }

    public int? Steps { get; set; }

    /// <summary>Omitted or negative: a random seed, reported back in the job.</summary>
    public long? Seed { get; set; }

    public double? CfgScale { get; set; }

    /// <summary>Sampler name of the engine, for example <c>euler</c> or <c>euler_a</c>. Omitted: the model's default.</summary>
    public string? Sampler { get; set; }

    /// <summary>Video only: frame count (the model may round it, for example to 4n+1).</summary>
    public int? Frames { get; set; }

    /// <summary>Video only: frames per second of the clip file.</summary>
    public int? Fps { get; set; }

    /// <summary>
    /// Optional start picture: base64 PNG or JPEG (a <c>data:image/...;base64,</c> prefix is accepted) or the id of this app's picture upload (<c>upl_...</c>, for pictures over the request size limit). Video: the
    /// first frame (image to video). Image: the picture to rework (image to image, see <see cref="Strength"/>).
    /// </summary>
    public string? InitImage { get; set; }

    /// <summary>
    /// The id (<c>upl_...</c>) of this app's finished picture upload, as the start picture. The same as <see cref="InitImage"/> with
    /// an upload id; it is for pictures over the request size limit. Cannot be combined with <see cref="InitImage"/>.
    /// </summary>
    public string? InitUpload { get; set; }

    /// <summary>
    /// Inpaint (image jobs with an <see cref="InitImage"/> only): a PNG of the same size as the start picture, base64 or a
    /// picture upload id. White pixels are repainted, black pixels are kept.
    /// </summary>
    public string? MaskImage { get; set; }

    /// <summary>
    /// With <see cref="MaskImage"/>: <c>original</c> keeps the pixels outside the mask as they are (the default and the only value
    /// this host supports now). Any other value is <c>400 unsupported_parameter</c>.
    /// </summary>
    public string? InpaintMode { get; set; }

    /// <summary>
    /// Video only: the last frame, base64 PNG or JPEG or the id of a picture upload. Needs <see cref="InitImage"/> (or
    /// <see cref="ExtendFrom"/>) and a model with <c>video.flf2v</c>.
    /// </summary>
    public string? EndImage { get; set; }

    /// <summary>
    /// Video only: the id of a finished video job, join or video upload of this app to continue. The host takes its
    /// last frame as the start picture. Cannot be combined with <see cref="InitImage"/>.
    /// </summary>
    public string? ExtendFrom { get; set; }

    /// <summary>With <see cref="ExtendFrom"/>: the result is the old clip followed by the new part (default true, an MP4).</summary>
    public bool? JoinPrevious { get; set; }

    /// <summary>Video only: reference pictures (base64 or upload ids) for a model with <c>video.reference</c>.</summary>
    public List<string>? ReferenceImages { get; set; }

    /// <summary>Image to image: how much of the start picture is replaced, 0 to 1.</summary>
    public double? Strength { get; set; }

    /// <summary>
    /// Video only: the file type of the finished clip, <c>avi</c> (the default, motion JPEG) or <c>mp4</c> (H.264, plays
    /// everywhere). <c>mp4</c> needs ffmpeg on the host (see <see cref="GenerationAvailability.VideoContainers"/>).
    /// </summary>
    public string? Container { get; set; }

    /// <summary>
    /// Video with <c>container: "mp4"</c> only: how the MP4 is encoded (codec, preset, rate). Omitted: H.264 from the
    /// Windows encoder, as before.
    /// </summary>
    public EncodeRequest? Encode { get; set; }

    /// <summary>Optional LoRA adapters applied on top of the base model. Each LoRA's base-model family must match the base model.</summary>
    public List<GenerationLoraRequest>? Loras { get; set; }

    /// <summary>Optional speed preset (see <see cref="GenerationSpeedPresets"/>), e.g. <c>fast_lightning</c>.</summary>
    public string? SpeedPreset { get; set; }

    /// <summary>
    /// Video only: <c>final</c> (the default) or <c>draft</c>. A draft is a quick preview: it caps steps, frames and size (see
    /// <see cref="GenerationPriorities"/>) and is queued ahead of final jobs.
    /// </summary>
    public string? Priority { get; set; }

    /// <summary>Video with <c>container: "mp4"</c> only: seconds cut from the start of the finished clip.</summary>
    public double? TrimStartSeconds { get; set; }

    /// <summary>Video only: <c>auto</c> (default: this PC if the job fits, else the cloud when it is ready), <c>local</c> or <c>cloud</c>.</summary>
    public string? Backend { get; set; }

    /// <summary>Video, cloud backend: refuse the job at submit when its estimated cost is above this many US dollars.</summary>
    public double? MaxCostUsd { get; set; }

    /// <summary>
    /// Optional: a random id the app makes for this job and keeps until it has the answer (16 to 64 characters: letters, digits,
    /// - and _, no user data). Sent again by the same app and device, it returns the job it already made and starts nothing. Only
    /// when <see cref="GenerationAvailability.ClientRef"/> is true; an older Host ignores it.
    /// </summary>
    public string? ClientRef { get; set; }
}

/// <summary>Values of <see cref="GenerationJobRequest.Priority"/> and the caps a draft applies to values the request sets.</summary>
public static class GenerationPriorities
{
    public const string Draft = "draft";
    public const string Final = "final";
    public const int DraftMaxSteps = 12;
    public const int DraftMaxFrames = 33;
    public const int DraftMaxSide = 512;
}

/// <summary>
/// The answer of <c>POST /host/video/jobs?dry_run=true</c>: what the job would do and a rough time, with no job queued.
/// The time comes from a built-in rate, not from a measurement on this PC, so <see cref="Basis"/> says so.
/// </summary>
public sealed class GenerationEstimate
{
    public string Model { get; init; } = "";
    public string Priority { get; init; } = GenerationPriorities.Final;
    public int Width { get; init; }
    public int Height { get; init; }
    public int Steps { get; init; }
    public int Frames { get; init; }
    public int Fps { get; init; }

    /// <summary>Length of the clip after any <c>trim_start_seconds</c>.</summary>
    public double OutputSeconds { get; init; }

    public double? TrimStartSeconds { get; init; }

    /// <summary>Rough seconds of work once the job runs (not counting time in the queue).</summary>
    public double SecondsTotal { get; init; }

    /// <summary><c>built_in_rate</c>: a fixed rate, not measured on this PC.</summary>
    public string Basis { get; init; } = "built_in_rate";

    /// <summary>Video: the backend id the job would use (<c>local</c>, <c>cloud:runpod</c>, <c>cloud:fake</c>).</summary>
    public string? Backend { get; init; }

    /// <summary>Cloud backends only: the rough cost in US dollars (a conservative guess), else null.</summary>
    public double? EstimatedCostUsd { get; init; }

    /// <summary><c>built_in_rate</c> or <c>provider_quote</c>; null when there is no cost.</summary>
    public string? CostBasis { get; init; }
}

/// <summary>Where the work runs, as planned against the memory left on this PC.</summary>
public sealed class GenerationPlanInfo
{
    /// <summary><c>vulkan</c> or <c>cpu</c>.</summary>
    public string Backend { get; set; } = "cpu";

    public long GpuBytes { get; init; }
    public long CpuBytes { get; init; }

    /// <summary>Parts moved off the graphics card to fit: <c>text_encoder</c>, <c>vae</c>, <c>weights</c>.</summary>
    public List<string> OnCpu { get; set; } = [];
}

/// <summary>The finished file of a job.</summary>
public sealed class GenerationResultInfo
{
    /// <summary>Path of GET .../result, relative to the host's base URL.</summary>
    public string Url { get; set; } = "";

    public string ContentType { get; set; } = "";
    public string FileName { get; set; } = "";
    public long Bytes { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>Video only.</summary>
    public int? Frames { get; init; }

    public long Seed { get; init; }

    /// <summary>Video extended with <c>join_previous</c>: true when the file is the old clip followed by the new part.</summary>
    public bool? Joined { get; init; }
}

/// <summary>GET /host/{kind}/jobs/{id} (also the answer of POST and DELETE).</summary>
public sealed class GenerationJob
{
    public string Id { get; set; } = "";
    public string Object { get; set; } = "generation.job";

    /// <summary><c>image</c> or <c>video</c>.</summary>
    public string Kind { get; set; } = "";

    public string Model { get; set; } = "";

    /// <summary>Video jobs made with <c>extend_from</c>: the id of the clip that was extended.</summary>
    public string? ExtendFrom { get; set; }

    /// <summary>See <see cref="GenerationJobStates"/>.</summary>
    public string State { get; set; } = GenerationJobStates.Queued;

    /// <summary>While running, see <see cref="GenerationStages"/>.</summary>
    public string? Stage { get; set; }

    /// <summary>0 to 1 over the whole job.</summary>
    public double Progress { get; init; }

    public int? Step { get; init; }
    public int? Steps { get; init; }

    /// <summary>While queued: 1 is next.</summary>
    public int? QueuePosition { get; init; }

    /// <summary>
    /// Why a job is held or stopped (a short stable word such as engine_error, see <see cref="GenerationPausedReasons"/>): a video
    /// upscale in state <c>paused</c>, or a video job still <c>queued</c> while a game runs.
    /// </summary>
    public string? PausedReason { get; init; }

    /// <summary>Video upscale: frames and segments finished and in all (zero until the clip has been probed).</summary>
    public long? FramesDone { get; init; }
    public long? FramesTotal { get; init; }
    public int? SegmentsDone { get; init; }
    public int? SegmentsTotal { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>Path of GET .../preview while a preview picture exists, else null.</summary>
    public string? PreviewUrl { get; set; }

    public GenerationPlanInfo? Plan { get; set; }
    public GenerationResultInfo? Result { get; set; }

    /// <summary>Set when the state is failed (or cancelled by the host): the same body as an API error.</summary>
    public ApiErrorBody? Error { get; set; }

    /// <summary>Video: the backend that ran or will run the job (<c>local</c>, <c>cloud:runpod</c>, <c>cloud:fake</c>).</summary>
    public string? Backend { get; set; }

    /// <summary>Cloud jobs: the provider's own state word (IN_QUEUE, IN_PROGRESS, COMPLETED ...).</summary>
    public string? CloudState { get; set; }

    /// <summary>Cloud jobs: about what the job has cost so far, in US dollars. An estimate of this Host, not the provider's bill.</summary>
    public double? CostSoFarUsd { get; set; }

    /// <summary>True with <see cref="CostSoFarUsd"/>: show the amount as an estimate.</summary>
    public bool? CostIsEstimate { get; set; }

    /// <summary>Cloud jobs: the price shown to the owner before the job is sent, in US dollars (the same figure the confirmation carries).</summary>
    public double? EstimateUsd { get; set; }

    /// <summary>Cloud jobs in state <c>awaiting_confirmation</c>: when the job expires if nobody confirms it.</summary>
    public DateTimeOffset? ConfirmExpiresAt { get; set; }

    /// <summary>A failed or stopped cloud job: the honest cause, see <see cref="CloudFailureReasons"/>.</summary>
    public string? Reason { get; set; }

    /// <summary>When a fallback ran instead of the requested model, the model that was originally requested or tried first.</summary>
    public string? FallbackFromModel { get; set; }

    /// <summary>Short stable reason why a fallback occurred (for example <c>backend_unavailable</c> or <c>insufficient_memory</c>).</summary>
    public string? FallbackReason { get; set; }

    /// <summary>The <c>client_ref</c> the job was made with, else null. Only the app and device that sent it ever see it.</summary>
    public string? ClientRef { get; set; }
}

/// <summary>The <c>generation</c> section of /host/status and /host/capabilities.</summary>
public sealed class GenerationAvailability
{
    /// <summary>True when the engine is installed and an available image model is installed.</summary>
    public bool Image { get; init; }

    /// <summary>True when the engine is installed and an available video model is installed.</summary>
    public bool Video { get; init; }

    /// <summary>Jobs waiting in the queue on this host (every app).</summary>
    public int Queued { get; init; }

    /// <summary>Jobs running now (at most one).</summary>
    public int Running { get; init; }

    /// <summary>Why a kind is or is not available (additive; older hosts leave it out). The booleans above stay as they were.</summary>
    public GenerationDetail? Detail { get; init; }

    /// <summary>Video file types a job may ask for in <c>container</c>. Present while a video model can run.</summary>
    public List<string>? VideoContainers { get; init; }

    /// <summary>True when POST /host/video/joins is available (ffmpeg is installed and a video model can run).</summary>
    public bool VideoJoins { get; init; }

    /// <summary>
    /// What at least one installed, runnable video model can do, as <see cref="VideoFeatureNames"/> ids (video.i2v,
    /// video.flf2v, video.extend, video.reference). Present while a video model can run.
    /// </summary>
    public List<string>? VideoFeatures { get; init; }

    /// <summary>True when image jobs take <c>init_upload</c> (additive; older hosts leave it out). Set while the image kind can run.</summary>
    public bool InitUpload { get; init; }

    /// <summary>True when image jobs take <c>mask_image</c> with <c>inpaint_mode</c> (additive).</summary>
    public bool Inpaint { get; init; }

    /// <summary>True when <c>inpaint_mode: "fill"</c> is accepted. Always false for now: only <c>original</c> works (additive).</summary>
    public bool InpaintFill { get; init; }

    /// <summary>True when image and video jobs take <c>client_ref</c> (additive; older hosts leave it out and would start a second job).</summary>
    public bool ClientRef { get; init; }

    /// <summary>With <see cref="ClientRef"/>: for how many hours after a job ended its ref still returns it.</summary>
    public int? ClientRefHours { get; init; }

    /// <summary>With <see cref="ClientRef"/>: for how many days a used ref is known. After <see cref="ClientRefHours"/> it is refused, never started again.</summary>
    public int? ClientRefDays { get; init; }

    /// <summary>True when GET /host/media/encoders and the <c>encode</c> object are available (ffmpeg is installed).</summary>
    public bool MediaEncoders { get; init; }

    /// <summary>Image upscaling: availability, reason and tiers.</summary>
    public UpscaleAvailability? Upscale { get; init; }

    /// <summary>Music creation (additive, apps on this PC only; older Hosts leave it out).</summary>
    public MusicCapability? Music { get; set; }

    /// <summary>Stem separation (additive, apps on this PC only; older Hosts leave it out).</summary>
    public MusicCapability? Stems { get; set; }
}

/// <summary>Values of <see cref="GenerationDetail"/>. The set is open: clients ignore values they do not know.</summary>
public static class GenerationDetailStates
{
    /// <summary>Engine and a model are installed and no job is running.</summary>
    public const string Ready = "ready";

    /// <summary>Engine and a model are installed and a job is running now; new jobs wait in the queue.</summary>
    public const string Busy = "busy";

    /// <summary>The engine is installed but no usable model of this kind is.</summary>
    public const string NoModel = "no_model";

    /// <summary>The image and video engine is not installed on this PC.</summary>
    public const string NoEngine = "no_engine";

    /// <summary>Music and stems: the engine failed to answer when asked what it has (the Host log says why).</summary>
    public const string WorkerError = "worker_error";
}

/// <summary><c>generation.detail</c>: one state per kind, see <see cref="GenerationDetailStates"/>.</summary>
public sealed class GenerationDetail
{
    public string Image { get; init; } = GenerationDetailStates.NoEngine;
    public string Video { get; init; } = GenerationDetailStates.NoEngine;

    /// <summary>Additive: the same value as <c>generation.music.detail</c> (apps on this PC).</summary>
    public string? Music { get; set; }

    /// <summary>Additive: the same value as <c>generation.stems.detail</c> (apps on this PC).</summary>
    public string? Stems { get; set; }
}

/// <summary>GET /host/image/models and /host/video/models: the installed models of that kind.</summary>
public sealed class GenerationModelList
{
    public string Object { get; set; } = "list";
    public List<GenerationModelInfo> Data { get; set; } = [];
}

/// <summary>One installed image or video model.</summary>
public sealed class GenerationModelInfo
{
    /// <summary>Pass this as <c>model</c> when creating a job.</summary>
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";

    /// <summary>Category id (see ModelCategories): image or video.</summary>
    public string Category { get; set; } = "";
    public string Kind { get; set; } = "";

    /// <summary>Family the engine runs, for example sd1.5, sdxl, flux or wan.</summary>
    public string Family { get; set; } = "";

    /// <summary>Total size of the model's files on disk.</summary>
    public long SizeBytes { get; set; }

    /// <summary>True when a job with this model's default settings fits this PC's memory budget now (ignoring other jobs).</summary>
    public bool FitsThisPc { get; set; }

    /// <summary><see cref="FitLevels"/> value (yes, tight, no, unknown). Additive; the boolean above keeps its meaning.</summary>
    public string? FitsThisPcLevel { get; set; }

    /// <summary><see cref="FitReasons"/> code for the level; omitted when it fits.</summary>
    public string? FitsThisPcReason { get; set; }

    /// <summary>True when the engine can run this model. A model that is not runnable is listed but jobs with it are refused.</summary>
    public bool Runnable { get; set; }

    /// <summary>True for the model a job uses when it names none.</summary>
    public bool Default { get; set; }

    /// <summary>Video models: what this model can do (<see cref="VideoFeatureNames"/>). Null for image models.</summary>
    public List<string>? Features { get; set; }

    /// <summary>Video models: how many reference pictures a job may give (0 when the model takes none).</summary>
    public int? MaxReferenceImages { get; set; }
}

/// <summary>GET /host/{kind}/jobs: the calling app's jobs of that kind, newest first.</summary>
public sealed class GenerationJobList
{
    public string Object { get; set; } = "list";
    public List<GenerationJob> Data { get; set; } = [];
}

/// <summary>Values of <see cref="GenerationJobRequest.Container"/>.</summary>
public static class GenerationContainers
{
    public const string Avi = "avi";
    public const string Mp4 = "mp4";
}

/// <summary>Limits of POST /host/video/joins (api-v1.md).</summary>
public static class VideoJoinLimits
{
    public const int MaxClips = 20;
    public const int MaxAudioTracks = 4;
    public const double MaxCrossfadeSeconds = 5;

    /// <summary>Joins one app may have queued or running at once.</summary>
    public const int MaxOpenJoinsPerApp = 2;
}

/// <summary>The change after one clip of a join: <c>cut</c>, or <c>crossfade</c> of <c>seconds</c>.</summary>
public sealed class VideoJoinTransition
{
    /// <summary><c>cut</c> (default) or <c>crossfade</c>.</summary>
    public string Kind { get; set; } = "cut";

    /// <summary>Crossfade length in seconds (0.05 to 5, and at most half of the shorter clip). Default 0.5.</summary>
    public double? Seconds { get; set; }
}

/// <summary>
/// One soundtrack of a join. Exactly one source: a finished speech job of this app (<c>speech_job</c>) or the audio
/// bytes themselves (<c>data_base64</c>, WAV or MP3, small: the request is limited in size).
/// </summary>
public sealed class VideoJoinAudio
{
    public string? SpeechJob { get; set; }
    public string? DataBase64 { get; set; }

    /// <summary><c>music</c> (default) or <c>voice</c>.</summary>
    public string? Role { get; set; }

    /// <summary>0 to 2, default 1.</summary>
    public double? Volume { get; set; }

    /// <summary>Seconds into the video where the track starts, default 0.</summary>
    public double? StartSeconds { get; set; }
}

/// <summary>POST /host/video/joins.</summary>
public sealed class VideoJoinRequest
{
    /// <summary>
    /// The clips in order, 1 to 20. Each is the id of a finished video job of this app, or the file name of a clip in
    /// the host's own video folder (a name only, no folders). Never a path.
    /// </summary>
    public List<string> Clips { get; set; } = [];

    /// <summary>
    /// Omitted: cuts. One entry: used between every two clips. Otherwise one entry per gap (clips minus one).
    /// </summary>
    public List<VideoJoinTransition>? Transitions { get; set; }

    public List<VideoJoinAudio>? Audio { get; set; }

    /// <summary>With both music and voice tracks: the music sinks while the voice speaks.</summary>
    public bool? Duck { get; set; }

    /// <summary>How the joined MP4 is encoded. Omitted: H.264 from the Windows encoder, as before.</summary>
    public EncodeRequest? Encode { get; set; }
}

/// <summary>Values of <see cref="EncodeRequest"/> (api-v1.md, "Encode settings").</summary>
public static class EncodeValues
{
    public const string H264 = "h264";
    public const string Hevc = "hevc";
    public const string Av1 = "av1";
    public const string Vp9 = "vp9";
    public const string Auto = "auto";

    public const string Fast = "fast";
    public const string Balanced = "balanced";
    public const string Best = "best";

    public const string Quality = "quality";
    public const string Bitrate = "bitrate";

    /// <summary>Largest bitrate a request may ask for, in kbit/s.</summary>
    public const int MaxKbps = 200_000;
}

/// <summary>The <c>encode</c> object of an MP4 video job or a join.</summary>
public sealed class EncodeRequest
{
    /// <summary><c>h264</c> (default), <c>hevc</c> or <c>av1</c>. (<c>vp9</c> is WebM only and is refused for MP4.)</summary>
    public string? Codec { get; set; }

    /// <summary><c>fast</c>, <c>balanced</c> (default) or <c>best</c>.</summary>
    public string? Preset { get; set; }

    /// <summary><c>quality</c> (default) or <c>bitrate</c>.</summary>
    public string? Mode { get; set; }

    /// <summary>Quality mode: 0 to 100, higher is better. Omitted: the preset's own value.</summary>
    public int? Quality { get; set; }

    /// <summary>Bitrate mode: the target in kbit/s (required there).</summary>
    public int? BitrateKbps { get; set; }
}

/// <summary>One encoder that passed the test encode on this PC.</summary>
public sealed class MediaEncoder
{
    public string Id { get; init; } = "";
    public string Codec { get; init; } = "";
    public bool Hardware { get; init; }

    /// <summary><c>AMD</c>, <c>NVIDIA</c>, <c>Intel</c>, <c>Windows</c> or <c>software</c>.</summary>
    public string Vendor { get; init; } = "";

    /// <summary>The <c>mode</c> values the encoder supports: <c>quality</c>, <c>bitrate</c>.</summary>
    public List<string> Modes { get; init; } = [];
}

/// <summary>GET /host/media/encoders.</summary>
public sealed class MediaEncoderList
{
    public string Object { get; init; } = "list";
    public List<MediaEncoder> Data { get; init; } = [];

    /// <summary>The encoder <c>codec</c> "auto" uses, per codec (only codecs this PC can encode).</summary>
    public Dictionary<string, string> Auto { get; init; } = [];
}

/// <summary>POST /host/uploads (the answer) and GET /host/uploads/{id}: the record of one upload, never its content.</summary>
public sealed class UploadInfo
{
    /// <summary><c>upl_</c> and 32 hex digits.</summary>
    public string Id { get; set; } = "";

    public string Object { get; set; } = "upload";

    /// <summary>Size of the stored file.</summary>
    public long Bytes { get; set; }

    public string ContentType { get; set; } = "";

    /// <summary>UTC. Moves forward each time a job uses the upload.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Additive, audio uploads only: the length in seconds.</summary>
    public double? DurationS { get; set; }
}

/// <summary>Values of <see cref="GenerationJob.Reason"/> for cloud jobs.</summary>
public static class CloudFailureReasons
{
    public const string NoKey = "no_key";
    public const string NoEndpoint = "no_endpoint";
    public const string Cap = "cap";
    public const string ProviderFailed = "provider_failed";
    public const string TimedOut = "timed_out";

    /// <summary>The owner did not confirm the shown price in time; nothing was sent to the provider and nothing was charged.</summary>
    public const string ConfirmationExpired = "confirmation_expired";

    /// <summary>The provider, the price or the cap changed after the owner confirmed; nothing was sent and nothing was charged. Submit again to confirm the new price.</summary>
    public const string ConfirmationStale = "confirmation_stale";
    public const string Cancelled = "cancelled";

    /// <summary>The cancel call to the provider failed: the remote job may still run and bill. The owner must check the provider.</summary>
    public const string CancelFailed = "cancel_failed";

    /// <summary>The Host stopped while the job was at the provider and could not learn how it ended: it may have run and been charged. The owner checks the provider.</summary>
    public const string UnknownAtProvider = "unknown_at_provider";

    /// <summary>The spend record could not be read or saved, so the caps cannot be enforced and nothing was sent.</summary>
    public const string LedgerUnavailable = "ledger_unavailable";
    public const string Disabled = "disabled";
    public const string NoWorkflow = "no_workflow";
}

/// <summary>Values of <see cref="GenerationJobRequest.Backend"/>.</summary>
public static class VideoBackendChoices
{
    public const string Auto = "auto";
    public const string Local = "local";
    public const string Cloud = "cloud";
}

/// <summary>Where a video job can run, one entry of <c>video.backends</c> in /host/capabilities.</summary>
public sealed class VideoBackendInfo
{
    /// <summary><c>local</c>, <c>cloud:runpod</c> or <c>cloud:fake</c>.</summary>
    public string Id { get; init; } = "";

    public bool Available { get; init; }

    /// <summary>Why it is not available (a short stable word such as no_key, cap, disabled); null while available.</summary>
    public string? Reason { get; init; }

    public double? PricePerGpuSecondUsd { get; init; }
    public int MaxFrames { get; init; }
    public int MaxSide { get; init; }
}

/// <summary>The <c>video</c> section of /host/capabilities.</summary>
public sealed class VideoCapabilities
{
    public List<VideoBackendInfo> Backends { get; init; } = [];

    /// <summary>Personal build with a cloud backend: US dollars spent on cloud renders this UTC month (the host's own ledger; a render that was cancelled or hit a cap counts what it used). Omitted otherwise.</summary>
    public double? SpentThisMonthUsd { get; init; }

    /// <summary>The first day of that month (<c>yyyy-MM-01</c>, UTC); present with <c>spent_this_month_usd</c>.</summary>
    public string? MonthStart { get; init; }
}
