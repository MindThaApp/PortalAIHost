namespace Portal.AiHost.Core.Backends.Media;

/// <summary>The remote or local media backends managed by the AI Max media backend registry.</summary>
public enum MediaBackendKind
{
    ComfyUi,
    SpeechServer,
    LmStudioOrLlamaServer,
}

/// <summary>Explicit lifecycle and health state for a media backend.</summary>
public enum MediaBackendState
{
    Unconfigured,
    Checking,
    Offline,
    AuthFailed,
    VersionMismatch,
    Busy,
    Ready,
}

/// <summary>Primary corrective or operational action for a media backend in its current state.</summary>
public enum MediaBackendActionId
{
    Configure,
    CancelCheck,
    RetryCheck,
    UpdateCredentials,
    UpdateBackend,
    RefreshQueue,
    OpenWorkspace,
}

/// <summary>The single primary action shown for a media backend state.</summary>
public sealed record MediaBackendPrimaryAction(
    MediaBackendActionId Id,
    string Label,
    string Tooltip,
    bool Enabled);

/// <summary>Explicit enablement, visibility, and disabled-reason tooltip for one UI control.</summary>
public sealed record MediaBackendControlState(
    string ControlId,
    string Label,
    bool Enabled,
    bool Visible,
    string? DisabledReasonTooltip);

/// <summary>Optional diagnostic details captured during a backend health probe.</summary>
public sealed record MediaBackendProbeDetails(
    string? EndpointUrl = null,
    string? CauseDetail = null,
    string? DetectedVersion = null,
    string? RequiredMinimumVersion = null,
    int ActiveJobs = 0,
    int QueuedJobs = 0,
    int? HttpStatusCode = null);

/// <summary>Immutable health and UI-control snapshot for one media backend.</summary>
public sealed record MediaBackendHealthSnapshot(
    MediaBackendKind Kind,
    string DisplayName,
    string? EndpointUrl,
    MediaBackendState State,
    string StatusLine,
    MediaBackendPrimaryAction PrimaryAction,
    IReadOnlyList<MediaBackendControlState> Controls,
    string? DetectedVersion,
    string? RequiredMinimumVersion,
    int ActiveJobs,
    int QueuedJobs,
    DateTimeOffset CheckedAt)
{
    /// <summary>Finds a control state by its stable identifier.</summary>
    public MediaBackendControlState GetControl(string controlId) =>
        Controls.First(c => string.Equals(c.ControlId, controlId, StringComparison.Ordinal));
}

/// <summary>
/// Builds the explicit, deterministic state model for each media backend.
/// Every state has one honest status line naming the real cause, one primary action,
/// and explicit control enablement with disabled-reason tooltips.
/// </summary>
public static class MediaBackendStateModel
{
    public const string ControlRunJob = "run-job";
    public const string ControlTestConnection = "test-connection";
    public const string ControlEditEndpoint = "edit-endpoint";
    public const string ControlEditCredentials = "edit-credentials";

    public static string DisplayNameOf(MediaBackendKind kind) => kind switch
    {
        MediaBackendKind.ComfyUi => "ComfyUI",
        MediaBackendKind.SpeechServer => "Speech Server (Speaches / WhisperX)",
        MediaBackendKind.LmStudioOrLlamaServer => "LM Studio / llama-server",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown media backend kind."),
    };

    public static MediaBackendHealthSnapshot BuildSnapshot(
        MediaBackendKind kind,
        MediaBackendState state,
        MediaBackendProbeDetails? details = null,
        DateTimeOffset? checkedAt = null)
    {
        var name = DisplayNameOf(kind);
        var d = details ?? new MediaBackendProbeDetails();
        var timestamp = checkedAt ?? DateTimeOffset.UtcNow;

        var statusLine = BuildStatusLine(kind, name, state, d);
        var primaryAction = BuildPrimaryAction(name, state);
        var controls = BuildControls(name, state, d);

        return new MediaBackendHealthSnapshot(
            Kind: kind,
            DisplayName: name,
            EndpointUrl: d.EndpointUrl,
            State: state,
            StatusLine: statusLine,
            PrimaryAction: primaryAction,
            Controls: controls,
            DetectedVersion: d.DetectedVersion,
            RequiredMinimumVersion: d.RequiredMinimumVersion,
            ActiveJobs: d.ActiveJobs,
            QueuedJobs: d.QueuedJobs,
            CheckedAt: timestamp);
    }

    private static string BuildStatusLine(
        MediaBackendKind kind,
        string name,
        MediaBackendState state,
        MediaBackendProbeDetails d)
    {
        var endpoint = string.IsNullOrWhiteSpace(d.EndpointUrl) ? "no endpoint set" : d.EndpointUrl;
        var cause = string.IsNullOrWhiteSpace(d.CauseDetail) ? null : d.CauseDetail.Trim();

        return state switch
        {
            MediaBackendState.Unconfigured =>
                $"{name} is not configured: enter a local or LAN endpoint URL to enable it.",

            MediaBackendState.Checking =>
                $"Checking {name} health at {endpoint}...",

            MediaBackendState.Offline => cause is not null
                ? $"{name} is offline at {endpoint}: {cause}"
                : $"{name} is offline: could not reach {endpoint}.",

            MediaBackendState.AuthFailed => d.HttpStatusCode is { } code
                ? $"{name} rejected credentials at {endpoint} (HTTP {code}): check the API key."
                : $"{name} rejected credentials at {endpoint}: check the API key.",

            MediaBackendState.VersionMismatch =>
                $"{name} version mismatch at {endpoint}: found {d.DetectedVersion ?? "unknown"}, requires {d.RequiredMinimumVersion ?? "a newer version"} or later.",

            MediaBackendState.Busy => BuildBusyStatus(kind, name, d),

            MediaBackendState.Ready => d.DetectedVersion is { Length: > 0 } ver
                ? $"{name} is ready at {endpoint} (version {ver})."
                : $"{name} is ready at {endpoint}.",

            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown media backend state."),
        };
    }

