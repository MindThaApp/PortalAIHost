namespace Portal.AiHost.Contracts;

// Capability-based model negotiation (docs/specs/model-negotiation.md, docs/design/model-negotiation-core.md).
// Wire names are snake_case. Clients must ignore unknown fields and unknown values: every enumeration is a plain
// string with its constants below. No response ever carries prompt text, file paths or folder names.

/// <summary>Fixed numbers of model negotiation.</summary>
public static class NegotiationDefaults
{
    /// <summary>Free space kept on the models drive when an app asks for a download: 50 GB.</summary>
    public const long MinFreeDiskBytes = 50L * 1024 * 1024 * 1024;

    /// <summary>Smallest reserve a setting may choose: 10 GB.</summary>
    public const long MinFreeDiskFloorBytes = 10L * 1024 * 1024 * 1024;

    public const int MaxWaitSec = 60;
    public const int MaxWaitSecCeiling = 3600;
    public const int LeaseTtlSec = 300;
    public const int MinLeaseTtlSec = 30;
    public const int MaxLeaseTtlSec = 1800;

    /// <summary>Minutes a consent token stays valid.</summary>
    public const int ConsentMinutes = 15;
}

/// <summary>States of a negotiation (spec 2.3). Clients must treat unknown values as "not ready".</summary>
public static class NegotiationStates
{
    /// <summary>The model is loaded and a lease is held: send requests with <c>model = lease.model_id</c>.</summary>
    public const string Ready = "ready";

    /// <summary>An installed model is loading. Poll <c>GET /host/models/negotiate/{id}</c>.</summary>
    public const string Loading = "loading";

    /// <summary>The model cannot load yet (memory held by running work, leases or a recent swap). Poll again.</summary>
    public const string Queued = "queued";

    /// <summary>The best model is not installed. Ask the user, then send the consent (<c>POST .../download</c>).</summary>
    public const string NeedsDownload = "needs-download";

    /// <summary>The best model has a licence the user must accept first. Never accepted automatically.</summary>
    public const string NeedsConsent = "needs-consent";

    /// <summary>The user agreed and the model is downloading. Poll until it loads.</summary>
    public const string Downloading = "downloading";

    /// <summary>The request cannot be met; <c>refusal</c> says why.</summary>
    public const string Refused = "refused";

    /// <summary>A started load or download failed; <c>refusal</c> says why.</summary>
    public const string Failed = "failed";

    /// <summary>The caller (or the PC owner) cancelled the negotiation.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>True for the states that end a negotiation.</summary>
    public static bool IsFinal(string? state) => state is Refused or Failed or Cancelled;
}

/// <summary>Machine-readable refusal reasons (spec 2.3). Clients must treat unknown values as a plain refusal.</summary>
public static class NegotiationRefusalReasons
{
    public const string LowDisk = "low_disk";
    public const string LicenceDisallowedInStore = "licence_disallowed_in_store";
    public const string ExceedsSizeCap = "exceeds_size_cap";
    public const string NoMatchingModel = "no_matching_model";
    public const string InsufficientMemory = "insufficient_memory";
    public const string PinnedConflict = "pinned_conflict";
    public const string ActiveLeaseConflict = "active_lease_conflict";
    public const string HostBusyGaming = "host_busy_gaming";
    public const string AppPaused = "app_paused";
    public const string RemoteNotGranted = "remote_not_granted";

    /// <summary>
    /// A paired device asked for a model that is not installed on this PC. Devices may only use installed models; the
    /// PC owner downloads models on the PC itself.
    /// </summary>
    public const string NeedsDownloadOnHost = "needs_download_on_host";

    public const string OfflineCatalogueUnavailable = "offline_catalogue_unavailable";
    public const string EngineMissing = "engine_missing";

    /// <summary>The load or download stopped with an error.</summary>
    public const string LoadFailed = "load_failed";

    /// <summary>The download stopped with an error.</summary>
    public const string DownloadFailed = "download_failed";

    /// <summary>
    /// Set by the client library, never by a host: the host is older and has no negotiation. Send requests without a
    /// model name (or with an id from <c>GET /v1/models</c>) as before.
    /// </summary>
    public const string NotSupported = "not_supported";
}

/// <summary>Plain-language next steps a refusal may suggest.</summary>
public static class NegotiationSuggestedActions
{
    /// <summary>Unload loaded models in Portal AI Host to free memory.</summary>
    public const string UnloadModels = "unload_models";

    /// <summary>Open Portal AI Host &gt; Models so the user can remove models they no longer need (never done automatically).</summary>
    public const string OpenModelsToRemove = "open_models_to_remove";

    /// <summary>Try again later.</summary>
    public const string RetryLater = "retry_later";

    /// <summary>Ask the PC owner to download the model on the PC.</summary>
    public const string AskOwnerToDownload = "ask_owner_to_download";

    /// <summary>Use the installed alternative the response names.</summary>
    public const string UseInstalledAlternative = "use_installed_alternative";
}

/// <summary>Quality tiers of a negotiation request.</summary>
public static class NegotiationQualities
{
    public const string Best = "best";
    public const string Balanced = "balanced";
    public const string Fast = "fast";

