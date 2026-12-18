using Portal.AiHost.Contracts;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class TrayPopupStateModelTests
{
    [Fact]
    public void HostOff_OffersOpenAppAndDisablesModelControls()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: false,
            hostState: HostStates.Ready,
            chatModelFailed: false,
            isLoadingModel: true,
            hasActiveJob: true,
            canLoad: true,
            canUnload: true,
            canCancelLoad: true,
            canPauseActiveApp: true,
            canCancelActiveJob: true,
            isClientMode: false);

        Assert.Equal(TrayPopupState.HostOff, s.State);
        Assert.Equal(TrayPopupPrimaryAction.OpenApp, s.PrimaryAction);
        Assert.True(s.CanOpenApp);
        Assert.False(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.False(s.CanCancelLoad);
        Assert.False(s.ShowActiveJobCard);
        Assert.False(s.CanPauseActiveApp);
        Assert.False(s.CanCancelActiveJob);
        Assert.False(s.ShowLoadProgress);
        Assert.False(s.ShowModelMetrics);
        Assert.False(s.ShowLinkLine);
    }

    [Fact]
    public void Loading_WithCancelAllowed_OffersCancelLoadAndShowsProgress()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Loading,
            chatModelFailed: false,
            isLoadingModel: true,
            hasActiveJob: false,
            canLoad: false,
            canUnload: false,
            canCancelLoad: true,
            canPauseActiveApp: false,
            canCancelActiveJob: false,
            isClientMode: false);

        Assert.Equal(TrayPopupState.Loading, s.State);
        Assert.Equal(TrayPopupPrimaryAction.CancelLoad, s.PrimaryAction);
        Assert.True(s.CanOpenApp);
        Assert.True(s.CanCancelLoad);
        Assert.True(s.ShowLoadProgress);
        Assert.True(s.ShowModelMetrics);
        Assert.False(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.False(s.ShowActiveJobCard);
    }

    [Fact]
    public void Loading_WithoutCancelAllowed_HasNoPrimaryAction()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Idle,
            chatModelFailed: false,
            isLoadingModel: true,
            hasActiveJob: false,
            canLoad: false,
            canUnload: false,
            canCancelLoad: false,
            canPauseActiveApp: false,
            canCancelActiveJob: false,
            isClientMode: true);

        Assert.Equal(TrayPopupState.Loading, s.State);
        Assert.Equal(TrayPopupPrimaryAction.None, s.PrimaryAction);
        Assert.False(s.CanCancelLoad);
        Assert.True(s.ShowLoadProgress);
        Assert.True(s.ShowLinkLine);
    }

    [Fact]
    public void Downloading_OffersOpenAppAndHidesLoadUnloadControls()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Downloading,
            chatModelFailed: false,
            isLoadingModel: false,
            hasActiveJob: false,
            canLoad: true,
            canUnload: true,
            canCancelLoad: false,
            canPauseActiveApp: false,
            canCancelActiveJob: false,
            isClientMode: false);

        Assert.Equal(TrayPopupState.Downloading, s.State);
        Assert.Equal(TrayPopupPrimaryAction.OpenApp, s.PrimaryAction);
        Assert.True(s.CanOpenApp);
        Assert.False(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.False(s.ShowLoadProgress);
        Assert.True(s.ShowModelMetrics);
    }

    [Fact]
    public void NoModel_OffersOpenAppAndDisablesLoadUnload()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.NoModel,
            chatModelFailed: false,
            isLoadingModel: false,
            hasActiveJob: false,
            canLoad: true,
            canUnload: true,
            canCancelLoad: false,
            canPauseActiveApp: false,
            canCancelActiveJob: false,
            isClientMode: false);

        Assert.Equal(TrayPopupState.NoModel, s.State);
        Assert.Equal(TrayPopupPrimaryAction.OpenApp, s.PrimaryAction);
        Assert.True(s.CanOpenApp);
        Assert.False(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.False(s.ShowActiveJobCard);
        Assert.True(s.ShowModelMetrics);
    }

    [Fact]
    public void Busy_WithActiveJob_ShowsActiveJobControlsAndOffersCancel()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Busy,
            chatModelFailed: false,
            isLoadingModel: false,
            hasActiveJob: true,
            canLoad: false,
            canUnload: true,
            canCancelLoad: false,
            canPauseActiveApp: true,
            canCancelActiveJob: true,
            isClientMode: false);

        Assert.Equal(TrayPopupState.Busy, s.State);
        Assert.Equal(TrayPopupPrimaryAction.CancelActiveJob, s.PrimaryAction);
        Assert.True(s.ShowActiveJobCard);
        Assert.True(s.CanPauseActiveApp);
        Assert.True(s.CanCancelActiveJob);
        Assert.True(s.CanUnload);
        Assert.False(s.CanLoad);
    }

    [Fact]
    public void Busy_WithoutActiveJob_FallsBackToOpenAppAndHidesJobControls()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Busy,
            chatModelFailed: false,
            isLoadingModel: false,
            hasActiveJob: false,
            canLoad: false,
            canUnload: false,
            canCancelLoad: false,
            canPauseActiveApp: true,
            canCancelActiveJob: true,
            isClientMode: false);

        Assert.Equal(TrayPopupState.Busy, s.State);
        Assert.Equal(TrayPopupPrimaryAction.OpenApp, s.PrimaryAction);
        Assert.False(s.ShowActiveJobCard);
        Assert.False(s.CanPauseActiveApp);
        Assert.False(s.CanCancelActiveJob);
    }

    [Fact]
    public void Ready_WithUnloadAllowed_OffersUnloadModel()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Ready,
            chatModelFailed: false,
            isLoadingModel: false,
            hasActiveJob: false,
            canLoad: false,
            canUnload: true,
            canCancelLoad: false,
            canPauseActiveApp: false,
            canCancelActiveJob: false,
            isClientMode: false);

        Assert.Equal(TrayPopupState.Ready, s.State);
        Assert.Equal(TrayPopupPrimaryAction.UnloadModel, s.PrimaryAction);
        Assert.True(s.CanUnload);
        Assert.False(s.CanLoad);
        Assert.False(s.ShowActiveJobCard);
        Assert.True(s.ShowModelMetrics);
    }

    [Fact]
    public void Idle_WithLoadAllowed_OffersLoadModel()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Idle,
            chatModelFailed: false,
            isLoadingModel: false,
            hasActiveJob: false,
            canLoad: true,
            canUnload: false,
            canCancelLoad: false,
            canPauseActiveApp: false,
            canCancelActiveJob: false,
            isClientMode: false);

        Assert.Equal(TrayPopupState.Idle, s.State);
        Assert.Equal(TrayPopupPrimaryAction.LoadModel, s.PrimaryAction);
        Assert.True(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.True(s.ShowModelMetrics);
    }

    [Fact]
    public void Idle_WithChatModelFailed_ReportsModelFailed()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Idle,
            chatModelFailed: true,
            isLoadingModel: false,
            hasActiveJob: false,
            canLoad: true,
            canUnload: false,
            canCancelLoad: false,
            canPauseActiveApp: false,
            canCancelActiveJob: false,
            isClientMode: false);

        Assert.Equal(TrayPopupState.ModelFailed, s.State);
        Assert.Equal(TrayPopupPrimaryAction.LoadModel, s.PrimaryAction);
        Assert.True(s.CanLoad);
        Assert.False(s.CanUnload);
    }

    [Fact]
    public void ErrorState_WithoutCanLoad_OffersOpenApp()
    {
        var s = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: HostStates.Error,
            chatModelFailed: false,
            isLoadingModel: false,
            hasActiveJob: false,
            canLoad: false,
            canUnload: false,
            canCancelLoad: false,
            canPauseActiveApp: false,
            canCancelActiveJob: false,
            isClientMode: true);

        Assert.Equal(TrayPopupState.ModelFailed, s.State);
        Assert.Equal(TrayPopupPrimaryAction.OpenApp, s.PrimaryAction);
        Assert.False(s.CanLoad);
        Assert.True(s.ShowLinkLine);
    }

    [Fact]
    public void EveryState_HasUniqueStatusKeyAndNonEmptyText()
    {
        var samples = new[]
        {
            TrayPopupStateModel.Evaluate(false, null, false, false, false, false, false, false, false, false, false),
            TrayPopupStateModel.Evaluate(true, HostStates.Loading, false, true, false, false, false, true, false, false, false),
            TrayPopupStateModel.Evaluate(true, HostStates.Downloading, false, false, false, false, false, false, false, false, false),
            TrayPopupStateModel.Evaluate(true, HostStates.NoModel, false, false, false, false, false, false, false, false, false),
            TrayPopupStateModel.Evaluate(true, HostStates.Busy, false, false, true, false, false, false, true, true, false),
            TrayPopupStateModel.Evaluate(true, HostStates.Ready, false, false, false, false, true, false, false, false, false),
            TrayPopupStateModel.Evaluate(true, HostStates.Idle, false, false, false, true, false, false, false, false, false),
            TrayPopupStateModel.Evaluate(true, HostStates.Error, false, false, false, false, false, false, false, false, false),
        };

        Assert.Equal(Enum.GetValues<TrayPopupState>().Length, samples.Select(x => x.State).Distinct().Count());
        Assert.Equal(samples.Length, samples.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(samples.Length, samples.Select(x => x.DefaultStatusText).Distinct().Count());
        Assert.All(samples, x =>
        {
            Assert.False(string.IsNullOrWhiteSpace(x.StatusKey));
            Assert.False(string.IsNullOrWhiteSpace(x.DefaultStatusText));
        });
    }
}
