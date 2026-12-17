using Portal.AiHost.Contracts;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Explicit state model for the Tray Popup window.
/// Each state names the real cause, exposes at most one primary action, and determines
/// which cards and controls are valid in that state.
/// </summary>
public enum TrayPopupState
{
    HostOff,
    NoModel,
    Downloading,
    ModelFailed,
    Loading,
    Busy,
    Ready,
    Idle,
}

public enum TrayPopupPrimaryAction
{
    None,
    OpenApp,
    LoadModel,
    UnloadModel,
    CancelLoad,
    CancelActiveJob,
}

public sealed record TrayPopupStatus(
    TrayPopupState State,
    string StatusKey,
    string DefaultStatusText,
    TrayPopupPrimaryAction PrimaryAction,
    bool CanOpenApp,
    bool CanLoad,
    bool CanUnload,
    bool CanCancelLoad,
    bool ShowActiveJobCard,
    bool CanPauseActiveApp,
    bool CanCancelActiveJob,
    bool ShowLoadProgress,
    bool ShowModelMetrics,
    bool ShowLinkLine);

public static class TrayPopupStateModel
{
    public static TrayPopupStatus Evaluate(
        bool hostConnected,
        string? hostState,
        bool chatModelFailed,
        bool isLoadingModel,
        bool hasActiveJob,
        bool canLoad,
        bool canUnload,
        bool canCancelLoad,
        bool canPauseActiveApp,
        bool canCancelActiveJob,
        bool isClientMode)
    {
        if (!hostConnected)
        {
            return new TrayPopupStatus(
                TrayPopupState.HostOff,
                "TrayPopup_State_HostOff",
                "The local host is not running.",
                TrayPopupPrimaryAction.OpenApp,
                CanOpenApp: true,
                CanLoad: false,
                CanUnload: false,
                CanCancelLoad: false,
                ShowActiveJobCard: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                ShowLoadProgress: false,
                ShowModelMetrics: false,
                ShowLinkLine: isClientMode);
        }

        if (isLoadingModel || hostState == HostStates.Loading)
        {
            return new TrayPopupStatus(
                TrayPopupState.Loading,
                "TrayPopup_State_Loading",
                "Loading the model into memory.",
                canCancelLoad ? TrayPopupPrimaryAction.CancelLoad : TrayPopupPrimaryAction.None,
                CanOpenApp: true,
                CanLoad: false,
                CanUnload: false,
                CanCancelLoad: canCancelLoad,
                ShowActiveJobCard: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                ShowLoadProgress: true,
                ShowModelMetrics: true,
                ShowLinkLine: isClientMode);
        }

        if (hostState == HostStates.Downloading)
        {
            return new TrayPopupStatus(
                TrayPopupState.Downloading,
                "TrayPopup_State_Downloading",
                "Downloading a model.",
                TrayPopupPrimaryAction.OpenApp,
                CanOpenApp: true,
                CanLoad: false,
                CanUnload: false,
                CanCancelLoad: false,
                ShowActiveJobCard: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                ShowLoadProgress: false,
                ShowModelMetrics: true,
                ShowLinkLine: isClientMode);
        }

        if (hostState == HostStates.NoModel)
        {
            return new TrayPopupStatus(
                TrayPopupState.NoModel,
                "TrayPopup_State_NoModel",
                "No model is installed yet.",
                TrayPopupPrimaryAction.OpenApp,
                CanOpenApp: true,
                CanLoad: false,
                CanUnload: false,
                CanCancelLoad: false,
                ShowActiveJobCard: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                ShowLoadProgress: false,
                ShowModelMetrics: true,
                ShowLinkLine: isClientMode);
        }

        if (hostState == HostStates.Busy)
        {
            var canCancel = hasActiveJob && canCancelActiveJob;
            var canPause = hasActiveJob && canPauseActiveApp;
            return new TrayPopupStatus(
                TrayPopupState.Busy,
                "TrayPopup_State_Busy",
                "Processing an active request.",
                canCancel ? TrayPopupPrimaryAction.CancelActiveJob : TrayPopupPrimaryAction.OpenApp,
                CanOpenApp: true,
                CanLoad: false,
                CanUnload: canUnload,
                CanCancelLoad: false,
                ShowActiveJobCard: hasActiveJob,
                CanPauseActiveApp: canPause,
                CanCancelActiveJob: canCancel,
                ShowLoadProgress: false,
                ShowModelMetrics: true,
                ShowLinkLine: isClientMode);
        }

        if (hostState == HostStates.Ready)
        {
            return new TrayPopupStatus(
                TrayPopupState.Ready,
                "TrayPopup_State_Ready",
                "Model is loaded and ready.",
                canUnload ? TrayPopupPrimaryAction.UnloadModel : TrayPopupPrimaryAction.OpenApp,
                CanOpenApp: true,
                CanLoad: false,
                CanUnload: canUnload,
                CanCancelLoad: false,
                ShowActiveJobCard: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                ShowLoadProgress: false,
                ShowModelMetrics: true,
                ShowLinkLine: isClientMode);
        }

        if (hostState == HostStates.Idle && !chatModelFailed)
        {
            return new TrayPopupStatus(
                TrayPopupState.Idle,
                "TrayPopup_State_Idle",
                "Host is idle with no model loaded.",
                canLoad ? TrayPopupPrimaryAction.LoadModel : TrayPopupPrimaryAction.OpenApp,
                CanOpenApp: true,
                CanLoad: canLoad,
                CanUnload: false,
                CanCancelLoad: false,
                ShowActiveJobCard: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                ShowLoadProgress: false,
                ShowModelMetrics: true,
                ShowLinkLine: isClientMode);
        }

        return new TrayPopupStatus(
            TrayPopupState.ModelFailed,
            "TrayPopup_State_ModelFailed",
            "The model failed to load or the host reported an error.",
            canLoad ? TrayPopupPrimaryAction.LoadModel : TrayPopupPrimaryAction.OpenApp,
            CanOpenApp: true,
            CanLoad: canLoad,
            CanUnload: false,
            CanCancelLoad: false,
            ShowActiveJobCard: false,
            CanPauseActiveApp: false,
            CanCancelActiveJob: false,
            ShowLoadProgress: false,
            ShowModelMetrics: true,
            ShowLinkLine: isClientMode);
    }
}
