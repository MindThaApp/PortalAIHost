using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class LookSettingsStateModelTests
{
    [Fact]
    public void HostUnavailable_WhenAtDefaults_ShowsStatusBar_OffersReconnect_DisablesRestore()
    {
        var s = LookSettingsStateModel.Evaluate(
            hostAvailable: false,
            isAtDefaults: true);

        Assert.Equal(LookSettingsState.HostUnavailable, s.State);
        Assert.Equal(LookSettingsPrimaryAction.Reconnect, s.PrimaryAction);
        Assert.Equal("SettingsLook_Action_Reconnect", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.AppearanceControlsEnabled);
        Assert.Empty(s.AppearanceDisabledReasonKey);
        Assert.False(s.RestoreDefaultsEnabled);
        Assert.Equal("SettingsLook_Disabled_AlreadyDefault", s.RestoreDisabledReasonKey);
        Assert.NotEmpty(s.DefaultRestoreDisabledReason);
    }

    [Fact]
    public void HostUnavailable_WhenCustomized_ShowsStatusBar_OffersReconnect_EnablesRestore()
    {
        var s = LookSettingsStateModel.Evaluate(
            hostAvailable: false,
            isAtDefaults: false);

        Assert.Equal(LookSettingsState.HostUnavailable, s.State);
        Assert.Equal(LookSettingsPrimaryAction.Reconnect, s.PrimaryAction);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.AppearanceControlsEnabled);
        Assert.True(s.RestoreDefaultsEnabled);
        Assert.Empty(s.RestoreDisabledReasonKey);
        Assert.Empty(s.DefaultRestoreDisabledReason);
    }

    [Fact]
    public void Customized_HidesStatusBar_EnablesControlsAndRestore()
    {
        var s = LookSettingsStateModel.Evaluate(
            hostAvailable: true,
            isAtDefaults: false);

        Assert.Equal(LookSettingsState.Customized, s.State);
        Assert.Equal(LookSettingsPrimaryAction.None, s.PrimaryAction);
        Assert.Empty(s.PrimaryActionKey);
        Assert.False(s.ShowStatusBar);
        Assert.True(s.AppearanceControlsEnabled);
        Assert.Empty(s.AppearanceDisabledReasonKey);
        Assert.True(s.RestoreDefaultsEnabled);
        Assert.Empty(s.RestoreDisabledReasonKey);
    }

    [Fact]
    public void Default_HidesStatusBar_EnablesControls_DisablesRestoreWithReason()
    {
        var s = LookSettingsStateModel.Evaluate(
            hostAvailable: true,
            isAtDefaults: true);

        Assert.Equal(LookSettingsState.Default, s.State);
        Assert.Equal(LookSettingsPrimaryAction.None, s.PrimaryAction);
        Assert.Empty(s.PrimaryActionKey);
        Assert.False(s.ShowStatusBar);
        Assert.True(s.AppearanceControlsEnabled);
        Assert.Empty(s.AppearanceDisabledReasonKey);
        Assert.False(s.RestoreDefaultsEnabled);
        Assert.Equal("SettingsLook_Disabled_AlreadyDefault", s.RestoreDisabledReasonKey);
        Assert.NotEmpty(s.DefaultRestoreDisabledReason);
    }

    [Fact]
    public void EveryState_HasDistinctStatusKeyAndDefaultText()
    {
        var all = new[]
        {
            LookSettingsStateModel.Evaluate(false, true),
            LookSettingsStateModel.Evaluate(true, false),
            LookSettingsStateModel.Evaluate(true, true),
        };

        Assert.Equal(3, all.Select(x => x.State).Distinct().Count());
        Assert.Equal(3, all.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(3, all.Select(x => x.DefaultStatusText).Distinct().Count());
    }
}
