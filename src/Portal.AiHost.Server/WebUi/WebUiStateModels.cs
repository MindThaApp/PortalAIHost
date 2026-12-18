namespace Portal.AiHost.Server.WebUi;

public enum WebPageStatusKind
{
    Ready,
    Info,
    Warning,
    Error,
    Locked,
}

public enum WebSessionMode
{
    Unauthenticated,
    GuestReadOnly,
    PairedDevice,
}

public sealed record WebControlState(
    string Id,
    string Label,
    bool Visible,
    bool Enabled,
    string Tooltip,
    string? DisabledReason = null);

public sealed record WebActionState(
    string Id,
    string Label,
    string Tooltip,
    bool Enabled = true,
    bool IsPrimary = true);

// ---------------------------------------------------------------------------
// 1. Pairing / Sign-In Page State Model
// ---------------------------------------------------------------------------

public enum WebPairingStatus
{
    OffNetworkBlocked,
    PairingUnavailable,
    ReadyToPair,
    Verifying,
    CodeInvalid,
    CodeExpired,
    RateLimited,
    GuestReadOnly,
    Paired,
}

public sealed record WebPairingInput(
    bool IsHomeNetwork,
    WebSessionMode SessionMode,
    bool PairingCodeOpen,
    bool GuestModeAllowed,
    bool IsVerifying = false,
    bool LastCodeInvalid = false,
    bool LastCodeExpired = false,
    int? RetryAfterSeconds = null,
    string? PairedDeviceName = null,
    string? HostName = null);

public sealed record WebPairingState(
    WebPairingStatus Status,
    WebPageStatusKind StatusKind,
    string StatusLine,
    WebActionState PrimaryAction,
    IReadOnlyList<WebControlState> Controls,
    WebSessionMode SessionMode,
    string? HostName,
    string? PairedDeviceName);

public static class WebPairingStateModel
{
    public static WebPairingState Evaluate(WebPairingInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!input.IsHomeNetwork)
        {
            return new WebPairingState(
                Status: WebPairingStatus.OffNetworkBlocked,
                StatusKind: WebPageStatusKind.Locked,
                StatusLine: "The browser interface is only available on your home network.",
                PrimaryAction: new WebActionState("retry-network", "Check connection", "Reconnect to your home Wi-Fi or LAN and try again."),
                Controls:
                [
                    new WebControlState("code-input", "Pairing code", false, false, "Enter the 6-digit code shown on the host PC.", "Unavailable outside your home network."),
                    new WebControlState("pair-submit", "Pair browser", false, false, "Pair this browser with the host PC.", "Unavailable outside your home network."),
                    new WebControlState("guest-continue", "Guest view", false, false, "Open read-only view without pairing.", "Unavailable outside your home network."),
                    new WebControlState("sign-out", "Sign out", false, false, "End the current browser session.", "Not signed in."),
                ],
                SessionMode: WebSessionMode.Unauthenticated,
                HostName: input.HostName,
                PairedDeviceName: null);
        }

        if (input.SessionMode == WebSessionMode.PairedDevice)
        {
            var device = string.IsNullOrWhiteSpace(input.PairedDeviceName) ? "This browser" : input.PairedDeviceName;
            return new WebPairingState(
                Status: WebPairingStatus.Paired,
                StatusKind: WebPageStatusKind.Ready,
                StatusLine: $"Signed in as paired device \"{device}\".",
                PrimaryAction: new WebActionState("open-jobs", "Open Jobs", "Go to the Jobs page."),
                Controls:
                [
                    new WebControlState("code-input", "Pairing code", false, false, "Enter the 6-digit code shown on the host PC.", "Already paired."),
                    new WebControlState("pair-submit", "Pair browser", false, false, "Pair this browser with the host PC.", "Already paired."),
                    new WebControlState("guest-continue", "Guest view", false, false, "Open read-only view without pairing.", "Already paired."),
                    new WebControlState("sign-out", "Sign out", true, true, "End this paired browser session."),
                ],
                SessionMode: WebSessionMode.PairedDevice,
                HostName: input.HostName,
                PairedDeviceName: device);
        }

        if (input.SessionMode == WebSessionMode.GuestReadOnly)
        {
            var canUpgrade = input.PairingCodeOpen;
            return new WebPairingState(
                Status: WebPairingStatus.GuestReadOnly,
                StatusKind: WebPageStatusKind.Info,
                StatusLine: "Signed in as read-only guest. Pair this browser to run or cancel jobs.",
                PrimaryAction: canUpgrade
                    ? new WebActionState("pair-submit", "Pair browser", "Enter the 6-digit code from the host PC to unlock full control.")
                    : new WebActionState("open-jobs", "View Jobs", "Browse jobs in read-only mode."),
                Controls:
                [
                    new WebControlState("code-input", "Pairing code", true, canUpgrade, "Enter the 6-digit code shown on the host PC.", canUpgrade ? null : "Open a pairing code on the host PC first."),
                    new WebControlState("pair-submit", "Pair browser", true, canUpgrade, "Upgrade this guest session to a paired device.", canUpgrade ? null : "Open a pairing code on the host PC first."),
                    new WebControlState("guest-continue", "Guest view", false, false, "Already in guest read-only mode.", "Already in guest read-only mode."),
                    new WebControlState("sign-out", "Sign out", true, true, "Leave guest read-only mode."),
                ],
                SessionMode: WebSessionMode.GuestReadOnly,
                HostName: input.HostName,
                PairedDeviceName: null);
        }

