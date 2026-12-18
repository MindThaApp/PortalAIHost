namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Apps page so every state has an honest status and valid controls.</summary>
public enum AppsPageState
{
    Loading,
    HostUnavailable,
    Error,
    Empty,
    PendingApproval,
    Ready,
}

/// <summary>Single primary action offered for the current Apps page state.</summary>
public enum AppsPrimaryAction
{
    None,
    Retry,
    CreateToken,
}

public sealed record AppsStateView(
    AppsPageState State,
    string StatusKey,
    string DefaultStatusText,
    AppsPrimaryAction PrimaryAction,
    string? PrimaryActionKey,
    string? DefaultPrimaryActionText,
    bool ShowStatusBar,
    bool IsStatusError,
    bool ShowPendingSection,
    bool ShowApprovedSection,
    bool ShowEmptyState,
    bool ShowClientsList)
{
    public bool CanRetry => PrimaryAction == AppsPrimaryAction.Retry;
    public bool CanCreateToken => ShowApprovedSection;
}

public static class AppsStateModel
{
    public static AppsStateView Evaluate(
        bool isLoading,
        bool hostUnavailable,
        string? errorMessage,
        int approvedCount,
        int pendingCount)
    {
        var safeApproved = Math.Max(0, approvedCount);
        var safePending = Math.Max(0, pendingCount);

        if (isLoading)
        {
            return new AppsStateView(
                AppsPageState.Loading,
                "AppsState_Loading",
                "Checking connected apps...",
                AppsPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                ShowStatusBar: true,
                IsStatusError: false,
                ShowPendingSection: false,
                ShowApprovedSection: false,
                ShowEmptyState: false,
                ShowClientsList: false);
        }

        if (hostUnavailable)
        {
            return new AppsStateView(
                AppsPageState.HostUnavailable,
                "AppsState_HostUnavailable",
                "AI Host is not running. Start the host, then try again.",
                AppsPrimaryAction.Retry,
                PrimaryActionKey: "AppsState_Retry",
                DefaultPrimaryActionText: "Try again",
                ShowStatusBar: true,
                IsStatusError: true,
                ShowPendingSection: false,
                ShowApprovedSection: false,
                ShowEmptyState: false,
                ShowClientsList: false);
        }

        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            return new AppsStateView(
                AppsPageState.Error,
                "AppsState_Error",
                errorMessage.Trim(),
                AppsPrimaryAction.Retry,
                PrimaryActionKey: "AppsState_Retry",
                DefaultPrimaryActionText: "Try again",
                ShowStatusBar: true,
                IsStatusError: true,
                ShowPendingSection: safePending > 0,
                ShowApprovedSection: true,
                ShowEmptyState: safeApproved == 0,
                ShowClientsList: safeApproved > 0);
        }

        if (safePending > 0)
        {
            return new AppsStateView(
                AppsPageState.PendingApproval,
                "AppsState_PendingApproval",
                "Apps are waiting for your approval.",
                AppsPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                ShowStatusBar: false,
                IsStatusError: false,
                ShowPendingSection: true,
                ShowApprovedSection: true,
                ShowEmptyState: safeApproved == 0,
                ShowClientsList: safeApproved > 0);
        }

        if (safeApproved == 0)
        {
            return new AppsStateView(
                AppsPageState.Empty,
                "AppsState_Empty",
                "No apps have access yet. Create a tool token to connect an app or script.",
                AppsPrimaryAction.CreateToken,
                PrimaryActionKey: "AppsState_CreateToken",
                DefaultPrimaryActionText: "Create tool token",
                ShowStatusBar: false,
                IsStatusError: false,
                ShowPendingSection: false,
                ShowApprovedSection: true,
                ShowEmptyState: true,
                ShowClientsList: false);
        }

        return new AppsStateView(
            AppsPageState.Ready,
            "AppsState_Ready",
            "Connected apps can use this host.",
            AppsPrimaryAction.None,
            PrimaryActionKey: null,
            DefaultPrimaryActionText: null,
            ShowStatusBar: false,
            IsStatusError: false,
            ShowPendingSection: false,
            ShowApprovedSection: true,
            ShowEmptyState: false,
            ShowClientsList: true);
    }
}
