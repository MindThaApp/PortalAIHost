using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class SettingsPageStateModelTests
{
    [Fact]
    public void HostUnreachable_TakesPrecedenceAndDisablesSearchAndTopicContent()
    {
        var status = SettingsPageStateModel.Evaluate(
            hostUnreachable: true,
            isLoading: true,
            settingsAvailable: false,
            currentTopicPage: "speed",
            hasSearchQuery: true,
            searchResultCount: 0,
            hasPageMessage: true);

        Assert.Equal(SettingsPageState.HostUnreachable, status.State);
        Assert.Equal(SettingsPagePrimaryAction.Retry, status.PrimaryAction);
        Assert.True(status.ShowStatusBar);
        Assert.False(status.ShowHomeHost);
        Assert.True(status.ShowTopicHost);
        Assert.True(status.ShowBackNavigation);
        Assert.False(status.SearchEnabled);
        Assert.NotEmpty(status.SearchDisabledReasonKey);
        Assert.NotEmpty(status.DefaultSearchDisabledReason);
        Assert.True(status.BackNavigationEnabled);
        Assert.Empty(status.BackNavigationDisabledReasonKey);
        Assert.False(status.TopicContentEnabled);
        Assert.NotEmpty(status.TopicContentDisabledReasonKey);
        Assert.True(status.ShowResultBar);
    }

    [Fact]
    public void Loading_ShowsStatusBarWithNoPrimaryActionAndDisablesEditing()
    {
        var status = SettingsPageStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: true,
            settingsAvailable: false,
            currentTopicPage: null,
            hasSearchQuery: false,
            searchResultCount: 0,
            hasPageMessage: false);

        Assert.Equal(SettingsPageState.Loading, status.State);
        Assert.Equal(SettingsPagePrimaryAction.None, status.PrimaryAction);
        Assert.Empty(status.PrimaryActionKey);
        Assert.Empty(status.DefaultPrimaryActionLabel);
        Assert.True(status.ShowStatusBar);
        Assert.True(status.ShowHomeHost);
        Assert.False(status.ShowTopicHost);
        Assert.False(status.ShowBackNavigation);
        Assert.False(status.SearchEnabled);
        Assert.NotEmpty(status.SearchDisabledReasonKey);
        Assert.False(status.BackNavigationEnabled);
        Assert.NotEmpty(status.BackNavigationDisabledReasonKey);
        Assert.False(status.TopicContentEnabled);
        Assert.NotEmpty(status.TopicContentDisabledReasonKey);
        Assert.False(status.ShowResultBar);
    }

    [Fact]
    public void LoadFailed_PromptsRetryAndDisablesSearchAndTopicContent()
    {
        var status = SettingsPageStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: false,
            settingsAvailable: false,
            currentTopicPage: "models",
            hasSearchQuery: false,
            searchResultCount: 0,
            hasPageMessage: true);

        Assert.Equal(SettingsPageState.LoadFailed, status.State);
        Assert.Equal(SettingsPagePrimaryAction.Retry, status.PrimaryAction);
        Assert.NotEmpty(status.PrimaryActionKey);
        Assert.NotEmpty(status.DefaultPrimaryActionLabel);
        Assert.True(status.ShowStatusBar);
        Assert.False(status.SearchEnabled);
        Assert.NotEmpty(status.SearchDisabledReasonKey);
        Assert.True(status.BackNavigationEnabled);
        Assert.False(status.TopicContentEnabled);
        Assert.NotEmpty(status.TopicContentDisabledReasonKey);
        Assert.True(status.ShowResultBar);
    }

    [Fact]
    public void SearchNoResults_PromptsClearSearchWhileKeepingSearchEnabled()
    {
        var status = SettingsPageStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: false,
            settingsAvailable: true,
            currentTopicPage: null,
            hasSearchQuery: true,
            searchResultCount: 0,
            hasPageMessage: false);

        Assert.Equal(SettingsPageState.SearchNoResults, status.State);
        Assert.Equal(SettingsPagePrimaryAction.ClearSearch, status.PrimaryAction);
        Assert.NotEmpty(status.PrimaryActionKey);
        Assert.NotEmpty(status.DefaultPrimaryActionLabel);
        Assert.True(status.ShowStatusBar);
        Assert.True(status.ShowHomeHost);
        Assert.False(status.ShowTopicHost);
        Assert.True(status.SearchEnabled);
        Assert.Empty(status.SearchDisabledReasonKey);
        Assert.False(status.BackNavigationEnabled);
        Assert.NotEmpty(status.BackNavigationDisabledReasonKey);
        Assert.False(status.TopicContentEnabled);
        Assert.NotEmpty(status.TopicContentDisabledReasonKey);
    }

    [Fact]
    public void ViewingTopic_EnablesBackNavigationSearchAndTopicContent()
    {
        var status = SettingsPageStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: false,
            settingsAvailable: true,
            currentTopicPage: "devices",
            hasSearchQuery: true,
            searchResultCount: 3,
            hasPageMessage: true);

        Assert.Equal(SettingsPageState.ViewingTopic, status.State);
        Assert.Equal(SettingsPagePrimaryAction.BackToHome, status.PrimaryAction);
        Assert.NotEmpty(status.PrimaryActionKey);
        Assert.NotEmpty(status.DefaultPrimaryActionLabel);
        Assert.False(status.ShowStatusBar);
        Assert.False(status.ShowHomeHost);
        Assert.True(status.ShowTopicHost);
        Assert.True(status.ShowBackNavigation);
        Assert.True(status.SearchEnabled);
        Assert.True(status.BackNavigationEnabled);
        Assert.True(status.TopicContentEnabled);
        Assert.Empty(status.TopicContentDisabledReasonKey);
        Assert.True(status.ShowResultBar);
    }

    [Fact]
    public void HomeReady_ShowsHomeHostAndDisablesBackNavigationWithReason()
    {
        var status = SettingsPageStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: false,
            settingsAvailable: true,
            currentTopicPage: "   ",
            hasSearchQuery: false,
            searchResultCount: 0,
            hasPageMessage: false);

        Assert.Equal(SettingsPageState.HomeReady, status.State);
        Assert.Equal(SettingsPagePrimaryAction.None, status.PrimaryAction);
        Assert.False(status.ShowStatusBar);
        Assert.True(status.ShowHomeHost);
        Assert.False(status.ShowTopicHost);
        Assert.False(status.ShowBackNavigation);
        Assert.True(status.SearchEnabled);
        Assert.False(status.BackNavigationEnabled);
        Assert.NotEmpty(status.BackNavigationDisabledReasonKey);
        Assert.NotEmpty(status.DefaultBackNavigationDisabledReason);
        Assert.False(status.TopicContentEnabled);
        Assert.NotEmpty(status.TopicContentDisabledReasonKey);
        Assert.NotEmpty(status.DefaultTopicContentDisabledReason);
        Assert.False(status.ShowResultBar);
    }

    [Fact]
    public void EveryState_HasDistinctStatusKeyAndDefaultText()
    {
        var states = new[]
        {
            SettingsPageStateModel.Evaluate(true, false, false, null, false, 0, false),
            SettingsPageStateModel.Evaluate(false, true, false, null, false, 0, false),
            SettingsPageStateModel.Evaluate(false, false, false, null, false, 0, false),
            SettingsPageStateModel.Evaluate(false, false, true, null, true, 0, false),
            SettingsPageStateModel.Evaluate(false, false, true, "ai", false, 0, false),
            SettingsPageStateModel.Evaluate(false, false, true, null, false, 0, false),
        };

        Assert.Equal(6, states.Select(s => s.State).Distinct().Count());
        Assert.Equal(6, states.Select(s => s.StatusKey).Distinct().Count());
        Assert.Equal(6, states.Select(s => s.DefaultStatusText).Distinct().Count());
    }
}