        if (input.RetryAfterSeconds is > 0)
        {
            var wait = input.RetryAfterSeconds.Value;
            return new WebPairingState(
                Status: WebPairingStatus.RateLimited,
                StatusKind: WebPageStatusKind.Warning,
                StatusLine: $"Too many pairing attempts. Wait {wait} seconds before trying again.",
                PrimaryAction: new WebActionState("refresh-pairing", "Check again", "Check whether pairing is unlocked now."),
                Controls:
                [
                    new WebControlState("code-input", "Pairing code", true, false, "Enter the 6-digit code shown on the host PC.", $"Rate limited for {wait} seconds."),
                    new WebControlState("pair-submit", "Pair browser", true, false, "Pair this browser with the host PC.", $"Rate limited for {wait} seconds."),
                    GuestControl(input.GuestModeAllowed),
                    new WebControlState("sign-out", "Sign out", false, false, "End the current browser session.", "Not signed in."),
                ],
                SessionMode: WebSessionMode.Unauthenticated,
                HostName: input.HostName,
                PairedDeviceName: null);
        }

        if (input.IsVerifying)
        {
            return new WebPairingState(
                Status: WebPairingStatus.Verifying,
                StatusKind: WebPageStatusKind.Info,
                StatusLine: "Checking pairing code with the host PC...",
                PrimaryAction: new WebActionState("pair-submit", "Pairing...", "Waiting for the host PC to confirm the code.", Enabled: false),
                Controls:
                [
                    new WebControlState("code-input", "Pairing code", true, false, "Enter the 6-digit code shown on the host PC.", "Verification in progress."),
                    new WebControlState("pair-submit", "Pair browser", true, false, "Pair this browser with the host PC.", "Verification in progress."),
                    new WebControlState("guest-continue", "Guest view", input.GuestModeAllowed, false, "Open read-only view without pairing.", "Verification in progress."),
                    new WebControlState("sign-out", "Sign out", false, false, "End the current browser session.", "Not signed in."),
                ],
                SessionMode: WebSessionMode.Unauthenticated,
                HostName: input.HostName,
                PairedDeviceName: null);
        }

        if (input.LastCodeExpired)
        {
            return new WebPairingState(
                Status: WebPairingStatus.CodeExpired,
                StatusKind: WebPageStatusKind.Warning,
                StatusLine: "That pairing code expired. Open a new code on the host PC and try again.",
                PrimaryAction: new WebActionState("refresh-pairing", "Check for code", "Check if a new pairing code is open on the host PC."),
                Controls:
                [
                    new WebControlState("code-input", "Pairing code", true, input.PairingCodeOpen, "Enter the 6-digit code shown on the host PC.", input.PairingCodeOpen ? null : "Open a new pairing code on the host PC first."),
                    new WebControlState("pair-submit", "Pair browser", true, input.PairingCodeOpen, "Pair this browser with the host PC.", input.PairingCodeOpen ? null : "Open a new pairing code on the host PC first."),
                    GuestControl(input.GuestModeAllowed),
                    new WebControlState("sign-out", "Sign out", false, false, "End the current browser session.", "Not signed in."),
                ],
                SessionMode: WebSessionMode.Unauthenticated,
                HostName: input.HostName,
                PairedDeviceName: null);
        }

        if (input.LastCodeInvalid)
        {
            return new WebPairingState(
                Status: WebPairingStatus.CodeInvalid,
                StatusKind: WebPageStatusKind.Error,
                StatusLine: "The pairing code did not match. Check the 6-digit code on the host PC.",
                PrimaryAction: new WebActionState("pair-submit", "Try again", "Submit the corrected 6-digit pairing code.", Enabled: input.PairingCodeOpen),
                Controls:
                [
                    new WebControlState("code-input", "Pairing code", true, input.PairingCodeOpen, "Enter the 6-digit code shown on the host PC.", input.PairingCodeOpen ? null : "No pairing code is currently open."),
                    new WebControlState("pair-submit", "Pair browser", true, input.PairingCodeOpen, "Pair this browser with the host PC.", input.PairingCodeOpen ? null : "No pairing code is currently open."),
                    GuestControl(input.GuestModeAllowed),
                    new WebControlState("sign-out", "Sign out", false, false, "End the current browser session.", "Not signed in."),
                ],
                SessionMode: WebSessionMode.Unauthenticated,
                HostName: input.HostName,
                PairedDeviceName: null);
        }

