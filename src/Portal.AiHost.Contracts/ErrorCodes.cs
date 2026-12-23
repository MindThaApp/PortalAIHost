using System.Text.Json;

namespace Portal.AiHost.Contracts;

/// <summary>Stable error codes (api-v1.md section 5). Clients switch on these, never on message text.</summary>
public static class ErrorCodes
{
    public const string InvalidRequest = "invalid_request";
    public const string UnsupportedParameter = "unsupported_parameter";
    public const string ContextLengthExceeded = "context_length_exceeded";
    public const string AuthRequired = "auth_required";
    public const string TokenInvalid = "token_invalid";
    public const string TokenRevoked = "token_revoked";
    public const string AccessDenied = "access_denied";
    public const string AppPaused = "app_paused";
    public const string ForbiddenOrigin = "forbidden_origin";
    public const string NotFound = "not_found";
    public const string FeatureDisabled = "feature_disabled";
    public const string RequestTooLarge = "request_too_large";
    public const string QueueFull = "queue_full";
    public const string RateLimited = "rate_limited";
    public const string NoModel = "no_model";
    public const string ModelLoading = "model_loading";
    public const string EngineRestarting = "engine_restarting";
    public const string InsufficientMemory = "insufficient_memory";
    public const string HostStopping = "host_stopping";
    public const string AuthUnavailable = "auth_unavailable";
    public const string RemoteUnreachable = "remote_unreachable";
    public const string DeviceUnauthorized = "device_unauthorized";
    public const string PairingFailed = "pairing_failed";
    public const string ModelControlRequired = "model_control_required";
    public const string ModelConflict = "model_conflict";
    public const string ModelNotFound = "model_not_found";
    public const string DevicePaused = "device_paused";
    public const string DeviceQuietHours = "device_quiet_hours";
    public const string HostBusyGaming = "host_busy_gaming";
    public const string DeviceLimitReached = "device_limit_reached";
    public const string DeadlineExceeded = "deadline_exceeded";
    public const string ConsentRequired = "consent_required";
    public const string UnsupportedAudio = "unsupported_audio";
    public const string UnsupportedMedia = "unsupported_media";
    public const string VoiceNotFound = "voice_not_found";
    public const string VoiceInUse = "voice_in_use";
    public const string EngineError = "engine_error";
    public const string InternalError = "internal_error";

    /// <summary>The engine this request needs is not part of this installation (for example the generation engine).</summary>
    public const string EngineMissing = "engine_missing";

    /// <summary>Windows Smart App Control or Application Control policy blocked the engine or helper from starting.</summary>
    public const string EngineBlockedByWindows = "engine_blocked_by_windows";
    /// <summary>MP4 audio needs the Windows AAC encoder (Media Feature Pack on Windows N editions); the client shows its own localized text.</summary>
    public const string AudioEncoderMissing = "audio_encoder_missing";

    /// <summary>No installed model of the needed kind, or the named model is not installed.</summary>
    public const string ModelNotInstalled = "model_not_installed";

    /// <summary>No detected face of the picture overlaps the box the caller chose (POST /host/faces/embed).</summary>
    public const string FaceNotFound = "face_not_found";

    /// <summary>The tier needs hardware or an add-on this PC does not have.</summary>
    public const string TierUnavailable = "tier_unavailable";

    /// <summary>Resume was asked for a job that is not paused.</summary>
    public const string NotPaused = "not_paused";

    /// <summary>The upload has a supported type but its picture could not be decoded (damaged or truncated file).</summary>
    public const string DecodeFailed = "decode_failed";

    /// <summary>A source audio is longer than the job takes (details: max_s, source_s).</summary>
    public const string AudioTooLong = "audio_too_long";

    /// <summary>Not enough free disk space on this PC for the job's outputs (details: needed_bytes).</summary>
    public const string InsufficientStorage = "insufficient_storage";

    /// <summary>X-Portal-Local-Only was sent and the request could only be served by the paired PC (client mode).</summary>
    public const string RemoteRouteRefused = "remote_route_refused";

    /// <summary>A tool token whose expiry date has passed.</summary>
    public const string TokenExpired = "token_expired";

    /// <summary>The user switched tool access off in the host; tool tokens are kept but refused.</summary>
    public const string ToolAccessOff = "tool_access_off";

    /// <summary>The tool token does not grant the endpoint that was called.</summary>
    public const string ToolScopeDenied = "tool_scope_denied";

