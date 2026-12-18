namespace Portal.AiHost.Server.WebUi;

#region Overdub Span Approval & Before/After Playback

/// <summary>A page control with an explicit enabled flag; a disabled control always carries the reason shown in its tooltip.</summary>
public sealed record WebGuardedControl(bool IsEnabled, string? DisabledReason = null)
{
    public static WebGuardedControl Enabled() => new(true);

    public static WebGuardedControl Disabled(string reason) => new(false, reason);
}

/// <summary>The one primary action of a page state.</summary>
public sealed record WebPageAction(string Id, string Label, bool Enabled, string? DisabledReason = null);
`r`npublic enum WebOverdubReviewState
{
    Unpaired,
    BackendOffline,
    GuestReadOnly,
    SynthesizingPreview,
    NoPendingSpans,
    AwaitingDecision,
    ReadyToExport,
}

public sealed record WebOverdubReviewInput(
    bool IsPaired,
    bool BackendOnline,
    bool IsGuestReadOnly,
    bool IsSynthesizingPreview,
    int PendingSpanCount,
    int ApprovedSpanCount,
    bool HasBeforeAudio,
    bool HasAfterPreviewAudio);

public sealed record WebOverdubReviewSnapshot(
    WebOverdubReviewState State,
    string StatusLine,
    WebPageAction PrimaryAction,
    WebGuardedControl ApproveSpanControl,
    WebGuardedControl RejectSpanControl,
    WebGuardedControl PlayBeforeControl,
    WebGuardedControl PlayAfterControl,
    WebGuardedControl ExportUniqueCopyControl);

public static class WebOverdubReviewStateModel
{
    public static WebOverdubReviewSnapshot Evaluate(WebOverdubReviewInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!input.IsPaired && !input.IsGuestReadOnly)
        {
            const string reason = "Pair this device before reviewing or approving overdub spans.";
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.Unpaired,
                "This device is not paired with the host.",
                new WebPageAction("pair", "Pair device", true),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason));
        }

        if (!input.BackendOnline)
        {
            const string reason = "Host is offline; reconnect before reviewing overdubs.";
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.BackendOffline,
                "Host is offline; overdub review is unavailable.",
                new WebPageAction("reconnect", "Reconnect", true),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason));
        }

        if (input.IsGuestReadOnly)
        {
            const string reason = "Guest read-only mode cannot approve, reject, or export overdubs.";
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.GuestReadOnly,
                "Connected in read-only guest mode; overdub playback is view-only.",
                new WebPageAction("play-before-after", "Play preview", input.HasBeforeAudio && input.HasAfterPreviewAudio,
                    input.HasBeforeAudio && input.HasAfterPreviewAudio ? null : "Preview audio is not ready yet."),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                input.HasBeforeAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Original source audio is unavailable."),
                input.HasAfterPreviewAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Overdub preview audio is unavailable."),
                WebGuardedControl.Disabled(reason));
        }

        if (input.IsSynthesizingPreview)
        {
            const string reason = "Wait for overdub preview synthesis to finish.";
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.SynthesizingPreview,
                "Synthesizing overdub preview audio...",
                new WebPageAction("wait-preview", "Synthesizing", false, reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                input.HasBeforeAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Original source audio is unavailable."),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason));
        }

        if (input.PendingSpanCount > 0)
        {
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.AwaitingDecision,
                $"{input.PendingSpanCount} overdub span(s) awaiting approval.",
                new WebPageAction("approve-span", "Approve span", input.HasAfterPreviewAudio,
                    input.HasAfterPreviewAudio ? null : "Generate or load the preview before approving."),
                input.HasAfterPreviewAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Preview audio is required before approving."),
                WebGuardedControl.Enabled(),
                input.HasBeforeAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Original source audio is unavailable."),
                input.HasAfterPreviewAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Overdub preview audio is unavailable."),
                input.ApprovedSpanCount > 0
                    ? WebGuardedControl.Enabled()
                    : WebGuardedControl.Disabled("Approve at least one overdub span before exporting."));
        }

        if (input.ApprovedSpanCount > 0)
        {
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.ReadyToExport,
                $"{input.ApprovedSpanCount} overdub span(s) approved; ready to export a new copy.",
                new WebPageAction("export-copy", "Export copy", true),
                WebGuardedControl.Disabled("All pending spans have already been decided."),
                WebGuardedControl.Disabled("No pending spans left to reject."),
                input.HasBeforeAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Original source audio is unavailable."),
                input.HasAfterPreviewAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Overdub preview audio is unavailable."),
                WebGuardedControl.Enabled());
        }

        return new WebOverdubReviewSnapshot(
            WebOverdubReviewState.NoPendingSpans,
            "No overdub spans are pending review.",
            new WebPageAction("edit-transcript", "Edit transcript", true),
            WebGuardedControl.Disabled("Edit the transcript to create an overdub span first."),
            WebGuardedControl.Disabled("No pending spans to reject."),
            input.HasBeforeAudio ? WebGuardedControl.Enabled() : WebGuardedControl.Disabled("Original source audio is unavailable."),
            WebGuardedControl.Disabled("No overdub preview audio is available."),
            WebGuardedControl.Disabled("Approve an overdub span before exporting."));
    }
}