        if (!input.PairingCodeOpen)
        {
            return new WebPairingState(
                Status: WebPairingStatus.PairingUnavailable,
                StatusKind: WebPageStatusKind.Info,
                StatusLine: "No pairing code is open on the host PC. Open Devices on the host PC to show a code.",
                PrimaryAction: input.GuestModeAllowed
                    ? new WebActionState("guest-continue", "Guest view", "Browse Jobs, Downloads, and Health in read-only mode.")
                    : new WebActionState("refresh-pairing", "Check again", "Check if a pairing code has been opened on the host PC."),
                Controls:
                [
                    new WebControlState("code-input", "Pairing code", true, false, "Enter the 6-digit code shown on the host PC.", "No pairing code is open on the host PC."),
                    new WebControlState("pair-submit", "Pair browser", true, false, "Pair this browser with the host PC.", "No pairing code is open on the host PC."),
                    GuestControl(input.GuestModeAllowed),
                    new WebControlState("sign-out", "Sign out", false, false, "End the current browser session.", "Not signed in."),
                ],
                SessionMode: WebSessionMode.Unauthenticated,
                HostName: input.HostName,
                PairedDeviceName: null);
        }

        return new WebPairingState(
            Status: WebPairingStatus.ReadyToPair,
            StatusKind: WebPageStatusKind.Ready,
            StatusLine: "A pairing code is open on the host PC. Enter the 6-digit code to sign in.",
            PrimaryAction: new WebActionState("pair-submit", "Pair browser", "Submit the 6-digit code to pair this browser."),
            Controls:
            [
                new WebControlState("code-input", "Pairing code", true, true, "Enter the 6-digit code shown on the host PC."),
                new WebControlState("pair-submit", "Pair browser", true, true, "Pair this browser with the host PC."),
                GuestControl(input.GuestModeAllowed),
                new WebControlState("sign-out", "Sign out", false, false, "End the current browser session.", "Not signed in."),
            ],
            SessionMode: WebSessionMode.Unauthenticated,
            HostName: input.HostName,
            PairedDeviceName: null);
    }

    private static WebControlState GuestControl(bool allowed) =>
        new("guest-continue", "Guest view", allowed, allowed,
            "Open read-only view without pairing.",
            allowed ? null : "Guest read-only mode is turned off on the host PC.");
}

// ---------------------------------------------------------------------------
// 2. Jobs Page State Model
// ---------------------------------------------------------------------------

public enum WebJobsStatus
{
    SignInRequired,
    GuestReadOnly,
    HostOffline,
    PausedByHost,
    Empty,
    Active,
    Error,
}

public sealed record WebJobsInput(
    WebSessionMode SessionMode,
    bool HostOnline,
    bool PausedByHost,
    string? PauseReason,
    int ActiveJobCount,
    int QueuedJobCount,
    int CompletedJobCount,
    string? ErrorMessage = null);

public sealed record WebJobsPageState(
    WebJobsStatus Status,
    WebPageStatusKind StatusKind,
    string StatusLine,
    WebActionState PrimaryAction,
    IReadOnlyList<WebControlState> Controls,
    int ActiveJobCount,
    int QueuedJobCount,
    int CompletedJobCount);

public static class WebJobsPageStateModel
{
    public static WebJobsPageState Evaluate(WebJobsInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.SessionMode == WebSessionMode.Unauthenticated)
        {
            return new WebJobsPageState(
                Status: WebJobsStatus.SignInRequired,
                StatusKind: WebPageStatusKind.Locked,
                StatusLine: "Sign in with a pairing code to view and manage jobs.",
                PrimaryAction: new WebActionState("go-pairing", "Sign in", "Open the Pairing page to sign in."),
                Controls:
                [
                    new WebControlState("refresh-jobs", "Refresh", false, false, "Reload the job list.", "Sign in required."),
                    new WebControlState("new-job", "New job", false, false, "Start a new job on the host PC.", "Sign in required."),
                    new WebControlState("cancel-job", "Cancel job", false, false, "Cancel the selected running or queued job.", "Sign in required."),
                    new WebControlState("clear-completed", "Clear done", false, false, "Remove finished jobs from the list.", "Sign in required."),
                ],
                ActiveJobCount: 0,
                QueuedJobCount: 0,
                CompletedJobCount: 0);
        }

