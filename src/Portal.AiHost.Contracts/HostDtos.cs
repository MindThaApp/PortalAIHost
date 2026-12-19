using System.Text.Json;
using System.Text.Json.Serialization;

namespace Portal.AiHost.Contracts;

// DTOs for /host/* endpoints (api-v1.md sections 2, 3, 6). Wire names are snake_case.
// Clients must ignore unknown fields and unknown values, so every string-valued
// enumeration is a plain string with constants in Constants.cs.

/// <summary>Contents of host.json (api-v1.md section 2).</summary>
public sealed class DiscoveryFile
{
    public int Schema { get; set; } = 1;
    public string Service { get; set; } = ApiInfo.ServiceName;
    public string ApiVersion { get; set; } = Contracts.ApiInfo.ApiVersion;
    public string BaseUrl { get; set; } = "";
    public int Port { get; init; }
    public int Pid { get; init; }
    public string InstanceId { get; set; } = "";
    public string HostVersion { get; set; } = "";
    public DateTimeOffset StartedAt { get; init; }
}

/// <summary>GET /host/ping.</summary>
public sealed class PingResponse
{
    public string Service { get; set; } = ApiInfo.ServiceName;
    public string ApiVersion { get; set; } = Contracts.ApiInfo.ApiVersion;
    public string HostVersion { get; set; } = "";
    public string InstanceId { get; set; } = "";
}

// ---- /host/auth ------------------------------------------------------------

/// <summary>POST /host/auth/requests body.</summary>
public sealed class AuthRequestCreate
{
    public string AppId { get; set; } = "";
    public string AppName { get; set; } = "";
    public string? AppVersion { get; init; }
    public string? Reason { get; init; }
}

/// <summary>202 response of POST /host/auth/requests.</summary>
public sealed class AuthRequestCreated
{
    public string RequestId { get; set; } = "";
    public string Status { get; set; } = AuthStatuses.Pending;
    public DateTimeOffset ExpiresAt { get; init; }
    public int PollWaitMs { get; set; } = ApiLimits.AuthWaitMsDefault;
}

/// <summary>GET /host/auth/requests/{id}. The token is present once, on approval.</summary>
public sealed class AuthRequestStatus
{
    public string Status { get; set; } = AuthStatuses.Pending;
    public string? Token { get; init; }
    public string? TokenId { get; init; }
    public string? AppId { get; init; }
}

// ---- /host/status ----------------------------------------------------------

/// <summary>GET /host/status.</summary>
public sealed class HostStatus
{
    public string ApiVersion { get; set; } = Contracts.ApiInfo.ApiVersion;
    public string HostVersion { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public string State { get; set; } = HostStates.NoModel;
    public StatusClient? Client { get; init; }

    /// <summary><c>client</c> while this host uses a paired PC (docs/client-mode-v1.md section 4.2); omitted in server mode.</summary>
    public string? Mode { get; set; }

    /// <summary>The paired PC and the route to it, in client mode only. Never an address, a key or a token.</summary>
    public StatusRemote? Remote { get; set; }

    /// <summary>Keyed by model kind. Expect unknown kinds and ignore them.</summary>
    public Dictionary<string, ModelStatus> Models { get; set; } = new();

    public QueueStatus Queue { get; set; } = new();
    public HardwareInfo Hardware { get; set; } = new();
    public bool UpgradeAvailable { get; init; }
    public SharingStatus Sharing { get; set; } = new();

    /// <summary>Live use of the engine. Counts and speeds only. Null until the host has sampled.</summary>
    public HostUsage? Usage { get; set; }

    /// <summary>Planned memory of every running engine against the user's RAM limit. Null when the host cannot tell yet.</summary>
    public MemoryBudgetStatus? Memory { get; set; }

    /// <summary>
    /// Models resident in memory right now (loading, ready, busy or stopping), one entry per engine slot plus a running
    /// image or video job. Ids, names, states and byte counts only: never a prompt or a file path. Additive; null on older
    /// hosts and when nothing is resident.
    /// </summary>
    public List<ResidentModelInfo>? LoadedModels { get; set; }

    /// <summary>Image and video jobs: what can run here and how many jobs are queued or running. Null on older hosts.</summary>
    public GenerationAvailability? Generation { get; set; }

    /// <summary>Where video jobs can run (this PC, a cloud provider). Additive; older hosts leave it out.</summary>
    public VideoCapabilities? Video { get; set; }

    /// <summary>
    /// Where chat requests are served from right now: <see cref="ServesFromValues"/>. Additive. A host without this
    /// field is an older host: read a missing value as <c>unknown</c>, never as <c>this_pc</c>.
    /// </summary>
    public string? ServesFrom { get; set; }

    /// <summary><c>lan</c> or <c>relay</c>. Only while <c>serves_from</c> is <c>paired_pc</c> and the route is known; omitted otherwise.</summary>
    public string? Route { get; set; }

    /// <summary>The label the user gave the paired PC. Only while <c>serves_from</c> is <c>paired_pc</c>; never an address, id or token.</summary>
    public string? PairedPcName { get; set; }

    /// <summary>Counts of the apps connected under "Works with". Additive; absent on a host without that feature.</summary>
    public StatusWorksWith? WorksWith { get; set; }
}

/// <summary>The paired PC as <c>/host/status</c> shows it in client mode.</summary>
public sealed class StatusRemote
{
    public string Name { get; set; } = "";

    /// <summary><c>lan</c>, <c>relay</c> or <c>down</c>.</summary>
    public string Route { get; set; } = "down";