#endregion

#region Downloads Page

public enum WebExportDownloadsState
{
    Unpaired,
    BackendOffline,
    Empty,
    Exporting,
    GuestReadOnly,
    Ready,
}

public sealed record WebExportDownloadsInput(
    bool IsPaired,
    bool BackendOnline,
    bool IsGuestReadOnly,
    bool IsExporting,
    int AvailableFileCount,
    int HostCacheFileCount);

public sealed record WebExportDownloadsSnapshot(
    WebExportDownloadsState State,
    string StatusLine,
    WebPageAction PrimaryAction,
    WebGuardedControl DownloadFileControl,
    WebGuardedControl ClearCacheControl,
    bool NeverDeletesUserMedia);

public static class WebExportDownloadsStateModel
{
    /// <summary>
    /// Returns a unique filename (e.g. <c>clip (2).mp4</c>) that never collides with <paramref name="existingNames"/>,
    /// ensuring downloads never overwrite existing files.
    /// </summary>
    public static string MakeUniqueFileName(string desiredFileName, IReadOnlySet<string> existingNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(desiredFileName);
        ArgumentNullException.ThrowIfNull(existingNames);

        if (!existingNames.Contains(desiredFileName))
        {
            return desiredFileName;
        }

        var stem = Path.GetFileNameWithoutExtension(desiredFileName);
        var ext = Path.GetExtension(desiredFileName);
        var index = 2;
        while (true)
        {
            var candidate = $"{stem} ({index}){ext}";
            if (!existingNames.Contains(candidate))
            {
                return candidate;
            }

            index++;
        }
    }

    public static WebExportDownloadsSnapshot Evaluate(WebExportDownloadsInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!input.IsPaired && !input.IsGuestReadOnly)
        {
            const string reason = "Pair this device to access generated downloads.";
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.Unpaired,
                "This device is not paired with the host.",
                new WebPageAction("pair", "Pair device", true),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                NeverDeletesUserMedia: true);
        }

        if (!input.BackendOnline)
        {
            const string reason = "Host is offline; reconnect to download files.";
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.BackendOffline,
                "Host is offline; downloads are unavailable.",
                new WebPageAction("reconnect", "Reconnect", true),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                NeverDeletesUserMedia: true);
        }

        if (input.IsExporting)
        {
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.Exporting,
                "Exporting a new unique output file...",
                new WebPageAction("wait-export", "Exporting", false, "Wait for the current export to finish."),
                input.AvailableFileCount > 0
                    ? WebGuardedControl.Enabled()
                    : WebGuardedControl.Disabled("No completed downloads are ready yet."),
                WebGuardedControl.Disabled("Cannot clear host cache while an export is running."),
                NeverDeletesUserMedia: true);
        }

        if (input.IsGuestReadOnly)
        {
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.GuestReadOnly,
                $"Guest read-only mode ({input.AvailableFileCount} download(s) available).",
                new WebPageAction("download", "Download", input.AvailableFileCount > 0,
                    input.AvailableFileCount > 0 ? null : "No files available to download."),
                input.AvailableFileCount > 0
                    ? WebGuardedControl.Enabled()
                    : WebGuardedControl.Disabled("No files available to download."),
                WebGuardedControl.Disabled("Guest read-only mode cannot clear the host output cache."),
                NeverDeletesUserMedia: true);
        }

        if (input.AvailableFileCount <= 0)
        {
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.Empty,
                "No generated downloads yet.",
                new WebPageAction("go-generate", "Generate", true),
                WebGuardedControl.Disabled("No files available to download."),
                input.HostCacheFileCount > 0
                    ? WebGuardedControl.Enabled()
                    : WebGuardedControl.Disabled("Host output cache is already empty."),
                NeverDeletesUserMedia: true);
        }

        return new WebExportDownloadsSnapshot(
            WebExportDownloadsState.Ready,
            $"{input.AvailableFileCount} generated file(s) ready to download.",
            new WebPageAction("download", "Download", true),
            WebGuardedControl.Enabled(),
            input.HostCacheFileCount > 0
                ? WebGuardedControl.Enabled()
                : WebGuardedControl.Disabled("Host output cache is already empty."),
            NeverDeletesUserMedia: true);
    }
}

