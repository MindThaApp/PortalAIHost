using Portal.AiHost.Core.Scheduling;

namespace Portal.AiHost.Core.Training;

/// <summary>Explicit UI state for the local LoRA training surface.</summary>
public enum LoraTrainingUiState
{
    StoreBuildExcluded,
    UnsupportedGpu,
    TrainerNotInstalled,
    DatasetInvalid,
    ConsentRequired,
    PausedForSchedule,
    Running,
    Completed,
    Failed,
    ReadyToStart,
}

/// <summary>Evaluated UI state with one honest status line, one primary action, and explicit control enablement.</summary>
public sealed record LoraTrainingUiStatus(
    LoraTrainingUiState State,
    bool ShowEntry,
    string StatusKey,
    string DefaultStatusText,
    string? PrimaryActionKey,
    bool CanStart,
    bool CanQueueOvernight,
    bool CanPause,
    bool CanCancel,
    bool CanDeleteWorkspace,
    bool AutoCaptionEnabled,
    string? DisabledReasonTooltip);

/// <summary>
/// Explicit, unit-tested state model for the LoRA training page.
/// Every prerequisite and runtime state maps to one distinct honest status line, one primary action,
/// and only controls that work in that state.
/// </summary>
public static class LoraTrainingStateModel
{
    public static LoraTrainingUiStatus Evaluate(
        bool isStoreBuild,
        bool isGpuSupported,
        bool isTrainerInstalled,
        int validImageCount,
        bool consentConfirmed,
        bool hasLocalVisionModel,
        LoraTrainingPhase? activePhase = null,
        BatchScheduleDecision? scheduleDecision = null,
        string? failureReason = null)
    {
        if (isStoreBuild)
        {
            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.StoreBuildExcluded,
                ShowEntry: false,
                StatusKey: "TrainLora_StoreUnavailable",
                DefaultStatusText: "Local LoRA training is only available in Personal builds.",
                PrimaryActionKey: null,
                CanStart: false,
                CanQueueOvernight: false,
                CanPause: false,
                CanCancel: false,
                CanDeleteWorkspace: false,
                AutoCaptionEnabled: false,
                DisabledReasonTooltip: "Local LoRA training is not available in the Microsoft Store build.");
        }

