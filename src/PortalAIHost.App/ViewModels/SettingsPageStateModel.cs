namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the top-level Settings shell page.</summary>
public enum SettingsPageState
{
    HostUnreachable,
    Loading,
    LoadFailed,
    SearchNoResults,
    ViewingTopic,
    HomeReady,
}

public enum SettingsPagePrimaryAction
{
    None,
    Retry,
    ClearSearch,
    BackToHome,
}

public sealed record SettingsPageStatus(
    SettingsPageState State,
    string StatusKey,
    string DefaultStatusText,
    SettingsPagePrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool ShowStatusBar,
    bool ShowHomeHost,
    bool ShowTopicHost,
    bool ShowBackNavigation,
    bool SearchEnabled,
    string SearchDisabledReasonKey,
    string DefaultSearchDisabledReason,
    bool BackNavigationEnabled,
    string BackNavigationDisabledReasonKey,
    string DefaultBackNavigationDisabledReason,
    bool TopicContentEnabled,
    string TopicContentDisabledReasonKey,
    string DefaultTopicContentDisabledReason,
    bool ShowResultBar);

public static class SettingsPageStateModel
{
    private const string HostUnreachableReasonKey = "SettingsPage_Disabled_HostUnreachable";
    private const string HostUnreachableReasonDefault = "Host is not reachable. Try reconnecting first.";

    private const string LoadingReasonKey = "SettingsPage_Disabled_Loading";
    private const string LoadingReasonDefault = "Waiting for settings to finish loading.";

    private const string LoadFailedReasonKey = "SettingsPage_Disabled_LoadFailed";
    private const string LoadFailedReasonDefault = "Settings could not be loaded from the host.";

    private const string AlreadyHomeReasonKey = "SettingsPage_Disabled_AlreadyHome";
    private const string AlreadyHomeReasonDefault = "You are already on the Settings home page.";

    private const string NoTopicSelectedReasonKey = "SettingsPage_Disabled_NoTopicSelected";
    private const string NoTopicSelectedReasonDefault = "Select a settings topic to view its options.";

