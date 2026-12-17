using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class SpeedSettingsStateModelTests
{
    [Fact]
    public void LoadingState_DisablesControlsAndShowsInformationalStatus()
    {
        var loading = SpeedSettingsStateModel.Evaluate(
            isLoading: true,
            checkingHardware: false,
            performanceAvailable: true,
            hardwareAvailable: true,
            smartAppControlBlocked: false,
            hasDetectedGpus: true);

        Assert.Equal(SpeedSettingsPageState.Loading, loading.State);
        Assert.True(loading.ShowStatusBar);
        Assert.False(loading.IsStatusError);
        Assert.False(loading.IsStatusWarning);
        Assert.Equal(SpeedSettingsPrimaryAction.None, loading.PrimaryAction);
        Assert.False(loading.HasPrimaryAction);
        Assert.False(loading.CanEditPerformance);
        Assert.False(loading.CanCheckHardware);
        Assert.False(loading.CanEditHardware);
        Assert.False(string.IsNullOrWhiteSpace(loading.DefaultPerformanceTooltip));
        Assert.False(string.IsNullOrWhiteSpace(loading.DefaultCheckHardwareTooltip));
        Assert.False(string.IsNullOrWhiteSpace(loading.DefaultHardwareTooltip));

        var probing = SpeedSettingsStateModel.Evaluate(
            isLoading: false,
            checkingHardware: true,
            performanceAvailable: false,
            hardwareAvailable: false,
            smartAppControlBlocked: true,
            hasDetectedGpus: false);

        Assert.Equal(SpeedSettingsPageState.Loading, probing.State);
        Assert.False(probing.CanCheckHardware);
    }

    [Fact]
    public void HostUnavailableState_ShowsErrorAndRetryPrimaryAction()
    {
        var view = SpeedSettingsStateModel.Evaluate(
            isLoading: false,
            checkingHardware: false,
            performanceAvailable: false,
            hardwareAvailable: false,
            smartAppControlBlocked: false,
            hasDetectedGpus: false);

        Assert.Equal(SpeedSettingsPageState.HostUnavailable, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.True(view.IsStatusError);
        Assert.False(view.IsStatusWarning);
        Assert.Equal(SpeedSettingsPrimaryAction.Retry, view.PrimaryAction);
        Assert.True(view.HasPrimaryAction);
        Assert.Equal("SpeedState_Retry", view.PrimaryActionKey);
        Assert.False(view.CanEditPerformance);
        Assert.False(view.CanCheckHardware);
        Assert.False(view.CanEditHardware);
    }

    [Fact]
    public void SmartAppControlBlockedState_ShowsWarningAndCheckHardwarePrimaryAction()
    {
        var view = SpeedSettingsStateModel.Evaluate(
            isLoading: false,
            checkingHardware: false,
            performanceAvailable: true,
            hardwareAvailable: true,
            smartAppControlBlocked: true,
            hasDetectedGpus: false);

        Assert.Equal(SpeedSettingsPageState.SmartAppControlBlocked, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.True(view.IsStatusWarning);
        Assert.Equal(SpeedSettingsPrimaryAction.CheckHardware, view.PrimaryAction);
        Assert.True(view.HasPrimaryAction);
        Assert.True(view.CanEditPerformance);
        Assert.True(view.CanCheckHardware);
        Assert.True(view.CanEditHardware);
    }

    [Fact]
    public void NoGpuState_ShowsInformationalStatusAndCheckHardwarePrimaryAction()
    {
        var view = SpeedSettingsStateModel.Evaluate(
            isLoading: false,
            checkingHardware: false,
            performanceAvailable: true,
            hardwareAvailable: true,
            smartAppControlBlocked: false,
            hasDetectedGpus: false);

        Assert.Equal(SpeedSettingsPageState.NoGpu, view.State);
        Assert.True(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.False(view.IsStatusWarning);
        Assert.Equal(SpeedSettingsPrimaryAction.CheckHardware, view.PrimaryAction);
        Assert.True(view.HasPrimaryAction);
        Assert.True(view.CanEditPerformance);
        Assert.True(view.CanCheckHardware);
        Assert.True(view.CanEditHardware);
    }

    [Fact]
    public void ReadyState_HidesStatusBarAndEnablesControls()
    {
        var view = SpeedSettingsStateModel.Evaluate(
            isLoading: false,
            checkingHardware: false,
            performanceAvailable: true,
            hardwareAvailable: true,
            smartAppControlBlocked: false,
            hasDetectedGpus: true);

        Assert.Equal(SpeedSettingsPageState.Ready, view.State);
        Assert.False(view.ShowStatusBar);
        Assert.False(view.IsStatusError);
        Assert.False(view.IsStatusWarning);
        Assert.Equal(SpeedSettingsPrimaryAction.None, view.PrimaryAction);
        Assert.False(view.HasPrimaryAction);
        Assert.True(view.CanEditPerformance);
        Assert.True(view.CanCheckHardware);
        Assert.True(view.CanEditHardware);
    }

    [Fact]
    public void AllFiveStates_HaveDistinctStatusKeysAndTexts()
    {
        var states = new[]
        {
            SpeedSettingsStateModel.Evaluate(true, false, false, false, false, false),
            SpeedSettingsStateModel.Evaluate(false, false, false, false, false, false),
            SpeedSettingsStateModel.Evaluate(false, false, true, true, true, true),
            SpeedSettingsStateModel.Evaluate(false, false, true, true, false, false),
            SpeedSettingsStateModel.Evaluate(false, false, true, true, false, true),
        };

        Assert.Equal(5, states.Select(s => s.State).Distinct().Count());
        Assert.Equal(5, states.Select(s => s.StatusKey).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(5, states.Select(s => s.DefaultStatusText).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void PartialAvailability_EnablesOnlyWorkingControls()
    {
        var perfOnly = SpeedSettingsStateModel.Evaluate(
            isLoading: false,
            checkingHardware: false,
            performanceAvailable: true,
            hardwareAvailable: false,
            smartAppControlBlocked: false,
            hasDetectedGpus: false);

        Assert.Equal(SpeedSettingsPageState.Ready, perfOnly.State);
        Assert.True(perfOnly.CanEditPerformance);
        Assert.False(perfOnly.CanCheckHardware);
        Assert.False(perfOnly.CanEditHardware);

        var hwOnly = SpeedSettingsStateModel.Evaluate(
            isLoading: false,
            checkingHardware: false,
            performanceAvailable: false,
            hardwareAvailable: true,
            smartAppControlBlocked: false,
            hasDetectedGpus: false);

        Assert.Equal(SpeedSettingsPageState.NoGpu, hwOnly.State);
        Assert.False(hwOnly.CanEditPerformance);
        Assert.True(hwOnly.CanCheckHardware);
        Assert.True(hwOnly.CanEditHardware);
    }
}
