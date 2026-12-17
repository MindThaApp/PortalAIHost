using Portal.AppDirectory;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class SuiteAppsStateModelTests
{
    [Fact]
    public void DetectingStateDisablesRefreshWithReasonAndHidesEmptyAndReset()
    {
        var state = SuiteAppsStateModel.Evaluate(
            isDetecting: true,
            errorMessage: "Ignored while detecting",
            appCount: 5,
            installedCount: 2,
            hasDismissedSuggestions: true);

        Assert.Equal(SuiteAppsPageState.Detecting, state.State);
        Assert.Equal("SuiteAppsState_Detecting", state.StatusKey);
        Assert.Equal(SuiteAppsPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.HasPrimaryAction);
        Assert.True(state.ShowStatusBar);
        Assert.False(state.IsStatusError);
        Assert.False(state.CanRefresh);
        Assert.Equal("SuiteAppsState_RefreshDisabledTip", state.RefreshTooltipKey);
        Assert.True(state.ShowAppsList);
        Assert.False(state.ShowEmptyState);
        Assert.False(state.ShowResetDismissals);
    }

    [Fact]
    public void LaunchErrorStateShowsHonestMessageAndOffersRefresh()
    {
        var state = SuiteAppsStateModel.Evaluate(
            isDetecting: false,
            errorMessage: "  Could not open Microsoft Store.  ",
            appCount: 3,
            installedCount: 1,
            hasDismissedSuggestions: true);

        Assert.Equal(SuiteAppsPageState.LaunchError, state.State);
        Assert.Equal("SuiteAppsState_Error", state.StatusKey);
        Assert.Equal("Could not open Microsoft Store.", state.DefaultStatusText);
        Assert.Equal(SuiteAppsPrimaryAction.Refresh, state.PrimaryAction);
        Assert.True(state.HasPrimaryAction);
        Assert.Equal("SuiteAppsState_Refresh", state.PrimaryActionKey);
        Assert.True(state.ShowStatusBar);
        Assert.True(state.IsStatusError);
        Assert.True(state.CanRefresh);
        Assert.Equal("SuiteAppsState_RefreshTip", state.RefreshTooltipKey);
        Assert.True(state.ShowAppsList);
        Assert.False(state.ShowEmptyState);
        Assert.True(state.ShowResetDismissals);
    }

    [Fact]
    public void EmptyStateHidesListAndOffersPrimaryRefreshAction()
    {
        var state = SuiteAppsStateModel.Evaluate(
            isDetecting: false,
            errorMessage: null,
            appCount: 0,
            installedCount: 0,
            hasDismissedSuggestions: false);

        Assert.Equal(SuiteAppsPageState.Empty, state.State);
        Assert.Equal("SuiteAppsState_Empty", state.StatusKey);
        Assert.Equal(SuiteAppsPrimaryAction.Refresh, state.PrimaryAction);
        Assert.True(state.HasPrimaryAction);
        Assert.False(state.ShowStatusBar);
        Assert.False(state.IsStatusError);
        Assert.True(state.CanRefresh);
        Assert.False(state.ShowAppsList);
        Assert.True(state.ShowEmptyState);
        Assert.False(state.ShowResetDismissals);
    }

    [Fact]
    public void AllInstalledStateHasDistinctStatusAndShowsAppsList()
    {
        var state = SuiteAppsStateModel.Evaluate(
            isDetecting: false,
            errorMessage: null,
            appCount: 5,
            installedCount: 5,
            hasDismissedSuggestions: false);

        Assert.Equal(SuiteAppsPageState.AllInstalled, state.State);
        Assert.Equal("SuiteAppsState_AllInstalled", state.StatusKey);
        Assert.Equal(SuiteAppsPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.HasPrimaryAction);
        Assert.False(state.ShowStatusBar);
        Assert.True(state.CanRefresh);
        Assert.True(state.ShowAppsList);
        Assert.False(state.ShowEmptyState);
    }

    [Fact]
    public void ReadyStateShowsAppsListAndRespectsDismissedSuggestions()
    {
        var state = SuiteAppsStateModel.Evaluate(
            isDetecting: false,
            errorMessage: null,
            appCount: 5,
            installedCount: 2,
            hasDismissedSuggestions: true);

        Assert.Equal(SuiteAppsPageState.Ready, state.State);
        Assert.Equal("SuiteAppsState_Ready", state.StatusKey);
        Assert.Equal(SuiteAppsPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.ShowStatusBar);
        Assert.True(state.CanRefresh);
        Assert.True(state.ShowAppsList);
        Assert.False(state.ShowEmptyState);
        Assert.True(state.ShowResetDismissals);
    }

    [Fact]
    public void EveryStateUsesDistinctStatusKeyAndText()
    {
        var states = new[]
        {
            SuiteAppsStateModel.Evaluate(true, null, 2, 0, false),
            SuiteAppsStateModel.Evaluate(false, "Launch failed.", 2, 0, false),
            SuiteAppsStateModel.Evaluate(false, null, 0, 0, false),
            SuiteAppsStateModel.Evaluate(false, null, 2, 2, false),
            SuiteAppsStateModel.Evaluate(false, null, 2, 1, false),
        };

        Assert.Equal(states.Length, states.Select(s => s.State).Distinct().Count());
        Assert.Equal(states.Length, states.Select(s => s.StatusKey).Distinct().Count());
        Assert.Equal(states.Length, states.Select(s => s.DefaultStatusText).Distinct().Count());
    }

    [Fact]
    public void NegativeCountsAreClampedSafely()
    {
        var state = SuiteAppsStateModel.Evaluate(
            isDetecting: false,
            errorMessage: null,
            appCount: -3,
            installedCount: -1,
            hasDismissedSuggestions: false);

        Assert.Equal(SuiteAppsPageState.Empty, state.State);
        Assert.True(state.ShowEmptyState);
        Assert.False(state.ShowAppsList);
    }

    [Fact]
    public async Task ViewModelExposesReadyAndAllInstalledStatesFromService()
    {
        var catalog = AppDirectoryCatalog.LoadEmbedded();
        var visible = catalog.GetVisibleApps(AppDirectoryConstants.AiHostId, AppDirectoryConstants.AiHostStoreProductId);
        var platform = new FakeSuiteAppPlatform();
        var dismissals = new MemoryAppSuggestionDismissalStore();
        var service = new SuiteAppService(catalog, platform, dismissals);

        using var vm = new SuiteAppsViewModel(service, new InlineDispatcher(), new KeyStrings());
        await vm.LoadAsync();

        Assert.Equal(SuiteAppsPageState.Ready, vm.PageState.State);
        Assert.True(vm.CanRefresh);
        Assert.True(vm.ShowAppsList);
        Assert.False(vm.ShowEmptyState);
        Assert.False(vm.ShowResetDismissals);

        service.DismissSuggestion(visible[0].Id);
        Assert.True(vm.ShowResetDismissals);

        vm.ResetDismissalsCommand.Execute(null);
        Assert.False(vm.ShowResetDismissals);
    }
}
