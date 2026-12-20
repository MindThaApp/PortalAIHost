namespace Portal.AiHost.Contracts;

/// <summary>API version and fixed identifiers (api-v1.md sections 1, 2, 6).</summary>
/// <summary>Folder names shared by the host and the window.</summary>
public static class HostFolders
{
    /// <summary>Subfolder the host creates (and marks) inside a models folder the user picked.</summary>
    public const string ModelsSubfolder = "Portal AI Host Models";
}

public static class ApiInfo
{
    public const string ApiVersion = "1";
    public const string ServiceName = "portal-ai-host";
    public const string DefaultHost = "127.0.0.1";
    public const int DefaultPort = 41870;
    public const string UrlOverrideEnvironmentVariable = "PORTAL_AI_HOST_URL";
    public const string TokenPrefix = "pah_";
    public const string ProtocolScheme = "portal-ai-host";
}

/// <summary>Request and response header names (api-v1.md section 4).</summary>
public static class HeaderNames
{
    public const string Authorization = "Authorization";
    public const string Priority = "X-Portal-Priority";
    public const string DeadlineMs = "X-Portal-Deadline-Ms";
    public const string Load = "X-Portal-Load";
    public const string ClientRequestId = "X-Portal-Client-Request-Id";
    public const string RequestId = "X-Portal-Request-Id";
    public const string QueueMs = "X-Portal-Queue-Ms";
    public const string Model = "X-Portal-Model";
    public const string CapabilitiesRevision = "X-Portal-Capabilities-Revision";

    /// <summary>Asks for a smaller working context for this request; clamped, never an error.</summary>
    public const string ContextTokens = "X-Portal-Context-Tokens";

    /// <summary>"1": never send this request to the paired PC (client mode); refused with 409 remote_route_refused instead.</summary>
    public const string LocalOnly = "X-Portal-Local-Only";

    /// <summary>Optional explicit peer host backend id to route a request to (must be paired).</summary>
    public const string PeerHost = "X-Portal-Peer-Host";
    public const string RetryAfter = "Retry-After";
}

/// <summary>
/// Optional host behaviours listed in <c>host_features</c> of /host/capabilities. Open strings: a client ignores names it
/// does not know, and a missing name (or a missing list on an older host) means the behaviour is absent.
/// </summary>
public static class HostFeatureNames
{
    /// <summary>The host honours <see cref="HeaderNames.LocalOnly"/>.</summary>
    public const string LocalOnlyHeader = "local_only_header";

    /// <summary>Vision multimodal projector (--mmproj) support is enabled.</summary>
    public const string VisionProjector = "vision_mmproj";

    /// <summary>Tool calling and JSON schema / GBNF grammar output (--jinja, --grammar) are enabled.</summary>
    public const string ToolCallingGrammar = "tool_calling_grammar";

    /// <summary>Document reranking endpoint (/v1/rerank) is enabled.</summary>
    public const string Rerank = "rerank";

    /// <summary>Multi-model router mode (--models-dir) is enabled.</summary>
    public const string RouterMode = "router_mode";

    /// <summary>Speculative decoding with a draft model (--model-draft) is enabled.</summary>
    public const string SpeculativeDecoding = "speculative_decoding";
}

/// <summary>What a tool token may call (docs/design/tool-tokens.md). Read-only status routes are always allowed.</summary>
public static class ToolScopes
{
    public const string Chat = "chat";
    public const string Embeddings = "embeddings";
    public const string Images = "images";
    public const string Video = "video";
    public const string Speech = "speech";

    public static IReadOnlyList<string> All { get; } = [Chat, Embeddings, Images, Video, Speech];

    public static bool IsValid(string? scope) => scope is Chat or Embeddings or Images or Video or Speech;
}

/// <summary>
/// What a paired device may use (docs/client-mode-v1.md 5.7, "Capabilities"). Every capability is allowed until the owner
/// switches it off; a device stores the ones switched off. Which route needs which capability is decided in one place,
/// <c>Portal.AiHost.Core.Api.RouteCapabilities</c>.
/// </summary>
public static class DeviceCapabilities
{
    public const string Chat = "chat";
    public const string Embeddings = "embeddings";
    public const string Images = "images";
    public const string Video = "video";
    public const string Voice = "voice";

    public static IReadOnlyList<string> All { get; } = [Chat, Embeddings, Images, Video, Voice];

    public static bool IsValid(string? capability) => capability is Chat or Embeddings or Images or Video or Voice;
}

