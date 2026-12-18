using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class HealthStateModelTests
{
    [Fact]
    public void Checking_state_disables_controls_and_hides_primary_action()
    {
        var view = HealthStateModel.Evaluate(
            isBusy: true,
            hostUnavailable: true,
            hasReport: true,
            errorMessage: "ignored while busy",
            failCount: 2,
            warnCount: 1,
            fixableCount: 1);

        Assert.Equal(HealthPanelState.Checking, view.State);
        Assert.Equal("HealthState_Checking", view.StatusKey);
        Assert.Equal(HealthPrimaryAction.None, view.PrimaryAction);
        Assert.False(view.HasPrimaryAction);
        Assert.False(view.CanCheck);
        Assert.False(view.CanRunFix);
        Assert.True(view.ShowCard);
        Assert.True(view.ShowRows);
        Assert.False(view.ShowErrorBar);
    }

    [Fact]
    public void HostUnavailable_state_shows_error_bar_and_offers_check_again()
    {
        var view = HealthStateModel.Evaluate(
            isBusy: false,
            hostUnavailable: true,
            hasReport: false,
            errorMessage: null,
            failCount: 0,
            warnCount: 0,
            fixableCount: 0);

        Assert.Equal(HealthPanelState.HostUnavailable, view.State);
        Assert.Equal("HealthState_HostUnavailable", view.StatusKey);
        Assert.Equal(HealthPrimaryAction.CheckAgain, view.PrimaryAction);
        Assert.True(view.HasPrimaryAction);
        Assert.True(view.ShowErrorBar);
        Assert.True(view.IsStatusError);
        Assert.False(view.ShowCard);
        Assert.False(view.ShowRows);
        Assert.True(view.CanCheck);
        Assert.False(view.CanRunFix);
    }

    [Fact]
    public void FixError_state_preserves_trimmed_error_message_and_existing_card()
    {
        var view = HealthStateModel.Evaluate(
            isBusy: false,
            hostUnavailable: false,
            hasReport: true,
            errorMessage: "  Fix failed: disk full  ",
            failCount: 1,
            warnCount: 0,
            fixableCount: 1);

        Assert.Equal(HealthPanelState.FixError, view.State);
        Assert.Equal("HealthState_FixError", view.StatusKey);
        Assert.Equal("Fix failed: disk full", view.DefaultStatusText);
        Assert.Equal(HealthPrimaryAction.CheckAgain, view.PrimaryAction);
        Assert.True(view.ShowErrorBar);
        Assert.True(view.IsStatusError);
        Assert.True(view.ShowCard);
        Assert.True(view.ShowRows);
        Assert.True(view.CanCheck);
        Assert.True(view.CanRunFix);
    }

    [Fact]
    public void NotChecked_state_hides_card_and_offers_check_now()
    {
        var view = HealthStateModel.Evaluate(
            isBusy: false,
            hostUnavailable: false,
            hasReport: false,
            errorMessage: "   ",
            failCount: 0,
            warnCount: 0,
            fixableCount: 0);

        Assert.Equal(HealthPanelState.NotChecked, view.State);
        Assert.Equal("HealthState_NotChecked", view.StatusKey);
        Assert.Equal(HealthPrimaryAction.CheckAgain, view.PrimaryAction);
        Assert.Equal("HealthState_CheckNow", view.PrimaryActionKey);
        Assert.False(view.ShowCard);
        Assert.False(view.ShowRows);
        Assert.False(view.ShowErrorBar);
        Assert.True(view.CanCheck);
        Assert.False(view.CanRunFix);
    }

    [Fact]
    public void Failing_state_offers_run_fix_when_fixable_and_check_again_otherwise()
    {
        var fixable = HealthStateModel.Evaluate(
            isBusy: false,
            hostUnavailable: false,
            hasReport: true,
            errorMessage: null,
            failCount: 1,
            warnCount: 2,
            fixableCount: 1);

        Assert.Equal(HealthPanelState.Failing, fixable.State);
        Assert.Equal(HealthPrimaryAction.RunFix, fixable.PrimaryAction);
        Assert.True(fixable.CanRunFix);
        Assert.True(fixable.IsStatusError);
        Assert.True(fixable.ShowCard);
        Assert.True(fixable.ShowRows);

        var manual = HealthStateModel.Evaluate(
            isBusy: false,
            hostUnavailable: false,
            hasReport: true,
            errorMessage: null,
            failCount: 1,
            warnCount: 0,
            fixableCount: 0);

        Assert.Equal(HealthPanelState.Failing, manual.State);
        Assert.Equal(HealthPrimaryAction.CheckAgain, manual.PrimaryAction);
        Assert.False(manual.CanRunFix);
    }

    [Fact]
    public void Warning_state_offers_run_fix_when_fixable_and_is_not_error()
    {
        var view = HealthStateModel.Evaluate(
            isBusy: false,
            hostUnavailable: false,
            hasReport: true,
            errorMessage: null,
            failCount: 0,
            warnCount: 2,
            fixableCount: 1);

        Assert.Equal(HealthPanelState.Warning, view.State);
        Assert.Equal("HealthState_Warning", view.StatusKey);
        Assert.Equal(HealthPrimaryAction.RunFix, view.PrimaryAction);
        Assert.True(view.CanRunFix);
        Assert.False(view.IsStatusError);
        Assert.True(view.ShowCard);
        Assert.True(view.ShowRows);
    }

    [Fact]
    public void AllGood_state_clamps_negative_counts_and_disables_fix()
    {
        var view = HealthStateModel.Evaluate(
            isBusy: false,
            hostUnavailable: false,
            hasReport: true,
            errorMessage: null,
            failCount: -3,
            warnCount: -1,
            fixableCount: -2);

        Assert.Equal(HealthPanelState.AllGood, view.State);
        Assert.Equal("HealthState_AllGood", view.StatusKey);
        Assert.Equal(HealthPrimaryAction.CheckAgain, view.PrimaryAction);
        Assert.True(view.ShowCard);
        Assert.True(view.ShowRows);
        Assert.False(view.IsStatusError);
        Assert.True(view.CanCheck);
        Assert.False(view.CanRunFix);
    }

    [Fact]
    public void Every_state_has_a_distinct_status_key_and_non_empty_default_text()
    {
        var states = new[]
        {
            HealthStateModel.Evaluate(true, false, false, null, 0, 0, 0),
            HealthStateModel.Evaluate(false, true, false, null, 0, 0, 0),
            HealthStateModel.Evaluate(false, false, true, "Failure", 0, 0, 0),
            HealthStateModel.Evaluate(false, false, false, null, 0, 0, 0),
            HealthStateModel.Evaluate(false, false, true, null, 1, 0, 0),
            HealthStateModel.Evaluate(false, false, true, null, 0, 1, 0),
            HealthStateModel.Evaluate(false, false, true, null, 0, 0, 0),
        };

        Assert.Equal(Enum.GetValues<HealthPanelState>().Length, states.Select(s => s.State).Distinct().Count());
        Assert.Equal(states.Length, states.Select(s => s.StatusKey).Distinct().Count());
        Assert.All(states, s => Assert.False(string.IsNullOrWhiteSpace(s.DefaultStatusText)));
    }

    [Fact]
    public async Task ViewModel_updates_state_view_across_lifecycle()
    {
        var host = new FakeHostControl(FakeScenario.Loaded, autoTick: false);
        var vm = new HealthViewModel(host, new InlineDispatcher(), new KeyStrings());

        Assert.Equal(HealthPanelState.NotChecked, vm.StateView.State);

        host.HealthOverride = new HealthReport
        {
            Status = HealthStatuses.Ok,
            NeedsAttention = 0,
            Checks = [new HealthCheck { Id = "c1", Status = HealthStatuses.Ok, Title = "OK", Detail = "Good" }],
        };
        await vm.RefreshAsync(force: true);
        Assert.Equal(HealthPanelState.AllGood, vm.StateView.State);

        host.HealthOverride = new HealthReport
        {
            Status = HealthStatuses.Fail,
            NeedsAttention = 1,
            Checks = [new HealthCheck { Id = "c2", Status = HealthStatuses.Fail, Title = "Fail", Detail = "Bad", FixAction = HealthFixes.LoadModel }],
        };
        await vm.RefreshAsync(force: true);
        Assert.Equal(HealthPanelState.Failing, vm.StateView.State);
        Assert.True(vm.StateView.CanRunFix);

        var offlineHost = new FakeHostControl(FakeScenario.NoHost, autoTick: false);
        var offlineVm = new HealthViewModel(offlineHost, new InlineDispatcher(), new KeyStrings());
        await offlineVm.RefreshAsync(force: true);
        Assert.Equal(HealthPanelState.HostUnavailable, offlineVm.StateView.State);
    }
}
