using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class ToolAccessStateModelTests
{
    [Fact]
    public void Loading_state_disables_controls_with_reason_tooltips_and_no_primary_action()
    {
        var view = ToolAccessStateModel.Evaluate(isLoading: true, available: true, enabled: true, tokenCount: 0);

        Assert.Equal(ToolAccessPageState.Loading, view.State);
        Assert.Equal("ToolsState_Loading", view.StatusKey);
        Assert.True(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.Equal(ToolAccessPrimaryAction.None, view.PrimaryAction);
        Assert.False(view.HasPrimaryAction);
        Assert.False(view.CanToggle);
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultToggleTooltip));
        Assert.False(view.CanCreate);
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultCreateTooltip));
        Assert.False(view.ShowOffNote);
        Assert.False(view.ShowEmptyState);
        Assert.False(view.ShowTokenList);
    }

    [Fact]
    public void Loading_state_keeps_existing_tokens_visible()
    {
        var view = ToolAccessStateModel.Evaluate(isLoading: true, available: true, enabled: true, tokenCount: 2);

        Assert.Equal(ToolAccessPageState.Loading, view.State);
        Assert.True(view.ShowTokenList);
    }

    [Fact]
    public void HostUnavailable_state_reports_error_hides_off_note_and_offers_retry()
    {
        var view = ToolAccessStateModel.Evaluate(isLoading: false, available: false, enabled: false, tokenCount: 1);

        Assert.Equal(ToolAccessPageState.HostUnavailable, view.State);
        Assert.Equal("ToolsState_HostUnavailable", view.StatusKey);
        Assert.True(view.ShowStatusBar);
        Assert.True(view.IsStatusError);
        Assert.Equal(ToolAccessPrimaryAction.Retry, view.PrimaryAction);
        Assert.True(view.HasPrimaryAction);
        Assert.Equal("ToolsState_Retry", view.PrimaryActionKey);
        Assert.False(view.CanToggle);
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultToggleTooltip));
        Assert.False(view.CanCreate);
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultCreateTooltip));
        Assert.False(view.ShowOffNote);
        Assert.False(view.ShowEmptyState);
        Assert.False(view.ShowTokenList);
    }

    [Fact]
    public void Disabled_state_allows_toggle_disables_create_with_reason_and_offers_enable()
    {
        var emptyView = ToolAccessStateModel.Evaluate(isLoading: false, available: true, enabled: false, tokenCount: 0);
        var withTokens = ToolAccessStateModel.Evaluate(isLoading: false, available: true, enabled: false, tokenCount: 2);

        Assert.Equal(ToolAccessPageState.Disabled, emptyView.State);
        Assert.Equal("ToolsState_Disabled", emptyView.StatusKey);
        Assert.True(emptyView.ShowStatusBar);
        Assert.False(emptyView.IsStatusError);
        Assert.Equal(ToolAccessPrimaryAction.Enable, emptyView.PrimaryAction);
        Assert.True(emptyView.HasPrimaryAction);
        Assert.Equal("ToolsState_Enable", emptyView.PrimaryActionKey);
        Assert.True(emptyView.CanToggle);
        Assert.False(emptyView.CanCreate);
        Assert.False(string.IsNullOrWhiteSpace(emptyView.DefaultCreateTooltip));
        Assert.True(emptyView.ShowOffNote);
        Assert.False(emptyView.ShowEmptyState);
        Assert.False(emptyView.ShowTokenList);
        Assert.True(withTokens.ShowTokenList);
    }

    [Fact]
    public void Empty_state_shows_empty_card_and_offers_create_token()
    {
        var view = ToolAccessStateModel.Evaluate(isLoading: false, available: true, enabled: true, tokenCount: 0);

        Assert.Equal(ToolAccessPageState.Empty, view.State);
        Assert.Equal("ToolsState_Empty", view.StatusKey);
        Assert.False(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.Equal(ToolAccessPrimaryAction.CreateToken, view.PrimaryAction);
        Assert.True(view.HasPrimaryAction);
        Assert.Equal("ToolsState_CreateToken", view.PrimaryActionKey);
        Assert.True(view.CanToggle);
        Assert.True(view.CanCreate);
        Assert.False(view.ShowOffNote);
        Assert.True(view.ShowEmptyState);
        Assert.False(view.ShowTokenList);
    }

    [Fact]
    public void Ready_state_shows_token_list_with_no_status_bar()
    {
        var view = ToolAccessStateModel.Evaluate(isLoading: false, available: true, enabled: true, tokenCount: 3);

        Assert.Equal(ToolAccessPageState.Ready, view.State);
        Assert.Equal("ToolsState_Ready", view.StatusKey);
        Assert.False(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.Equal(ToolAccessPrimaryAction.None, view.PrimaryAction);
        Assert.False(view.HasPrimaryAction);
        Assert.True(view.CanToggle);
        Assert.True(view.CanCreate);
        Assert.False(view.ShowOffNote);
        Assert.False(view.ShowEmptyState);
        Assert.True(view.ShowTokenList);
    }

    [Fact]
    public void Negative_token_count_is_clamped_to_empty()
    {
        var view = ToolAccessStateModel.Evaluate(isLoading: false, available: true, enabled: true, tokenCount: -5);

        Assert.Equal(ToolAccessPageState.Empty, view.State);
        Assert.True(view.ShowEmptyState);
        Assert.False(view.ShowTokenList);
    }

    [Fact]
    public void Every_state_has_a_distinct_status_key_and_text()
    {
        var views = new[]
        {
            ToolAccessStateModel.Evaluate(true, true, false, 0),
            ToolAccessStateModel.Evaluate(false, false, false, 0),
            ToolAccessStateModel.Evaluate(false, true, false, 0),
            ToolAccessStateModel.Evaluate(false, true, true, 0),
            ToolAccessStateModel.Evaluate(false, true, true, 1),
        };

        Assert.Equal(views.Length, views.Select(v => v.State).Distinct().Count());
        Assert.Equal(views.Length, views.Select(v => v.StatusKey).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(views.Length, views.Select(v => v.DefaultStatusText).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task ViewModel_transitions_through_disabled_empty_and_ready_via_primary_action()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var dialogs = new ScriptedToolDialogs { Fill = d => d.Name = "CLI tool" };
        var vm = new ToolAccessViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, dialogs, () => new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

        await vm.LoadAsync();
        Assert.Equal(ToolAccessPageState.Disabled, vm.PageState);
        Assert.True(vm.ShowStateStatusBar);
        Assert.False(vm.IsStateStatusError);
        Assert.True(vm.CanToggle);
        Assert.False(vm.CanCreate);
        Assert.False(string.IsNullOrWhiteSpace(vm.CreateTooltip));

        await vm.RunPrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal(ToolAccessPageState.Empty, vm.PageState);
        Assert.True(vm.Enabled);
        Assert.True(vm.CanCreate);
        Assert.True(vm.ShowEmpty);
        Assert.False(vm.ShowTokenList);

        await vm.RunPrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal(ToolAccessPageState.Ready, vm.PageState);
        Assert.False(vm.ShowEmpty);
        Assert.True(vm.ShowTokenList);
        Assert.False(vm.HasPrimaryAction);
    }

    [Fact]
    public async Task ViewModel_in_no_host_scenario_is_host_unavailable_and_hides_off_note()
    {
        using var rig = new Rig(FakeScenario.NoHost);
        var dialogs = new ScriptedToolDialogs();
        var vm = new ToolAccessViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, dialogs);

        await vm.LoadAsync();
        Assert.Equal(ToolAccessPageState.HostUnavailable, vm.PageState);
        Assert.True(vm.ShowStateStatusBar);
        Assert.True(vm.IsStateStatusError);
        Assert.False(vm.IsOff);
        Assert.False(vm.CanToggle);
        Assert.False(vm.CanCreate);
        Assert.True(vm.HasPrimaryAction);
        Assert.False(string.IsNullOrWhiteSpace(vm.PrimaryActionLabel));
        Assert.False(string.IsNullOrWhiteSpace(vm.ToggleTooltip));
        Assert.False(string.IsNullOrWhiteSpace(vm.CreateTooltip));
    }
}