        if (!string.IsNullOrWhiteSpace(input.ErrorMessage))
        {
            return new WebJobsPageState(
                Status: WebJobsStatus.Error,
                StatusKind: WebPageStatusKind.Error,
                StatusLine: $"Could not load jobs: {input.ErrorMessage}",
                PrimaryAction: new WebActionState("refresh-jobs", "Retry", "Try loading the job list again."),
                Controls:
                [
                    new WebControlState("refresh-jobs", "Refresh", true, true, "Try loading the job list again."),
                    new WebControlState("new-job", "New job", true, false, "Start a new job on the host PC.", "Job status could not be loaded."),
                    new WebControlState("cancel-job", "Cancel job", true, false, "Cancel the selected running or queued job.", "Job status could not be loaded."),
                    new WebControlState("clear-completed", "Clear done", true, false, "Remove finished jobs from the list.", "Job status could not be loaded."),
                ],
                ActiveJobCount: input.ActiveJobCount,
                QueuedJobCount: input.QueuedJobCount,
                CompletedJobCount: input.CompletedJobCount);
        }

        if (!input.HostOnline)
        {
            return new WebJobsPageState(
                Status: WebJobsStatus.HostOffline,
                StatusKind: WebPageStatusKind.Warning,
                StatusLine: "The host runtime is offline. Jobs cannot run until the host is back.",
                PrimaryAction: new WebActionState("refresh-jobs", "Check host", "Check whether the host runtime is back online."),
                Controls:
                [
                    new WebControlState("refresh-jobs", "Refresh", true, true, "Check whether the host runtime is back online."),
                    new WebControlState("new-job", "New job", true, false, "Start a new job on the host PC.", "Host runtime is offline."),
                    new WebControlState("cancel-job", "Cancel job", true, false, "Cancel the selected running or queued job.", "Host runtime is offline."),
                    new WebControlState("clear-completed", "Clear done", true, false, "Remove finished jobs from the list.", "Host runtime is offline."),
                ],
                ActiveJobCount: input.ActiveJobCount,
                QueuedJobCount: input.QueuedJobCount,
                CompletedJobCount: input.CompletedJobCount);
        }

        if (input.SessionMode == WebSessionMode.GuestReadOnly)
        {
            var summary = input.ActiveJobCount + input.QueuedJobCount > 0
                ? $"Guest view: {input.ActiveJobCount} running, {input.QueuedJobCount} queued. Pair this browser to start or cancel jobs."
                : "Guest view: no jobs running right now. Pair this browser to start jobs.";
            return new WebJobsPageState(
                Status: WebJobsStatus.GuestReadOnly,
                StatusKind: WebPageStatusKind.Info,
                StatusLine: summary,
                PrimaryAction: new WebActionState("go-pairing", "Pair browser", "Pair this browser to start or cancel jobs."),
                Controls:
                [
                    new WebControlState("refresh-jobs", "Refresh", true, true, "Reload the job list."),
                    new WebControlState("new-job", "New job", true, false, "Start a new job on the host PC.", "Read-only guest mode cannot start jobs."),
                    new WebControlState("cancel-job", "Cancel job", true, false, "Cancel the selected running or queued job.", "Read-only guest mode cannot cancel jobs."),
                    new WebControlState("clear-completed", "Clear done", true, false, "Remove finished jobs from the list.", "Read-only guest mode cannot modify the list."),
                ],
                ActiveJobCount: input.ActiveJobCount,
                QueuedJobCount: input.QueuedJobCount,
                CompletedJobCount: input.CompletedJobCount);
        }

        if (input.PausedByHost)
        {
            var reason = string.IsNullOrWhiteSpace(input.PauseReason) ? "paused by the host PC" : input.PauseReason;
            return new WebJobsPageState(
                Status: WebJobsStatus.PausedByHost,
                StatusKind: WebPageStatusKind.Warning,
                StatusLine: $"New jobs are paused ({reason}).",
                PrimaryAction: new WebActionState("refresh-jobs", "Refresh", "Check whether the host PC has resumed."),
                Controls:
                [
                    new WebControlState("refresh-jobs", "Refresh", true, true, "Check whether the host PC has resumed."),
                    new WebControlState("new-job", "New job", true, false, "Start a new job on the host PC.", $"Blocked while {reason}."),
                    new WebControlState("cancel-job", "Cancel job", true, input.ActiveJobCount + input.QueuedJobCount > 0, "Cancel the selected running or queued job.", input.ActiveJobCount + input.QueuedJobCount > 0 ? null : "No running or queued jobs to cancel."),
                    new WebControlState("clear-completed", "Clear done", true, input.CompletedJobCount > 0, "Remove finished jobs from the list.", input.CompletedJobCount > 0 ? null : "No completed jobs to clear."),
                ],
                ActiveJobCount: input.ActiveJobCount,
                QueuedJobCount: input.QueuedJobCount,
                CompletedJobCount: input.CompletedJobCount);
        }

