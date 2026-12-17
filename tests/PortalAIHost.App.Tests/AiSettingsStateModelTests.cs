using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class AiSettingsStateModelTests
{
    [Fact]
    public void HostUnavailable_DisablesAllControls_OffersReconnect()
    {
        var s = AiSettingsStateModel.Evaluate(
            hostAvailable: false,
            startupChangeable: true,
            homePaired: true,
            homeBusy: false);

        Assert.Equal(AiSettingsState.HostUnavailable, s.State);
        Assert.Equal(AiSettingsPrimaryAction.Reconnect, s.PrimaryAction);
        Assert.True(s.ShowStatusBar);
        Assert.False(s.StartupToggleEnabled);
        Assert.False(s.HostControlsEnabled);
        Assert.False(s.HomePcModeEnabled);
        Assert.False(s.HomePcPairedControlsEnabled);
        Assert.False(s.RestoreDefaultsEnabled);
        Assert.NotEmpty(s.StartupDisabledReasonKey);
        Assert.NotEmpty(s.HostControlsDisabledReasonKey);
        Assert.NotEmpty(s.HomePcModeDisabledReasonKey);
        Assert.NotEmpty(s.HomePcPairedDisabledReasonKey);
        Assert.NotEmpty(s.RestoreDisabledReasonKey);
    }

    [Fact]
    public void HomePcBusy_DisablesHomePcAndRestore_KeepsHostControlsEnabled()
    {
        var s = AiSettingsStateModel.Evaluate(
            hostAvailable: true,
            startupChangeable: true,
            homePaired: true,
            homeBusy: true);

        Assert.Equal(AiSettingsState.HomePcBusy, s.State);
        Assert.Equal(AiSettingsPrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.StartupToggleEnabled);
        Assert.True(s.HostControlsEnabled);
        Assert.False(s.HomePcModeEnabled);
        Assert.False(s.HomePcPairedControlsEnabled);
        Assert.False(s.RestoreDefaultsEnabled);
        Assert.Empty(s.StartupDisabledReasonKey);
        Assert.Empty(s.HostControlsDisabledReasonKey);
        Assert.NotEmpty(s.HomePcModeDisabledReasonKey);
        Assert.NotEmpty(s.HomePcPairedDisabledReasonKey);
        Assert.NotEmpty(s.RestoreDisabledReasonKey);
    }

    [Fact]
    public void HomePcBusy_WhenStartupLocked_AlsoDisablesStartupWithReason()
    {
        var s = AiSettingsStateModel.Evaluate(
            hostAvailable: true,
            startupChangeable: false,
            homePaired: true,
            homeBusy: true);

        Assert.Equal(AiSettingsState.HomePcBusy, s.State);
        Assert.False(s.StartupToggleEnabled);
        Assert.Equal("SettingsAi_Disabled_StartupLocked", s.StartupDisabledReasonKey);
        Assert.NotEmpty(s.DefaultStartupDisabledReason);
    }

    [Fact]
    public void StartupLocked_DisablesOnlyStartupWhenPaired()
    {
        var s = AiSettingsStateModel.Evaluate(
            hostAvailable: true,
            startupChangeable: false,
            homePaired: true,
            homeBusy: false);

        Assert.Equal(AiSettingsState.StartupLocked, s.State);
        Assert.Equal(AiSettingsPrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowStatusBar);
        Assert.False(s.StartupToggleEnabled);
        Assert.True(s.HostControlsEnabled);
        Assert.True(s.HomePcModeEnabled);
        Assert.True(s.HomePcPairedControlsEnabled);
        Assert.True(s.RestoreDefaultsEnabled);
        Assert.NotEmpty(s.StartupDisabledReasonKey);
        Assert.Empty(s.HomePcPairedDisabledReasonKey);
    }

    [Fact]
    public void StartupLocked_WhenNotPaired_DisablesPairedControlsWithReason()
    {
        var s = AiSettingsStateModel.Evaluate(
            hostAvailable: true,
            startupChangeable: false,
            homePaired: false,
            homeBusy: false);

        Assert.Equal(AiSettingsState.StartupLocked, s.State);
        Assert.False(s.StartupToggleEnabled);
        Assert.False(s.HomePcPairedControlsEnabled);
        Assert.Equal("SettingsAi_Disabled_HomePcNotPaired", s.HomePcPairedDisabledReasonKey);
        Assert.NotEmpty(s.DefaultHomePcPairedDisabledReason);
    }

    [Fact]
    public void HomePcNotPaired_DisablesPairedControls_OffersPairHomePc()
    {
        var s = AiSettingsStateModel.Evaluate(
            hostAvailable: true,
            startupChangeable: true,
            homePaired: false,
            homeBusy: false);

        Assert.Equal(AiSettingsState.HomePcNotPaired, s.State);
        Assert.Equal(AiSettingsPrimaryAction.PairHomePc, s.PrimaryAction);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.StartupToggleEnabled);
        Assert.True(s.HostControlsEnabled);
        Assert.True(s.HomePcModeEnabled);
        Assert.False(s.HomePcPairedControlsEnabled);
        Assert.True(s.RestoreDefaultsEnabled);
        Assert.NotEmpty(s.HomePcPairedDisabledReasonKey);
        Assert.NotEmpty(s.DefaultHomePcPairedDisabledReason);
    }

    [Fact]
    public void Ready_EnablesAllControls_HidesStatusBar()
    {
        var s = AiSettingsStateModel.Evaluate(
            hostAvailable: true,
            startupChangeable: true,
            homePaired: true,
            homeBusy: false);

        Assert.Equal(AiSettingsState.Ready, s.State);
        Assert.Equal(AiSettingsPrimaryAction.None, s.PrimaryAction);
        Assert.False(s.ShowStatusBar);
        Assert.True(s.StartupToggleEnabled);
        Assert.True(s.HostControlsEnabled);
        Assert.True(s.HomePcModeEnabled);
        Assert.True(s.HomePcPairedControlsEnabled);
        Assert.True(s.RestoreDefaultsEnabled);
        Assert.Empty(s.StartupDisabledReasonKey);
        Assert.Empty(s.HostControlsDisabledReasonKey);
        Assert.Empty(s.HomePcModeDisabledReasonKey);
        Assert.Empty(s.HomePcPairedDisabledReasonKey);
        Assert.Empty(s.RestoreDisabledReasonKey);
    }

    [Fact]
    public void EveryState_HasDistinctStatusKeyAndDefaultText()
    {
        var all = new[]
        {
            AiSettingsStateModel.Evaluate(false, true, true, false),
            AiSettingsStateModel.Evaluate(true, true, true, true),
            AiSettingsStateModel.Evaluate(true, false, true, false),
            AiSettingsStateModel.Evaluate(true, true, false, false),
            AiSettingsStateModel.Evaluate(true, true, true, false),
        };

        Assert.Equal(5, all.Select(x => x.State).Distinct().Count());
        Assert.Equal(5, all.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(5, all.Select(x => x.DefaultStatusText).Distinct().Count());
    }
}