    public int? RttMs { get; set; }
}

public sealed class StatusClient
{
    public string AppId { get; set; } = "";
    public string TokenId { get; set; } = "";
    public DateTimeOffset ApprovedAt { get; init; }

    /// <summary>True while the user has paused this app: new generation requests get 403 app_paused.</summary>
    public bool Paused { get; init; }

    /// <summary>"high", "normal" or "low": how the queue ranks this app.</summary>
    public string Priority { get; init; } = "normal";
}

public sealed class ModelStatus
{
    public string? Id { get; init; }
    public string? DisplayName { get; init; }
    public string State { get; set; } = ModelStates.NotInstalled;
    public DateTimeOffset? LoadedSince { get; init; }
    public double LoadProgress { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LoadBytesRead { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LoadBytesTotal { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TeardownStalled { get; init; }

    public bool KeepLoaded { get; init; }
    public int IdleUnloadSeconds { get; init; }
    public string? Error { get; init; }
    public string? ErrorDetails { get; init; }
}

public sealed class QueueStatus
{
    public int Running { get; init; }
    public int Waiting { get; init; }
    public int WaitingInteractive { get; init; }
    public int WaitingBatch { get; init; }
    public int YoursWaiting { get; init; }

    /// <summary>
    /// True while batch-priority requests (<c>X-Portal-Priority: batch</c>) wait because the PC's graphics card is
    /// busy (a game or another heavy program). They start on their own when it ends. False on older hosts.
    /// </summary>
    public bool PausedForGpu { get; init; }
}

public sealed class HardwareInfo
{
    public string Os { get; set; } = "windows";
    public string Arch { get; set; } = "x64";
    public int CpuCores { get; init; }
    public long RamBytes { get; init; }
    public List<GpuInfo> Gpus { get; set; } = new();
}

public sealed class GpuInfo
{
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public long VramBytes { get; init; }
    public string Backend { get; set; } = "";

    /// <summary>Dedicated GPU memory (DXGI DedicatedVideoMemory / Variable Graphics Memory) in bytes. 0 on older hosts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DedicatedVramBytes { get; init; }

    /// <summary>Live free/budget bytes for dedicated GPU memory (<c>DEVICE_LOCAL</c> heap or DXGI budget). 0 when unknown.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DedicatedVramFreeBytes { get; init; }

    /// <summary>Shared system memory usable by a unified/integrated GPU (DXGI SharedSystemMemory) in bytes. 0 on discrete GPUs or older hosts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long SharedVramBytes { get; init; }

    /// <summary>Live free/budget bytes for shared GPU memory on unified-memory GPUs. 0 on discrete GPUs or when unknown.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long SharedVramFreeBytes { get; init; }

    /// <summary>True when this adapter is an integrated / unified-memory GPU.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsUnifiedMemory { get; init; }
}

public sealed class SharingStatus
{
    public bool Lan { get; init; }
    public bool Relay { get; init; }
}

// ---- /host/capabilities ----------------------------------------------------

/// <summary>GET /host/capabilities.</summary>
public sealed class HostCapabilities
{
    public string ApiVersion { get; set; } = Contracts.ApiInfo.ApiVersion;
    public long CapabilitiesRevision { get; init; }
    public ChatCapabilities Chat { get; set; } = new();
    public EmbeddingCapabilities Embeddings { get; set; } = new();
    public CapabilityLimits Limits { get; set; } = new();
    public List<string> Endpoints { get; set; } = new();

    /// <summary>Voice cloning and speech (api-v1 section 6, Voice). Absent when this host has no voice feature.</summary>
    public VoiceCapabilities? Voice { get; set; }

    /// <summary>
    /// Only in the answer to a paired device: whether this device has Model control (4.7). Missing for local apps.
    /// </summary>
    public bool? ModelControl { get; set; }

    /// <summary>Image and video jobs: what can run here and how many jobs are queued or running. Null on older hosts.</summary>
    public GenerationAvailability? Generation { get; set; }

    /// <summary>Where video jobs can run (this PC, a cloud provider). Additive; older hosts leave it out.</summary>
    public VideoCapabilities? Video { get; set; }

    /// <summary>Picture captions and OCR (api-v1 section 6, Vision). Additive: older Hosts leave it out.</summary>
    public VisionCapabilities? Vision { get; set; }

    /// <summary>GPUs, the flavour each engine runs on and which flavours are installed. Null on older hosts.</summary>
    public HardwareCapabilities? Hardware { get; set; }

    /// <summary>
    /// Where chat requests are served from right now: <see cref="ServesFromValues"/>. Additive. A host without this
    /// field is an older host: read a missing value as <c>unknown</c>, never as <c>this_pc</c>.
    /// </summary>
    public string? ServesFrom { get; set; }

    /// <summary><c>lan</c> or <c>relay</c>. Only while <c>serves_from</c> is <c>paired_pc</c> and the route is known; omitted otherwise.</summary>
    public string? Route { get; set; }

    /// <summary>The label the user gave the paired PC. Only while <c>serves_from</c> is <c>paired_pc</c>; never an address, id or token.</summary>
    public string? PairedPcName { get; set; }

    /// <summary>
    /// Optional behaviours of this host (<see cref="HostFeatureNames"/>), always this host's own list (in client mode too).
    /// Null on older hosts: read as an empty list.
    /// </summary>
    public List<string>? HostFeatures { get; set; }
}

/// <summary>The values of <c>serves_from</c> in <c>/host/status</c> and <c>/host/capabilities</c>.</summary>
public static class ServesFromValues
{
    /// <summary>This PC's own model answers (server mode, or client mode after falling back to the local model).</summary>
    public const string ThisPc = "this_pc";

    /// <summary>The paired PC answers (client mode while its route serves).</summary>
    public const string PairedPc = "paired_pc";

    /// <summary>The host cannot tell yet (client mode before the link state is known).</summary>
    public const string Unknown = "unknown";
}

public sealed class ChatCapabilities
{
    public bool Available { get; init; }

    /// <summary>Set when Available is false: see <see cref="UnavailableReasons"/>.</summary>
    public string? Reason { get; init; }

    public ChatModelInfo? Model { get; init; }
    public int? ContextTokens { get; init; }
    public int? ContextTokensMax { get; init; }
    public int? MaxOutputTokens { get; init; }
    public int? ParallelSlots { get; init; }
    public ChatFeatures? Features { get; init; }
    public PlacementInfo? Placement { get; init; }
    public SpeedEstimate? SpeedEstimate { get; init; }

    /// <summary>
    /// Models of other local apps this app may use (needs the user's "use models from other apps" grant). Additive: absent
    /// on older hosts and when there are none. The other fields above always describe the host's own model.
    /// </summary>
    public List<ExternalModelInfo>? ExternalModels { get; set; }
}

public sealed class ChatModelInfo
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? Family { get; init; }
    public double? ParamsTotalB { get; init; }
    public double? ParamsActiveB { get; init; }
    public string? Quant { get; init; }
    public long? SizeBytes { get; init; }
}

public sealed class ChatFeatures
{
    public bool Streaming { get; init; }
    public bool SystemPrompt { get; init; }
    public bool JsonObject { get; init; }
    public bool JsonSchema { get; init; }
    public bool Tools { get; init; }
    public bool Reasoning { get; init; }

    /// <summary>The loaded model reads pictures (image_url parts with base64 data URLs). Additive.</summary>
    public bool? Vision { get; init; }

    /// <summary>GBNF grammar constraint is accepted on chat completions. Additive.</summary>
    public bool? Grammar { get; init; }

    /// <summary>Multi-model router mode (--models-dir) is active. Additive.</summary>
    public bool? RouterMode { get; init; }

    /// <summary>Speculative decoding with a draft model (--model-draft) is active. Additive.</summary>
    public bool? SpeculativeDecoding { get; init; }
}

public sealed class PlacementInfo
{
    public string Backend { get; set; } = "";
    public string GpuOffload { get; set; } = "";
    public int GpuLayers { get; init; }
    public int TotalLayers { get; init; }
    public int? MoeExpertLayersOnCpu { get; init; }
}

public sealed class SpeedEstimate
{
    public double PromptTokensPerSecond { get; init; }
    public double GenerationTokensPerSecond { get; init; }
}

public sealed class EmbeddingCapabilities
{
    public bool Available { get; init; }
    public string? Reason { get; init; }
    public EmbeddingModelInfo? Model { get; init; }
    public int? Dimensions { get; init; }
    public int? MaxInputTokens { get; init; }
    public int? MaxBatchInputs { get; init; }
    public bool? Normalized { get; init; }

    /// <summary>Document reranking endpoint (/v1/rerank) is supported. Additive.</summary>
    public bool? Rerank { get; init; }
}

public sealed class EmbeddingModelInfo
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
}

public sealed class CapabilityLimits
{
    public int MaxRequestBytes { get; set; } = ApiLimits.MaxRequestBytes;