        if (input.ActiveJobCount == 0 && input.QueuedJobCount == 0)
        {
            return new WebJobsPageState(
                Status: WebJobsStatus.Empty,
                StatusKind: WebPageStatusKind.Ready,
                StatusLine: "No jobs are running or queued.",
                PrimaryAction: new WebActionState("new-job", "New job", "Queue a new job on the host PC."),
                Controls:
                [
                    new WebControlState("refresh-jobs", "Refresh", true, true, "Reload the job list."),
                    new WebControlState("new-job", "New job", true, true, "Start a new job on the host PC."),
                    new WebControlState("cancel-job", "Cancel job", true, false, "Cancel the selected running or queued job.", "No running or queued jobs to cancel."),
                    new WebControlState("clear-completed", "Clear done", true, input.CompletedJobCount > 0, "Remove finished jobs from the list.", input.CompletedJobCount > 0 ? null : "No completed jobs to clear."),
                ],
                ActiveJobCount: 0,
                QueuedJobCount: 0,
                CompletedJobCount: input.CompletedJobCount);
        }

        return new WebJobsPageState(
            Status: WebJobsStatus.Active,
            StatusKind: WebPageStatusKind.Ready,
            StatusLine: $"{input.ActiveJobCount} running, {input.QueuedJobCount} queued.",
            PrimaryAction: new WebActionState("new-job", "New job", "Queue another job on the host PC."),
            Controls:
            [
                new WebControlState("refresh-jobs", "Refresh", true, true, "Reload the job list."),
                new WebControlState("new-job", "New job", true, true, "Start a new job on the host PC."),
                new WebControlState("cancel-job", "Cancel job", true, true, "Cancel the selected running or queued job."),
                new WebControlState("clear-completed", "Clear done", true, input.CompletedJobCount > 0, "Remove finished jobs from the list.", input.CompletedJobCount > 0 ? null : "No completed jobs to clear."),
            ],
            ActiveJobCount: input.ActiveJobCount,
            QueuedJobCount: input.QueuedJobCount,
            CompletedJobCount: input.CompletedJobCount);
    }
}

// ---------------------------------------------------------------------------
// 3. Downloads Page State Model
// ---------------------------------------------------------------------------

public enum WebDownloadsStatus
{
    SignInRequired,
    GuestReadOnly,
    DiskSpaceLow,
    Offline,
    Empty,
    Downloading,
    Error,
}

public sealed record WebDownloadsInput(
    WebSessionMode SessionMode,
    bool NetworkAvailable,
    bool DiskSpaceLow,
    int ActiveDownloadCount,
    int PausedDownloadCount,
    int FailedDownloadCount,
    int OverallProgressPercent = 0,
    string? ErrorMessage = null);

public sealed record WebDownloadsPageState(
    WebDownloadsStatus Status,
    WebPageStatusKind StatusKind,
    string StatusLine,
    WebActionState PrimaryAction,
    IReadOnlyList<WebControlState> Controls,
    int ActiveDownloadCount,
    int PausedDownloadCount,
    int FailedDownloadCount,
    int OverallProgressPercent);

public static class WebDownloadsPageStateModel
{
    public static WebDownloadsPageState Evaluate(WebDownloadsInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.SessionMode == WebSessionMode.Unauthenticated)
        {
            return new WebDownloadsPageState(
                Status: WebDownloadsStatus.SignInRequired,
                StatusKind: WebPageStatusKind.Locked,
                StatusLine: "Sign in with a pairing code to view and manage model downloads.",
                PrimaryAction: new WebActionState("go-pairing", "Sign in", "Open the Pairing page to sign in."),
                Controls:
                [
                    new WebControlState("refresh-downloads", "Refresh", false, false, "Reload the download queue.", "Sign in required."),
                    new WebControlState("pause-all", "Pause all", false, false, "Pause active downloads.", "Sign in required."),
                    new WebControlState("resume-all", "Resume all", false, false, "Resume paused downloads.", "Sign in required."),
                    new WebControlState("cancel-download", "Cancel", false, false, "Cancel the selected download.", "Sign in required."),
                    new WebControlState("retry-failed", "Retry failed", false, false, "Retry failed downloads.", "Sign in required."),
                ],
                ActiveDownloadCount: 0,
                PausedDownloadCount: 0,
                FailedDownloadCount: 0,
                OverallProgressPercent: 0);
        }

        if (input.SessionMode == WebSessionMode.GuestReadOnly)
        {
            var summary = input.ActiveDownloadCount > 0
                ? $"Guest view: {input.ActiveDownloadCount} download(s) in progress ({input.OverallProgressPercent}%). Pair to manage downloads."
                : "Guest view: no active downloads. Pair this browser to manage downloads.";
            return new WebDownloadsPageState(
                Status: WebDownloadsStatus.GuestReadOnly,
                StatusKind: WebPageStatusKind.Info,
                StatusLine: summary,
                PrimaryAction: new WebActionState("go-pairing", "Pair browser", "Pair this browser to pause, resume, or cancel downloads."),
                Controls:
                [
                    new WebControlState("refresh-downloads", "Refresh", true, true, "Reload the download queue."),
                    new WebControlState("pause-all", "Pause all", true, false, "Pause active downloads.", "Read-only guest mode cannot pause downloads."),
                    new WebControlState("resume-all", "Resume all", true, false, "Resume paused downloads.", "Read-only guest mode cannot resume downloads."),
                    new WebControlState("cancel-download", "Cancel", true, false, "Cancel the selected download.", "Read-only guest mode cannot cancel downloads."),
                    new WebControlState("retry-failed", "Retry failed", true, false, "Retry failed downloads.", "Read-only guest mode cannot retry downloads."),
                ],
                ActiveDownloadCount: input.ActiveDownloadCount,
                PausedDownloadCount: input.PausedDownloadCount,
                FailedDownloadCount: input.FailedDownloadCount,
                OverallProgressPercent: input.OverallProgressPercent);
        }

