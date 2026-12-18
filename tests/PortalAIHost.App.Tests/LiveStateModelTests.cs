using Portal.AiHost.Contracts;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class LiveStateModelTests
{
    [Fact]
    public void HostOffline_DisablesAllControlsAndHidesIndicators()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: false,
            chatModelState: ModelStates.Loaded,
            isLoadingModel: true,
            actionPending: true,
            isGenerating: true,
            hasActiveJob: true,
            hasActiveJobAppId: true,
            hasMemory: true,
            hasActionError: true,
            hasErrorDetails: true,
            hasDesktopReserveWarning: true,
            hasTeardownStalledWarning: true,
            canCancelLoad: true);

        Assert.Equal(LiveState.HostOffline, s.State);
        Assert.Equal(LivePrimaryAction.None, s.PrimaryAction);
        Assert.False(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.False(s.CanCancelLoad);
        Assert.False(s.CanPauseActiveApp);
        Assert.False(s.CanCancelActiveJob);
        Assert.False(s.CanUseSafeSettings);
        Assert.False(s.CanCopyErrorDetails);
        Assert.False(s.ShowLoadProgress);
        Assert.False(s.ShowPendingRing);
        Assert.False(s.ShowMemoryMeters);
        Assert.False(s.ShowActiveJob);
        Assert.False(s.ShowActionError);
        Assert.False(s.ShowDesktopReserveWarning);
        Assert.False(s.ShowTeardownStalledWarning);
    }

    [Fact]
    public void LoadingModel_WithCancelAllowed_OffersCancelLoadAndShowsProgress()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Loading,
            isLoadingModel: true,
            actionPending: true,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: true,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: true);

        Assert.Equal(LiveState.LoadingModel, s.State);
        Assert.Equal(LivePrimaryAction.CancelLoad, s.PrimaryAction);
        Assert.True(s.CanCancelLoad);
        Assert.True(s.ShowLoadProgress);
        Assert.True(s.ShowMemoryMeters);
        Assert.False(s.ShowPendingRing);
        Assert.False(s.CanLoad);
        Assert.False(s.CanUnload);
    }

    [Fact]
    public void LoadingModel_WhenCancelNotAllowed_HasNoPrimaryAction()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Loading,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: false,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.LoadingModel, s.State);
        Assert.Equal(LivePrimaryAction.None, s.PrimaryAction);
        Assert.False(s.CanCancelLoad);
        Assert.True(s.ShowLoadProgress);
        Assert.False(s.ShowMemoryMeters);
    }

    [Fact]
    public void ActionPending_ShowsPendingRingAndDisablesActions()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Loaded,
            isLoadingModel: false,
            actionPending: true,
            isGenerating: true,
            hasActiveJob: true,
            hasActiveJobAppId: true,
            hasMemory: true,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.ActionPending, s.State);
        Assert.Equal(LivePrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowPendingRing);
        Assert.True(s.ShowMemoryMeters);
        Assert.True(s.ShowActiveJob);
        Assert.False(s.ShowLoadProgress);
        Assert.False(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.False(s.CanPauseActiveApp);
        Assert.False(s.CanCancelActiveJob);
    }

    [Fact]
    public void TeardownStalled_WhenUnloaded_ShowsWarningAndAllowsRetryLoad()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Unloaded,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: false,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: true,
            canCancelLoad: false);

        Assert.Equal(LiveState.TeardownStalled, s.State);
        Assert.Equal(LivePrimaryAction.LoadModel, s.PrimaryAction);
        Assert.True(s.CanLoad);
        Assert.True(s.ShowTeardownStalledWarning);
        Assert.False(s.ShowActionError);
        Assert.False(s.ShowDesktopReserveWarning);
    }

    [Fact]
    public void TeardownStalled_WhenNotInstalled_HasNoPrimaryAction()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.NotInstalled,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: false,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: true,
            hasTeardownStalledWarning: true,
            canCancelLoad: false);

        Assert.Equal(LiveState.TeardownStalled, s.State);
        Assert.Equal(LivePrimaryAction.None, s.PrimaryAction);
        Assert.False(s.CanLoad);
        Assert.True(s.ShowTeardownStalledWarning);
    }

    [Fact]
    public void DesktopReserveWarning_OffersUseSafeSettings()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Failed,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: false,
            hasActionError: false,
            hasErrorDetails: true,
            hasDesktopReserveWarning: true,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.DesktopReserveWarning, s.State);
        Assert.Equal(LivePrimaryAction.UseSafeSettings, s.PrimaryAction);
        Assert.True(s.CanUseSafeSettings);
        Assert.True(s.CanLoad);
        Assert.True(s.CanCopyErrorDetails);
        Assert.True(s.ShowDesktopReserveWarning);
        Assert.False(s.ShowActionError);
    }

    [Fact]
    public void LoadFailed_WhenModelFailed_OffersLoadModelAndCopyDetails()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Failed,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: false,
            hasActionError: true,
            hasErrorDetails: true,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.LoadFailed, s.State);
        Assert.Equal(LivePrimaryAction.LoadModel, s.PrimaryAction);
        Assert.True(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.True(s.CanCopyErrorDetails);
        Assert.True(s.ShowActionError);
    }

    [Fact]
    public void LoadFailed_WhenActionErrorWhileLoaded_FallsBackToCopyErrorDetails()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Loaded,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: true,
            hasActionError: true,
            hasErrorDetails: true,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.LoadFailed, s.State);
        Assert.Equal(LivePrimaryAction.CopyErrorDetails, s.PrimaryAction);
        Assert.False(s.CanLoad);
        Assert.True(s.CanUnload);
        Assert.True(s.CanCopyErrorDetails);
        Assert.True(s.ShowActionError);
        Assert.True(s.ShowMemoryMeters);
    }

    [Fact]
    public void LoadFailed_WithoutCanLoadOrDetails_HasNoPrimaryAction()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.NotInstalled,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: false,
            hasActionError: true,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.LoadFailed, s.State);
        Assert.Equal(LivePrimaryAction.None, s.PrimaryAction);
        Assert.False(s.CanLoad);
        Assert.False(s.CanCopyErrorDetails);
        Assert.True(s.ShowActionError);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(ModelStates.NotInstalled)]
    public void NoModelInstalled_DisablesLoadAndUnload(string? chatState)
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: chatState,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: false,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.NoModelInstalled, s.State);
        Assert.Equal(LivePrimaryAction.None, s.PrimaryAction);
        Assert.False(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.False(s.ShowMemoryMeters);
    }

    [Fact]
    public void Unloaded_OffersLoadModel()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Unloaded,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: false,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.Unloaded, s.State);
        Assert.Equal(LivePrimaryAction.LoadModel, s.PrimaryAction);
        Assert.True(s.CanLoad);
        Assert.False(s.CanUnload);
        Assert.False(s.ShowMemoryMeters);
    }

    [Fact]
    public void Generating_WithActiveAppId_OffersCancelAndPause()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Loaded,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: true,
            hasActiveJob: true,
            hasActiveJobAppId: true,
            hasMemory: true,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.Generating, s.State);
        Assert.Equal(LivePrimaryAction.CancelActiveJob, s.PrimaryAction);
        Assert.True(s.ShowActiveJob);
        Assert.True(s.CanPauseActiveApp);
        Assert.True(s.CanCancelActiveJob);
        Assert.True(s.CanUnload);
        Assert.True(s.ShowMemoryMeters);
        Assert.False(s.CanLoad);
    }

    [Fact]
    public void Generating_WithoutAppId_AllowsCancelButNotPause()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Loaded,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: true,
            hasActiveJobAppId: false,
            hasMemory: true,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.Generating, s.State);
        Assert.Equal(LivePrimaryAction.CancelActiveJob, s.PrimaryAction);
        Assert.True(s.CanCancelActiveJob);
        Assert.False(s.CanPauseActiveApp);
        Assert.True(s.ShowActiveJob);
    }

    [Fact]
    public void Ready_OffersUnloadModelAndShowsMemory()
    {
        var s = LiveStateModel.Evaluate(
            hostConnected: true,
            chatModelState: ModelStates.Loaded,
            isLoadingModel: false,
            actionPending: false,
            isGenerating: false,
            hasActiveJob: false,
            hasActiveJobAppId: false,
            hasMemory: true,
            hasActionError: false,
            hasErrorDetails: false,
            hasDesktopReserveWarning: false,
            hasTeardownStalledWarning: false,
            canCancelLoad: false);

        Assert.Equal(LiveState.Ready, s.State);
        Assert.Equal(LivePrimaryAction.UnloadModel, s.PrimaryAction);
        Assert.True(s.CanUnload);
        Assert.True(s.ShowMemoryMeters);
        Assert.False(s.CanLoad);
        Assert.False(s.ShowActiveJob);
        Assert.False(s.ShowLoadProgress);
    }

    [Fact]
    public void EveryState_HasUniqueNonEmptyStatusKeyAndDefaultText()
    {
        var statuses = new[]
        {
            LiveStateModel.Evaluate(false, null, false, false, false, false, false, false, false, false, false, false, false),
            LiveStateModel.Evaluate(true, ModelStates.Loading, true, false, false, false, false, true, false, false, false, false, true),
            LiveStateModel.Evaluate(true, ModelStates.Loaded, false, true, false, false, false, true, false, false, false, false, false),
            LiveStateModel.Evaluate(true, ModelStates.Unloaded, false, false, false, false, false, false, false, false, false, true, false),
            LiveStateModel.Evaluate(true, ModelStates.Failed, false, false, false, false, false, false, false, true, true, false, false),
            LiveStateModel.Evaluate(true, ModelStates.Failed, false, false, false, false, false, false, true, true, false, false, false),
            LiveStateModel.Evaluate(true, ModelStates.NotInstalled, false, false, false, false, false, false, false, false, false, false, false),
            LiveStateModel.Evaluate(true, ModelStates.Unloaded, false, false, false, false, false, false, false, false, false, false, false),
            LiveStateModel.Evaluate(true, ModelStates.Loaded, false, false, true, true, true, true, false, false, false, false, false),
            LiveStateModel.Evaluate(true, ModelStates.Loaded, false, false, false, false, false, true, false, false, false, false, false),
        };

        Assert.Equal(Enum.GetValues<LiveState>().Length, statuses.Length);
        Assert.Equal(statuses.Length, statuses.Select(x => x.State).Distinct().Count());
        Assert.Equal(statuses.Length, statuses.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(statuses.Length, statuses.Select(x => x.DefaultStatusText).Distinct().Count());
        Assert.All(statuses, x =>
        {
            Assert.False(string.IsNullOrWhiteSpace(x.StatusKey));
            Assert.False(string.IsNullOrWhiteSpace(x.DefaultStatusText));
        });
    }
}