    /// <summary>Body limit of POST /v1/chat/completions (room for pictures). Additive.</summary>
    public int? MaxChatRequestBytes { get; set; }

    /// <summary>Largest picture, decoded, in a chat message. Additive.</summary>
    public int? MaxImageBytes { get; set; }

    /// <summary>Most pictures per chat request. Additive.</summary>
    public int? MaxImagesPerRequest { get; set; }

    /// <summary>Largest body of POST /host/uploads. Present while uploads work (additive).</summary>
    public long? MaxUploadBytes { get; set; }
    public int MaxQueuedPerApp { get; set; } = ApiLimits.MaxQueuedPerApp;
    public DeadlineDefaults DefaultDeadlineMs { get; set; } = new();
    public int MaxDeadlineMs { get; set; } = ApiLimits.MaxDeadlineMs;
}

public sealed class DeadlineDefaults
{
    public int Interactive { get; set; } = ApiLimits.DefaultInteractiveDeadlineMs;
    public int Batch { get; set; } = ApiLimits.DefaultBatchDeadlineMs;
}

// ---- /v1/models, warmup, tokenize -------------------------------------------

/// <summary>GET /v1/models.</summary>
public sealed class ModelList
{
    public string Object { get; set; } = "list";
    public List<ModelEntry> Data { get; set; } = new();
}

public sealed class ModelEntry
{
    public string Id { get; set; } = "";
    public string Object { get; set; } = "model";
    public string OwnedBy { get; set; } = ApiInfo.ServiceName;
    public string Kind { get; set; } = ModelKinds.Chat;
    public bool Active { get; init; }
    public bool Loaded { get; init; }
    public int? ContextTokens { get; init; }

    /// <summary><c>external</c> for a model served by another local app (Ollama, LM Studio, Jan...); absent for the host's own models.</summary>
    public string? Source { get; init; }

    /// <summary>
    /// For an external model: <see cref="ModelServesFrom"/>, where the model really runs (<c>this_pc</c> or <c>gateway</c>).
    /// Absent for the host's own models. Not the same thing as <c>serves_from</c> in <c>/host/status</c>.
    /// </summary>
    public string? ServesFrom { get; init; }