        if (!string.IsNullOrWhiteSpace(input.ErrorMessage) || input.FailedDownloadCount > 0)
        {
            var reason = !string.IsNullOrWhiteSpace(input.ErrorMessage)
                ? input.ErrorMessage
                : $"{input.FailedDownloadCount} download(s) failed.";
            return new WebDownloadsPageState(
                Status: WebDownloadsStatus.Error,
                StatusKind: WebPageStatusKind.Error,
                StatusLine: $"Download attention needed: {reason}",
                PrimaryAction: new WebActionState("retry-failed", "Retry failed", "Retry failed downloads now.", Enabled: input.NetworkAvailable && !input.DiskSpaceLow),
                Controls:
                [
                    new WebControlState("refresh-downloads", "Refresh", true, true, "Reload the download queue."),
                    new WebControlState("pause-all", "Pause all", true, input.ActiveDownloadCount > 0, "Pause active downloads.", input.ActiveDownloadCount > 0 ? null : "No active downloads."),
                    new WebControlState("resume-all", "Resume all", true, input.PausedDownloadCount > 0 && input.NetworkAvailable && !input.DiskSpaceLow, "Resume paused downloads.", input.PausedDownloadCount > 0 ? (input.NetworkAvailable ? (input.DiskSpaceLow ? "Free up disk space first." : null) : "Host has no internet access.") : "No paused downloads."),
                    new WebControlState("cancel-download", "Cancel", true, input.ActiveDownloadCount + input.PausedDownloadCount + input.FailedDownloadCount > 0, "Cancel the selected download."),
                    new WebControlState("retry-failed", "Retry failed", true, input.NetworkAvailable && !input.DiskSpaceLow, "Retry failed downloads.", !input.NetworkAvailable ? "Host has no internet access." : (input.DiskSpaceLow ? "Free up disk space first." : null)),
                ],
                ActiveDownloadCount: input.ActiveDownloadCount,
                PausedDownloadCount: input.PausedDownloadCount,
                FailedDownloadCount: input.FailedDownloadCount,
                OverallProgressPercent: input.OverallProgressPercent);
        }

        if (input.DiskSpaceLow)
        {
            return new WebDownloadsPageState(
                Status: WebDownloadsStatus.DiskSpaceLow,
                StatusKind: WebPageStatusKind.Warning,
                StatusLine: "Low disk space on the host models drive. Free space before starting or resuming downloads.",
                PrimaryAction: new WebActionState("refresh-downloads", "Re-check space", "Check available disk space on the host PC."),
                Controls:
                [
                    new WebControlState("refresh-downloads", "Refresh", true, true, "Check available disk space on the host PC."),
                    new WebControlState("pause-all", "Pause all", true, input.ActiveDownloadCount > 0, "Pause active downloads.", input.ActiveDownloadCount > 0 ? null : "No active downloads."),
                    new WebControlState("resume-all", "Resume all", true, false, "Resume paused downloads.", "Disk space is too low on the host PC."),
                    new WebControlState("cancel-download", "Cancel", true, input.ActiveDownloadCount + input.PausedDownloadCount > 0, "Cancel the selected download.", input.ActiveDownloadCount + input.PausedDownloadCount > 0 ? null : "No downloads to cancel."),
                    new WebControlState("retry-failed", "Retry failed", true, false, "Retry failed downloads.", "Disk space is too low on the host PC."),
                ],
                ActiveDownloadCount: input.ActiveDownloadCount,
                PausedDownloadCount: input.PausedDownloadCount,
                FailedDownloadCount: 0,
                OverallProgressPercent: input.OverallProgressPercent);
        }