    private static string BuildBusyStatus(MediaBackendKind kind, string name, MediaBackendProbeDetails d)
    {
        var endpoint = string.IsNullOrWhiteSpace(d.EndpointUrl) ? "the configured endpoint" : d.EndpointUrl;
        if (d.ActiveJobs > 0 || d.QueuedJobs > 0)
        {
            return $"{name} is busy at {endpoint}: {d.ActiveJobs} running, {d.QueuedJobs} queued.";
        }

        if (!string.IsNullOrWhiteSpace(d.CauseDetail))
        {
            return $"{name} is busy at {endpoint}: {d.CauseDetail.Trim()}";
        }

        return kind switch
        {
            MediaBackendKind.ComfyUi => $"{name} is busy at {endpoint}: another workflow is currently executing.",
            MediaBackendKind.SpeechServer => $"{name} is busy at {endpoint}: another transcription or synthesis job is running.",
            MediaBackendKind.LmStudioOrLlamaServer => $"{name} is busy at {endpoint}: all inference slots are currently occupied.",
            _ => $"{name} is busy at {endpoint}.",
        };
    }

    private static MediaBackendPrimaryAction BuildPrimaryAction(string name, MediaBackendState state) => state switch
    {
        MediaBackendState.Unconfigured => new(
            MediaBackendActionId.Configure,
            "Configure",
            $"Enter the endpoint URL for {name}.",
            Enabled: true),

        MediaBackendState.Checking => new(
            MediaBackendActionId.CancelCheck,
            "Cancel",
            $"Cancel the active health check for {name}.",
            Enabled: true),

        MediaBackendState.Offline => new(
            MediaBackendActionId.RetryCheck,
            "Retry",
            $"Re-run the health check for {name}.",
            Enabled: true),

        MediaBackendState.AuthFailed => new(
            MediaBackendActionId.UpdateCredentials,
            "Update key",
            $"Enter a valid API key for {name}.",
            Enabled: true),

        MediaBackendState.VersionMismatch => new(
            MediaBackendActionId.UpdateBackend,
            "Check version",
            $"Update {name} to the minimum required version and re-check.",
            Enabled: true),

        MediaBackendState.Busy => new(
            MediaBackendActionId.RefreshQueue,
            "Refresh status",
            $"Check whether {name} has finished its active jobs.",
            Enabled: true),

        MediaBackendState.Ready => new(
            MediaBackendActionId.OpenWorkspace,
            "Use backend",
            $"Start a job on {name}.",
            Enabled: true),

        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown media backend state."),
    };

    private static IReadOnlyList<MediaBackendControlState> BuildControls(
        string name,
        MediaBackendState state,
        MediaBackendProbeDetails d)
    {
        var runEnabled = state == MediaBackendState.Ready;
        var runVisible = state != MediaBackendState.Unconfigured;
        var runDisabledReason = state switch
        {
            MediaBackendState.Unconfigured => $"Configure {name} before running jobs.",
            MediaBackendState.Checking => $"Wait for the {name} health check to finish before running jobs.",
            MediaBackendState.Offline => $"{name} is offline and cannot accept jobs.",
            MediaBackendState.AuthFailed => $"Update the API key for {name} before running jobs.",
            MediaBackendState.VersionMismatch => $"Update {name} to version {d.RequiredMinimumVersion ?? "the required minimum"} before running jobs.",
            MediaBackendState.Busy => $"{name} is currently busy processing another job.",
            MediaBackendState.Ready => null,
            _ => $"{name} is not ready.",
        };

        var testEnabled = state is not (MediaBackendState.Unconfigured or MediaBackendState.Checking);
        var testDisabledReason = state switch
        {
            MediaBackendState.Unconfigured => $"Enter an endpoint URL for {name} before testing the connection.",
            MediaBackendState.Checking => $"A health check for {name} is already in progress.",
            _ => null,
        };

        var editEndpointEnabled = state != MediaBackendState.Checking;
        var editEndpointDisabledReason = state == MediaBackendState.Checking
            ? $"Wait for the {name} health check to finish before changing the endpoint."
            : null;

        var editCredentialsEnabled = state is not (MediaBackendState.Unconfigured or MediaBackendState.Checking);
        var editCredentialsDisabledReason = state switch
        {
            MediaBackendState.Unconfigured => $"Configure the {name} endpoint before setting credentials.",
            MediaBackendState.Checking => $"Wait for the {name} health check to finish before updating credentials.",
            _ => null,
        };

        return
        [
            new MediaBackendControlState(ControlRunJob, "Run job", runEnabled, runVisible, runDisabledReason),
            new MediaBackendControlState(ControlTestConnection, "Test connection", testEnabled, Visible: true, testDisabledReason),
            new MediaBackendControlState(ControlEditEndpoint, "Endpoint", editEndpointEnabled, Visible: true, editEndpointDisabledReason),
            new MediaBackendControlState(ControlEditCredentials, "Credentials", editCredentialsEnabled, Visible: true, editCredentialsDisabledReason),
        ];
    }
}