/// <summary>Values of <see cref="HeaderNames.Priority"/>.</summary>
public static class PriorityValues
{
    public const string Interactive = "interactive";
    public const string Batch = "batch";
}

/// <summary>Values of <see cref="HeaderNames.Load"/>.</summary>
public static class LoadBehaviorValues
{
    public const string Wait = "wait";
    public const string Fail = "fail";
}

/// <summary>Numeric limits stated in api-v1.md.</summary>
public static class ApiLimits
{
    public const int MinDeadlineMs = 1000;
    public const int MaxDeadlineMs = 3_600_000;
    public const int DefaultInteractiveDeadlineMs = 120_000;
    public const int DefaultBatchDeadlineMs = 1_800_000;
    public const int MaxRequestBytes = 4 * 1024 * 1024;

    /// <summary>Body limit of POST /v1/chat/completions: room for base64 pictures (see <see cref="MaxImageBytes"/>).</summary>
    public const int MaxChatRequestBytes = 48 * 1024 * 1024;

    /// <summary>Largest picture in a chat message, after base64 decoding.</summary>
    public const int MaxImageBytes = 8 * 1024 * 1024;

    /// <summary>Most pictures one chat request may carry.</summary>
    public const int MaxImagesPerRequest = 4;

    /// <summary>The body limit that applies to a request: the larger chat limit for POST /v1/chat/completions, else the general one.</summary>
    public static int BodyLimitFor(string method, string? path, int general, int chat) =>
        string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(path?.TrimEnd('/'), Routes.ChatCompletions, StringComparison.Ordinal)
            ? Math.Max(general, chat)
            : general;
    public const int MaxQueuedPerApp = 8;
    public const int MaxClientRequestIdLength = 64;
    public const int AuthWaitMsDefault = 25_000;
    public const int AuthRequestLifetimeMinutes = 10;
    public const int AuthRequestsPerHourPerApp = 10;
    public const int DeniedCooldownHours = 24;
    public const int ProgressCommentIntervalSeconds = 5;
}

/// <summary>
/// Model kinds. Open strings so a host or client ignores kinds it does not know
/// (a speech kind can be added later without a contract change).
/// </summary>
public static class ModelKinds
{
    public const string Chat = "chat";
    public const string Embedding = "embedding";
    public const string Transcription = "transcription";
    public const string Voice = "voice";

    /// <summary>Still pictures from a text prompt (generation engine, <see cref="Routes.ImageJobs"/>).</summary>
    public const string Image = "image";

    /// <summary>Short clips from a text prompt or a start picture (generation engine, <see cref="Routes.VideoJobs"/>).</summary>
    public const string Video = "video";

    /// <summary>Low-Rank Adaptation weights applied on top of a compatible image or video base model.</summary>
    public const string Lora = "lora";
}

/// <summary>
/// Use-case categories the Models page groups by. Open strings: a catalogue or host may send an id this build does not
/// know, which then shows under <see cref="Other"/>. <see cref="Resolve"/> falls back to the model kind.
/// </summary>
public static class ModelCategories
{
    public const string Chat = "chat";
    public const string Coding = "coding";
    public const string Reasoning = "reasoning";
    public const string Vision = "vision";
    public const string Search = "search";
    public const string Image = "image";
    public const string Video = "video";
    public const string Lora = "lora";
    public const string Speech = "speech";
    public const string Other = "other";

    /// <summary>Display order of the known categories.</summary>
    public static IReadOnlyList<string> Ordered { get; } =
        [Chat, Coding, Reasoning, Vision, Search, Image, Video, Lora, Speech, Other];

    /// <summary>Category for a model kind when the catalogue gives none.</summary>
    public static string FromKind(string? kind) => kind switch
    {
        ModelKinds.Chat => Chat,
        ModelKinds.Embedding => Search,
        ModelKinds.Transcription => Speech,
        ModelKinds.Voice => Speech,
        "speech" => Speech,
        "image" => Image,
        "video" => Video,
        ModelKinds.Lora => Lora,
        _ => Other,
    };

    /// <summary>The catalogue category when it is a known id, otherwise the one derived from the kind.</summary>
    public static string Resolve(string? category, string? kind)
    {
        var c = category?.Trim().ToLowerInvariant();
        return c is { Length: > 0 } && Ordered.Contains(c) ? c : FromKind(kind);
    }
}