        if (!isGpuSupported)
        {
            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.UnsupportedGpu,
                ShowEntry: true,
                StatusKey: "TrainLora_UnsupportedGpu",
                DefaultStatusText: "A supported NVIDIA CUDA GPU (8 GB+ VRAM) is required for local LoRA training.",
                PrimaryActionKey: null,
                CanStart: false,
                CanQueueOvernight: false,
                CanPause: false,
                CanCancel: false,
                CanDeleteWorkspace: false,
                AutoCaptionEnabled: false,
                DisabledReasonTooltip: "Local LoRA training requires a supported GPU.");
        }

        if (!isTrainerInstalled)
        {
            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.TrainerNotInstalled,
                ShowEntry: true,
                StatusKey: "TrainLora_TrainerMissing",
                DefaultStatusText: "The local LoRA trainer runtime is not installed yet.",
                PrimaryActionKey: "TrainLora_InstallTrainerBtn",
                CanStart: false,
                CanQueueOvernight: false,
                CanPause: false,
                CanCancel: false,
                CanDeleteWorkspace: false,
                AutoCaptionEnabled: false,
                DisabledReasonTooltip: "Install the verified local trainer runtime first.");
        }

        if (activePhase is LoraTrainingPhase.PreparingWorkspace or LoraTrainingPhase.Captioning or LoraTrainingPhase.Training or LoraTrainingPhase.Exporting or LoraTrainingPhase.Queued)
        {
            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.Running,
                ShowEntry: true,
                StatusKey: activePhase switch
                {
                    LoraTrainingPhase.Queued => "TrainLora_StatusQueued",
                    LoraTrainingPhase.PreparingWorkspace => "TrainLora_StatusPreparing",
                    LoraTrainingPhase.Captioning => "TrainLora_StatusCaptioning",
                    LoraTrainingPhase.Exporting => "TrainLora_StatusExporting",
                    _ => "TrainLora_StatusTraining",
                },
                DefaultStatusText: $"Training in progress ({activePhase}).",
                PrimaryActionKey: null,
                CanStart: false,
                CanQueueOvernight: false,
                CanPause: true,
                CanCancel: true,
                CanDeleteWorkspace: false,
                AutoCaptionEnabled: false,
                DisabledReasonTooltip: "Wait for the active training job to finish or cancel it.");
        }

        if (activePhase == LoraTrainingPhase.Paused || scheduleDecision is { ShouldPause: true })
        {
            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.PausedForSchedule,
                ShowEntry: true,
                StatusKey: "TrainLora_StatusPaused",
                DefaultStatusText: scheduleDecision?.Reason ?? "Training paused.",
                PrimaryActionKey: null,
                CanStart: false,
                CanQueueOvernight: false,
                CanPause: false,
                CanCancel: true,
                CanDeleteWorkspace: false,
                AutoCaptionEnabled: false,
                DisabledReasonTooltip: scheduleDecision?.Reason ?? "Training is paused.");
        }

        if (activePhase == LoraTrainingPhase.Completed)
        {
            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.Completed,
                ShowEntry: true,
                StatusKey: "TrainLora_StatusCompleted",
                DefaultStatusText: "Training complete. Your LoRA is ready in Models > LoRAs.",
                PrimaryActionKey: "TrainLora_TryNowBtn",
                CanStart: true,
                CanQueueOvernight: true,
                CanPause: false,
                CanCancel: false,
                CanDeleteWorkspace: true,
                AutoCaptionEnabled: hasLocalVisionModel,
                DisabledReasonTooltip: null);
        }

        if (activePhase == LoraTrainingPhase.Failed)
        {
            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.Failed,
                ShowEntry: true,
                StatusKey: "TrainLora_StatusFailed",
                DefaultStatusText: string.IsNullOrWhiteSpace(failureReason) ? "Training failed." : failureReason,
                PrimaryActionKey: "TrainLora_RetrainBtn",
                CanStart: true,
                CanQueueOvernight: true,
                CanPause: false,
                CanCancel: false,
                CanDeleteWorkspace: true,
                AutoCaptionEnabled: hasLocalVisionModel,
                DisabledReasonTooltip: null);
        }

        if (validImageCount < TrainingWorkspaceManager.MinImages || validImageCount > TrainingWorkspaceManager.MaxImages)
        {
            var msg = validImageCount < TrainingWorkspaceManager.MinImages
                ? $"Select a folder with at least {TrainingWorkspaceManager.MinImages} images ({validImageCount} found)."
                : $"Select a folder with at most {TrainingWorkspaceManager.MaxImages} images ({validImageCount} found).";

            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.DatasetInvalid,
                ShowEntry: true,
                StatusKey: "TrainLora_DatasetInvalid",
                DefaultStatusText: msg,
                PrimaryActionKey: "TrainLora_FolderBtn",
                CanStart: false,
                CanQueueOvernight: false,
                CanPause: false,
                CanCancel: false,
                CanDeleteWorkspace: false,
                AutoCaptionEnabled: hasLocalVisionModel,
                DisabledReasonTooltip: msg);
        }

        if (!consentConfirmed)
        {
            return new LoraTrainingUiStatus(
                State: LoraTrainingUiState.ConsentRequired,
                ShowEntry: true,
                StatusKey: "TrainLora_ConsentTitle",
                DefaultStatusText: "Confirm rights, local-only processing, and preset rules before starting.",
                PrimaryActionKey: null,
                CanStart: false,
                CanQueueOvernight: false,
                CanPause: false,
                CanCancel: false,
                CanDeleteWorkspace: false,
                AutoCaptionEnabled: hasLocalVisionModel,
                DisabledReasonTooltip: "Complete all required consent checkboxes before starting.");
        }

        return new LoraTrainingUiStatus(
            State: LoraTrainingUiState.ReadyToStart,
            ShowEntry: true,
            StatusKey: "TrainLora_ReadyStatus",
            DefaultStatusText: "Ready to train locally.",
            PrimaryActionKey: "TrainLora_StartNowBtn",
            CanStart: true,
            CanQueueOvernight: true,
            CanPause: false,
            CanCancel: false,
            CanDeleteWorkspace: false,
            AutoCaptionEnabled: hasLocalVisionModel,
            DisabledReasonTooltip: null);
    }
}
