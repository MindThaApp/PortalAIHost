using Portal.AiHost.Contracts;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Explicit state model for the Live activity and engine status panel shared by
/// the Home page and Tray Popup.
/// Each state names the real cause, exposes at most one primary action, and
/// determines which controls and indicators are valid in that state.
/// </summary>
public enum LiveState
{
    HostOffline,
    ActionPending,
    LoadingModel,
    TeardownStalled,
    DesktopReserveWarning,
    LoadFailed,
    NoModelInstalled,
    Unloaded,
    Generating,
    Ready,
}

public enum LivePrimaryAction
{
    None,
    LoadModel,
    UnloadModel,
    CancelLoad,
    CancelActiveJob,
    UseSafeSettings,
    CopyErrorDetails,
}

public sealed record LiveStatus(
    LiveState State,
    string StatusKey,
    string DefaultStatusText,
    LivePrimaryAction PrimaryAction,
    bool CanLoad,
    bool CanUnload,
    bool CanCancelLoad,
    bool CanPauseActiveApp,
    bool CanCancelActiveJob,
    bool CanUseSafeSettings,
    bool CanCopyErrorDetails,
    bool ShowLoadProgress,
    bool ShowPendingRing,
    bool ShowMemoryMeters,
    bool ShowActiveJob,
    bool ShowActionError,
    bool ShowDesktopReserveWarning,
    bool ShowTeardownStalledWarning);