/// <summary>
/// The second concurrent engine slot of a kind. A slot is named by its key: the kind itself for the first slot (the PC's
/// own model lives there) and the kind plus ".2" for the second, which only a device with Model control fills.
/// </summary>
public static class ModelSlots
{
    public const string SecondSuffix = ".2";

    public static string Second(string kind) => kind + SecondSuffix;

    public static bool IsSecond(string key) => key.EndsWith(SecondSuffix, StringComparison.Ordinal);

    /// <summary>The model kind of a slot key ("chat.2" is "chat").</summary>
    public static string KindOf(string key) => IsSecond(key) ? key[..^SecondSuffix.Length] : key;
}

/// <summary>Engine kinds. Open strings, see <see cref="ModelKinds"/>.</summary>
public static class EngineKinds
{
    public const string LlamaServer = "llama-server";
    public const string WhisperServer = "whisper-server";

    /// <summary>Image and video generation (model kinds image and video), served by the bundled stable-diffusion.cpp runtime.</summary>
    public const string StableDiffusionCpp = "stable-diffusion-cpp";
    public const string VoiceServer = "voice-server";
}

/// <summary>Model names clients may send in the request model field.</summary>
public static class ModelAliases
{
    public const string DefaultChat = "default";
    public const string DefaultEmbedding = "default-embedding";
}

/// <summary>Values of the /host/status state field.</summary>
public static class HostStates
{
    public const string Ready = "ready";
    public const string Busy = "busy";
    public const string Loading = "loading";
    public const string Idle = "idle";
    public const string NoModel = "no_model";
    public const string Downloading = "downloading";
    public const string Error = "error";
}

/// <summary>Values of the per-kind model state field.</summary>
public static class ModelStates
{
    public const string Unloaded = "unloaded";
    public const string Loading = "loading";
    public const string Loaded = "loaded";
    public const string Failed = "failed";
    public const string NotInstalled = "not_installed";
}

/// <summary>Values of the access-request status field.</summary>
public static class AuthStatuses
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Denied = "denied";
    public const string Expired = "expired";
    public const string Claimed = "claimed";
}

/// <summary>Chat roles.</summary>
public static class ChatRoles
{
    public const string System = "system";
    public const string User = "user";
    public const string Assistant = "assistant";
    public const string Tool = "tool";
}

/// <summary>Chat finish reasons.</summary>
public static class FinishReasons
{
    public const string Stop = "stop";
    public const string Length = "length";
    public const string ToolCalls = "tool_calls";
}

/// <summary>Reasons a capabilities section is unavailable.</summary>
public static class UnavailableReasons
{
    public const string NoModel = "no_model";
    public const string InsufficientMemory = "insufficient_memory";
    public const string Disabled = "disabled";
}

/// <summary>Phases reported in deadline_exceeded details.</summary>
public static class DeadlinePhases
{
    public const string Queued = "queued";
    public const string Loading = "loading";
    public const string Generating = "generating";
}

/// <summary>Event names of the ": portal {...}" SSE comment lines.</summary>
public static class ProgressEvents
{
    public const string Queued = "queued";
    public const string Loading = "loading";
    public const string Started = "started";
    public const string CommentPrefix = ": portal ";
}

/// <summary>Endpoint names listed in /host/capabilities.</summary>
public static class EndpointNames
{
    public const string ChatCompletions = "chat.completions";
    public const string Embeddings = "embeddings";
    public const string Rerank = "rerank";
    public const string Models = "models";
    public const string Tokenize = "tokenize";
    public const string Warmup = "warmup";
    public const string Performance = "performance";
    public const string EaseOff = "ease-off";
    public const string Health = "health";

    /// <summary>Listed while an image model can run (POST /host/image/jobs).</summary>
    public const string ImageJobs = "image.jobs";

    /// <summary>Listed while a video model can run (POST /host/video/jobs).</summary>
    public const string VideoJobs = "video.jobs";

    /// <summary>Listed while the host can answer it, even with no video model installed: GET /host/video/fit, which catalogue video models fit this PC.</summary>
    public const string VideoFit = "video.fit";

    /// <summary>Listed while ffmpeg is installed and a video model can run (POST /host/video/joins).</summary>
    public const string VideoJoins = "video.joins";

    /// <summary>Listed while an upscale model and the helper are installed (POST /host/image/upscales).</summary>
    public const string ImageUpscales = "image.upscales";

    /// <summary>Listed while ffmpeg, the upscale helper and an upscale model are installed (POST /host/video/upscales).</summary>
    public const string VideoUpscales = "video.upscales";