#endregion

#region Backend Health & Restart Confirmation

public enum WebBackendRestartState
{
    Unpaired,
    GuestReadOnly,
    Restarting,
    ConfirmRestart,
    Offline,
    Degraded,
    Healthy,
}

public sealed record WebBackendRestartInput(
    bool IsPaired,
    bool IsGuestReadOnly,
    bool IsRestarting,
    bool RestartConfirmationOpen,
    bool BackendReachable,
    bool HasDegradedWorker,
    int ActiveJobCount,
    string? DegradedReason = null);

public sealed record WebBackendRestartSnapshot(
    WebBackendRestartState State,
    string StatusLine,
    WebPageAction PrimaryAction,
    WebGuardedControl RestartButtonControl,
    WebGuardedControl ConfirmRestartControl,
    WebGuardedControl CancelRestartControl,
    WebGuardedControl RefreshHealthControl,
    bool RequiresConfirmationDialog,
    string? ConfirmDialogMessage);

public static class WebBackendRestartStateModel
{
    public static WebBackendRestartSnapshot Evaluate(WebBackendRestartInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!input.IsPaired && !input.IsGuestReadOnly)
        {
            const string reason = "Pair this device before viewing or restarting backends.";
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.Unpaired,
                "This device is not paired with the host.",
                new WebPageAction("pair", "Pair device", true),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                RequiresConfirmationDialog: false,
                ConfirmDialogMessage: null);
        }

        if (input.IsGuestReadOnly)
        {
            const string reason = "Guest read-only mode cannot restart backends.";
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.GuestReadOnly,
                "Backend health is view-only in guest mode.",
                new WebPageAction("refresh-health", "Refresh", true),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Enabled(),
                RequiresConfirmationDialog: false,
                ConfirmDialogMessage: null);
        }

        if (input.IsRestarting)
        {
            const string reason = "A backend restart is already in progress.";
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.Restarting,
                "Restarting backend service...",
                new WebPageAction("restarting", "Restarting", false, reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                WebGuardedControl.Disabled(reason),
                RequiresConfirmationDialog: false,
                ConfirmDialogMessage: null);
        }

        if (input.RestartConfirmationOpen)
        {
            var warning = input.ActiveJobCount > 0
                ? $"Restarting will interrupt {input.ActiveJobCount} active job(s). Source files will not be modified."
                : "Restart the backend service now? Source files will not be modified.";
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.ConfirmRestart,
                "Confirm backend restart before proceeding.",
                new WebPageAction("confirm-restart", "Confirm restart", true),
                WebGuardedControl.Disabled("Confirm or cancel the pending restart dialog."),
                WebGuardedControl.Enabled(),
                WebGuardedControl.Enabled(),
                WebGuardedControl.Disabled("Close the restart dialog before refreshing."),
                RequiresConfirmationDialog: true,
                ConfirmDialogMessage: warning);
        }

        if (!input.BackendReachable)
        {
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.Offline,
                "Backend is offline and not responding to health checks.",
                new WebPageAction("restart-backend", "Restart", true),
                WebGuardedControl.Enabled(),
                WebGuardedControl.Disabled("Click Restart to open the confirmation dialog."),
                WebGuardedControl.Disabled("No restart confirmation dialog is open."),
                WebGuardedControl.Enabled(),
                RequiresConfirmationDialog: false,
                ConfirmDialogMessage: null);
        }

        if (input.HasDegradedWorker)
        {
            var detail = string.IsNullOrWhiteSpace(input.DegradedReason)
                ? "Backend is running in a degraded state."
                : $"Backend is degraded: {input.DegradedReason}";
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.Degraded,
                detail,
                new WebPageAction("restart-backend", "Restart", true),
                WebGuardedControl.Enabled(),
                WebGuardedControl.Disabled("Click Restart to open the confirmation dialog."),
                WebGuardedControl.Disabled("No restart confirmation dialog is open."),
                WebGuardedControl.Enabled(),
                RequiresConfirmationDialog: false,
                ConfirmDialogMessage: null);
        }

        return new WebBackendRestartSnapshot(
            WebBackendRestartState.Healthy,
            "All configured media backends are healthy.",
            new WebPageAction("refresh-health", "Refresh", true),
            WebGuardedControl.Enabled(),
            WebGuardedControl.Disabled("Click Restart to open the confirmation dialog."),
            WebGuardedControl.Disabled("No restart confirmation dialog is open."),
            WebGuardedControl.Enabled(),
            RequiresConfirmationDialog: false,
            ConfirmDialogMessage: null);
    }
}

#endregion
