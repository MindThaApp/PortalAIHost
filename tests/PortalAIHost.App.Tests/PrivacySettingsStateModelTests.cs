using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class PrivacySettingsStateModelTests
{
    [Fact]
    public void HostUnavailable_WhenCrashReportsOn_ShowsStatusBar_OffersReconnect_DisablesRestore()
    {
        var s = PrivacySettingsStateModel.Evaluate(
            hostAvailable: false,
            sendCrashReports: true);

        Assert.Equal(PrivacySettingsState.HostUnavailable, s.State);
        Assert.Equal(PrivacySettingsPrimaryAction.Reconnect, s.PrimaryAction);
        Assert.Equal("SettingsPrivacy_Action_Reconnect", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.CrashReportsToggleEnabled);
        Assert.Empty(s.CrashReportsDisabledReasonKey);
        Assert.False(s.RestoreDefaultsEnabled);
        Assert.Equal("SettingsPrivacy_Disabled_AlreadyDefault", s.RestoreDisabledReasonKey);
        Assert.NotEmpty(s.DefaultRestoreDisabledReason);
    }

    [Fact]
    public void HostUnavailable_WhenCrashReportsOff_ShowsStatusBar_OffersReconnect_EnablesRestore()
    {
        var s = PrivacySettingsStateModel.Evaluate(
            hostAvailable: false,
            sendCrashReports: false);

        Assert.Equal(PrivacySettingsState.HostUnavailable, s.State);
        Assert.Equal(PrivacySettingsPrimaryAction.Reconnect, s.PrimaryAction);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.CrashReportsToggleEnabled);
        Assert.True(s.RestoreDefaultsEnabled);
        Assert.Empty(s.RestoreDisabledReasonKey);
        Assert.Empty(s.DefaultRestoreDisabledReason);
    }

    [Fact]
    public void CrashReportsOff_HidesStatusBar_EnablesToggleAndRestore()
    {
        var s = PrivacySettingsStateModel.Evaluate(
            hostAvailable: true,
            sendCrashReports: false);

        Assert.Equal(PrivacySettingsState.CrashReportsOff, s.State);
        Assert.Equal(PrivacySettingsPrimaryAction.None, s.PrimaryAction);
        Assert.Empty(s.PrimaryActionKey);
        Assert.False(s.ShowStatusBar);
        Assert.True(s.CrashReportsToggleEnabled);
        Assert.Empty(s.CrashReportsDisabledReasonKey);
        Assert.True(s.RestoreDefaultsEnabled);
        Assert.Empty(s.RestoreDisabledReasonKey);
    }

    [Fact]
    public void Ready_HidesStatusBar_EnablesToggle_DisablesRestoreWithReason()
    {
        var s = PrivacySettingsStateModel.Evaluate(
            hostAvailable: true,
            sendCrashReports: true);

        Assert.Equal(PrivacySettingsState.Ready, s.State);
        Assert.Equal(PrivacySettingsPrimaryAction.None, s.PrimaryAction);
        Assert.Empty(s.PrimaryActionKey);
        Assert.False(s.ShowStatusBar);
        Assert.True(s.CrashReportsToggleEnabled);
        Assert.Empty(s.CrashReportsDisabledReasonKey);
        Assert.False(s.RestoreDefaultsEnabled);
        Assert.Equal("SettingsPrivacy_Disabled_AlreadyDefault", s.RestoreDisabledReasonKey);
        Assert.NotEmpty(s.DefaultRestoreDisabledReason);
    }

    [Fact]
    public void EveryState_HasDistinctStatusKeyAndDefaultText()
    {
        var all = new[]
        {
            PrivacySettingsStateModel.Evaluate(false, true),
            PrivacySettingsStateModel.Evaluate(true, false),
            PrivacySettingsStateModel.Evaluate(true, true),
        };

        Assert.Equal(3, all.Select(x => x.State).Distinct().Count());
        Assert.Equal(3, all.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(3, all.Select(x => x.DefaultStatusText).Distinct().Count());
    }
}
