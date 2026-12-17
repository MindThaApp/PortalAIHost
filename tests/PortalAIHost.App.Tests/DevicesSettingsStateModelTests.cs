using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class DevicesSettingsStateModelTests
{
    [Fact]
    public void LoadingState_DisablesAllControlsAndShowsInformationalStatus()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            isLoading: true,
            available: true,
            remoteEnabled: true,
            hasPublicNetworkWarning: false,
            hasRemoteProblem: false,
            pairingOpen: false,
            hasDevices: true,
            remoteRelay: true,
            relayAdmission: true);

        Assert.Equal(DevicesSettingsPageState.Loading, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.False(view.IsStatusWarning);
        Assert.Equal(DevicesSettingsPrimaryAction.None, view.PrimaryAction);
        Assert.False(view.HasPrimaryAction);
        Assert.False(view.CanToggleRemote);
        Assert.False(view.CanPairDevice);
        Assert.False(view.CanEditFineTune);
        Assert.False(view.CanEditRelayAdmission);
        Assert.False(view.CanRotateRelayKey);
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultRemoteToggleTooltip));
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultPairDeviceTooltip));
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultFineTuneTooltip));
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultRelayAdmissionTooltip));
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultRotateRelayKeyTooltip));
    }

    [Fact]
    public void HostUnavailableState_ShowsErrorRetryAndDisablesAllControls()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            isLoading: false,
            available: false,
            remoteEnabled: false,
            hasPublicNetworkWarning: false,
            hasRemoteProblem: false,
            pairingOpen: false,
            hasDevices: false,
            remoteRelay: true,
            relayAdmission: true);

        Assert.Equal(DevicesSettingsPageState.HostUnavailable, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.True(view.IsStatusError);
        Assert.False(view.IsStatusWarning);
        Assert.Equal(DevicesSettingsPrimaryAction.Retry, view.PrimaryAction);
        Assert.True(view.HasPrimaryAction);
        Assert.False(view.CanToggleRemote);
        Assert.False(view.CanPairDevice);
        Assert.False(view.CanEditFineTune);
        Assert.False(view.CanEditRelayAdmission);
        Assert.False(view.CanRotateRelayKey);
    }

    [Fact]
    public void DisabledState_OffersTurnOnAndDisablesPairingAndFineTune()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            isLoading: false,
            available: true,
            remoteEnabled: false,
            hasPublicNetworkWarning: false,
            hasRemoteProblem: false,
            pairingOpen: false,
            hasDevices: false,
            remoteRelay: true,
            relayAdmission: true);

        Assert.Equal(DevicesSettingsPageState.Disabled, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.False(view.IsStatusWarning);
        Assert.Equal(DevicesSettingsPrimaryAction.EnableRemote, view.PrimaryAction);
        Assert.True(view.HasPrimaryAction);
        Assert.True(view.CanToggleRemote);
        Assert.False(view.CanPairDevice);
        Assert.False(view.CanEditFineTune);
        Assert.False(view.CanEditRelayAdmission);
        Assert.False(view.CanRotateRelayKey);
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultPairDeviceTooltip));
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultFineTuneTooltip));
    }

    [Fact]
    public void PublicNetworkState_ShowsWarningWithOpenNetworkSettingsAction()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            isLoading: false,
            available: true,
            remoteEnabled: true,
            hasPublicNetworkWarning: true,
            hasRemoteProblem: false,
            pairingOpen: false,
            hasDevices: false,
            remoteRelay: true,
            relayAdmission: false);

        Assert.Equal(DevicesSettingsPageState.PublicNetwork, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.True(view.IsStatusWarning);
        Assert.Equal(DevicesSettingsPrimaryAction.OpenNetworkSettings, view.PrimaryAction);
        Assert.True(view.CanToggleRemote);
        Assert.True(view.CanPairDevice);
        Assert.True(view.CanEditFineTune);
        Assert.True(view.CanEditRelayAdmission);
        Assert.False(view.CanRotateRelayKey);
    }

    [Fact]
    public void RemoteProblemState_ShowsWarningWithRetryAction()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            isLoading: false,
            available: true,
            remoteEnabled: true,
            hasPublicNetworkWarning: false,
            hasRemoteProblem: true,
            pairingOpen: false,
            hasDevices: true,
            remoteRelay: false,
            relayAdmission: true);

        Assert.Equal(DevicesSettingsPageState.RemoteProblem, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.True(view.IsStatusWarning);
        Assert.Equal(DevicesSettingsPrimaryAction.Retry, view.PrimaryAction);
        Assert.True(view.CanToggleRemote);
        Assert.True(view.CanPairDevice);
        Assert.True(view.CanEditFineTune);
        Assert.False(view.CanEditRelayAdmission);
        Assert.False(view.CanRotateRelayKey);
    }

    [Fact]
    public void PairingState_OffersCancelPairingAndDisablesSecondPairAction()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            isLoading: false,
            available: true,
            remoteEnabled: true,
            hasPublicNetworkWarning: false,
            hasRemoteProblem: false,
            pairingOpen: true,
            hasDevices: false,
            remoteRelay: true,
            relayAdmission: true);

        Assert.Equal(DevicesSettingsPageState.Pairing, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.False(view.IsStatusWarning);
        Assert.Equal(DevicesSettingsPrimaryAction.CancelPairing, view.PrimaryAction);
        Assert.True(view.CanToggleRemote);
        Assert.False(view.CanPairDevice);
        Assert.True(view.CanEditFineTune);
        Assert.True(view.CanEditRelayAdmission);
        Assert.True(view.CanRotateRelayKey);
        Assert.False(string.IsNullOrWhiteSpace(view.DefaultPairDeviceTooltip));
    }

    [Fact]
    public void NoDevicesState_OffersPairDeviceAndHidesStatusBar()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            isLoading: false,
            available: true,
            remoteEnabled: true,
            hasPublicNetworkWarning: false,
            hasRemoteProblem: false,
            pairingOpen: false,
            hasDevices: false,
            remoteRelay: true,
            relayAdmission: false);

        Assert.Equal(DevicesSettingsPageState.NoDevices, view.State);
        Assert.False(view.ShowStatusBar);
        Assert.Equal(DevicesSettingsPrimaryAction.PairDevice, view.PrimaryAction);
        Assert.True(view.CanToggleRemote);
        Assert.True(view.CanPairDevice);
        Assert.True(view.CanEditFineTune);
        Assert.True(view.CanEditRelayAdmission);
        Assert.False(view.CanRotateRelayKey);
    }

    [Fact]
    public void ReadyState_EnablesAllControlsWhenRelayAndAdmissionAreOn()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            isLoading: false,
            available: true,
            remoteEnabled: true,
            hasPublicNetworkWarning: false,
            hasRemoteProblem: false,
            pairingOpen: false,
            hasDevices: true,
            remoteRelay: true,
            relayAdmission: true);

        Assert.Equal(DevicesSettingsPageState.Ready, view.State);
        Assert.False(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.False(view.IsStatusWarning);
        Assert.Equal(DevicesSettingsPrimaryAction.None, view.PrimaryAction);
        Assert.False(view.HasPrimaryAction);
        Assert.True(view.CanToggleRemote);
        Assert.True(view.CanPairDevice);
        Assert.True(view.CanEditFineTune);
        Assert.True(view.CanEditRelayAdmission);
        Assert.True(view.CanRotateRelayKey);
    }

    [Fact]
    public void EveryState_HasDistinctHonestStatusKeyAndText()
    {
        var states = new[]
        {
            DevicesSettingsStateModel.Evaluate(true, true, true, false, false, false, true, true, true),
            DevicesSettingsStateModel.Evaluate(false, false, false, false, false, false, false, true, true),
            DevicesSettingsStateModel.Evaluate(false, true, false, false, false, false, false, true, true),
            DevicesSettingsStateModel.Evaluate(false, true, true, true, false, false, false, true, true),
            DevicesSettingsStateModel.Evaluate(false, true, true, false, true, false, false, true, true),
            DevicesSettingsStateModel.Evaluate(false, true, true, false, false, true, false, true, true),
            DevicesSettingsStateModel.Evaluate(false, true, true, false, false, false, false, true, true),
            DevicesSettingsStateModel.Evaluate(false, true, true, false, false, false, true, true, true),
        };

        Assert.Equal(8, states.Select(s => s.State).Distinct().Count());
        Assert.Equal(8, states.Select(s => s.StatusKey).Distinct().Count());
        Assert.Equal(8, states.Select(s => s.DefaultStatusText).Distinct().Count());
    }
}
