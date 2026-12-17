using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class DevicesStateModelTests
{
    [Fact]
    public void LoadingHidesAllInteractiveControls()
    {
        var s = DevicesStateModel.Evaluate(
            isLoading: true,
            hostUnavailable: false,
            loadFailed: false,
            hasDevices: false);

        Assert.Equal(DevicesPageState.Loading, s.State);
        Assert.Equal(DevicesPrimaryAction.None, s.PrimaryAction);
        Assert.Equal("", s.StatusKey);
        Assert.False(s.ShowGamingCard);
        Assert.False(s.CanToggleGamingMode);
        Assert.False(s.ShowRetry);
        Assert.False(s.ShowEmpty);
        Assert.False(s.ShowCards);
    }

    [Fact]
    public void HostUnavailableShowsRetryAndHidesEmptyAndGamingCard()
    {
        var s = DevicesStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: true,
            loadFailed: false,
            hasDevices: false);

        Assert.Equal(DevicesPageState.HostUnavailable, s.State);
        Assert.Equal(DevicesPrimaryAction.Retry, s.PrimaryAction);
        Assert.Equal("Vm_NoHostTitle", s.StatusKey);
        Assert.False(s.ShowGamingCard);
        Assert.False(s.CanToggleGamingMode);
        Assert.True(s.ShowRetry);
        Assert.False(s.ShowEmpty);
        Assert.False(s.ShowCards);
    }

    [Fact]
    public void LoadFailedShowsRetryAndHidesEmptyAndGamingCard()
    {
        var s = DevicesStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: false,
            loadFailed: true,
            hasDevices: false);

        Assert.Equal(DevicesPageState.LoadFailed, s.State);
        Assert.Equal(DevicesPrimaryAction.Retry, s.PrimaryAction);
        Assert.False(s.ShowGamingCard);
        Assert.False(s.CanToggleGamingMode);
        Assert.True(s.ShowRetry);
        Assert.False(s.ShowEmpty);
        Assert.False(s.ShowCards);
    }

    [Fact]
    public void EmptyShowsPairActionAndGamingCard()
    {
        var s = DevicesStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: false,
            loadFailed: false,
            hasDevices: false);

        Assert.Equal(DevicesPageState.Empty, s.State);
        Assert.Equal(DevicesPrimaryAction.PairDevice, s.PrimaryAction);
        Assert.True(s.ShowGamingCard);
        Assert.True(s.CanToggleGamingMode);
        Assert.False(s.ShowRetry);
        Assert.True(s.ShowEmpty);
        Assert.False(s.ShowCards);
    }

    [Fact]
    public void ReadyShowsCardsAndGamingCard()
    {
        var s = DevicesStateModel.Evaluate(
            isLoading: false,
            hostUnavailable: false,
            loadFailed: false,
            hasDevices: true);

        Assert.Equal(DevicesPageState.Ready, s.State);
        Assert.Equal(DevicesPrimaryAction.PairDevice, s.PrimaryAction);
        Assert.True(s.ShowGamingCard);
        Assert.True(s.CanToggleGamingMode);
        Assert.False(s.ShowRetry);
        Assert.False(s.ShowEmpty);
        Assert.True(s.ShowCards);
    }

    [Fact]
    public async Task ViewModelEntersHostUnavailableAndRecoversOnRetry()
    {
        var rig = new Rig(FakeScenario.NoHost);
        using var _ = rig;
        var vm = new DevicesViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);

        Assert.Equal(DevicesPageState.Loading, vm.PageState);
        Assert.False(vm.ShowGamingCard);
        Assert.False(vm.ShowEmpty);

        await vm.LoadAsync();
        Assert.Equal(DevicesPageState.HostUnavailable, vm.PageState);
        Assert.Equal(DevicesPrimaryAction.Retry, vm.PrimaryAction);
        Assert.True(vm.HasMessage);
        Assert.Equal("Vm_NoHostTitle", vm.Message);
        Assert.True(vm.ShowRetry);
        Assert.False(vm.ShowEmpty);
        Assert.False(vm.ShowGamingCard);
        Assert.False(vm.ShowCards);

        rig.Host.Reachable = true;
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.Equal(DevicesPageState.Empty, vm.PageState);
        Assert.Equal(DevicesPrimaryAction.PairDevice, vm.PrimaryAction);
        Assert.False(vm.HasMessage);
        Assert.False(vm.ShowRetry);
        Assert.True(vm.ShowEmpty);
        Assert.True(vm.ShowGamingCard);
        Assert.True(vm.CanToggleGamingMode);

        rig.Host.CompletePairing("Studio laptop");
        await vm.RefreshAsync(default);
        Assert.Equal(DevicesPageState.Ready, vm.PageState);
        Assert.False(vm.ShowEmpty);
        Assert.True(vm.ShowCards);
        vm.Dispose();
    }
}
