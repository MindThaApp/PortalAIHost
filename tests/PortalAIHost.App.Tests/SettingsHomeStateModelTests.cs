using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class SettingsHomeStateModelTests
{
    [Fact]
    public void HostUnreachable_TakesPrecedenceOverAllOtherStates()
    {
        var status = SettingsHomeStateModel.Evaluate(
            hostUnreachable: true,
            isLoading: true,
            settingsAvailable: true,
            isClientMode: true,
            startupChangeable: true,
            performanceAvailable: true,
            remoteEnabled: true);

        Assert.Equal(SettingsHomeState.HostUnreachable, status.State);
        Assert.Equal("SettingsHome_State_HostUnreachable", status.StatusKey);
        Assert.False(string.IsNullOrWhiteSpace(status.DefaultStatusText));
        Assert.Equal(SettingsHomePrimaryAction.Retry, status.PrimaryAction);
        Assert.Equal("SettingsHome_Action_Retry", status.PrimaryActionKey);
        Assert.Equal("Try again", status.DefaultPrimaryActionLabel);
        Assert.True(status.ShowStatusBar);
        Assert.True(status.StartWithWindowsEnabled);
        Assert.Empty(status.StartWithWindowsDisabledReasonKey);
        Assert.False(status.PresetEnabled);
        Assert.Equal("SettingsHome_Disabled_HostUnreachable", status.PresetDisabledReasonKey);
        Assert.False(status.RemoteToggleEnabled);
        Assert.Equal("SettingsHome_Disabled_HostUnreachable", status.RemoteToggleDisabledReasonKey);
        Assert.False(status.PairDeviceEnabled);
        Assert.Equal("SettingsHome_Disabled_HostUnreachable", status.PairDeviceDisabledReasonKey);
        Assert.True(status.TaskChipsEnabled);
        Assert.True(status.TopicCardsEnabled);
    }

    [Fact]
    public void Loading_TakesPrecedenceOverSettingsUnavailableAndClientMode()
    {
        var status = SettingsHomeStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: true,
            settingsAvailable: false,
            isClientMode: true,
            startupChangeable: false,
            performanceAvailable: true,
            remoteEnabled: true);

        Assert.Equal(SettingsHomeState.Loading, status.State);
        Assert.Equal("SettingsHome_State_Loading", status.StatusKey);
        Assert.Equal(SettingsHomePrimaryAction.None, status.PrimaryAction);
        Assert.Empty(status.PrimaryActionKey);
        Assert.Empty(status.DefaultPrimaryActionLabel);
        Assert.True(status.ShowStatusBar);
        Assert.False(status.StartWithWindowsEnabled);
        Assert.Equal("SettingsHome_Disabled_StartupUnavailable", status.StartWithWindowsDisabledReasonKey);
        Assert.False(status.PresetEnabled);
        Assert.Equal("SettingsHome_Disabled_Loading", status.PresetDisabledReasonKey);
        Assert.False(status.RemoteToggleEnabled);
        Assert.Equal("SettingsHome_Disabled_Loading", status.RemoteToggleDisabledReasonKey);
        Assert.False(status.PairDeviceEnabled);
        Assert.Equal("SettingsHome_Disabled_Loading", status.PairDeviceDisabledReasonKey);
    }

    [Fact]
    public void SettingsUnavailable_OffersRetryAndDisablesHostBackedControls()
    {
        var status = SettingsHomeStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: false,
            settingsAvailable: false,
            isClientMode: true,
            startupChangeable: true,
            performanceAvailable: true,
            remoteEnabled: true);

        Assert.Equal(SettingsHomeState.SettingsUnavailable, status.State);
        Assert.Equal("SettingsHome_State_SettingsUnavailable", status.StatusKey);
        Assert.Equal(SettingsHomePrimaryAction.Retry, status.PrimaryAction);
        Assert.Equal("SettingsHome_Action_Retry", status.PrimaryActionKey);
        Assert.True(status.ShowStatusBar);
        Assert.True(status.StartWithWindowsEnabled);
        Assert.False(status.PresetEnabled);
        Assert.Equal("SettingsHome_Disabled_SettingsUnavailable", status.PresetDisabledReasonKey);
        Assert.False(status.RemoteToggleEnabled);
        Assert.Equal("SettingsHome_Disabled_SettingsUnavailable", status.RemoteToggleDisabledReasonKey);
        Assert.False(status.PairDeviceEnabled);
        Assert.Equal("SettingsHome_Disabled_SettingsUnavailable", status.PairDeviceDisabledReasonKey);
    }

    [Fact]
    public void ClientMode_ShowsStatusBarWithOpenDevicesAction()
    {
        var status = SettingsHomeStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: false,
            settingsAvailable: true,
            isClientMode: true,
            startupChangeable: true,
            performanceAvailable: true,
            remoteEnabled: true);

        Assert.Equal(SettingsHomeState.ClientMode, status.State);
        Assert.Equal("SettingsHome_State_ClientMode", status.StatusKey);
        Assert.Equal(SettingsHomePrimaryAction.OpenDevices, status.PrimaryAction);
        Assert.Equal("SettingsHome_Action_OpenDevices", status.PrimaryActionKey);
        Assert.Equal("Open Devices", status.DefaultPrimaryActionLabel);
        Assert.True(status.ShowStatusBar);
        Assert.True(status.StartWithWindowsEnabled);
        Assert.True(status.PresetEnabled);
        Assert.True(status.RemoteToggleEnabled);
        Assert.True(status.PairDeviceEnabled);
    }

    [Fact]
    public void Ready_HidesStatusBarAndEnablesAvailableControls()
    {
        var status = SettingsHomeStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: false,
            settingsAvailable: true,
            isClientMode: false,
            startupChangeable: true,
            performanceAvailable: true,
            remoteEnabled: true);

        Assert.Equal(SettingsHomeState.Ready, status.State);
        Assert.Equal("SettingsHome_State_Ready", status.StatusKey);
        Assert.Equal(SettingsHomePrimaryAction.None, status.PrimaryAction);
        Assert.False(status.ShowStatusBar);
        Assert.True(status.StartWithWindowsEnabled);
        Assert.Empty(status.StartWithWindowsDisabledReasonKey);
        Assert.True(status.PresetEnabled);
        Assert.Empty(status.PresetDisabledReasonKey);
        Assert.True(status.RemoteToggleEnabled);
        Assert.Empty(status.RemoteToggleDisabledReasonKey);
        Assert.True(status.PairDeviceEnabled);
        Assert.Empty(status.PairDeviceDisabledReasonKey);
        Assert.True(status.TaskChipsEnabled);
        Assert.True(status.TopicCardsEnabled);
    }

    [Fact]
    public void Ready_DisabledSubControlsHaveExplicitHonestReasons()
    {
        var status = SettingsHomeStateModel.Evaluate(
            hostUnreachable: false,
            isLoading: false,
            settingsAvailable: true,
            isClientMode: false,
            startupChangeable: false,
            performanceAvailable: false,
            remoteEnabled: false);

        Assert.Equal(SettingsHomeState.Ready, status.State);
        Assert.False(status.StartWithWindowsEnabled);
        Assert.Equal("SettingsHome_Disabled_StartupUnavailable", status.StartWithWindowsDisabledReasonKey);
        Assert.False(string.IsNullOrWhiteSpace(status.DefaultStartWithWindowsDisabledReason));

        Assert.False(status.PresetEnabled);
        Assert.Equal("SettingsHome_Disabled_PerformanceUnavailable", status.PresetDisabledReasonKey);
        Assert.False(string.IsNullOrWhiteSpace(status.DefaultPresetDisabledReason));

        Assert.True(status.RemoteToggleEnabled);
        Assert.Empty(status.RemoteToggleDisabledReasonKey);

        Assert.False(status.PairDeviceEnabled);
        Assert.Equal("SettingsHome_Disabled_RemoteOff", status.PairDeviceDisabledReasonKey);
        Assert.False(string.IsNullOrWhiteSpace(status.DefaultPairDeviceDisabledReason));
    }

    [Fact]
    public void EveryState_HasUniqueStatusKeyAndDefaultText()
    {
        var states = new[]
        {
            SettingsHomeStateModel.Evaluate(true, false, false, false, true, true, true),
            SettingsHomeStateModel.Evaluate(false, true, false, false, true, true, true),
            SettingsHomeStateModel.Evaluate(false, false, false, false, true, true, true),
            SettingsHomeStateModel.Evaluate(false, false, true, true, true, true, true),
            SettingsHomeStateModel.Evaluate(false, false, true, false, true, true, true),
        };

        var allEnumValues = Enum.GetValues<SettingsHomeState>();
        Assert.Equal(allEnumValues.Length, states.Length);
        Assert.Equal(allEnumValues.Length, states.Select(s => s.State).Distinct().Count());
        Assert.Equal(allEnumValues.Length, states.Select(s => s.StatusKey).Distinct().Count());
        Assert.Equal(allEnumValues.Length, states.Select(s => s.DefaultStatusText).Distinct().Count());

        foreach (var status in states)
        {
            Assert.False(string.IsNullOrWhiteSpace(status.StatusKey));
            Assert.False(string.IsNullOrWhiteSpace(status.DefaultStatusText));
            if (status.PrimaryAction == SettingsHomePrimaryAction.None)
            {
                Assert.Empty(status.PrimaryActionKey);
                Assert.Empty(status.DefaultPrimaryActionLabel);
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(status.PrimaryActionKey));
                Assert.False(string.IsNullOrWhiteSpace(status.DefaultPrimaryActionLabel));
            }
        }
    }
}