    public static SettingsPageStatus Evaluate(
        bool hostUnreachable,
        bool isLoading,
        bool settingsAvailable,
        string? currentTopicPage,
        bool hasSearchQuery,
        int searchResultCount,
        bool hasPageMessage)
    {
        var isViewingTopic = !string.IsNullOrWhiteSpace(currentTopicPage);
        var backReasonKey = isViewingTopic ? "" : AlreadyHomeReasonKey;
        var backReasonDefault = isViewingTopic ? "" : AlreadyHomeReasonDefault;

        if (hostUnreachable)
        {
            return new SettingsPageStatus(
                State: SettingsPageState.HostUnreachable,
                StatusKey: "SettingsPage_State_HostUnreachable",
                DefaultStatusText: "Portal AI Host is not responding. Settings cannot be loaded or saved.",
                PrimaryAction: SettingsPagePrimaryAction.Retry,
                PrimaryActionKey: "SettingsPage_Action_Retry",
                DefaultPrimaryActionLabel: "Try again",
                ShowStatusBar: true,
                ShowHomeHost: !isViewingTopic,
                ShowTopicHost: isViewingTopic,
                ShowBackNavigation: isViewingTopic,
                SearchEnabled: false,
                SearchDisabledReasonKey: HostUnreachableReasonKey,
                DefaultSearchDisabledReason: HostUnreachableReasonDefault,
                BackNavigationEnabled: isViewingTopic,
                BackNavigationDisabledReasonKey: backReasonKey,
                DefaultBackNavigationDisabledReason: backReasonDefault,
                TopicContentEnabled: false,
                TopicContentDisabledReasonKey: HostUnreachableReasonKey,
                DefaultTopicContentDisabledReason: HostUnreachableReasonDefault,
                ShowResultBar: hasPageMessage);
        }

        if (isLoading)
        {
            return new SettingsPageStatus(
                State: SettingsPageState.Loading,
                StatusKey: "SettingsPage_State_Loading",
                DefaultStatusText: "Loading settings from Portal AI Host...",
                PrimaryAction: SettingsPagePrimaryAction.None,
                PrimaryActionKey: "",
                DefaultPrimaryActionLabel: "",
                ShowStatusBar: true,
                ShowHomeHost: !isViewingTopic,
                ShowTopicHost: isViewingTopic,
                ShowBackNavigation: isViewingTopic,
                SearchEnabled: false,
                SearchDisabledReasonKey: LoadingReasonKey,
                DefaultSearchDisabledReason: LoadingReasonDefault,
                BackNavigationEnabled: isViewingTopic,
                BackNavigationDisabledReasonKey: backReasonKey,
                DefaultBackNavigationDisabledReason: backReasonDefault,
                TopicContentEnabled: false,
                TopicContentDisabledReasonKey: LoadingReasonKey,
                DefaultTopicContentDisabledReason: LoadingReasonDefault,
                ShowResultBar: hasPageMessage);
        }

        if (!settingsAvailable)
        {
            return new SettingsPageStatus(
                State: SettingsPageState.LoadFailed,
                StatusKey: "SettingsPage_State_LoadFailed",
                DefaultStatusText: "Settings could not be loaded from Portal AI Host.",
                PrimaryAction: SettingsPagePrimaryAction.Retry,
                PrimaryActionKey: "SettingsPage_Action_Retry",
                DefaultPrimaryActionLabel: "Try again",
                ShowStatusBar: true,
                ShowHomeHost: !isViewingTopic,
                ShowTopicHost: isViewingTopic,
                ShowBackNavigation: isViewingTopic,
                SearchEnabled: false,
                SearchDisabledReasonKey: LoadFailedReasonKey,
                DefaultSearchDisabledReason: LoadFailedReasonDefault,
                BackNavigationEnabled: isViewingTopic,
                BackNavigationDisabledReasonKey: backReasonKey,
                DefaultBackNavigationDisabledReason: backReasonDefault,
                TopicContentEnabled: false,
                TopicContentDisabledReasonKey: LoadFailedReasonKey,
                DefaultTopicContentDisabledReason: LoadFailedReasonDefault,
                ShowResultBar: hasPageMessage);
        }

        if (hasSearchQuery && searchResultCount <= 0)
        {
            return new SettingsPageStatus(
                State: SettingsPageState.SearchNoResults,
                StatusKey: "SettingsPage_State_SearchNoResults",
                DefaultStatusText: "No settings match your search. Try a different keyword.",
                PrimaryAction: SettingsPagePrimaryAction.ClearSearch,
                PrimaryActionKey: "SettingsPage_Action_ClearSearch",
                DefaultPrimaryActionLabel: "Clear search",
                ShowStatusBar: true,
                ShowHomeHost: !isViewingTopic,
                ShowTopicHost: isViewingTopic,
                ShowBackNavigation: isViewingTopic,
                SearchEnabled: true,
                SearchDisabledReasonKey: "",
                DefaultSearchDisabledReason: "",
                BackNavigationEnabled: isViewingTopic,
                BackNavigationDisabledReasonKey: backReasonKey,
                DefaultBackNavigationDisabledReason: backReasonDefault,
                TopicContentEnabled: isViewingTopic,
                TopicContentDisabledReasonKey: isViewingTopic ? "" : NoTopicSelectedReasonKey,
                DefaultTopicContentDisabledReason: isViewingTopic ? "" : NoTopicSelectedReasonDefault,
                ShowResultBar: hasPageMessage);
        }

        if (isViewingTopic)
        {
            return new SettingsPageStatus(
                State: SettingsPageState.ViewingTopic,
                StatusKey: "SettingsPage_State_ViewingTopic",
                DefaultStatusText: "Viewing a settings topic.",
                PrimaryAction: SettingsPagePrimaryAction.BackToHome,
                PrimaryActionKey: "SettingsPage_Action_BackToHome",
                DefaultPrimaryActionLabel: "All settings",
                ShowStatusBar: false,
                ShowHomeHost: false,
                ShowTopicHost: true,
                ShowBackNavigation: true,
                SearchEnabled: true,
                SearchDisabledReasonKey: "",
                DefaultSearchDisabledReason: "",
                BackNavigationEnabled: true,
                BackNavigationDisabledReasonKey: "",
                DefaultBackNavigationDisabledReason: "",
                TopicContentEnabled: true,
                TopicContentDisabledReasonKey: "",
                DefaultTopicContentDisabledReason: "",
                ShowResultBar: hasPageMessage);
        }

        return new SettingsPageStatus(
            State: SettingsPageState.HomeReady,
            StatusKey: "SettingsPage_State_HomeReady",
            DefaultStatusText: "All settings topics are ready.",
            PrimaryAction: SettingsPagePrimaryAction.None,
            PrimaryActionKey: "",
            DefaultPrimaryActionLabel: "",
            ShowStatusBar: false,
            ShowHomeHost: true,
            ShowTopicHost: false,
            ShowBackNavigation: false,
            SearchEnabled: true,
            SearchDisabledReasonKey: "",
            DefaultSearchDisabledReason: "",
            BackNavigationEnabled: false,
            BackNavigationDisabledReasonKey: AlreadyHomeReasonKey,
            DefaultBackNavigationDisabledReason: AlreadyHomeReasonDefault,
            TopicContentEnabled: false,
            TopicContentDisabledReasonKey: NoTopicSelectedReasonKey,
            DefaultTopicContentDisabledReason: NoTopicSelectedReasonDefault,
            ShowResultBar: hasPageMessage);
    }
}