    /// <summary>For an external model: the id of the backend that serves it (the part before the first <c>/</c> of <see cref="Id"/>).</summary>
    public string? Backend { get; init; }

    /// <summary>
    /// Whether the model fits this PC (<see cref="FitLevels"/>: yes, tight, no or unknown; an open set). Additive;
    /// an older host leaves it out.
    /// </summary>
    public string? FitsThisPc { get; set; }

    /// <summary>Fixed code for <see cref="FitsThisPc"/> (<see cref="FitReasons"/>); omitted when the model fits (<c>yes</c>).</summary>
    public string? FitsThisPcReason { get; set; }
}

/// <summary>Values of <c>fits_this_pc</c> (and <c>fits_this_pc_level</c> where a boolean <c>fits_this_pc</c> already exists). Open set: ignore unknown values.</summary>
public static class FitLevels
{
    /// <summary>Comfortably within this PC's memory budget, with headroom.</summary>
    public const string Yes = "yes";

    /// <summary>Fits only with part of the model on the processor, or with a reduced context.</summary>
    public const string Tight = "tight";

    /// <summary>The host would refuse to load it.</summary>
    public const string No = "no";

    /// <summary>The hardware or the model's size is not known.</summary>
    public const string Unknown = "unknown";
}

/// <summary>Fixed codes for <c>fits_this_pc_reason</c>. Open set: ignore unknown values.</summary>
public static class FitReasons
{
    public const string VramShort = "vram_short";
    public const string RamShort = "ram_short";
    public const string NeedsGpu = "needs_gpu";
    public const string NoHardwareInfo = "no_hardware_info";
    public const string SizeUnknown = "size_unknown";
    public const string NotRunnable = "not_runnable";
    public const string ExternalApp = "external_app";
}

/// <summary>Values of <see cref="ModelEntry.Source"/>.</summary>
public static class ModelSources
{
    public const string External = "external";
}

/// <summary>Whether an external model can do something: reported by its app, set by the user, or not known.</summary>
public static class FeatureSupport
{
    public const string Yes = "yes";
    public const string No = "no";

    /// <summary>The app did not report it. The host treats it as not available and refuses requests that need it.</summary>
    public const string Unknown = "unknown";
}

/// <summary>One model served by another local app, as listed in <c>chat.external_models</c> of /host/capabilities.</summary>
public sealed class ExternalModelInfo
{
    /// <summary>The id to send in <c>model</c>: <c>&lt;backend&gt;/&lt;model id in that app&gt;</c>.</summary>
    public string Id { get; set; } = "";

    /// <summary>The backend id (for example <c>ollama</c>).</summary>
    public string Backend { get; set; } = "";

    /// <summary>The app's name as the user sees it (for example "Ollama"). Display text, already cleaned.</summary>
    public string BackendName { get; set; } = "";

    /// <summary><c>chat</c> or <c>embedding</c>.</summary>
    public string Kind { get; set; } = ModelKinds.Chat;

    /// <summary>The model's context length when its app reports it; absent when unknown.</summary>
    public int? ContextTokens { get; init; }

    public ExternalModelFeatures Features { get; set; } = new();

    /// <summary><see cref="ModelServesFrom"/>: <c>this_pc</c>, or <c>gateway</c> when the app may forward the request elsewhere.</summary>
    public string ServesFrom { get; set; } = ModelServesFrom.ThisPc;
}

/// <summary>Values of <c>serves_from</c> on a model of another app (<c>/v1/models</c>, <c>chat.external_models</c>).</summary>
public static class ModelServesFrom
{
    /// <summary>A local app that runs the model on this PC.</summary>
    public const string ThisPc = "this_pc";

    /// <summary>A gateway app (for example Open WebUI): it may send the request to an online service.</summary>
    public const string Gateway = "gateway";
}

/// <summary>GET /host/backends: the apps the user connected under "Works with". Read-only; no addresses beyond the loopback port, never keys.</summary>
public sealed class BackendsView
{
    /// <summary>The "Use apps I already have" switch.</summary>
    public bool Enabled { get; set; }

    public List<BackendInfo> Backends { get; set; } = new();
}

public sealed class BackendInfo
{
    /// <summary>The backend id (the prefix of its model ids).</summary>
    public string Id { get; set; } = "";

    /// <summary>Display name, already cleaned.</summary>
    public string Name { get; set; } = "";

    /// <summary>The built-in profile id (for example <c>ollama</c>).</summary>
    public string Profile { get; set; } = "";

    /// <summary>The loopback port the app answers on.</summary>
    public int Port { get; set; }
    public bool Enabled { get; set; }

    /// <summary>A <c>BackendStatuses</c> value from the last check (<c>running</c>, <c>not_running</c>, ...).</summary>
    public string Status { get; set; } = "unknown";
    public int ModelCount { get; set; }

    /// <summary>True for a gateway app that may forward requests to online services.</summary>
    public bool Gateway { get; set; }
}

/// <summary>The <c>works_with</c> block of /host/status: counts only.</summary>
public sealed class StatusWorksWith
{
    /// <summary>The "Use apps I already have" switch.</summary>
    public bool Enabled { get; set; }

    /// <summary>How many apps the user connected.</summary>
    public int Configured { get; set; }

    /// <summary>How many of them are switched on.</summary>
    public int EnabledBackends { get; set; }