        if (!input.NetworkAvailable)
        {
            return new WebDownloadsPageState(
                Status: WebDownloadsStatus.Offline,
                StatusKind: WebPageStatusKind.Warning,
                StatusLine: "The host PC is offline. Downloads will resume when internet access returns.",
                PrimaryAction: new WebActionState("refresh-downloads", "Check network", "Check whether the host PC is back online."),
                Controls:
                [
                    new WebControlState("refresh-downloads", "Refresh", true, true, "Check whether the host PC is back online."),
                    new WebControlState("pause-all", "Pause all", true, false, "Pause active downloads.", "Host PC is offline."),
                    new WebControlState("resume-all", "Resume all", true, false, "Resume paused downloads.", "Host PC is offline."),
                    new WebControlState("cancel-download", "Cancel", true, input.ActiveDownloadCount + input.PausedDownloadCount > 0, "Cancel the selected download.", input.ActiveDownloadCount + input.PausedDownloadCount > 0 ? null : "No downloads to cancel."),
                    new WebControlState("retry-failed", "Retry failed", true, false, "Retry failed downloads.", "Host PC is offline."),
                ],
                ActiveDownloadCount: input.ActiveDownloadCount,
                PausedDownloadCount: input.PausedDownloadCount,
                FailedDownloadCount: 0,
                OverallProgressPercent: input.OverallProgressPercent);
        }

        if (input.ActiveDownloadCount > 0)
        {
            return new WebDownloadsPageState(
                Status: WebDownloadsStatus.Downloading,
                StatusKind: WebPageStatusKind.Ready,
                StatusLine: $"Downloading {input.ActiveDownloadCount} item(s) ({input.OverallProgressPercent}% complete).",
                PrimaryAction: new WebActionState("pause-all", "Pause all", "Pause all active downloads."),
                Controls:
                [
                    new WebControlState("refresh-downloads", "Refresh", true, true, "Reload the download queue."),
                    new WebControlState("pause-all", "Pause all", true, true, "Pause all active downloads."),
                    new WebControlState("resume-all", "Resume all", true, input.PausedDownloadCount > 0, "Resume paused downloads.", input.PausedDownloadCount > 0 ? null : "No paused downloads."),
                    new WebControlState("cancel-download", "Cancel", true, true, "Cancel the selected download."),
                    new WebControlState("retry-failed", "Retry failed", true, false, "Retry failed downloads.", "No failed downloads."),
                ],
                ActiveDownloadCount: input.ActiveDownloadCount,
                PausedDownloadCount: input.PausedDownloadCount,
                FailedDownloadCount: 0,
                OverallProgressPercent: input.OverallProgressPercent);
        }

        return new WebDownloadsPageState(
            Status: WebDownloadsStatus.Empty,
            StatusKind: WebPageStatusKind.Ready,
            StatusLine: input.PausedDownloadCount > 0
                ? $"{input.PausedDownloadCount} download(s) paused. Resume when ready."
                : "No model downloads in progress.",
            PrimaryAction: input.PausedDownloadCount > 0
                ? new WebActionState("resume-all", "Resume all", "Resume all paused downloads.")
                : new WebActionState("refresh-downloads", "Refresh", "Check for new downloads."),
            Controls:
            [
                new WebControlState("refresh-downloads", "Refresh", true, true, "Reload the download queue."),
                new WebControlState("pause-all", "Pause all", true, false, "Pause active downloads.", "No active downloads."),
                new WebControlState("resume-all", "Resume all", true, input.PausedDownloadCount > 0, "Resume paused downloads.", input.PausedDownloadCount > 0 ? null : "No paused downloads."),
                new WebControlState("cancel-download", "Cancel", true, input.PausedDownloadCount > 0, "Cancel the selected download.", input.PausedDownloadCount > 0 ? null : "No downloads to cancel."),
                new WebControlState("retry-failed", "Retry failed", true, false, "Retry failed downloads.", "No failed downloads."),
            ],
            ActiveDownloadCount: 0,
            PausedDownloadCount: input.PausedDownloadCount,
            FailedDownloadCount: 0,
            OverallProgressPercent: input.OverallProgressPercent);
    }
}

// ---------------------------------------------------------------------------
// 4. Health Page State Model
// ---------------------------------------------------------------------------

public enum WebHealthStatus
{
    SignInRequired,
    GuestReadOnly,
    ListenerError,
    Degraded,
    NoModelsLoaded,
    Healthy,
}

public sealed record WebHealthInput(
    WebSessionMode SessionMode,
    bool LanListening,
    int LoadedModelCount,
    string? ListenerProblem = null,
    string? DegradedReason = null,
    string? HostName = null,
    int? Port = null);

public sealed record WebHealthPageState(
    WebHealthStatus Status,
    WebPageStatusKind StatusKind,
    string StatusLine,
    WebActionState PrimaryAction,
    IReadOnlyList<WebControlState> Controls,
    string? HostName,
    int? Port,
    int LoadedModelCount);

public static class WebHealthPageStateModel
{
    public static WebHealthPageState Evaluate(WebHealthInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.SessionMode == WebSessionMode.Unauthenticated)
        {
            return new WebHealthPageState(
                Status: WebHealthStatus.SignInRequired,
                StatusKind: WebPageStatusKind.Locked,
                StatusLine: "Sign in with a pairing code to inspect host health and diagnostics.",
                PrimaryAction: new WebActionState("go-pairing", "Sign in", "Open the Pairing page to sign in."),
                Controls:
                [
                    new WebControlState("refresh-health", "Refresh", false, false, "Refresh host health.", "Sign in required."),
                    new WebControlState("run-self-check", "Run check", false, false, "Run a quick host self-check.", "Sign in required."),
                    new WebControlState("copy-diagnostics", "Copy summary", false, false, "Copy health summary to clipboard.", "Sign in required."),
                ],
                HostName: input.HostName,
                Port: input.Port,
                LoadedModelCount: 0);
        }

