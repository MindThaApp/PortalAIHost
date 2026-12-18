namespace Portal.AiHost.Core.Generation;

/// <summary>Explicit states of the video queue screen and API status summary.</summary>
public enum VideoQueueState
{
    BackendOffline,
    Unpaired,
    GuestReadOnly,
    PausedForGaming,
    Empty,
    Busy,
    Error,
    Ready,
}

/// <summary>Single primary action that fixes or advances the current video queue state.</summary>
public enum VideoQueuePrimaryAction
{
    None,
    ReconnectBackend,
    PairDevice,
    ViewQueue,
    ResumeQueue,
    SubmitDraft,
    MonitorProgress,
    RetryFailed,
}

/// <summary>Inputs used to evaluate <see cref="VideoQueueStateModel"/>.</summary>
public sealed record VideoQueueSnapshot(
    bool BackendReachable,
    bool IsPaired,
    bool IsGuestReadOnly,
    bool IsPausedForGaming,
    int ActiveJobCount,
    int QueuedJobCount,
    int FailedJobCount,
    int CompletedJobCount,
    string? LastErrorDetail = null);

/// <summary>
/// Explicit, unit-tested state model for the video queue.
/// Every state exposes one honest status line naming the real cause, one primary action with a short 1-3 word label,
/// and explicit capability flags with disabled-reason tooltips.
/// </summary>
public sealed record VideoQueueViewState(
    VideoQueueState State,
    string StatusLine,
    VideoQueuePrimaryAction PrimaryAction,
    string PrimaryActionLabel,
    string PrimaryActionTooltip,
    bool CanSubmitDraft,
    bool CanSubmitOvernight,
    bool CanCancelJob,
    bool CanRetryJob,
    bool CanClearFinished,
    string? SubmitDisabledReason,
    string? CancelDisabledReason,
    string? RetryDisabledReason,
    string? ClearDisabledReason);

public static class VideoQueueStateModel
{
    public static VideoQueueViewState Evaluate(VideoQueueSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);

        if (!s.IsPaired && !s.IsGuestReadOnly)
        {
            const string reason = "Pair this device before managing the video queue.";
            return new VideoQueueViewState(
                VideoQueueState.Unpaired,
                "This device is not paired with the host.",
                VideoQueuePrimaryAction.PairDevice,
                "Pair device",
                "Enter a 6-digit pairing code to connect this device.",
                CanSubmitDraft: false,
                CanSubmitOvernight: false,
                CanCancelJob: false,
                CanRetryJob: false,
                CanClearFinished: false,
                SubmitDisabledReason: reason,
                CancelDisabledReason: reason,
                RetryDisabledReason: reason,
                ClearDisabledReason: reason);
        }

        if (s.IsGuestReadOnly)
        {
            const string reason = "Guest sessions are read-only and cannot modify the queue.";
            return new VideoQueueViewState(
                VideoQueueState.GuestReadOnly,
                "Connected in read-only guest mode.",
                VideoQueuePrimaryAction.ViewQueue,
                "View queue",
                "Inspect active and completed jobs in read-only mode.",
                CanSubmitDraft: false,
                CanSubmitOvernight: false,
                CanCancelJob: false,
                CanRetryJob: false,
                CanClearFinished: false,
                SubmitDisabledReason: reason,
                CancelDisabledReason: reason,
                RetryDisabledReason: reason,
                ClearDisabledReason: reason);
        }

        if (!s.BackendReachable)
        {
            const string reason = "The video backend is offline.";
            return new VideoQueueViewState(
                VideoQueueState.BackendOffline,
                "Video backend is unreachable on the local network.",
                VideoQueuePrimaryAction.ReconnectBackend,
                "Reconnect",
                "Retry connecting to the configured video backend.",
                CanSubmitDraft: false,
                CanSubmitOvernight: false,
                CanCancelJob: false,
                CanRetryJob: false,
                CanClearFinished: s.CompletedJobCount > 0,
                SubmitDisabledReason: reason,
                CancelDisabledReason: reason,
                RetryDisabledReason: reason,
                ClearDisabledReason: s.CompletedJobCount > 0 ? null : "No finished jobs to clear.");
        }