    /// <summary>How many switched-on apps answered at the last check.</summary>
    public int Running { get; set; }

    /// <summary>True when a switched-on gateway app is connected.</summary>
    public bool GatewayPresent { get; set; }
}

/// <summary>Per-feature support of an external model: <see cref="FeatureSupport"/> values. Unknown is never reported as yes.</summary>
public sealed class ExternalModelFeatures
{
    public bool Streaming { get; init; } = true;
    public string Tools { get; init; } = FeatureSupport.Unknown;
    public string JsonSchema { get; init; } = FeatureSupport.Unknown;
    public string Vision { get; init; } = FeatureSupport.Unknown;
    public string Reasoning { get; init; } = FeatureSupport.Unknown;
    public string Embeddings { get; init; } = FeatureSupport.Unknown;
}

/// <summary>POST /host/warmup body.</summary>
public sealed class WarmupRequest
{
    public string Kind { get; set; } = ModelKinds.Chat;
}

/// <summary>POST /host/warmup response: 202 (loading) or 200 (loaded).</summary>
public sealed class WarmupResponse
{
    public string State { get; set; } = ModelStates.Loading;
    public double? LoadProgress { get; init; }
}

/// <summary>POST /host/tokenize body: either Messages or Text.</summary>
public sealed class TokenizeRequest
{
    public string? Model { get; init; }
    public List<ChatMessage>? Messages { get; init; }
    public string? Text { get; init; }
}

public sealed class TokenizeResponse
{
    public int Tokens { get; init; }
    public int ContextTokens { get; init; }
}

// ---- errors ----------------------------------------------------------------

/// <summary>The error envelope: {"error":{...}} (api-v1.md section 5).</summary>
public sealed class ApiError
{
    public ApiErrorBody Error { get; set; } = new();
}

public sealed class ApiErrorBody
{
    public string Message { get; set; } = "";
    public string Type { get; set; } = ErrorTypes.Server;
    public string Code { get; set; } = ErrorCodes.InternalError;

    /// <summary>Always written, as null when absent, to match the documented shape.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Param { get; init; }

    public int? RetryAfterMs { get; init; }
    public Dictionary<string, JsonElement>? Details { get; init; }
}

/// <summary>Payload of the ": portal {...}" SSE comment lines.</summary>
public sealed class PortalProgressEvent
{
    [JsonPropertyName("event")]
    public string Event { get; set; } = ProgressEvents.Queued;

    public int? Position { get; init; }
    public double? Progress { get; init; }
}

/// <summary>Live use of the engine process(es), sampled at most every 1.5 seconds and only while someone asks.</summary>
public sealed class HostUsage
{
    public long RamUsedBytes { get; init; }
    public long VramUsedBytes { get; init; }

    /// <summary>Engine processor use as a share of the whole PC, 0 to 100.</summary>
    public int CpuPercent { get; init; }