public static class LiveStateModel
{
    public static LiveStatus Evaluate(
        bool hostConnected,
        string? chatModelState,
        bool isLoadingModel,
        bool actionPending,
        bool isGenerating,
        bool hasActiveJob,
        bool hasActiveJobAppId,
        bool hasMemory,
        bool hasActionError,
        bool hasErrorDetails,
        bool hasDesktopReserveWarning,
        bool hasTeardownStalledWarning,
        bool canCancelLoad)
    {
        if (!hostConnected)
        {
            return new LiveStatus(
                LiveState.HostOffline,
                "Live_State_HostOffline",
                "The local host is not running.",
                LivePrimaryAction.None,
                CanLoad: false,
                CanUnload: false,
                CanCancelLoad: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                CanUseSafeSettings: false,
                CanCopyErrorDetails: false,
                ShowLoadProgress: false,
                ShowPendingRing: false,
                ShowMemoryMeters: false,
                ShowActiveJob: false,
                ShowActionError: false,
                ShowDesktopReserveWarning: false,
                ShowTeardownStalledWarning: false);
        }

        if (isLoadingModel || chatModelState == ModelStates.Loading)
        {
            return new LiveStatus(
                LiveState.LoadingModel,
                "Live_State_LoadingModel",
                "Loading the model into memory.",
                canCancelLoad ? LivePrimaryAction.CancelLoad : LivePrimaryAction.None,
                CanLoad: false,
                CanUnload: false,
                CanCancelLoad: canCancelLoad,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                CanUseSafeSettings: false,
                CanCopyErrorDetails: false,
                ShowLoadProgress: true,
                ShowPendingRing: false,
                ShowMemoryMeters: hasMemory,
                ShowActiveJob: false,
                ShowActionError: false,
                ShowDesktopReserveWarning: false,
                ShowTeardownStalledWarning: false);
        }

        if (actionPending)
        {
            return new LiveStatus(
                LiveState.ActionPending,
                "Live_State_ActionPending",
                "Applying the requested engine action.",
                LivePrimaryAction.None,
                CanLoad: false,
                CanUnload: false,
                CanCancelLoad: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                CanUseSafeSettings: false,
                CanCopyErrorDetails: false,
                ShowLoadProgress: false,
                ShowPendingRing: true,
                ShowMemoryMeters: hasMemory,
                ShowActiveJob: hasActiveJob,
                ShowActionError: false,
                ShowDesktopReserveWarning: false,
                ShowTeardownStalledWarning: false);
        }

        var hasInstalledModel = !string.IsNullOrEmpty(chatModelState)
            && chatModelState != ModelStates.NotInstalled;

        if (hasTeardownStalledWarning)
        {
            var canLoad = hasInstalledModel && chatModelState is ModelStates.Unloaded or ModelStates.Failed;
            return new LiveStatus(
                LiveState.TeardownStalled,
                "Live_State_TeardownStalled",
                "The graphics driver is still freeing memory from the previous model.",
                canLoad ? LivePrimaryAction.LoadModel : LivePrimaryAction.None,
                CanLoad: canLoad,
                CanUnload: false,
                CanCancelLoad: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                CanUseSafeSettings: false,
                CanCopyErrorDetails: false,
                ShowLoadProgress: false,
                ShowPendingRing: false,
                ShowMemoryMeters: false,
                ShowActiveJob: false,
                ShowActionError: false,
                ShowDesktopReserveWarning: false,
                ShowTeardownStalledWarning: true);
        }

        if (hasDesktopReserveWarning)
        {
            var canLoad = hasInstalledModel && chatModelState is ModelStates.Unloaded or ModelStates.Failed;
            return new LiveStatus(
                LiveState.DesktopReserveWarning,
                "Live_State_DesktopReserveWarning",
                "The model needs more graphics memory than the desktop reserve allows.",
                LivePrimaryAction.UseSafeSettings,
                CanLoad: canLoad,
                CanUnload: false,
                CanCancelLoad: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                CanUseSafeSettings: true,
                CanCopyErrorDetails: hasErrorDetails,
                ShowLoadProgress: false,
                ShowPendingRing: false,
                ShowMemoryMeters: false,
                ShowActiveJob: false,
                ShowActionError: false,
                ShowDesktopReserveWarning: true,
                ShowTeardownStalledWarning: false);
        }

        if (hasActionError || chatModelState == ModelStates.Failed)
        {
            var canLoad = hasInstalledModel && chatModelState is ModelStates.Unloaded or ModelStates.Failed;
            var canUnload = chatModelState == ModelStates.Loaded;
            var primary = canLoad
                ? LivePrimaryAction.LoadModel
                : hasErrorDetails
                    ? LivePrimaryAction.CopyErrorDetails
                    : LivePrimaryAction.None;

            return new LiveStatus(
                LiveState.LoadFailed,
                "Live_State_LoadFailed",
                "The model could not be loaded.",
                primary,
                CanLoad: canLoad,
                CanUnload: canUnload,
                CanCancelLoad: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                CanUseSafeSettings: false,
                CanCopyErrorDetails: hasErrorDetails,
                ShowLoadProgress: false,
                ShowPendingRing: false,
                ShowMemoryMeters: hasMemory,
                ShowActiveJob: false,
                ShowActionError: true,
                ShowDesktopReserveWarning: false,
                ShowTeardownStalledWarning: false);
        }

        if (!hasInstalledModel)
        {
            return new LiveStatus(
                LiveState.NoModelInstalled,
                "Live_State_NoModelInstalled",
                "No chat model is installed yet.",
                LivePrimaryAction.None,
                CanLoad: false,
                CanUnload: false,
                CanCancelLoad: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                CanUseSafeSettings: false,
                CanCopyErrorDetails: false,
                ShowLoadProgress: false,
                ShowPendingRing: false,
                ShowMemoryMeters: false,
                ShowActiveJob: false,
                ShowActionError: false,
                ShowDesktopReserveWarning: false,
                ShowTeardownStalledWarning: false);
        }

        if (chatModelState == ModelStates.Unloaded)
        {
            return new LiveStatus(
                LiveState.Unloaded,
                "Live_State_Unloaded",
                "The model is unloaded to save memory.",
                LivePrimaryAction.LoadModel,
                CanLoad: true,
                CanUnload: false,
                CanCancelLoad: false,
                CanPauseActiveApp: false,
                CanCancelActiveJob: false,
                CanUseSafeSettings: false,
                CanCopyErrorDetails: false,
                ShowLoadProgress: false,
                ShowPendingRing: false,
                ShowMemoryMeters: false,
                ShowActiveJob: false,
                ShowActionError: false,
                ShowDesktopReserveWarning: false,
                ShowTeardownStalledWarning: false);
        }

        if (isGenerating || hasActiveJob)
        {
            return new LiveStatus(
                LiveState.Generating,
                "Live_State_Generating",
                "The model is actively handling a request.",
                LivePrimaryAction.CancelActiveJob,
                CanLoad: false,
                CanUnload: chatModelState == ModelStates.Loaded,
                CanCancelLoad: false,
                CanPauseActiveApp: hasActiveJobAppId,
                CanCancelActiveJob: true,
                CanUseSafeSettings: false,
                CanCopyErrorDetails: false,
                ShowLoadProgress: false,
                ShowPendingRing: false,
                ShowMemoryMeters: hasMemory,
                ShowActiveJob: true,
                ShowActionError: false,
                ShowDesktopReserveWarning: false,
                ShowTeardownStalledWarning: false);
        }

        return new LiveStatus(
            LiveState.Ready,
            "Live_State_Ready",
            "The model is loaded and ready for requests.",
            LivePrimaryAction.UnloadModel,
            CanLoad: false,
            CanUnload: chatModelState == ModelStates.Loaded,
            CanCancelLoad: false,
            CanPauseActiveApp: false,
            CanCancelActiveJob: false,
            CanUseSafeSettings: false,
            CanCopyErrorDetails: false,
            ShowLoadProgress: false,
            ShowPendingRing: false,
            ShowMemoryMeters: hasMemory,
            ShowActiveJob: false,
            ShowActionError: false,
            ShowDesktopReserveWarning: false,
            ShowTeardownStalledWarning: false);
    }
}
