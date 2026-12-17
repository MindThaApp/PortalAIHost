namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Suite Apps page so every state has an honest status and valid controls.</summary>
public enum SuiteAppsPageState
{
    Detecting,
    LaunchError,
    Empty,
    AllInstalled,
    Ready,
}

/// <summary>Single primary action offered for the current Suite Apps page state.</summary>
public enum SuiteAppsPrimaryAction
{
    None,
    Refresh,
}

public sealed record SuiteAppsStateView(
    SuiteAppsPageState State,
    string StatusKey,
    string DefaultStatusText,
    SuiteAppsPrimaryAction PrimaryAction,
    string? PrimaryActionKey,
    string? DefaultPrimaryActionText,
    bool ShowStatusBar,
    bool IsStatusError,
    bool CanRefresh,
    string RefreshTooltipKey,
    string DefaultRefreshTooltip,
    bool ShowAppsList,
    bool ShowEmptyState,
    bool ShowResetDismissals)
{
    public bool HasPrimaryAction => PrimaryAction != SuiteAppsPrimaryAction.None;
}

public static class SuiteAppsStateModel
{
    public static SuiteAppsStateView Evaluate(
        bool isDetecting,
        string? errorMessage,
        int appCount,
        int installedCount,
        bool hasDismissedSuggestions)
    {
        var safeApps = Math.Max(0, appCount);
        var safeInstalled = Math.Clamp(installedCount, 0, safeApps);

        if (isDetecting)
        {
            return new SuiteAppsStateView(
                SuiteAppsPageState.Detecting,
                "SuiteAppsState_Detecting",
                "Checking which Portal apps are installed...",
                SuiteAppsPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                ShowStatusBar: true,
                IsStatusError: false,
                CanRefresh: false,
                RefreshTooltipKey: "SuiteAppsState_RefreshDisabledTip",
                DefaultRefreshTooltip: "Already checking installed apps.",
                ShowAppsList: safeApps > 0,
                ShowEmptyState: false,
                ShowResetDismissals: false);
        }

        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            return new SuiteAppsStateView(
                SuiteAppsPageState.LaunchError,
                "SuiteAppsState_Error",
                errorMessage.Trim(),
                SuiteAppsPrimaryAction.Refresh,
                PrimaryActionKey: "SuiteAppsState_Refresh",
                DefaultPrimaryActionText: "Refresh",
                ShowStatusBar: true,
                IsStatusError: true,
                CanRefresh: true,
                RefreshTooltipKey: "SuiteAppsState_RefreshTip",
                DefaultRefreshTooltip: "Check again which Portal apps are installed on this PC.",
                ShowAppsList: safeApps > 0,
                ShowEmptyState: safeApps == 0,
                ShowResetDismissals: hasDismissedSuggestions);
        }

        if (safeApps == 0)
        {
            return new SuiteAppsStateView(
                SuiteAppsPageState.Empty,
                "SuiteAppsState_Empty",
                "No companion apps are available right now. Refresh to check again.",
                SuiteAppsPrimaryAction.Refresh,
                PrimaryActionKey: "SuiteAppsState_Refresh",
                DefaultPrimaryActionText: "Refresh",
                ShowStatusBar: false,
                IsStatusError: false,
                CanRefresh: true,
                RefreshTooltipKey: "SuiteAppsState_RefreshTip",
                DefaultRefreshTooltip: "Check again which Portal apps are installed on this PC.",
                ShowAppsList: false,
                ShowEmptyState: true,
                ShowResetDismissals: hasDismissedSuggestions);
        }

        if (safeInstalled >= safeApps)
        {
            return new SuiteAppsStateView(
                SuiteAppsPageState.AllInstalled,
                "SuiteAppsState_AllInstalled",
                "All Portal apps are installed and ready to open.",
                SuiteAppsPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                ShowStatusBar: false,
                IsStatusError: false,
                CanRefresh: true,
                RefreshTooltipKey: "SuiteAppsState_RefreshTip",
                DefaultRefreshTooltip: "Check again which Portal apps are installed on this PC.",
                ShowAppsList: true,
                ShowEmptyState: false,
                ShowResetDismissals: hasDismissedSuggestions);
        }

        return new SuiteAppsStateView(
            SuiteAppsPageState.Ready,
            "SuiteAppsState_Ready",
            "Open installed apps or get more from the Microsoft Store.",
            SuiteAppsPrimaryAction.None,
            PrimaryActionKey: null,
            DefaultPrimaryActionText: null,
            ShowStatusBar: false,
            IsStatusError: false,
            CanRefresh: true,
            RefreshTooltipKey: "SuiteAppsState_RefreshTip",
            DefaultRefreshTooltip: "Check again which Portal apps are installed on this PC.",
            ShowAppsList: true,
            ShowEmptyState: false,
            ShowResetDismissals: hasDismissedSuggestions);
    }
}
