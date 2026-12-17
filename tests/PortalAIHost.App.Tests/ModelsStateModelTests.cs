using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public class ModelsStateModelTests
{
    [Fact]
    public void Loading_hides_non_working_controls_and_has_no_primary_action()
    {
        var state = ModelsStateModel.Evaluate(
            isLoading: true,
            hostUnavailable: false,
            errorMessage: null,
            catalogueUnavailable: false,
            installedCount: 0,
            catalogueCount: 0,
            hasProfiles: false);

        Assert.Equal(ModelsPageState.Loading, state.State);
        Assert.Equal("ModelsState_Loading", state.StatusKey);
        Assert.Equal(ModelsPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.CanRetry);
        Assert.True(state.ShowStatusBar);
        Assert.False(state.IsStatusError);
        Assert.False(state.ShowStorageCard);
        Assert.False(state.ShowProfilesExpander);
        Assert.False(state.ShowBrowseControls);
        Assert.False(state.ShowMoreHeader);
    }

    [Fact]
    public void HostUnavailable_hides_controls_and_offers_retry()
    {
        var state = ModelsStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: true,
            errorMessage: "AI Host is not running",
            catalogueUnavailable: false,
            installedCount: 0,
            catalogueCount: 0,
            hasProfiles: true);

        Assert.Equal(ModelsPageState.HostUnavailable, state.State);
        Assert.Equal("ModelsState_HostUnavailable", state.StatusKey);
        Assert.Equal(ModelsPrimaryAction.Retry, state.PrimaryAction);
        Assert.True(state.CanRetry);
        Assert.True(state.ShowStatusBar);
        Assert.True(state.IsStatusError);
        Assert.False(state.ShowStorageCard);
        Assert.False(state.ShowProfilesExpander);
        Assert.False(state.ShowBrowseControls);
        Assert.False(state.ShowMoreHeader);
    }

    [Fact]
    public void Error_surfaces_real_message_and_hides_empty_lists()
    {
        var state = ModelsStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: false,
            errorMessage: "  Storage folder could not be read.  ",
            catalogueUnavailable: false,
            installedCount: 0,
            catalogueCount: 0,
            hasProfiles: false);

        Assert.Equal(ModelsPageState.Error, state.State);
        Assert.Equal("ModelsState_Error", state.StatusKey);
        Assert.Equal("Storage folder could not be read.", state.DefaultStatusText);
        Assert.Equal(ModelsPrimaryAction.Retry, state.PrimaryAction);
        Assert.True(state.CanRetry);
        Assert.True(state.ShowStatusBar);
        Assert.True(state.IsStatusError);
        Assert.False(state.ShowStorageCard);
        Assert.False(state.ShowBrowseControls);
    }

    [Fact]
    public void CatalogueUnavailable_with_no_installed_models_keeps_storage_card_and_hides_browse()
    {
        var state = ModelsStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: false,
            errorMessage: null,
            catalogueUnavailable: true,
            installedCount: 0,
            catalogueCount: 0,
            hasProfiles: false);

        Assert.Equal(ModelsPageState.CatalogueUnavailableEmpty, state.State);
        Assert.Equal("ModelsState_CatalogueUnavailableEmpty", state.StatusKey);
        Assert.Equal(ModelsPrimaryAction.Retry, state.PrimaryAction);
        Assert.True(state.CanRetry);
        Assert.True(state.ShowStatusBar);
        Assert.True(state.IsStatusError);
        Assert.True(state.ShowStorageCard);
        Assert.False(state.ShowProfilesExpander);
        Assert.False(state.ShowBrowseControls);
        Assert.False(state.ShowMoreHeader);
    }

    [Fact]
    public void CatalogueUnavailable_with_installed_models_shows_installed_and_hides_more_header()
    {
        var state = ModelsStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: false,
            errorMessage: null,
            catalogueUnavailable: true,
            installedCount: 2,
            catalogueCount: 0,
            hasProfiles: true);

        Assert.Equal(ModelsPageState.CatalogueUnavailableWithInstalled, state.State);
        Assert.Equal("ModelsState_CatalogueUnavailableWithInstalled", state.StatusKey);
        Assert.Equal(ModelsPrimaryAction.Retry, state.PrimaryAction);
        Assert.True(state.CanRetry);
        Assert.True(state.ShowStatusBar);
        Assert.False(state.IsStatusError);
        Assert.True(state.ShowStorageCard);
        Assert.True(state.ShowProfilesExpander);
        Assert.True(state.ShowBrowseControls);
        Assert.False(state.ShowMoreHeader);
    }

    [Fact]
    public void Empty_catalogue_keeps_storage_card_and_offers_retry()
    {
        var state = ModelsStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: false,
            errorMessage: null,
            catalogueUnavailable: false,
            installedCount: 0,
            catalogueCount: 0,
            hasProfiles: false);

        Assert.Equal(ModelsPageState.Empty, state.State);
        Assert.Equal("ModelsState_Empty", state.StatusKey);
        Assert.Equal(ModelsPrimaryAction.Retry, state.PrimaryAction);
        Assert.True(state.CanRetry);
        Assert.True(state.ShowStatusBar);
        Assert.False(state.IsStatusError);
        Assert.True(state.ShowStorageCard);
        Assert.False(state.ShowProfilesExpander);
        Assert.False(state.ShowBrowseControls);
        Assert.False(state.ShowMoreHeader);
    }

    [Fact]
    public void Ready_hides_status_bar_and_shows_working_controls()
    {
        var state = ModelsStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: false,
            errorMessage: null,
            catalogueUnavailable: false,
            installedCount: 1,
            catalogueCount: 3,
            hasProfiles: true);

        Assert.Equal(ModelsPageState.Ready, state.State);
        Assert.Equal("ModelsState_Ready", state.StatusKey);
        Assert.Equal(ModelsPrimaryAction.None, state.PrimaryAction);
        Assert.False(state.CanRetry);
        Assert.False(state.ShowStatusBar);
        Assert.False(state.IsStatusError);
        Assert.True(state.ShowStorageCard);
        Assert.True(state.ShowProfilesExpander);
        Assert.True(state.ShowBrowseControls);
        Assert.True(state.ShowMoreHeader);
    }

    [Fact]
    public void Every_state_has_distinct_status_text_and_key()
    {
        var states = new[]
        {
            ModelsStateModel.Evaluate(true, false, null, false, 0, 0, false),
            ModelsStateModel.Evaluate(false, true, null, false, 0, 0, false),
            ModelsStateModel.Evaluate(false, false, "Disk read failed", false, 0, 0, false),
            ModelsStateModel.Evaluate(false, false, null, true, 0, 0, false),
            ModelsStateModel.Evaluate(false, false, null, true, 1, 0, false),
            ModelsStateModel.Evaluate(false, false, null, false, 0, 0, false),
            ModelsStateModel.Evaluate(false, false, null, false, 1, 2, true),
        };

        Assert.Equal(states.Length, states.Select(s => s.State).Distinct().Count());
        Assert.Equal(states.Length, states.Select(s => s.StatusKey).Distinct().Count());
        Assert.Equal(states.Length, states.Select(s => s.DefaultStatusText).Distinct().Count());
    }

    [Fact]
    public async Task ViewModel_reports_host_unavailable_and_ready_states()
    {
        using var downRig = new Rig(FakeScenario.NoHost);
        var downVm = new ModelsViewModel(downRig.Shell, downRig.Ui, downRig.Strings, downRig.Dialogs);

        await downVm.LoadAsync();
        Assert.Equal(ModelsPageState.HostUnavailable, downVm.PageState.State);
        Assert.True(downVm.ShowStateStatusBar);
        Assert.True(downVm.CanRetry);
        Assert.False(downVm.ShowStorageCard);
        Assert.False(downVm.ShowBrowseControls);

        using var loadedRig = new Rig(FakeScenario.Loaded);
        var loadedVm = new ModelsViewModel(loadedRig.Shell, loadedRig.Ui, loadedRig.Strings, loadedRig.Dialogs);

        await loadedVm.LoadAsync();
        Assert.Equal(ModelsPageState.Ready, loadedVm.PageState.State);
        Assert.False(loadedVm.ShowStateStatusBar);
        Assert.False(loadedVm.CanRetry);
        Assert.True(loadedVm.ShowStorageCard);
        Assert.True(loadedVm.ShowBrowseControls);
    }
}