    /// <summary>Paired devices only: the owner switched off the capability this route needs; details.capability names it.</summary>
    public const string CapabilityNotAllowed = "capability_not_allowed";

    /// <summary>The tool token's requests-per-minute or concurrency limit is used up; details.reason says which.</summary>
    public const string ToolLimitReached = "tool_limit_reached";

    /// <summary>The local app that serves an external model (Ollama, LM Studio, Jan...) is not answering; details.reason says why.</summary>
    public const string BackendUnavailable = "backend_unavailable";

    /// <summary>The request uses tools, json_schema, pictures or embeddings on an external model that does not report that feature.</summary>
    public const string FeatureNotSupported = "feature_not_supported";

    /// <summary>The request names an external model, and the user has not allowed this app to use models from other apps.</summary>
    public const string ExternalModelsNotAllowed = "external_models_not_allowed";

    /// <summary>A job's error only: the Host stopped (crash or restart) while the job was running, or could not queue it again.</summary>
    public const string InterruptedByRestart = "interrupted_by_restart";
    public const string CloudCapReached = "cloud_cap_reached";

    /// <summary>The routing policy, a missing cloud key or price, or the monthly cloud cap leaves no place to run the request; the message names which.</summary>
    public const string CloudRoutingBlocked = "cloud_routing_blocked";

    /// <summary>POST .../confirm over the API: a cloud job is confirmed in the Host window only, never with an API token.</summary>
    public const string ConfirmationRequiredInHost = "confirmation_required_in_host";

    /// <summary>The cloud price changed after it was shown: the answer carries the new figure; confirm again if it is fine.</summary>
    public const string PriceChanged = "price_changed";

    /// <summary>The job is not waiting for a confirmation (already sent, finished or expired).</summary>
    public const string JobNotAwaitingConfirmation = "job_not_awaiting_confirmation";

    /// <summary>The <c>client_ref</c> already belongs to a job of this app and device with different content. Nothing was started.</summary>
    public const string ClientRefConflict = "client_ref_conflict";

    /// <summary>The <c>client_ref</c> was used for a job whose details are gone or whose unknown end was settled. Nothing was started.</summary>
    public const string ClientRefExpired = "client_ref_expired";

    /// <summary>The Host remembers no further <c>client_ref</c> of this app until old ones run out. Nothing was started; sending it again does not help.</summary>
    public const string ClientRefLimit = "client_ref_limit";

    /// <summary>A job with a <c>client_ref</c> could not be saved on this PC, so it was not started. Send it again with the same ref.</summary>
    public const string JobNotSaved = "job_not_saved";

    /// <summary>A job's error only: the Host stopped while the job was at the cloud provider and does not know how it ended. It never starts again by itself.</summary>
    public const string CloudJobUnknown = "cloud_job_unknown";
}

/// <summary>Values of the error type field.</summary>
public static class ErrorTypes
{
    public const string InvalidRequest = "invalid_request_error";
    public const string Authentication = "authentication_error";
    public const string Permission = "permission_error";
    public const string NotFound = "not_found_error";
    public const string Conflict = "conflict_error";
    public const string RateLimit = "rate_limit_error";
    public const string Unavailable = "unavailable";
    public const string Timeout = "timeout";
    public const string Server = "server_error";
}

/// <summary>HTTP status, error type and retry advice for one error code.</summary>
public readonly record struct ErrorInfo(int HttpStatus, string Type, bool Retryable);

