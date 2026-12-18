namespace Portal.AiHost.Engine;

/// <summary>Explicit prerequisite and execution state for lip-sync video/audio remuxing.</summary>
public enum LipSyncRemuxState
{
    FfmpegMissing,
    SourceVideoMissing,
    DubbedAudioMissing,
    Remuxing,
    Failed,
    Ready,
}

/// <summary>Single primary action for the current lip-sync remux state.</summary>
public enum LipSyncRemuxAction
{
    InstallFfmpeg,
    SelectSourceVideo,
    SelectDubbedAudio,
    CancelRemux,
    RetryRemux,
    StartRemux,
}

/// <summary>Inputs for evaluating <see cref="LipSyncRemuxStateModel"/>.</summary>
public sealed record LipSyncRemuxInput(
    bool FfmpegAvailable,
    bool HasSourceVideo,
    bool HasDubbedAudio,
    bool IsRemuxing,
    string? LastError = null);

/// <summary>
/// Explicit, unit-tested state model for non-destructive lip-sync span remuxing.
/// Every state exposes one honest status line, one primary action (1-3 word label + tooltip),
/// and disabled-reason tooltips. Never overwrites or deletes the user's source media.
/// </summary>
public sealed record LipSyncRemuxViewState(
    LipSyncRemuxState State,
    string StatusLine,
    LipSyncRemuxAction PrimaryAction,
    string PrimaryActionLabel,
    string PrimaryActionTooltip,
    bool CanStartRemux,
    bool CanCancelRemux,
    string? StartDisabledReason,
    string? CancelDisabledReason,
    bool NeverOverwritesSource);

public static class LipSyncRemuxStateModel
{
    /// <summary>
    /// Generates a unique output path (<c>name-lipsync.mp4</c>, <c>name-lipsync (2).mp4</c>, ...) that never equals
    /// <paramref name="sourceVideoPath"/> and does not collide with <paramref name="existingPaths"/>.
    /// </summary>
    public static string CreateUniqueRemuxOutputPath(string sourceVideoPath, IReadOnlySet<string> existingPaths)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceVideoPath);
        ArgumentNullException.ThrowIfNull(existingPaths);

        var dir = Path.GetDirectoryName(sourceVideoPath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(sourceVideoPath);
        var ext = Path.GetExtension(sourceVideoPath);
        if (string.IsNullOrEmpty(ext))
        {
            ext = ".mp4";
        }

        var candidate = Path.Combine(dir, $"{stem}-lipsync{ext}");
        if (!string.Equals(candidate, sourceVideoPath, StringComparison.OrdinalIgnoreCase)
            && !existingPaths.Contains(candidate))
        {
            return candidate;
        }

        var index = 2;
        while (true)
        {
            candidate = Path.Combine(dir, $"{stem}-lipsync ({index}){ext}");
            if (!string.Equals(candidate, sourceVideoPath, StringComparison.OrdinalIgnoreCase)
                && !existingPaths.Contains(candidate))
            {
                return candidate;
            }

            index++;
        }
    }

    public static LipSyncRemuxViewState Evaluate(LipSyncRemuxInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!input.FfmpegAvailable)
        {
            const string reason = "FFmpeg is required to remux lip-synced video.";
            return new LipSyncRemuxViewState(
                LipSyncRemuxState.FfmpegMissing,
                "FFmpeg is not installed; lip-sync remuxing is unavailable.",
                LipSyncRemuxAction.InstallFfmpeg,
                "Install FFmpeg",
                "Install or configure FFmpeg to enable non-destructive video remuxing.",
                CanStartRemux: false,
                CanCancelRemux: false,
                StartDisabledReason: reason,
                CancelDisabledReason: "No remux job is running.",
                NeverOverwritesSource: true);
        }

        if (!input.HasSourceVideo)
        {
            const string reason = "Select a source video file first.";
            return new LipSyncRemuxViewState(
                LipSyncRemuxState.SourceVideoMissing,
                "No source video selected for lip-sync remux.",
                LipSyncRemuxAction.SelectSourceVideo,
                "Choose video",
                "Select the original video clip (read-only; never overwritten).",
                CanStartRemux: false,
                CanCancelRemux: false,
                StartDisabledReason: reason,
                CancelDisabledReason: "No remux job is running.",
                NeverOverwritesSource: true);
        }

        if (!input.HasDubbedAudio)
        {
            const string reason = "Provide dubbed or spliced audio before remuxing.";
            return new LipSyncRemuxViewState(
                LipSyncRemuxState.DubbedAudioMissing,
                "Dubbed audio track is missing.",
                LipSyncRemuxAction.SelectDubbedAudio,
                "Choose audio",
                "Select the overdubbed audio track to mux into a new video copy.",
                CanStartRemux: false,
                CanCancelRemux: false,
                StartDisabledReason: reason,
                CancelDisabledReason: "No remux job is running.",
                NeverOverwritesSource: true);
        }

        if (input.IsRemuxing)
        {
            return new LipSyncRemuxViewState(
                LipSyncRemuxState.Remuxing,
                "Remuxing lip-synced spans into a new video file...",
                LipSyncRemuxAction.CancelRemux,
                "Cancel remux",
                "Stop the active remux job without modifying source media.",
                CanStartRemux: false,
                CanCancelRemux: true,
                StartDisabledReason: "A lip-sync remux job is already running.",
                CancelDisabledReason: null,
                NeverOverwritesSource: true);
        }

        if (!string.IsNullOrWhiteSpace(input.LastError))
        {
            return new LipSyncRemuxViewState(
                LipSyncRemuxState.Failed,
                $"Lip-sync remux failed: {input.LastError}",
                LipSyncRemuxAction.RetryRemux,
                "Retry remux",
                "Retry remuxing into a new unique output file.",
                CanStartRemux: true,
                CanCancelRemux: false,
                StartDisabledReason: null,
                CancelDisabledReason: "No remux job is running.",
                NeverOverwritesSource: true);
        }

        return new LipSyncRemuxViewState(
            LipSyncRemuxState.Ready,
            "Ready to remux lip-synced video into a new file.",
            LipSyncRemuxAction.StartRemux,
            "Remux video",
            "Create a new remuxed video copy without altering the original.",
            CanStartRemux: true,
            CanCancelRemux: false,
            StartDisabledReason: null,
            CancelDisabledReason: "No remux job is running.",
            NeverOverwritesSource: true);
    }
}
