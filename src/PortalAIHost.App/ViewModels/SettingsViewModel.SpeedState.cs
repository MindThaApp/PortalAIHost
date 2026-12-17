using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit Controls-rule state model bindings for the Speed &amp; memory settings page.</summary>
public sealed partial class SettingsViewModel
{
    private bool _speedLoading;

    [ObservableProperty] private SpeedSettingsPageState _speedPageState = SpeedSettingsPageState.HostUnavailable;
    [ObservableProperty] private SpeedSettingsPrimaryAction _speedPrimaryAction = SpeedSettingsPrimaryAction.Retry;
    [ObservableProperty] private bool _showSpeedStateStatusBar = true;
    [ObservableProperty] private bool _isSpeedStateStatusError = true;
    [ObservableProperty] private bool _isSpeedStateStatusWarning;
    [ObservableProperty] private string _speedStateStatusText = "";
    [ObservableProperty] private bool _hasSpeedPrimaryAction = true;
    [ObservableProperty] private string _speedPrimaryActionLabel = "";
    [ObservableProperty] private string _speedPrimaryActionTooltip = "";
    [ObservableProperty] private bool _canEditSpeedPerformance;
    [ObservableProperty] private string _speedPerformanceTooltip = "";
    [ObservableProperty] private bool _canCheckSpeedHardware;
    [ObservableProperty] private string _speedCheckHardwareTooltip = "";
    [ObservableProperty] private bool _canEditSpeedHardware;
    [ObservableProperty] private string _speedHardwareTooltip = "";

    partial void OnPerformanceAvailableChanged(bool value) => RefreshSpeedState();
    partial void OnHardwareAvailableChanged(bool value) => RefreshSpeedState();
    partial void OnCheckingHardwareChanged(bool value) => RefreshSpeedState();
    partial void OnSmartAppControlBlockedChanged(bool value) => RefreshSpeedState();
    partial void OnHasDetectedGpusChanged(bool value) => RefreshSpeedState();

    private void RefreshSpeedState()
    {
        var view = SpeedSettingsStateModel.Evaluate(
            _speedLoading,
            CheckingHardware,
            PerformanceAvailable,
            HardwareAvailable,
            SmartAppControlBlocked,
            HasDetectedGpus);

        SpeedPageState = view.State;
        SpeedPrimaryAction = view.PrimaryAction;
        ShowSpeedStateStatusBar = view.ShowStatusBar;
        IsSpeedStateStatusError = view.IsStatusError;
        IsSpeedStateStatusWarning = view.IsStatusWarning;
        SpeedStateStatusText = ResolveSpeedText(view.StatusKey, view.DefaultStatusText);
        HasSpeedPrimaryAction = view.HasPrimaryAction;
        SpeedPrimaryActionLabel = view.PrimaryActionKey is not null
            ? ResolveSpeedText(view.PrimaryActionKey, view.DefaultPrimaryActionText ?? "")
            : "";
        SpeedPrimaryActionTooltip = view.PrimaryActionTooltipKey is not null
            ? ResolveSpeedText(view.PrimaryActionTooltipKey, view.DefaultPrimaryActionTooltip ?? "")
            : "";
        CanEditSpeedPerformance = view.CanEditPerformance;
        SpeedPerformanceTooltip = ResolveSpeedText(view.PerformanceTooltipKey, view.DefaultPerformanceTooltip);
        CanCheckSpeedHardware = view.CanCheckHardware;
        SpeedCheckHardwareTooltip = ResolveSpeedText(view.CheckHardwareTooltipKey, view.DefaultCheckHardwareTooltip);
        CanEditSpeedHardware = view.CanEditHardware;
        SpeedHardwareTooltip = ResolveSpeedText(view.HardwareTooltipKey, view.DefaultHardwareTooltip);
    }

    private string ResolveSpeedText(string key, string fallback)
    {
        var text = _s.Get(key);
        return string.IsNullOrWhiteSpace(text) || string.Equals(text, key, StringComparison.Ordinal)
            ? fallback
            : text;
    }

    [RelayCommand]
    private async Task RunSpeedPrimaryActionAsync()
    {
        switch (SpeedPrimaryAction)
        {
            case SpeedSettingsPrimaryAction.Retry:
                await LoadAsync();
                break;
            case SpeedSettingsPrimaryAction.CheckHardware:
                await CheckHardwareAsync();
                break;
        }
    }
}