    /// <summary>Listed while ffmpeg is installed (GET /host/media/encoders and the <c>encode</c> object).</summary>
    public const string MediaEncoders = "media.encoders";
    /// <summary>Always listed: GET /v1/events/feed, a titles-only read of recent host jobs and the GPU pause (loopback apps and paired devices).</summary>
    public const string EventsFeed = "events.feed";

    /// <summary>Always listed: GET /host/models/loaded, the GPU budget and the models resident now (ids, names and bytes only).</summary>
    public const string LoadedModels = "models.loaded";

    /// <summary>
    /// Listed while capability negotiation is there: POST /host/models/negotiate, GET and DELETE
    /// /host/models/negotiate/{id}, POST /host/models/negotiate/{id}/download (docs/specs/model-negotiation.md).
    /// </summary>
    public const string ModelsNegotiate = "models.negotiate";

    /// <summary>Listed with <see cref="ModelsNegotiate"/>: GET /host/models/leases, DELETE /host/models/leases/{id} and its heartbeat.</summary>
    public const string ModelLeases = "models.leases";

    /// <summary>Listed while the job routes are there: GET /host/inbox, the caller's own jobs across kinds (titles only).</summary>
    public const string Inbox = "inbox";

    /// <summary>Listed while uploads work (POST /host/uploads; this PC's own apps only in v1).</summary>
    public const string Uploads = "uploads";
    public const string Voices = "voices";
    public const string Speech = "speech";

    /// <summary>Listed while the vision helper, ffmpeg and both face models are installed (POST /host/faces/analyse, GET /host/vision/models).</summary>
    public const string FacesAnalyse = "faces.analyse";

    /// <summary>Listed while the vision helper, ffmpeg and the embedding model are installed (POST /host/vision/embed).</summary>
    public const string VisionEmbed = "vision.embed";

    /// <summary>Listed while a caption model is installed (POST /host/vision/caption).</summary>
    public const string VisionCaption = "vision.caption";

    /// <summary>Listed while an OCR model is installed (POST /host/vision/ocr).</summary>
    public const string VisionOcr = "vision.ocr";

    /// <summary>Listed while music creation is available (POST /host/music/jobs; apps on this PC only).</summary>
    public const string MusicJobs = "music.jobs";

    /// <summary>Listed while stem separation is available (POST /host/stems/jobs; apps on this PC only).</summary>
    public const string StemsJobs = "stems.jobs";
}

/// <summary>Route paths.</summary>
public static class Routes
{
    public const string Ping = "/host/ping";
    public const string Status = "/host/status";
    public const string Capabilities = "/host/capabilities";
    public const string Backends = "/host/backends";
    public const string Performance = "/host/performance";
    public const string EaseOff = "/host/ease-off";

    // Model control (paired devices with the grant only; docs/client-mode-v1.md section 4.7).
    public const string DeviceModels = "/host/models";
    public const string DeviceModelLoad = "/host/models/load";
    public const string DeviceModelUnload = "/host/models/unload";
    public const string DevicePlacement = "/host/placement";

    /// <summary>GET: the GPU budget and the models resident now. Read-only status: ids, names, states and bytes, never prompts or paths.</summary>
    public const string LoadedModels = "/host/models/loaded";

    /// <summary>
    /// POST: capability negotiation (docs/specs/model-negotiation.md 2.4). GET and DELETE <c>/{id}</c> poll and cancel,
    /// POST <c>/{id}/download</c> sends the user's consent. Bound to the calling app (and device).
    /// </summary>
    public const string ModelsNegotiate = "/host/models/negotiate";

    /// <summary>GET: the caller's own model leases. DELETE <c>/{id}</c> releases one, POST <c>/{id}/heartbeat</c> renews it.</summary>
    public const string ModelLeases = "/host/models/leases";
    public const string Health = "/host/health";
    public const string Warmup = "/host/warmup";
    public const string Tokenize = "/host/tokenize";
    public const string AuthRequests = "/host/auth/requests";
    public const string AuthToken = "/host/auth/token";

    /// <summary>GET: the caller's own jobs across kinds, newest first, titles only (api-v1.md, "Inbox").</summary>
    public const string Inbox = "/host/inbox";

    /// <summary>GET: titles-only feed of recent host jobs and the GPU pause.</summary>
    public const string EventsFeed = "/v1/events/feed";
    public const string Models = "/v1/models";
    public const string ChatCompletions = "/v1/chat/completions";
    public const string Embeddings = "/v1/embeddings";
    public const string Rerank = "/v1/rerank";
    public const string AudioTranscriptions = "/v1/audio/transcriptions";