    public static bool IsValid(string? value) => value is Best or Balanced or Fast;
}

/// <summary>Capability flags a negotiation may require (<c>needs</c>). Every flag listed is a hard filter.</summary>
public static class NegotiationNeeds
{
    public const string Vision = "vision";
    public const string Tools = "tools";
    public const string JsonSchema = "json_schema";
    public const string Reasoning = "reasoning";
    public const string Streaming = "streaming";
    public const string Embeddings = "embeddings";
}

/// <summary>POST /host/models/negotiate: what the caller needs, not which model.</summary>
public sealed class ModelNegotiateRequest
{
    /// <summary>Workload hint, for example <c>chat</c>, <c>long-document-assembly</c>, <c>coding</c>, <c>embedding</c>.</summary>
    public string? Task { get; set; }

    /// <summary>Explicit model kind (<see cref="ModelKinds"/>); derived from <see cref="Task"/> when null.</summary>
    public string? Kind { get; set; }

    /// <summary>Smallest usable context in tokens, or null.</summary>
    public int? MinContext { get; set; }

    /// <summary>Required capabilities (<see cref="NegotiationNeeds"/>). Unknown flags match no model.</summary>
    public List<string>? Needs { get; set; }

    /// <summary><see cref="NegotiationQualities"/>; null reads as balanced.</summary>
    public string? Quality { get; set; }

    /// <summary>Seconds the caller will wait for a load (0 = answer at once, never queue). Null reads as 60; clamped to 0..3600.</summary>
    public int? MaxWaitSec { get; set; }

    /// <summary><c>interactive</c> or <c>batch</c> (<see cref="PriorityValues"/>); null reads the X-Portal-Priority header, else interactive.</summary>
    public string? Priority { get; set; }

    /// <summary>Preferred model when it meets every requirement (breaks ties only).</summary>
    public string? PreferredModelId { get; set; }

    /// <summary>Lease lifetime in seconds; null reads as 300, clamped to 30..1800.</summary>
    public int? LeaseTtlSec { get; set; }
}

/// <summary>The model a negotiation chose.</summary>
public sealed class NegotiatedModel
{
    public string ModelId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Kind { get; set; } = ModelKinds.Chat;

    /// <summary>Largest context the model supports (0 when unknown).</summary>
    public int ContextTokens { get; set; }

    /// <summary>Capability flags the model has (<see cref="NegotiationNeeds"/>).</summary>
    public List<string> Capabilities { get; set; } = new();

    /// <summary>Estimated generation speed on this PC, or null when unknown.</summary>
    public double? EstimatedTps { get; set; }
}

/// <summary>Memory the chosen model would use once loaded.</summary>
public sealed class NegotiationMemoryImpact
{
    public long VramBytes { get; set; }
    public long RamBytes { get; set; }

    /// <summary>Share of the GPU budget planned after the load, or null without a graphics card.</summary>
    public int? GpuBudgetPercentAfter { get; set; }
}

/// <summary>A loaded model the load may unload (least recently used first).</summary>
public sealed class NegotiationUnloadPreview
{
    public string Slot { get; set; } = "";
    public string? ModelId { get; set; }
    public string? DisplayName { get; set; }
    public long VramBytes { get; set; }
    public long RamBytes { get; set; }
}

/// <summary>
/// A download offer (state needs-download) or a licence to accept (state needs-consent). Size and licence come from the
/// signed model list only. Send <see cref="ConsentToken"/> back with the user's answer; it is bound to this negotiation,
/// this model and the calling app, valid 15 minutes and usable once.
/// </summary>
public sealed class NegotiationDownloadOffer
{
    public string ModelId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public long BytesTotal { get; set; }

    /// <summary>For example "19.0 GB".</summary>
    public string SizeDisplay { get; set; } = "";

    public string? LicenceSpdx { get; set; }
    public string? LicenceUrl { get; set; }
    public bool CommercialOk { get; set; }

    /// <summary>True when the licence must be read and accepted by the user (<c>licence_accepted: true</c>).</summary>
    public bool ClickThroughRequired { get; set; }

    /// <summary>A plain-language question for the app's own chat, for example "This needs Qwen3 32B (19.0 GB, Apache-2.0). Download it?".</summary>
    public string SuggestedPrompt { get; set; } = "";

    /// <summary>Echo this in <c>POST /host/models/negotiate/{id}/download</c>.</summary>
    public string ConsentToken { get; set; } = "";

    /// <summary>When <see cref="ConsentToken"/> stops being valid.</summary>
    public DateTimeOffset ConsentExpiresAt { get; set; }
}

/// <summary>An installed model that meets every hard requirement, offered next to a download.</summary>
public sealed class NegotiationAlternative
{
    public string ModelId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public int ContextTokens { get; set; }
}

/// <summary>Why a negotiation was refused or failed.</summary>
public sealed class NegotiationRefusal
{
    /// <summary><see cref="NegotiationRefusalReasons"/>.</summary>
    public string Reason { get; set; } = "";

    public string Message { get; set; } = "";