        if (s.IsPausedForGaming)
        {
            return new VideoQueueViewState(
                VideoQueueState.PausedForGaming,
                "Video queue is paused while a game is running.",
                VideoQueuePrimaryAction.ResumeQueue,
                "Resume queue",
                "Resume queued video jobs immediately.",
                CanSubmitDraft: true,
                CanSubmitOvernight: true,
                CanCancelJob: s.ActiveJobCount + s.QueuedJobCount > 0,
                CanRetryJob: s.FailedJobCount > 0,
                CanClearFinished: s.CompletedJobCount > 0,
                SubmitDisabledReason: null,
                CancelDisabledReason: s.ActiveJobCount + s.QueuedJobCount > 0 ? null : "No active or queued jobs to cancel.",
                RetryDisabledReason: s.FailedJobCount > 0 ? null : "No failed jobs to retry.",
                ClearDisabledReason: s.CompletedJobCount > 0 ? null : "No finished jobs to clear.");
        }

        if (s.FailedJobCount > 0 && s.ActiveJobCount == 0)
        {
            var detail = string.IsNullOrWhiteSpace(s.LastErrorDetail)
                ? $"{s.FailedJobCount} video job(s) failed."
                : $"{s.FailedJobCount} video job(s) failed: {s.LastErrorDetail}";
            return new VideoQueueViewState(
                VideoQueueState.Error,
                detail,
                VideoQueuePrimaryAction.RetryFailed,
                "Retry failed",
                "Re-queue failed video jobs without overwriting source files.",
                CanSubmitDraft: true,
                CanSubmitOvernight: true,
                CanCancelJob: s.QueuedJobCount > 0,
                CanRetryJob: true,
                CanClearFinished: s.CompletedJobCount > 0,
                SubmitDisabledReason: null,
                CancelDisabledReason: s.QueuedJobCount > 0 ? null : "No queued jobs to cancel.",
                RetryDisabledReason: null,
                ClearDisabledReason: s.CompletedJobCount > 0 ? null : "No finished jobs to clear.");
        }

        if (s.ActiveJobCount > 0)
        {
            return new VideoQueueViewState(
                VideoQueueState.Busy,
                $"Running {s.ActiveJobCount} video job(s) with {s.QueuedJobCount} queued.",
                VideoQueuePrimaryAction.MonitorProgress,
                "View progress",
                "Follow live frame progress and ETA for the running job.",
                CanSubmitDraft: true,
                CanSubmitOvernight: true,
                CanCancelJob: true,
                CanRetryJob: s.FailedJobCount > 0,
                CanClearFinished: s.CompletedJobCount > 0,
                SubmitDisabledReason: null,
                CancelDisabledReason: null,
                RetryDisabledReason: s.FailedJobCount > 0 ? null : "No failed jobs to retry.",
                ClearDisabledReason: s.CompletedJobCount > 0 ? null : "No finished jobs to clear.");
        }

        if (s.QueuedJobCount == 0 && s.CompletedJobCount == 0)
        {
            return new VideoQueueViewState(
                VideoQueueState.Empty,
                "No video jobs in the queue yet.",
                VideoQueuePrimaryAction.SubmitDraft,
                "New draft",
                "Queue a fast draft video job.",
                CanSubmitDraft: true,
                CanSubmitOvernight: true,
                CanCancelJob: false,
                CanRetryJob: false,
                CanClearFinished: false,
                SubmitDisabledReason: null,
                CancelDisabledReason: "No active or queued jobs to cancel.",
                RetryDisabledReason: "No failed jobs to retry.",
                ClearDisabledReason: "No finished jobs to clear.");
        }

        return new VideoQueueViewState(
            VideoQueueState.Ready,
            $"Video queue is ready ({s.QueuedJobCount} queued, {s.CompletedJobCount} finished).",
            VideoQueuePrimaryAction.SubmitDraft,
            "New draft",
            "Queue a fast draft video job ahead of overnight finals.",
            CanSubmitDraft: true,
            CanSubmitOvernight: true,
            CanCancelJob: s.QueuedJobCount > 0,
            CanRetryJob: false,
            CanClearFinished: s.CompletedJobCount > 0,
            SubmitDisabledReason: null,
            CancelDisabledReason: s.QueuedJobCount > 0 ? null : "No queued jobs to cancel.",
            RetryDisabledReason: "No failed jobs to retry.",
            ClearDisabledReason: s.CompletedJobCount > 0 ? null : "No finished jobs to clear.");
    }
}
