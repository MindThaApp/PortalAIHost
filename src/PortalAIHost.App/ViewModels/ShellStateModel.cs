namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Explicit state model for the main window shell.
/// Each state names the real cause, exposes at most one primary action, and determines
/// which shell banners and controls are valid in that state.
/// </summary>
public enum ShellState
{
    Starting,
    StartFailed,
    HostOffline,
    FirstRunRequired,
    ApprovalPending,
    DeviceNotice,
    Ready,
}

public enum ShellPrimaryAction
{
    None,
    StartHost,
    RetryStartHost,
    CompleteFirstRun,
    ReviewApproval,
    DismissDeviceNotice,
}

public sealed record ShellStatus(
    ShellState State,
    string StatusKey,
    string DefaultStatusText,
    ShellPrimaryAction PrimaryAction,
    bool ShowStartProgress,
    bool CanStartHost,
    bool CanNavigatePages,
    bool ShowFirstRunBanner,
    bool ShowPendingApproval,
    bool CanAnswerApproval,
    bool ShowDeviceNotice,
    bool CanDismissDeviceNotice,
    bool CanOpenCommandPalette);

public static class ShellStateModel
{
    public static ShellStatus Evaluate(
        bool hostConnected,
        bool starting,
        bool hasStartError,
        bool showFirstRun,
        int pendingApprovalCount,
        bool hasDeviceNotice)
    {
        if (starting)
        {
            return new ShellStatus(
                ShellState.Starting,
                "Shell_State_Starting",
                "Starting the local host.",
                ShellPrimaryAction.None,
                ShowStartProgress: true,
                CanStartHost: false,
                CanNavigatePages: true,
                ShowFirstRunBanner: false,
                ShowPendingApproval: false,
                CanAnswerApproval: false,
                ShowDeviceNotice: false,
                CanDismissDeviceNotice: false,
                CanOpenCommandPalette: true);
        }

        if (!hostConnected)
        {
            if (hasStartError)
            {
                return new ShellStatus(
                    ShellState.StartFailed,
                    "Shell_State_StartFailed",
                    "Could not start the local host.",
                    ShellPrimaryAction.RetryStartHost,
                    ShowStartProgress: false,
                    CanStartHost: true,
                    CanNavigatePages: true,
                    ShowFirstRunBanner: false,
                    ShowPendingApproval: false,
                    CanAnswerApproval: false,
                    ShowDeviceNotice: false,
                    CanDismissDeviceNotice: false,
                    CanOpenCommandPalette: true);
            }

            return new ShellStatus(
                ShellState.HostOffline,
                "Shell_State_HostOffline",
                "The local host is not running.",
                ShellPrimaryAction.StartHost,
                ShowStartProgress: false,
                CanStartHost: true,
                CanNavigatePages: true,
                ShowFirstRunBanner: false,
                ShowPendingApproval: false,
                CanAnswerApproval: false,
                ShowDeviceNotice: false,
                CanDismissDeviceNotice: false,
                CanOpenCommandPalette: true);
        }

        var hasPendingApprovals = pendingApprovalCount > 0;

        if (showFirstRun)
        {
            return new ShellStatus(
                ShellState.FirstRunRequired,
                "Shell_State_FirstRunRequired",
                "Finish first-run setup to install your first model.",
                ShellPrimaryAction.CompleteFirstRun,
                ShowStartProgress: false,
                CanStartHost: false,
                CanNavigatePages: true,
                ShowFirstRunBanner: true,
                ShowPendingApproval: hasPendingApprovals,
                CanAnswerApproval: hasPendingApprovals,
                ShowDeviceNotice: hasDeviceNotice,
                CanDismissDeviceNotice: hasDeviceNotice,
                CanOpenCommandPalette: true);
        }

        if (hasPendingApprovals)
        {
            return new ShellStatus(
                ShellState.ApprovalPending,
                "Shell_State_ApprovalPending",
                "An app is waiting for access approval.",
                ShellPrimaryAction.ReviewApproval,
                ShowStartProgress: false,
                CanStartHost: false,
                CanNavigatePages: true,
                ShowFirstRunBanner: false,
                ShowPendingApproval: true,
                CanAnswerApproval: true,
                ShowDeviceNotice: hasDeviceNotice,
                CanDismissDeviceNotice: hasDeviceNotice,
                CanOpenCommandPalette: true);
        }

        if (hasDeviceNotice)
        {
            return new ShellStatus(
                ShellState.DeviceNotice,
                "Shell_State_DeviceNotice",
                "A paired device connected.",
                ShellPrimaryAction.DismissDeviceNotice,
                ShowStartProgress: false,
                CanStartHost: false,
                CanNavigatePages: true,
                ShowFirstRunBanner: false,
                ShowPendingApproval: false,
                CanAnswerApproval: false,
                ShowDeviceNotice: true,
                CanDismissDeviceNotice: true,
                CanOpenCommandPalette: true);
        }

        return new ShellStatus(
            ShellState.Ready,
            "Shell_State_Ready",
            "Connected to the local host.",
            ShellPrimaryAction.None,
            ShowStartProgress: false,
            CanStartHost: false,
            CanNavigatePages: true,
            ShowFirstRunBanner: false,
            ShowPendingApproval: false,
            CanAnswerApproval: false,
            ShowDeviceNotice: false,
            CanDismissDeviceNotice: false,
            CanOpenCommandPalette: true);
    }
}