    /// <summary>Tokens per second of the last finished request, or null when none yet.</summary>
    public double? GenerationTokensPerSecond { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>
/// Planned memory across all running engines (a loading engine counts from the moment its placement is decided).
/// "Planned" is what the planner reserved, not what the operating system reports.
/// </summary>
public sealed class MemoryBudgetStatus
{
    /// <summary>The user's RAM limit for the host's engines.</summary>
    public long RamLimitBytes { get; set; }

    /// <summary>Sum of the planned RAM of every engine, plus memory apps reserved for their own models.</summary>
    public long RamPlannedBytes { get; set; }

    /// <summary>Limit minus planned, never below zero.</summary>
    public long RamFreeBytes { get; set; }

    /// <summary>Video memory of the best graphics card; 0 when there is none or it is unknown.</summary>
    public long VramTotalBytes { get; set; }

    public long VramPlannedBytes { get; set; }

    public long VramFreeBytes { get; set; }

    /// <summary>True when the active GPU uses unified/shared system memory (integrated GPU / APU).</summary>
    public bool IsUnifiedMemory { get; set; }

    /// <summary>
    /// Dedicated graphics memory (Variable Graphics Memory / BIOS allocation) on a unified-memory GPU, in bytes.
    /// 0 on discrete GPUs or when unknown.
    /// </summary>
    public long VariableGraphicsMemoryBytes { get; set; }

    /// <summary>Real dedicated GPU memory in bytes (<c>DEVICE_LOCAL</c> heap / DXGI DedicatedVideoMemory).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DedicatedVramBytes { get; set; }

    /// <summary>Live free/budget bytes for dedicated GPU memory (<c>DEVICE_LOCAL</c> heap / DXGI QueryVideoMemoryInfo).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DedicatedVramFreeBytes { get; set; }

    /// <summary>Real shared GPU memory in bytes (non-<c>DEVICE_LOCAL</c> heap / DXGI SharedSystemMemory) on unified-memory GPUs.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long SharedVramBytes { get; set; }

    /// <summary>Live free/budget bytes for shared GPU memory on unified-memory GPUs.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long SharedVramFreeBytes { get; set; }

    /// <summary>True when any running or loading engine spills into shared GPU memory.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsesSharedMemory { get; set; }

    /// <summary>Desktop / DWM reserve kept free on DEVICE_LOCAL GPU memory in bytes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DesktopReserveBytes { get; set; }

    /// <summary>Fit budget on DEVICE_LOCAL GPU memory after desktop reserve and 10% headroom, in bytes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DedicatedFitBudgetBytes { get; set; }

    /// <summary>Measured UMA shared-memory slowdown factor if calibrated on this PC, or null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? UmaSpillSlowdownFactor { get; set; }

    /// <summary>
    /// The GPU residency budget in percent of GPU-visible memory (25 to 90, default 70). Additive; omitted when the PC has
    /// no supported graphics card or on older hosts.
    /// </summary>
    public int? GpuBudgetPercent { get; set; }

    /// <summary>The GPU residency budget in bytes, derived from <see cref="GpuBudgetPercent"/>. Additive; omitted like it.</summary>
    public long? VramBudgetBytes { get; set; }

    /// <summary>
    /// <see cref="VramBudgetBytes"/> minus the planned video memory, never below zero. Separate from
    /// <see cref="VramFreeBytes"/>, which keeps its meaning (free dedicated video memory). Additive.
    /// </summary>
    public long? VramBudgetFreeBytes { get; set; }

    /// <summary>
    /// True when the user chose the GPU budget (it then caps placement and a lower budget unloads idle models). False: the
    /// default budget is reported for display only and placement keeps its earlier limits. Additive.
    /// </summary>
    public bool? GpuBudgetEnforced { get; set; }

    /// <summary>Per engine split. Engines of other kinds and apps' own reservations use their own names.</summary>
    public List<EngineMemoryStatus> Engines { get; set; } = [];
}

/// <summary>States of a resident model (<see cref="ResidentModelInfo.State"/>). Open set.</summary>
public static class LoadedModelStates
{
    public const string Loading = "loading";
    public const string Ready = "ready";
    public const string Busy = "busy";
    public const string Stopping = "stopping";
}

/// <summary>
/// One model resident in memory: <c>loaded_models</c> of GET /host/status, GET /host/performance and
/// GET /host/models/loaded. Ids, names, states and byte counts only.
/// </summary>
public sealed class ResidentModelInfo
{
    /// <summary>Slot key: <c>chat</c>, <c>chat.2</c>, <c>embedding</c> or <c>generation</c> for a running image or video job.</summary>
    public string Slot { get; set; } = "";

    public string? ModelId { get; set; }

    public string? DisplayName { get; set; }

    /// <summary><see cref="ModelKinds"/> value of the slot.</summary>
    public string Kind { get; set; } = "";

    /// <summary><see cref="LoadedModelStates"/>.</summary>
    public string State { get; set; } = LoadedModelStates.Ready;

    /// <summary>Planned video memory.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public long VramBytes { get; set; }

    /// <summary>Planned system memory.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public long RamBytes { get; set; }

    /// <summary>When the engine became ready; omitted while it loads.</summary>
    public DateTimeOffset? LoadedSince { get; set; }

    /// <summary>When a request last started or finished on it (the load time until then); omitted while it loads.</summary>
    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>Requests running on it now. A busy model is never unloaded to make room.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int ActiveRequests { get; set; }

    /// <summary>True when the model is kept loaded (the kind's "Keep loaded" setting): never unloaded to make room.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool Pinned { get; set; }
}

/// <summary>GET /host/models/loaded and the admin pipe's <c>models.residency</c>: the GPU budget and the resident models.</summary>
public sealed class ResidencyStatus
{
    /// <summary>The GPU budget in percent (25 to 90); omitted when the PC has no supported graphics card.</summary>
    public int? GpuBudgetPercent { get; set; }

    /// <summary>The GPU budget in bytes; omitted like <see cref="GpuBudgetPercent"/>.</summary>
    public long? VramBudgetBytes { get; set; }

    /// <summary>GPU-visible memory the budget is a share of (unified memory: capped at the RAM size).</summary>
    public long? VramEffectiveTotalBytes { get; set; }

    /// <summary>Planned video memory of every resident model.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public long VramPlannedBytes { get; set; }

    /// <summary>The user's RAM limit for the host's engines (0 until the hardware is known).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public long RamLimitBytes { get; set; }

    /// <summary>Planned RAM of every resident model plus memory apps reserved for their own models.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public long RamPlannedBytes { get; set; }

    /// <summary>True on unified-memory graphics: video and system memory are one pool and are counted once.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool IsUnifiedMemory { get; set; }

    /// <summary>See <see cref="MemoryBudgetStatus.GpuBudgetEnforced"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool GpuBudgetEnforced { get; set; }

    /// <summary>Pool evictions recorded in the recent thrash window (default 5 minutes).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int RecentEvictions { get; set; }

    /// <summary>True when repeated recent evictions indicate the residency pool is thrashing.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool IsThrashing { get; set; }

    public List<ResidentModelInfo> LoadedModels { get; set; } = [];
}

public sealed class EngineMemoryStatus
{
    /// <summary>Slot key: <c>chat</c>, <c>chat.2</c>, <c>embedding</c> or <c>apps</c> for memory apps reserved.</summary>
    public string Slot { get; set; } = "";

    public string? ModelId { get; set; }

    public long RamBytes { get; set; }

    public long VramBytes { get; set; }

    /// <summary>True while the engine is still loading and the figures are a reservation.</summary>
    public bool Loading { get; set; }

    /// <summary>True when the engine runs on the processor only (the CPU-only preset or no graphics layers).</summary>
    public bool CpuOnly { get; set; }
}

// ---- /host/performance -------------------------------------------------------

/// <summary>POST /host/ease-off: an app asks the host to ease off while it does time-critical work.</summary>
public sealed class EaseOffRequest
{
    /// <summary>Short label such as live_audio. Never shown with content.</summary>
    public string Reason { get; set; } = "";

    /// <summary>How long the request lasts unless renewed, 1000 to 120000 ms.</summary>
    public int TtlMs { get; set; }

    /// <summary>Memory the app's own models hold, so the host plans around it.</summary>
    public long? ReservedBytes { get; set; }
}

/// <summary>GET /host/performance: the limits the host runs under. Read-only for apps.</summary>
public sealed class PerformanceInfo
{
    public string Preset { get; set; } = "balanced";
    public long MemoryLimitBytes { get; set; }
    public long KeepFreeBytes { get; set; }
    public string Compute { get; set; } = "auto";

    /// <summary>gpu or cpu: where the model really runs under these limits.</summary>
    public string ComputeEffective { get; set; } = "cpu";

    /// <summary>Graphics memory the AI may use; omitted when the PC has no supported graphics card.</summary>
    public long? GpuMemoryLimitBytes { get; set; }

    public int CpuThreads { get; set; }
    public string Priority { get; set; } = "low";

    /// <summary>The most of the processor the AI may use, 20 to 100.</summary>
    public int CpuCeilingPercent { get; set; } = 100;

    /// <summary>The ease-off flags that are on.</summary>
    public List<string> EaseOff { get; set; } = new();

    /// <summary>The reason the host is easing off now, or null; written as null so apps can rely on the key.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? EasedOffNow { get; set; }

    /// <summary>fits_fully, fits_partial, cpu_only, needs_smaller_model or too_big; omitted when no chat model is active.</summary>
    public string? Fit { get; set; }

    /// <summary>False when an engine could not start under the memory cap and was started once without it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool MemoryCapActive { get; set; } = true;

    /// <summary>Why the cap is not active, or omitted.</summary>
    public string? MemoryCapReason { get; set; }

    /// <summary>
    /// Whether another program is using the graphics card. Information only: the host changes nothing because of it.
    /// Additive; an older host leaves it out.
    /// </summary>
    public GpuPressureInfo? GpuPressure { get; set; }

    public PerformanceRanges Ranges { get; set; } = new();
    public string SettingsLink { get; set; } = "portal-ai-host:settings/performance";

    /// <summary>Explicit per-slot context override from settings, or null for safe auto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ContextTokensOverride { get; set; }

    /// <summary>Explicit parallel slots override from settings, or null for safe auto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ParallelSlotsOverride { get; set; }

    /// <summary>Measured UMA spill slowdown factor, or null if unmeasured.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? UmaSpillSlowdownFactor { get; set; }

    /// <summary>The GPU residency budget in percent (25 to 90, default 70); omitted when the PC has no supported graphics card. Additive.</summary>
    public int? GpuMemoryBudgetPercent { get; set; }

    /// <summary>The GPU residency budget in bytes; omitted like <see cref="GpuMemoryBudgetPercent"/>. Additive.</summary>
    public long? GpuMemoryBudgetBytes { get; set; }

    /// <summary>The models resident now, as in GET /host/status. Additive.</summary>
    public List<ResidentModelInfo>? LoadedModels { get; set; }
}

/// <summary>The <c>gpu_pressure</c> object of GET /host/performance. Counts and fixed codes only: never a program name or path.</summary>
public sealed class GpuPressureInfo
{
    /// <summary><see cref="GpuPressureStates"/>: none, busy or unknown (an open set).</summary>
    public string State { get; set; } = GpuPressureStates.Unknown;

    /// <summary>Graphics memory held by programs other than the host's own; omitted when it cannot be read per program.</summary>
    public long? OtherProcessesVramBytes { get; set; }

    /// <summary>Use of the card's engines in percent (0 to 100, all programs together); omitted when not known.</summary>
    public int? GpuUtilisationPercent { get; set; }

    /// <summary><see cref="GpuPressureReasons"/> code; omitted for <c>none</c>.</summary>
    public string? Reason { get; set; }
}

public static class GpuPressureStates
{
    public const string None = "none";
    public const string Busy = "busy";
    public const string Unknown = "unknown";
}

/// <summary>Fixed codes for <c>gpu_pressure.reason</c>. Open set.</summary>
public static class GpuPressureReasons
{
    public const string OtherAppLoad = "other_app_load";
    public const string OtherAppMemory = "other_app_memory";
    public const string NoCounters = "no_counters";
    public const string NoPerProcessMemory = "no_per_process_memory";
    public const string NoSample = "no_sample";
    public const string NotMonitored = "not_monitored";
}

public sealed class PerformanceRanges
{
    public NumberRange MemoryLimitBytes { get; set; } = new();
    public NumberRange KeepFreeBytes { get; set; } = new();
    public NumberRange? GpuMemoryLimitBytes { get; set; }
    public NumberRange CpuThreads { get; set; } = new();
    public bool GpuAvailable { get; set; }

    /// <summary>Range of the GPU residency budget in percent (25 to 90, step 5); null without a supported graphics card. Additive.</summary>
    public NumberRange? GpuMemoryBudgetPercent { get; set; }
}

public sealed class NumberRange
{
    public long Min { get; set; }
    public long Max { get; set; }

    /// <summary>Slider step; omitted for integer ranges that step by one.</summary>
    public long? Step { get; set; }
}

/// <summary>What a memory slider stop would fit, for the label "16 GB · fits Qwen3 14B fully".</summary>
public sealed class MemoryStop
{
    public long Bytes { get; set; }

    /// <summary>Display name of the largest installed or catalogue chat model that fits fully, or null.</summary>
    public string? FitsModel { get; set; }

    /// <summary>fits_fully or fits_partial for <see cref="FitsModel"/>, or null when nothing fits.</summary>
    public string? Fit { get; set; }
}

/// <summary>Answer to performance.get: the limits plus what the window needs to draw its controls.</summary>
public sealed class PerformanceView
{
    public PerformanceInfo Info { get; set; } = new();
    public long RamBytes { get; set; }
    public int LogicalCores { get; set; }
    public string? GpuName { get; set; }
    public long GpuVramBytes { get; set; }

    /// <summary>Why "Graphics card" is not offered, or null when it is.</summary>
    public string? GpuUnavailableReason { get; set; }

    /// <summary>Display name of the chat model the fit refers to, or null.</summary>
    public string? FitModel { get; set; }

    /// <summary>Smaller model that would fit, when Fit is needs_smaller_model.</summary>
    public string? SmallerModel { get; set; }

    /// <summary>One entry per memory slider stop.</summary>
    public List<MemoryStop> MemoryStops { get; set; } = new();

    /// <summary>The values of each preset on this PC, so the window shows them at once.</summary>
    public Dictionary<string, PerformancePresetValues> Presets { get; set; } = new();

    /// <summary>Desktop reserve kept free on the active GPU in bytes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DesktopReserveBytes { get; set; }

    /// <summary>Dedicated DEVICE_LOCAL GPU memory in bytes (without adding shared host RAM).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DedicatedVramBytes { get; set; }

    /// <summary>True when the best GPU is a unified-memory adapter.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsUnifiedMemory { get; set; }

    /// <summary>Estimated GPU memory (bytes) for the active chat model under candidate settings.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long EstimatedPlanGpuBytes { get; set; }

    /// <summary>Weights + compute overhead bytes of the active chat model for live client-side context cost preview.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long EstimatedWeightsAndOverheadBytes { get; set; }

    /// <summary>KV cache bytes per 1k context tokens of the active chat model for live client-side context cost preview.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double EstimatedKvBytesPer1kCtx { get; set; }

    /// <summary>Per-slot token threshold above which KV cache switches from f16 to q8_0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Q8KvAboveTokens { get; set; } = 16_384;

    /// <summary>True when candidate settings would leave less than <see cref="DesktopReserveBytes"/> free on GPU.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WouldExceedDesktopReserve { get; set; }
}

public sealed class PerformancePresetValues
{
    public long MemoryLimitBytes { get; set; }
    public int CpuThreads { get; set; }
    public string Priority { get; set; } = "low";
}

// ---- /host/health ------------------------------------------------------------

/// <summary>Values of <see cref="HealthCheck.Status"/>.</summary>
public static class HealthStatuses
{
    public const string Ok = "ok";
    public const string Warn = "warn";
    public const string Fail = "fail";
}

/// <summary>Values of <see cref="HealthCheck.Id"/>. New ids may appear; clients ignore ids they do not know.</summary>
public static class HealthIds
{
    public const string Service = "service";
    public const string Engine = "engine_files";
    public const string Graphics = "graphics";
    public const string Model = "model";
    public const string Disk = "disk";
    public const string Memory = "memory";
    public const string EaseOff = "ease_off";
    public const string MemoryCap = "memory_cap";
    public const string LanNetwork = "lan_network";
}

/// <summary>
/// Values of <see cref="HealthCheck.FixAction"/>. Each one is an operation the host already has: nothing here
/// deletes or overwrites anything.
/// </summary>
public static class HealthFixes
{
    /// <summary>Load the active model now (engine.load).</summary>
    public const string LoadModel = "load_model";

    /// <summary>Stop the engine and load the model again (engine.unload, then engine.load).</summary>
    public const string RestartEngine = "restart_engine";

    /// <summary>Re-check the files of the model in <see cref="HealthCheck.FixTarget"/> (models.verify).</summary>
    public const string CheckFiles = "check_files";

    /// <summary>Open Settings, Performance (the link in <see cref="HealthCheck.FixTarget"/>).</summary>
    public const string OpenPerformance = "open_performance";

    /// <summary>Open the Models page.</summary>
    public const string OpenModels = "open_models";

    /// <summary>Open Windows network settings (ms-settings:network-ethernet or ms-settings:network-wifi) for Public profile warning.</summary>
    public const string OpenNetworkSettings = "open_network_settings";
}

/// <summary>One line of the health report.</summary>
public sealed class HealthCheck
{
    /// <summary>One of <see cref="HealthIds"/>.</summary>
    public string Id { get; set; } = "";

    /// <summary>ok, warn or fail (<see cref="HealthStatuses"/>).</summary>
    public string Status { get; set; } = HealthStatuses.Ok;

    /// <summary>Short plain-language name, for example "Graphics card".</summary>
    public string Title { get; set; } = "";

    /// <summary>One or two plain sentences on what was found.</summary>
    public string Detail { get; set; } = "";

    /// <summary>One of <see cref="HealthFixes"/>, or omitted when nothing the host can do fixes it.</summary>
    public string? FixAction { get; set; }

    /// <summary>What the fix applies to: a model id for check_files, a portal-ai-host: link for open_performance.</summary>
    public string? FixTarget { get; set; }
}

/// <summary>GET /host/health: whether the host is working, one entry per check. Read-only; changes nothing.</summary>
public sealed class HealthReport
{
    /// <summary>The worst status of the checks.</summary>
    public string Status { get; set; } = HealthStatuses.Ok;

    /// <summary>How many checks are not ok.</summary>
    public int NeedsAttention { get; set; }

    public List<HealthCheck> Checks { get; set; } = new();
}