/// <summary>Lookup of every v1 error code.</summary>
public static class ErrorCatalog
{
    private static readonly Dictionary<string, ErrorInfo> Map = new(StringComparer.Ordinal)
    {
        [ErrorCodes.InvalidRequest] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.UnsupportedParameter] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.ContextLengthExceeded] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.AuthRequired] = new(401, ErrorTypes.Authentication, false),
        [ErrorCodes.TokenInvalid] = new(401, ErrorTypes.Authentication, false),
        [ErrorCodes.TokenRevoked] = new(401, ErrorTypes.Authentication, false),
        [ErrorCodes.DeviceUnauthorized] = new(401, ErrorTypes.Authentication, false),
        [ErrorCodes.PairingFailed] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.AccessDenied] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.ModelControlRequired] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.ModelConflict] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.ModelNotFound] = new(404, ErrorTypes.NotFound, false),
        [ErrorCodes.DevicePaused] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.DeviceQuietHours] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.HostBusyGaming] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.DeviceLimitReached] = new(429, ErrorTypes.RateLimit, true),
        [ErrorCodes.AppPaused] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.ForbiddenOrigin] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.NotFound] = new(404, ErrorTypes.NotFound, false),
        [ErrorCodes.FeatureDisabled] = new(404, ErrorTypes.NotFound, false),
        [ErrorCodes.RequestTooLarge] = new(413, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.QueueFull] = new(429, ErrorTypes.RateLimit, true),
        [ErrorCodes.RateLimited] = new(429, ErrorTypes.RateLimit, true),
        [ErrorCodes.NoModel] = new(503, ErrorTypes.Unavailable, false),
        [ErrorCodes.ModelLoading] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.EngineRestarting] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.InsufficientMemory] = new(503, ErrorTypes.Unavailable, false),
        [ErrorCodes.HostStopping] = new(503, ErrorTypes.Unavailable, false),
        [ErrorCodes.AuthUnavailable] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.RemoteUnreachable] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.DeadlineExceeded] = new(504, ErrorTypes.Timeout, false),
        [ErrorCodes.ConsentRequired] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.UnsupportedAudio] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.UnsupportedMedia] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.VoiceNotFound] = new(404, ErrorTypes.NotFound, false),
        [ErrorCodes.VoiceInUse] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.EngineError] = new(500, ErrorTypes.Server, true),
        [ErrorCodes.InternalError] = new(500, ErrorTypes.Server, true),
        [ErrorCodes.EngineMissing] = new(503, ErrorTypes.Unavailable, false),
        [ErrorCodes.EngineBlockedByWindows] = new(503, ErrorTypes.Unavailable, false),
        [ErrorCodes.AudioEncoderMissing] = new(503, ErrorTypes.Unavailable, false),
        [ErrorCodes.ModelNotInstalled] = new(404, ErrorTypes.NotFound, false),
        [ErrorCodes.FaceNotFound] = new(404, ErrorTypes.NotFound, false),
        [ErrorCodes.TierUnavailable] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.NotPaused] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.DecodeFailed] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.AudioTooLong] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.InsufficientStorage] = new(507, ErrorTypes.Unavailable, false),
        [ErrorCodes.RemoteRouteRefused] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.TokenExpired] = new(401, ErrorTypes.Authentication, false),
        [ErrorCodes.ToolAccessOff] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.ToolScopeDenied] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.CapabilityNotAllowed] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.ToolLimitReached] = new(429, ErrorTypes.RateLimit, true),
        [ErrorCodes.BackendUnavailable] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.FeatureNotSupported] = new(400, ErrorTypes.InvalidRequest, false),
        [ErrorCodes.ExternalModelsNotAllowed] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.InterruptedByRestart] = new(500, ErrorTypes.Server, true),
        [ErrorCodes.CloudCapReached] = new(429, ErrorTypes.RateLimit, false),
        [ErrorCodes.CloudRoutingBlocked] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.ConfirmationRequiredInHost] = new(403, ErrorTypes.Permission, false),
        [ErrorCodes.PriceChanged] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.JobNotAwaitingConfirmation] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.ClientRefConflict] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.ClientRefExpired] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.ClientRefLimit] = new(409, ErrorTypes.Conflict, false),
        [ErrorCodes.JobNotSaved] = new(503, ErrorTypes.Unavailable, true),
        [ErrorCodes.CloudJobUnknown] = new(500, ErrorTypes.Server, false),
    };

    public static IReadOnlyCollection<string> AllCodes => Map.Keys;

    public static bool TryGet(string code, out ErrorInfo info) => Map.TryGetValue(code, out info);

    public static ErrorInfo Get(string code) =>
        Map.TryGetValue(code, out var info) ? info : new ErrorInfo(500, ErrorTypes.Server, false);

    /// <summary>Builds a complete envelope for a code, using the catalogued type.</summary>
    public static ApiError Create(string code, string message, string? param = null,
        int? retryAfterMs = null, Dictionary<string, JsonElement>? details = null) =>
        new()
        {
            Error = new ApiErrorBody
            {
                Message = message,
                Type = Get(code).Type,
                Code = code,
                Param = param,
                RetryAfterMs = retryAfterMs,
                Details = details,
            },
        };
}
