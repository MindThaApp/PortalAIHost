using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class HardwareReadinessStateModelTests
{
    [Fact]
    public void HostUnreachable_DisablesControlsAndHidesNoGpuAndChecking()
    {
        var s = HardwareReadinessStateModel.Evaluate(
            hostUnreachable: true,
            checking: true,
            loadFailed: true,
            hardwareLoaded: true,
            settingsLoaded: true,
            detectedGpuCount: 0,
            hasNvidiaCudaOffer: true,
            mediaMissing: false);

        Assert.Equal(HardwareReadinessState.HostUnreachable, s.State);
        Assert.Equal(HardwarePrimaryAction.None, s.PrimaryAction);
        Assert.False(s.ShowCheckingProgress);
        Assert.False(s.CanCheckAgain);
        Assert.False(s.HardwareControlsEnabled);
        Assert.False(s.ShowDetectedGpus);
        Assert.False(s.ShowNoGpuMessage);
        Assert.False(s.ShowNvidiaOffer);
        Assert.False(s.LlamaFeaturesEnabled);
        Assert.False(s.MediaControlsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.HardwareDisabledReasonKey));
    }

    [Fact]
    public void Checking_DisablesReadyControlsAndNeverShowsNoGpuMessage()
    {
        var s = HardwareReadinessStateModel.Evaluate(
            hostUnreachable: false,
            checking: true,
            loadFailed: false,
            hardwareLoaded: false,
            settingsLoaded: true,
            detectedGpuCount: 0,
            hasNvidiaCudaOffer: true,
            mediaMissing: false);

        Assert.Equal(HardwareReadinessState.Checking, s.State);
        Assert.Equal(HardwarePrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowCheckingProgress);
        Assert.False(s.CanCheckAgain);
        Assert.False(s.HardwareControlsEnabled);
        Assert.False(s.ShowDetectedGpus);
        Assert.False(s.ShowNoGpuMessage);
        Assert.False(s.ShowNvidiaOffer);
        Assert.False(s.LlamaFeaturesEnabled);
        Assert.False(s.MediaControlsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.HardwareDisabledReasonKey));
    }

    [Fact]
    public void ReprobeWhilePreviouslyLoaded_StillMarksControlsNotReadyAndDisablesCheckAgain()
    {
        var s = HardwareReadinessStateModel.Evaluate(
            hostUnreachable: false,
            checking: true,
            loadFailed: false,
            hardwareLoaded: true,
            settingsLoaded: true,
            detectedGpuCount: 1,
            hasNvidiaCudaOffer: true,
            mediaMissing: false);

        Assert.Equal(HardwareReadinessState.Checking, s.State);
        Assert.True(s.ShowCheckingProgress);
        Assert.False(s.CanCheckAgain);
        Assert.False(s.HardwareControlsEnabled);
        Assert.False(s.ShowNvidiaOffer);
        Assert.False(s.LlamaFeaturesEnabled);
        Assert.False(s.MediaControlsEnabled);
    }

    [Fact]
    public void LoadFailed_AllowsCheckAgainWithoutShowingNoGpuOrReadyControls()
    {
        var s = HardwareReadinessStateModel.Evaluate(
            hostUnreachable: false,
            checking: false,
            loadFailed: true,
            hardwareLoaded: false,
            settingsLoaded: true,
            detectedGpuCount: 0,
            hasNvidiaCudaOffer: false,
            mediaMissing: false);

        Assert.Equal(HardwareReadinessState.LoadFailed, s.State);
        Assert.Equal(HardwarePrimaryAction.CheckAgain, s.PrimaryAction);
        Assert.False(s.ShowCheckingProgress);
        Assert.True(s.CanCheckAgain);
        Assert.False(s.HardwareControlsEnabled);
        Assert.False(s.ShowDetectedGpus);
        Assert.False(s.ShowNoGpuMessage);
        Assert.False(s.ShowNvidiaOffer);
        Assert.False(s.LlamaFeaturesEnabled);
        Assert.False(s.MediaControlsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.HardwareDisabledReasonKey));
    }

    [Fact]
    public void HardwareLoadedBeforeSettingsLoaded_KeepsControlsDisabledWithWaitingReason()
    {
        var s = HardwareReadinessStateModel.Evaluate(
            hostUnreachable: false,
            checking: false,
            loadFailed: false,
            hardwareLoaded: true,
            settingsLoaded: false,
            detectedGpuCount: 1,
            hasNvidiaCudaOffer: true,
            mediaMissing: false);

        Assert.Equal(HardwareReadinessState.Ready, s.State);
        Assert.True(s.CanCheckAgain);
        Assert.False(s.HardwareControlsEnabled);
        Assert.False(s.LlamaFeaturesEnabled);
        Assert.False(s.MediaControlsEnabled);
        Assert.False(s.ShowNvidiaOffer);
        Assert.True(s.ShowDetectedGpus);
        Assert.False(s.ShowNoGpuMessage);
        Assert.False(string.IsNullOrWhiteSpace(s.HardwareDisabledReasonKey));
    }

    [Fact]
    public void ReadyNoGpu_ShowsNoGpuMessageOnlyWhenFinishedWithZeroGpus()
    {
        var s = HardwareReadinessStateModel.Evaluate(
            hostUnreachable: false,
            checking: false,
            loadFailed: false,
            hardwareLoaded: true,
            settingsLoaded: true,
            detectedGpuCount: 0,
            hasNvidiaCudaOffer: false,
            mediaMissing: true);

        Assert.Equal(HardwareReadinessState.ReadyNoGpu, s.State);
        Assert.True(s.CanCheckAgain);
        Assert.True(s.HardwareControlsEnabled);
        Assert.False(s.ShowDetectedGpus);
        Assert.True(s.ShowNoGpuMessage);
        Assert.True(s.LlamaFeaturesEnabled);
        Assert.False(s.MediaControlsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.MediaControlsDisabledReasonKey));
    }

    [Fact]
    public void Ready_EnablesControlsAndClearsDisabledReasons()
    {
        var s = HardwareReadinessStateModel.Evaluate(
            hostUnreachable: false,
            checking: false,
            loadFailed: false,
            hardwareLoaded: true,
            settingsLoaded: true,
            detectedGpuCount: 1,
            hasNvidiaCudaOffer: true,
            mediaMissing: false);

        Assert.Equal(HardwareReadinessState.Ready, s.State);
        Assert.True(s.CanCheckAgain);
        Assert.True(s.HardwareControlsEnabled);
        Assert.True(s.ShowDetectedGpus);
        Assert.False(s.ShowNoGpuMessage);
        Assert.True(s.ShowNvidiaOffer);
        Assert.True(s.LlamaFeaturesEnabled);
        Assert.True(s.MediaControlsEnabled);
        Assert.Empty(s.HardwareDisabledReasonKey);
        Assert.Empty(s.MediaControlsDisabledReasonKey);
    }

    [Fact]
    public void EveryState_HasDistinctStatusKeyAndDefaultText()
    {
        var all = new[]
        {
            HardwareReadinessStateModel.Evaluate(true, false, false, false, false, 0, false, false),
            HardwareReadinessStateModel.Evaluate(false, true, false, false, false, 0, false, false),
            HardwareReadinessStateModel.Evaluate(false, false, true, false, false, 0, false, false),
            HardwareReadinessStateModel.Evaluate(false, false, false, true, true, 0, false, false),
            HardwareReadinessStateModel.Evaluate(false, false, false, true, true, 1, false, false),
        };

        Assert.Equal(Enum.GetValues<HardwareReadinessState>().Length, all.Select(x => x.State).Distinct().Count());
        Assert.Equal(all.Length, all.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(all.Length, all.Select(x => x.DefaultStatusText).Distinct().Count());
        Assert.All(all, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.StatusKey));
            Assert.False(string.IsNullOrWhiteSpace(s.DefaultStatusText));
        });
    }
}