    // Generation jobs (api-v1.md section 6, "Image and video jobs"): POST creates, GET /{id} reads, DELETE /{id} cancels,
    // GET /{id}/result and /{id}/preview return the file.
    public const string ImageJobs = "/host/image/jobs";
    public const string VideoJobs = "/host/video/jobs";

    /// <summary>Which catalogue video models fit this PC (GET).</summary>
    public const string VideoFit = "/host/video/fit";

    // Joins: POST creates, GET /{id}, DELETE /{id}, GET /{id}/result like a job; GET /host/video/jobs/{id}/last-frame
    // (and /host/video/joins/{id}/last-frame) returns the last picture as PNG.
    public const string VideoJoins = "/host/video/joins";

    public const string ImageUpscales = "/host/image/upscales";

    public const string VideoUpscales = "/host/video/upscales";

    /// <summary>GET: the encoders that passed the test encode on this PC.</summary>
    public const string MediaEncoders = "/host/media/encoders";
    // Uploads (api-v1.md): POST a raw body, GET /{id} the record, DELETE /{id}. Local apps only in v1.
    public const string Uploads = "/host/uploads";

    // Vision (api-v1.md, "Faces"): GET the installed vision models; POST an upload id to find and describe its faces. Local apps only.
    public const string VisionModels = "/host/vision/models";
    public const string FacesAnalyse = "/host/faces/analyse";

    /// <summary>POST: embeds the one face of a picture upload that the caller chose by its box (local apps only).</summary>
    public const string FacesEmbed = "/host/faces/embed";

    /// <summary>POST: embeds up to 32 picture uploads and texts into one shared vector space (local apps only).</summary>
    public const string VisionEmbed = "/host/vision/embed";

    /// <summary>POST: describes one picture upload in words (local apps only).</summary>
    public const string VisionCaption = "/host/vision/caption";

    /// <summary>POST: reads the text of one picture upload (local apps only).</summary>
    public const string VisionOcr = "/host/vision/ocr";

    /// <summary>The job collection route of a generation kind (image or video), or null for any other kind.</summary>
    public static string? JobsFor(string kind) => kind switch
    {
        ModelKinds.Image => ImageJobs,
        ModelKinds.Video => VideoJobs,
        _ => null,
    };

    // Music and stems (api-v1.md, "Music and stems"): POST creates, GET lists, GET /{id}, DELETE /{id} cancels,
    // GET /{id}/result[/{output_id}] returns a file. Apps on this PC only.
    public const string MusicJobs = "/host/music/jobs";
    public const string MusicEstimate = "/host/music/jobs/estimate";
    public const string MusicModels = "/host/music/models";
    public const string StemsJobs = "/host/stems/jobs";

    // Voice library and speech jobs (api-v1 section 6, Voice).
    public const string Voices = "/host/voices";
    public const string VoiceById = "/host/voices/{id}";
    public const string SpeechJobs = "/host/speech/jobs";
    public const string SpeechJobById = "/host/speech/jobs/{id}";
    public const string SpeechJobAudio = "/host/speech/jobs/{id}/audio";
}

/// <summary>Source app ids for models discovered in place on this PC.</summary>
public static class DiscoverySources
{
    public const string Ollama = "ollama";
    public const string LmStudio = "lm_studio";
    public const string HuggingFace = "huggingface";
    public const string Jan = "jan";
    public const string Gpt4All = "gpt4all";
    public const string ComfyUi = "comfyui";
    public const string Watched = "watched";
    public const string DriveScan = "drive_scan";
    public const string PortalStore = "portal_store";
    public const string PortalPortable = "portal_portable";
}

/// <summary>Reason codes when a discovered model file cannot be run directly by Portal AI Host.</summary>
public static class DiscoveryUnsupportedReasons
{
    public const string Safetensors = "safetensors";
    public const string CorruptGguf = "corrupt_gguf";
    public const string DiffusionGguf = "diffusion_gguf";
    public const string UnsupportedFormat = "unsupported_format";

    /// <summary>A split model is missing one or more of its parts.</summary>
    public const string SplitIncomplete = "split_incomplete";

    /// <summary>All parts of a split model are present but disagree with each other or hold no tensors.</summary>
    public const string SplitInvalid = "split_invalid";
}
