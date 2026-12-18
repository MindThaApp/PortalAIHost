using PortalAIHost.App.Services;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class HomeLabStateModelTests
{
    private static HomeLabViewModel Make(Rig rig, int seed = 0) =>
        new(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, newId: () => "id" + seed++);

    private static HomeLabServiceInfo Info(string id, string name) =>
        new() { Id = id, Name = name, Group = "media", Probe = "http", Address = "http://media.example.test:8096" };

    [Fact]
    public void HostUnavailable_hides_add_and_check_and_offers_retry()
    {
        var s = HomeLabStateModel.Evaluate(hostUnavailable: true, fileRejected: true, loadFailed: true, hasServices: true, isChecking: true);
        Assert.Equal(HomeLabPageState.HostUnavailable, s.State);
        Assert.Equal(HomeLabPrimaryAction.Retry, s.PrimaryAction);
        Assert.Equal("Vm_NoHostTitle", s.StatusKey);
        Assert.False(s.CanAdd);
        Assert.False(s.CanCheckNow);
        Assert.False(s.ShowCheckNow);
        Assert.True(s.ShowRetry);
        Assert.False(s.ShowEmpty);
        Assert.False(s.ShowGroups);
    }

    [Fact]
    public void FileRejected_beats_loadFailed_and_offers_retry()
    {
        var s = HomeLabStateModel.Evaluate(hostUnavailable: false, fileRejected: true, loadFailed: true, hasServices: false, isChecking: false);
        Assert.Equal(HomeLabPageState.FileRejected, s.State);
        Assert.Equal(HomeLabPrimaryAction.Retry, s.PrimaryAction);
        Assert.Equal("Vm_HomeLabFileRejected", s.StatusKey);
        Assert.False(s.CanAdd);
        Assert.False(s.CanCheckNow);
        Assert.True(s.ShowRetry);
        Assert.False(s.ShowEmpty);
        Assert.False(s.ShowGroups);
    }

    [Fact]
    public void LoadFailed_disables_controls_and_offers_retry()
    {
        var s = HomeLabStateModel.Evaluate(hostUnavailable: false, fileRejected: false, loadFailed: true, hasServices: true, isChecking: false);
        Assert.Equal(HomeLabPageState.LoadFailed, s.State);
        Assert.Equal(HomeLabPrimaryAction.Retry, s.PrimaryAction);
        Assert.Equal("Vm_HomeLabLoadFailed", s.StatusKey);
        Assert.False(s.CanAdd);
        Assert.False(s.CanCheckNow);
        Assert.False(s.ShowCheckNow);
        Assert.True(s.ShowRetry);
        Assert.False(s.ShowGroups);
    }

    [Fact]
    public void Checking_disables_check_now_while_keeping_groups_visible()
    {
        var s = HomeLabStateModel.Evaluate(hostUnavailable: false, fileRejected: false, loadFailed: false, hasServices: true, isChecking: true);
        Assert.Equal(HomeLabPageState.Checking, s.State);
        Assert.Equal(HomeLabPrimaryAction.AddService, s.PrimaryAction);
        Assert.Equal("Vm_HomeLabSummaryChecking", s.StatusKey);
        Assert.True(s.CanAdd);
        Assert.False(s.CanCheckNow);
        Assert.True(s.ShowCheckNow);
        Assert.False(s.ShowRetry);
        Assert.True(s.ShowGroups);
    }

    [Fact]
    public void Empty_shows_empty_state_and_add_without_check_now()
    {
        var s = HomeLabStateModel.Evaluate(hostUnavailable: false, fileRejected: false, loadFailed: false, hasServices: false, isChecking: false);
        Assert.Equal(HomeLabPageState.Empty, s.State);
        Assert.Equal(HomeLabPrimaryAction.AddService, s.PrimaryAction);
        Assert.Equal("", s.StatusKey);
        Assert.True(s.CanAdd);
        Assert.False(s.CanCheckNow);
        Assert.False(s.ShowCheckNow);
        Assert.False(s.ShowRetry);
        Assert.True(s.ShowEmpty);
        Assert.False(s.ShowGroups);
    }

    [Fact]
    public void Ready_enables_add_and_check_now_and_shows_groups()
    {
        var s = HomeLabStateModel.Evaluate(hostUnavailable: false, fileRejected: false, loadFailed: false, hasServices: true, isChecking: false);
        Assert.Equal(HomeLabPageState.Ready, s.State);
        Assert.Equal(HomeLabPrimaryAction.AddService, s.PrimaryAction);
        Assert.Equal("", s.StatusKey);
        Assert.True(s.CanAdd);
        Assert.True(s.CanCheckNow);
        Assert.True(s.ShowCheckNow);
        Assert.False(s.ShowRetry);
        Assert.False(s.ShowEmpty);
        Assert.True(s.ShowGroups);
    }

    [Fact]
    public void Every_error_state_has_a_distinct_status_key()
    {
        var keys = new[]
        {
            HomeLabStateModel.Evaluate(true, false, false, false, false).StatusKey,
            HomeLabStateModel.Evaluate(false, true, false, false, false).StatusKey,
            HomeLabStateModel.Evaluate(false, false, true, false, false).StatusKey,
        };
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys, k => Assert.False(string.IsNullOrWhiteSpace(k)));
    }

    [Fact]
    public async Task ViewModel_transitions_through_empty_ready_and_file_rejected()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig);
        await vm.LoadAsync();
        Assert.Equal(HomeLabPageState.Empty, vm.PageState);
        Assert.True(vm.CanAdd);
        Assert.False(vm.ShowRetry);
        Assert.False(vm.ShowCheckNow);

        vm.Show(new HomeLabListing
        {
            Services = [new() { Service = Info("a", "Media"), State = "up" }],
        });
        Assert.Equal(HomeLabPageState.Ready, vm.PageState);
        Assert.True(vm.CanAdd);
        Assert.True(vm.CanCheckNow);
        Assert.True(vm.ShowGroups);

        vm.Show(new HomeLabListing { LoadError = "invalid_json" });
        Assert.Equal(HomeLabPageState.FileRejected, vm.PageState);
        Assert.False(vm.CanAdd);
        Assert.True(vm.ShowRetry);
        Assert.Equal("Vm_HomeLabFileRejected", vm.ErrorLine);
    }
}
