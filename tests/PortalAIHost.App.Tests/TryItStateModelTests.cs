using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class TryItStateModelTests
{
    private static HostSnapshot ConnectedWithState(string state) =>
        new(Connected: true, Status: new HostStatus { State = state }, SafeMode: false);

    [Fact]
    public void AllSevenStates_HaveDistinctStatusLinesAndHonestControlEnablement()
    {
        var sOffline = TryItStateModel.Evaluate(HostSnapshot.NoHost, isBusy: false, prompt: "hello");
        var sNoModel = TryItStateModel.Evaluate(ConnectedWithState(HostStates.NoModel), isBusy: false, prompt: "hello");
        var sDownloading = TryItStateModel.Evaluate(ConnectedWithState(HostStates.Downloading), isBusy: false, prompt: "hello");
        var sError = TryItStateModel.Evaluate(ConnectedWithState(HostStates.Error), isBusy: false, prompt: "hello");
        var sBusy = TryItStateModel.Evaluate(ConnectedWithState(HostStates.Ready), isBusy: true, prompt: "hello");
        var sReadyEmpty = TryItStateModel.Evaluate(ConnectedWithState(HostStates.Ready), isBusy: false, prompt: "   ");
        var sReady = TryItStateModel.Evaluate(ConnectedWithState(HostStates.Ready), isBusy: false, prompt: "hello");

        Assert.Equal(TryItReadinessState.HostOffline, sOffline.State);
        Assert.True(sOffline.ShowPrerequisiteBanner);
        Assert.Equal(TryItPrimaryAction.StartHost, sOffline.PrimaryAction);
        Assert.False(sOffline.CanInteractWithPrompt);
        Assert.False(sOffline.SendEnabled);
        Assert.False(sOffline.StopVisible);

        Assert.Equal(TryItReadinessState.NoModel, sNoModel.State);
        Assert.True(sNoModel.ShowPrerequisiteBanner);
        Assert.Equal(TryItPrimaryAction.OpenModels, sNoModel.PrimaryAction);
        Assert.False(sNoModel.CanInteractWithPrompt);
        Assert.False(sNoModel.SendEnabled);

        Assert.Equal(TryItReadinessState.Downloading, sDownloading.State);
        Assert.True(sDownloading.ShowPrerequisiteBanner);
        Assert.Equal(TryItPrimaryAction.OpenModels, sDownloading.PrimaryAction);
        Assert.False(sDownloading.CanInteractWithPrompt);
        Assert.False(sDownloading.SendEnabled);

        Assert.Equal(TryItReadinessState.HostError, sError.State);
        Assert.True(sError.ShowPrerequisiteBanner);
        Assert.Equal(TryItPrimaryAction.OpenHome, sError.PrimaryAction);
        Assert.False(sError.CanInteractWithPrompt);
        Assert.False(sError.SendEnabled);

        Assert.Equal(TryItReadinessState.Busy, sBusy.State);
        Assert.False(sBusy.ShowPrerequisiteBanner);
        Assert.Equal(TryItPrimaryAction.None, sBusy.PrimaryAction);
        Assert.False(sBusy.CanInteractWithPrompt);
        Assert.False(sBusy.SendEnabled);
        Assert.True(sBusy.StopVisible);

        Assert.Equal(TryItReadinessState.ReadyEmptyPrompt, sReadyEmpty.State);
        Assert.False(sReadyEmpty.ShowPrerequisiteBanner);
        Assert.True(sReadyEmpty.CanInteractWithPrompt);
        Assert.False(sReadyEmpty.SendEnabled);
        Assert.False(sReadyEmpty.StopVisible);

        Assert.Equal(TryItReadinessState.ReadyToSend, sReady.State);
        Assert.False(sReady.ShowPrerequisiteBanner);
        Assert.True(sReady.CanInteractWithPrompt);
        Assert.True(sReady.SendEnabled);
        Assert.False(sReady.StopVisible);

        var all = new[] { sOffline, sNoModel, sDownloading, sError, sBusy, sReadyEmpty, sReady };
        Assert.Equal(7, all.Select(x => x.StatusKey).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(7, all.Select(x => x.DefaultStatusText).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(7, all.Select(x => x.SendTooltipKey).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(7, all.Select(x => x.DefaultSendTooltip).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task ViewModel_OfflineState_BlocksPromptAndPrimaryActionStartsHost()
    {
        using var rig = new Rig(FakeScenario.NoHost, launcherSucceeds: true);
        using var vm = new TryItViewModel(rig.Shell, rig.Ui, rig.Strings);

        Assert.Equal(TryItReadinessState.HostOffline, vm.ReadinessState);
        Assert.True(vm.ShowPrerequisiteBanner);
        Assert.Equal("Vm_TryStateOffline", vm.PrerequisiteMessage);
        Assert.Equal(TryItPrimaryAction.StartHost, vm.PrimaryAction);
        Assert.Equal("Vm_TryActionStartHost", vm.PrimaryActionLabel);
        Assert.False(vm.CanInteractWithPrompt);
        Assert.False(vm.ShowSuggestions);
        Assert.False(vm.SendCommand.CanExecute(null));
        Assert.Equal("Vm_TrySendTipOffline", vm.SendTooltip);

        vm.Prompt = "hello";
        Assert.False(vm.SendCommand.CanExecute(null));

        Assert.True(vm.PrimaryActionCommand.CanExecute(null));
        await vm.PrimaryActionCommand.ExecuteAsync(null);
        Assert.True(rig.Shell.Connected);
    }

    [Fact]
    public async Task ViewModel_NoModelState_PrimaryActionNavigatesToModels()
    {
        using var rig = new Rig(FakeScenario.Fresh);
        await rig.Shell.RefreshAsync();
        string? navigatedTo = null;
        using var vm = new TryItViewModel(rig.Shell, rig.Ui, rig.Strings, navigate: target => navigatedTo = target);

        Assert.Equal(TryItReadinessState.NoModel, vm.ReadinessState);
        Assert.True(vm.ShowPrerequisiteBanner);
        Assert.Equal("Vm_TryStateNoModel", vm.PrerequisiteMessage);
        Assert.Equal("Vm_TryActionOpenModels", vm.PrimaryActionLabel);
        Assert.False(vm.CanInteractWithPrompt);
        Assert.False(vm.ShowSuggestions);
        Assert.False(vm.SendCommand.CanExecute(null));

        await vm.PrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal("models", navigatedTo);
    }

    [Fact]
    public async Task ViewModel_ReadyState_EnablesPromptAndUpdatesTooltips()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.RefreshAsync();
        using var vm = new TryItViewModel(rig.Shell, rig.Ui, rig.Strings);

        Assert.Equal(TryItReadinessState.ReadyEmptyPrompt, vm.ReadinessState);
        Assert.False(vm.ShowPrerequisiteBanner);
        Assert.True(vm.CanInteractWithPrompt);
        Assert.True(vm.ShowSuggestions);
        Assert.False(vm.SendCommand.CanExecute(null));
        Assert.Equal("Vm_TrySendTipEmpty", vm.SendTooltip);
        Assert.Equal("Vm_TryClearTipEmpty", vm.ClearTooltip);

        vm.Prompt = "hello";
        Assert.Equal(TryItReadinessState.ReadyToSend, vm.ReadinessState);
        Assert.True(vm.SendCommand.CanExecute(null));
        Assert.Equal("Vm_TrySendTipReady", vm.SendTooltip);
    }
}
