using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit Controls-rule state model bindings for the Other devices settings page.</summary>
public sealed partial class SettingsViewModel
{
    private bool _devicesLoading;

    [ObservableProperty] private DevicesSettingsPageState _devicesPageState = DevicesSettingsPageState.HostUnavailable;
    [ObservableProperty] private DevicesSettingsPrimaryAction _devicesPrimaryAction = DevicesSettingsPrimaryAction.Retry;
    [ObservableProperty] private bool _showDevicesStateStatusBar = true;
    [ObservableProperty] private bool _isDevicesStateStatusError = true;
    [ObservableProperty] private bool _isDevicesStateStatusWarning;
    [ObservableProperty] private string _devicesStateStatusText = "";
    [ObservableProperty] private bool _hasDevicesPrimaryAction = true;
    [ObservableProperty] private string _devicesPrimaryActionLabel = "";
    [ObservableProperty] private string _devicesPrimaryActionTooltip = "";
    [ObservableProperty] private bool _canToggleDevicesRemote;
    [ObservableProperty] private string _devicesRemoteToggleTooltip = "";
    [ObservableProperty] private bool _canPairDevicesSettings;
    [ObservableProperty] private string _devicesPairTooltip = "";
    [ObservableProperty] private bool _canEditDevicesFineTune;
    [ObservableProperty] private string _devicesFineTuneTooltip = "";
    [ObservableProperty] private bool _canEditDevicesRelayAdmission;
    [ObservableProperty] private string _devicesRelayAdmissionTooltip = "";
    [ObservableProperty] private bool _canRotateDevicesRelayKey;
    [ObservableProperty] private string _devicesRotateRelayKeyTooltip = "";

    partial void OnAvailableChanged(bool value) => RefreshDevicesState();
    partial void OnHasPublicNetworkWarningChanged(bool value) => RefreshDevicesState();
    partial void OnHasRemoteProblemChanged(bool value) => RefreshDevicesState();
    partial void OnPairingOpenChanged(bool value) => RefreshDevicesState();

    private void RefreshDevicesState()
    {
        var view = DevicesSettingsStateModel.Evaluate(
            _devicesLoading,
            Available,
            RemoteEnabled,
            HasPublicNetworkWarning,
            HasRemoteProblem,
            PairingOpen,
            HasDevices,
            RemoteRelay,
            RelayAdmission);

        DevicesPageState = view.State;
        DevicesPrimaryAction = view.PrimaryAction;
        ShowDevicesStateStatusBar = view.ShowStatusBar;
        IsDevicesStateStatusError = view.IsStatusError;
        IsDevicesStateStatusWarning = view.IsStatusWarning;
        DevicesStateStatusText = ResolveDevicesText(view.StatusKey, view.DefaultStatusText);
        HasDevicesPrimaryAction = view.HasPrimaryAction;
        DevicesPrimaryActionLabel = view.PrimaryActionKey is not null
            ? ResolveDevicesText(view.PrimaryActionKey, view.DefaultPrimaryActionText ?? "")
            : "";
        DevicesPrimaryActionTooltip = view.PrimaryActionTooltipKey is not null
            ? ResolveDevicesText(view.PrimaryActionTooltipKey, view.DefaultPrimaryActionTooltip ?? "")
            : "";
        CanToggleDevicesRemote = view.CanToggleRemote;
        DevicesRemoteToggleTooltip = ResolveDevicesText(view.RemoteToggleTooltipKey, view.DefaultRemoteToggleTooltip);
        CanPairDevicesSettings = view.CanPairDevice;
        DevicesPairTooltip = ResolveDevicesText(view.PairDeviceTooltipKey, view.DefaultPairDeviceTooltip);
        CanEditDevicesFineTune = view.CanEditFineTune;
        DevicesFineTuneTooltip = ResolveDevicesText(view.FineTuneTooltipKey, view.DefaultFineTuneTooltip);
        CanEditDevicesRelayAdmission = view.CanEditRelayAdmission;
        DevicesRelayAdmissionTooltip = ResolveDevicesText(view.RelayAdmissionTooltipKey, view.DefaultRelayAdmissionTooltip);
        CanRotateDevicesRelayKey = view.CanRotateRelayKey;
        DevicesRotateRelayKeyTooltip = ResolveDevicesText(view.RotateRelayKeyTooltipKey, view.DefaultRotateRelayKeyTooltip);
    }

    private string ResolveDevicesText(string key, string fallback)
    {
        var text = _s.Get(key);
        return string.IsNullOrWhiteSpace(text) || string.Equals(text, key, StringComparison.Ordinal)
            ? fallback
            : text;
    }

    [RelayCommand]
    private async Task RunDevicesPrimaryActionAsync()
    {
        switch (DevicesPrimaryAction)
        {
            case DevicesSettingsPrimaryAction.Retry:
                await LoadAsync();
                break;
            case DevicesSettingsPrimaryAction.EnableRemote:
                RemoteEnabled = true;
                break;
            case DevicesSettingsPrimaryAction.OpenNetworkSettings:
                await OpenNetworkSettingsAsync();
                break;
            case DevicesSettingsPrimaryAction.CancelPairing:
                await CancelPairingAsync();
                break;
            case DevicesSettingsPrimaryAction.PairDevice:
                await PairDeviceAsync();
                break;
        }
    }
}