    /// <summary><see cref="NegotiationSuggestedActions"/>.</summary>
    public List<string> SuggestedActions { get; set; } = new();

    /// <summary>For low_disk: free bytes on the models drive.</summary>
    public long? FreeBytes { get; set; }

    /// <summary>For low_disk: free bytes the download needs (size, downloader headroom and the kept-free reserve).</summary>
    public long? NeededBytes { get; set; }

    /// <summary>For low_disk: the kept-free reserve (default 50 GB).</summary>
    public long? MinFreeBytes { get; set; }

    /// <summary>For pinned_conflict: the kept-loaded models holding the memory.</summary>
    public List<string>? PinnedModels { get; set; }
}

/// <summary>A model lease: while it is held, the model is not unloaded for being idle and is never evicted.</summary>
public sealed class ModelLeaseInfo
{
    public string LeaseId { get; set; } = "";
    public string ModelId { get; set; } = "";
    public string Slot { get; set; } = "";

    /// <summary><see cref="PriorityValues"/>.</summary>
    public string Priority { get; set; } = PriorityValues.Interactive;

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Send a heartbeat at least this often (a third of the lifetime).</summary>
    public int HeartbeatIntervalSec { get; set; }

    public int TtlSec { get; set; }

    /// <summary>Holder app id. Filled for the admin pipe only.</summary>
    public string? AppId { get; set; }

    /// <summary>Holder app name. Filled for the admin pipe only.</summary>
    public string? AppName { get; set; }

    /// <summary>Holder device id when a paired device holds it. Filled for the admin pipe only.</summary>
    public string? DeviceId { get; set; }
}

/// <summary>Answer of POST /host/models/negotiate and GET /host/models/negotiate/{id}.</summary>
public sealed class ModelNegotiateResponse
{
    public string NegotiationId { get; set; } = "";

    /// <summary><see cref="NegotiationStates"/>.</summary>
    public string State { get; set; } = NegotiationStates.Refused;

    public NegotiatedModel? Model { get; set; }

    /// <summary>Estimated seconds until ready (0 when ready).</summary>
    public int EtaSec { get; set; }

    /// <summary>For queued: position among waiting negotiations of the same kind (1 = next).</summary>
    public int? QueuePosition { get; set; }

    /// <summary>For downloading: bytes done so far.</summary>
    public long? BytesDone { get; set; }

    public NegotiationMemoryImpact? MemoryImpact { get; set; }

    public List<NegotiationUnloadPreview> WouldUnload { get; set; } = new();

    /// <summary>For needs-download.</summary>
    public NegotiationDownloadOffer? Download { get; set; }

    /// <summary>For needs-consent: the licence to accept (the same shape as <see cref="Download"/>).</summary>
    public NegotiationDownloadOffer? Consent { get; set; }

    public NegotiationAlternative? AlternativeInstalled { get; set; }

    /// <summary>For ready.</summary>
    public ModelLeaseInfo? Lease { get; set; }

    /// <summary>For refused and failed.</summary>
    public NegotiationRefusal? Refusal { get; set; }

    /// <summary>When the host forgets this negotiation if it is not ready.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>POST /host/models/negotiate/{id}/download: the user's answer to a download or licence question.</summary>
public sealed class NegotiationDownloadRequest
{
    /// <summary>Must equal the model id the negotiation offered.</summary>
    public string ModelId { get; set; } = "";

    /// <summary>The <c>consent_token</c> of the offer.</summary>
    public string ConsentToken { get; set; } = "";

    /// <summary>True only after the user said yes.</summary>
    public bool UserConsented { get; set; }

    /// <summary>True only after the user read and accepted a click-through licence.</summary>
    public bool LicenceAccepted { get; set; }
}

/// <summary>GET /host/models/leases (the caller's own) and the admin pipe's leases.list (all).</summary>
public sealed class ModelLeaseList
{
    public List<ModelLeaseInfo> Leases { get; set; } = new();
}

/// <summary>One negotiation as the PC owner sees it (admin pipe negotiation.list). Ids and names only.</summary>
public sealed class NegotiationSummary
{
    public string NegotiationId { get; set; } = "";
    public string State { get; set; } = "";
    public string? AppId { get; set; }
    public string? AppName { get; set; }
    public string? DeviceId { get; set; }
    public string? ModelId { get; set; }
    public string? DisplayName { get; set; }
    public string Kind { get; set; } = "";
    public string Priority { get; set; } = PriorityValues.Interactive;
    public DateTimeOffset CreatedAt { get; set; }
    public long? BytesTotal { get; set; }
    public long? BytesDone { get; set; }
}

/// <summary>Answer of the admin pipe's negotiation.list.</summary>
public sealed class NegotiationSnapshot
{
    public List<NegotiationSummary> Negotiations { get; set; } = new();
}

/// <summary>Payload of negotiation.cancel (admin pipe).</summary>
public sealed class CancelNegotiationCommand
{
    public string NegotiationId { get; set; } = "";
}

/// <summary>Payload of leases.force_release (admin pipe).</summary>
public sealed class ForceReleaseLeaseCommand
{
    public string LeaseId { get; set; } = "";
}
