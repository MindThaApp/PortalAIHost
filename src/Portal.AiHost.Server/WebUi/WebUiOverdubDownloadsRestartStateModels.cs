namespace Portal.AiHost.Server.WebUi;

#region Overdub Span Approval & Before/After Playback

public enum WebOverdubReviewState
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
    WebPrimaryAction PrimaryAction,
    WebControlState ApproveSpanControl,
    WebControlState RejectSpanControl,
    WebControlState PlayBeforeControl,
    WebControlState PlayAfterControl,
    WebControlState ExportUniqueCopyControl);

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
                new WebPrimaryAction("pair", "Pair device", true),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason));
        }

        if (!input.BackendOnline)
        {
            const string reason = "Host is offline; reconnect before reviewing overdubs.";
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.BackendOffline,
                "Host is offline; overdub review is unavailable.",
                new WebPrimaryAction("reconnect", "Reconnect", true),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason));
        }

        if (input.IsGuestReadOnly)
        {
            const string reason = "Guest read-only mode cannot approve, reject, or export overdubs.";
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.GuestReadOnly,
                "Connected in read-only guest mode; overdub playback is view-only.",
                new WebPrimaryAction("play-before-after", "Play preview", input.HasBeforeAudio && input.HasAfterPreviewAudio,
                    input.HasBeforeAudio && input.HasAfterPreviewAudio ? null : "Preview audio is not ready yet."),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                input.HasBeforeAudio ? WebControlState.Enabled() : WebControlState.Disabled("Original source audio is unavailable."),
                input.HasAfterPreviewAudio ? WebControlState.Enabled() : WebControlState.Disabled("Overdub preview audio is unavailable."),
                WebControlState.Disabled(reason));
        }

        if (input.IsSynthesizingPreview)
        {
            const string reason = "Wait for overdub preview synthesis to finish.";
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.SynthesizingPreview,
                "Synthesizing overdub preview audio...",
                new WebPrimaryAction("wait-preview", "Synthesizing", false, reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                input.HasBeforeAudio ? WebControlState.Enabled() : WebControlState.Disabled("Original source audio is unavailable."),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason));
        }

        if (input.PendingSpanCount > 0)
        {
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.AwaitingDecision,
                $"{input.PendingSpanCount} overdub span(s) awaiting approval.",
                new WebPrimaryAction("approve-span", "Approve span", input.HasAfterPreviewAudio,
                    input.HasAfterPreviewAudio ? null : "Generate or load the preview before approving."),
                input.HasAfterPreviewAudio ? WebControlState.Enabled() : WebControlState.Disabled("Preview audio is required before approving."),
                WebControlState.Enabled(),
                input.HasBeforeAudio ? WebControlState.Enabled() : WebControlState.Disabled("Original source audio is unavailable."),
                input.HasAfterPreviewAudio ? WebControlState.Enabled() : WebControlState.Disabled("Overdub preview audio is unavailable."),
                input.ApprovedSpanCount > 0
                    ? WebControlState.Enabled()
                    : WebControlState.Disabled("Approve at least one overdub span before exporting."));
        }

        if (input.ApprovedSpanCount > 0)
        {
            return new WebOverdubReviewSnapshot(
                WebOverdubReviewState.ReadyToExport,
                $"{input.ApprovedSpanCount} overdub span(s) approved; ready to export a new copy.",
                new WebPrimaryAction("export-copy", "Export copy", true),
                WebControlState.Disabled("All pending spans have already been decided."),
                WebControlState.Disabled("No pending spans left to reject."),
                input.HasBeforeAudio ? WebControlState.Enabled() : WebControlState.Disabled("Original source audio is unavailable."),
                input.HasAfterPreviewAudio ? WebControlState.Enabled() : WebControlState.Disabled("Overdub preview audio is unavailable."),
                WebControlState.Enabled());
        }

        return new WebOverdubReviewSnapshot(
            WebOverdubReviewState.NoPendingSpans,
            "No overdub spans are pending review.",
            new WebPrimaryAction("edit-transcript", "Edit transcript", true),
            WebControlState.Disabled("Edit the transcript to create an overdub span first."),
            WebControlState.Disabled("No pending spans to reject."),
            input.HasBeforeAudio ? WebControlState.Enabled() : WebControlState.Disabled("Original source audio is unavailable."),
            WebControlState.Disabled("No overdub preview audio is available."),
            WebControlState.Disabled("Approve an overdub span before exporting."));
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
    WebPrimaryAction PrimaryAction,
    WebControlState DownloadFileControl,
    WebControlState ClearCacheControl,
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
                new WebPrimaryAction("pair", "Pair device", true),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                NeverDeletesUserMedia: true);
        }

        if (!input.BackendOnline)
        {
            const string reason = "Host is offline; reconnect to download files.";
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.BackendOffline,
                "Host is offline; downloads are unavailable.",
                new WebPrimaryAction("reconnect", "Reconnect", true),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                NeverDeletesUserMedia: true);
        }

        if (input.IsExporting)
        {
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.Exporting,
                "Exporting a new unique output file...",
                new WebPrimaryAction("wait-export", "Exporting", false, "Wait for the current export to finish."),
                input.AvailableFileCount > 0
                    ? WebControlState.Enabled()
                    : WebControlState.Disabled("No completed downloads are ready yet."),
                WebControlState.Disabled("Cannot clear host cache while an export is running."),
                NeverDeletesUserMedia: true);
        }

        if (input.IsGuestReadOnly)
        {
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.GuestReadOnly,
                $"Guest read-only mode ({input.AvailableFileCount} download(s) available).",
                new WebPrimaryAction("download", "Download", input.AvailableFileCount > 0,
                    input.AvailableFileCount > 0 ? null : "No files available to download."),
                input.AvailableFileCount > 0
                    ? WebControlState.Enabled()
                    : WebControlState.Disabled("No files available to download."),
                WebControlState.Disabled("Guest read-only mode cannot clear the host output cache."),
                NeverDeletesUserMedia: true);
        }

        if (input.AvailableFileCount <= 0)
        {
            return new WebExportDownloadsSnapshot(
                WebExportDownloadsState.Empty,
                "No generated downloads yet.",
                new WebPrimaryAction("go-generate", "Generate", true),
                WebControlState.Disabled("No files available to download."),
                input.HostCacheFileCount > 0
                    ? WebControlState.Enabled()
                    : WebControlState.Disabled("Host output cache is already empty."),
                NeverDeletesUserMedia: true);
        }

        return new WebExportDownloadsSnapshot(
            WebExportDownloadsState.Ready,
            $"{input.AvailableFileCount} generated file(s) ready to download.",
            new WebPrimaryAction("download", "Download", true),
            WebControlState.Enabled(),
            input.HostCacheFileCount > 0
                ? WebControlState.Enabled()
                : WebControlState.Disabled("Host output cache is already empty."),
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
    WebPrimaryAction PrimaryAction,
    WebControlState RestartButtonControl,
    WebControlState ConfirmRestartControl,
    WebControlState CancelRestartControl,
    WebControlState RefreshHealthControl,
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
                new WebPrimaryAction("pair", "Pair device", true),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                RequiresConfirmationDialog: false,
                ConfirmDialogMessage: null);
        }

        if (input.IsGuestReadOnly)
        {
            const string reason = "Guest read-only mode cannot restart backends.";
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.GuestReadOnly,
                "Backend health is view-only in guest mode.",
                new WebPrimaryAction("refresh-health", "Refresh", true),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Enabled(),
                RequiresConfirmationDialog: false,
                ConfirmDialogMessage: null);
        }

        if (input.IsRestarting)
        {
            const string reason = "A backend restart is already in progress.";
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.Restarting,
                "Restarting backend service...",
                new WebPrimaryAction("restarting", "Restarting", false, reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
                WebControlState.Disabled(reason),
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
                new WebPrimaryAction("confirm-restart", "Confirm restart", true),
                WebControlState.Disabled("Confirm or cancel the pending restart dialog."),
                WebControlState.Enabled(),
                WebControlState.Enabled(),
                WebControlState.Disabled("Close the restart dialog before refreshing."),
                RequiresConfirmationDialog: true,
                ConfirmDialogMessage: warning);
        }

        if (!input.BackendReachable)
        {
            return new WebBackendRestartSnapshot(
                WebBackendRestartState.Offline,
                "Backend is offline and not responding to health checks.",
                new WebPrimaryAction("restart-backend", "Restart", true),
                WebControlState.Enabled(),
                WebControlState.Disabled("Click Restart to open the confirmation dialog."),
                WebControlState.Disabled("No restart confirmation dialog is open."),
                WebControlState.Enabled(),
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
                new WebPrimaryAction("restart-backend", "Restart", true),
                WebControlState.Enabled(),
                WebControlState.Disabled("Click Restart to open the confirmation dialog."),
                WebControlState.Disabled("No restart confirmation dialog is open."),
                WebControlState.Enabled(),
                RequiresConfirmationDialog: false,
                ConfirmDialogMessage: null);
        }

        return new WebBackendRestartSnapshot(
            WebBackendRestartState.Healthy,
            "All configured media backends are healthy.",
            new WebPrimaryAction("refresh-health", "Refresh", true),
            WebControlState.Enabled(),
            WebControlState.Disabled("Click Restart to open the confirmation dialog."),
            WebControlState.Disabled("No restart confirmation dialog is open."),
            WebControlState.Enabled(),
            RequiresConfirmationDialog: false,
            ConfirmDialogMessage: null);
    }
}

#endregion