        if (input.SessionMode == WebSessionMode.GuestReadOnly)
        {
            var summary = !input.LanListening
                ? "Guest view: LAN listener is not active."
                : $"Guest view: host is online with {input.LoadedModelCount} model(s) loaded.";
            return new WebHealthPageState(
                Status: WebHealthStatus.GuestReadOnly,
                StatusKind: WebPageStatusKind.Info,
                StatusLine: summary,
                PrimaryAction: new WebActionState("refresh-health", "Refresh", "Refresh host health."),
                Controls:
                [
                    new WebControlState("refresh-health", "Refresh", true, true, "Refresh host health."),
                    new WebControlState("run-self-check", "Run check", true, false, "Run a quick host self-check.", "Read-only guest mode cannot run diagnostics."),
                    new WebControlState("copy-diagnostics", "Copy summary", true, true, "Copy health summary to clipboard."),
                ],
                HostName: input.HostName,
                Port: input.Port,
                LoadedModelCount: input.LoadedModelCount);
        }

        if (!input.LanListening || !string.IsNullOrWhiteSpace(input.ListenerProblem))
        {
            var reason = string.IsNullOrWhiteSpace(input.ListenerProblem)
                ? "The LAN listener is not running."
                : input.ListenerProblem;
            return new WebHealthPageState(
                Status: WebHealthStatus.ListenerError,
                StatusKind: WebPageStatusKind.Error,
                StatusLine: $"Host listener issue: {reason}",
                PrimaryAction: new WebActionState("refresh-health", "Re-check", "Check whether the LAN listener recovered."),
                Controls:
                [
                    new WebControlState("refresh-health", "Refresh", true, true, "Check whether the LAN listener recovered."),
                    new WebControlState("run-self-check", "Run check", true, false, "Run a quick host self-check.", "Unavailable while the listener has an error."),
                    new WebControlState("copy-diagnostics", "Copy summary", true, true, "Copy health summary to clipboard."),
                ],
                HostName: input.HostName,
                Port: input.Port,
                LoadedModelCount: input.LoadedModelCount);
        }

        if (!string.IsNullOrWhiteSpace(input.DegradedReason))
        {
            return new WebHealthPageState(
                Status: WebHealthStatus.Degraded,
                StatusKind: WebPageStatusKind.Warning,
                StatusLine: $"Host is running with a warning: {input.DegradedReason}",
                PrimaryAction: new WebActionState("run-self-check", "Run check", "Run a quick host self-check."),
                Controls:
                [
                    new WebControlState("refresh-health", "Refresh", true, true, "Refresh host health."),
                    new WebControlState("run-self-check", "Run check", true, true, "Run a quick host self-check."),
                    new WebControlState("copy-diagnostics", "Copy summary", true, true, "Copy health summary to clipboard."),
                ],
                HostName: input.HostName,
                Port: input.Port,
                LoadedModelCount: input.LoadedModelCount);
        }

        if (input.LoadedModelCount <= 0)
        {
            return new WebHealthPageState(
                Status: WebHealthStatus.NoModelsLoaded,
                StatusKind: WebPageStatusKind.Info,
                StatusLine: "Host is online, but no model is loaded yet.",
                PrimaryAction: new WebActionState("refresh-health", "Refresh", "Check whether a model has finished loading."),
                Controls:
                [
                    new WebControlState("refresh-health", "Refresh", true, true, "Refresh host health."),
                    new WebControlState("run-self-check", "Run check", true, true, "Run a quick host self-check."),
                    new WebControlState("copy-diagnostics", "Copy summary", true, true, "Copy health summary to clipboard."),
                ],
                HostName: input.HostName,
                Port: input.Port,
                LoadedModelCount: 0);
        }

        return new WebHealthPageState(
            Status: WebHealthStatus.Healthy,
            StatusKind: WebPageStatusKind.Ready,
            StatusLine: $"Host is healthy. {input.LoadedModelCount} model(s) loaded and ready on your home network.",
            PrimaryAction: new WebActionState("run-self-check", "Run check", "Run a quick host self-check."),
            Controls:
            [
                new WebControlState("refresh-health", "Refresh", true, true, "Refresh host health."),
                new WebControlState("run-self-check", "Run check", true, true, "Run a quick host self-check."),
                new WebControlState("copy-diagnostics", "Copy summary", true, true, "Copy health summary to clipboard."),
            ],
            HostName: input.HostName,
            Port: input.Port,
            LoadedModelCount: input.LoadedModelCount);
    }
}
