using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class RelayKeyMessageTests
{
    private static async Task<(Rig Rig, SettingsViewModel Vm)> StartAsync()
    {
        var rig = new Rig(FakeScenario.Loaded);
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        await vm.LoadAsync();
        return (rig, vm);
    }

    [Fact]
    public async Task Confirming_a_new_key_says_it_worked_in_the_remote_card()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        rig.Dialogs.Answer = true;
        await vm.RotateRelayKeyCommand.ExecuteAsync(null);
        Assert.Equal(1, rig.Host.RelayKeyRotations);
        Assert.Equal("Vm_RotateKeyDone", vm.Message);
        Assert.Equal(SettingsViewModel.MessageSuccess, vm.MessageKind);
        Assert.True(vm.HasRemoteMessage);
        Assert.False(vm.HasPageMessage);
    }

    [Fact]
    public async Task Cancelling_changes_nothing_and_says_nothing()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        rig.Dialogs.Answer = false;
        await vm.RotateRelayKeyCommand.ExecuteAsync(null);
        Assert.Equal(0, rig.Host.RelayKeyRotations);
        Assert.Equal("", vm.Message);
        Assert.False(vm.HasMessage);
    }

    [Fact]
    public async Task A_refused_new_key_shows_the_error()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        rig.Dialogs.Answer = true;
        rig.Host.RefuseRotate = "Not now.";
        await vm.RotateRelayKeyCommand.ExecuteAsync(null);
        Assert.Equal("Not now.", vm.Message);
        Assert.Equal(SettingsViewModel.MessageError, vm.MessageKind);
        Assert.True(vm.HasRemoteMessage);
    }
}
