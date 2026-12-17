using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One paired device in the list.</summary>
public sealed record DeviceRow(string DeviceId, string Name, string LastSeenText, string RemoveAutomation,
    bool ModelControl = false, string ModelControlAutomation = "", string LoadedByText = "", string TakeBackKind = "chat",
    string TakeBackAutomation = "", bool UseExternalModels = false, bool CanToggleExternalModels = false,
    string ExternalModelsTooltip = "", string ExternalModelsAutomation = "")
{
    /// <summary>True while a model this device loaded is in memory (shows "Loaded by" and Take back).</summary>
    public bool HasLoaded => LoadedByText.Length > 0;
}

/// <summary>"Other devices": the switch, the pairing code and the paired-device list.</summary>
public sealed partial class SettingsViewModel
{
    private DateTimeOffset _pairingExpires;
    private bool _externalBackendsEnabled;

    public ObservableCollection<DeviceRow> Devices { get; } = [];

    [ObservableProperty] private bool _remoteEnabled;
    [ObservableProperty] private bool _remoteRelay = true;
    [ObservableProperty] private bool _allowReplaceModels;
    [ObservableProperty] private bool _relayAdmission;
    [ObservableProperty] private string _pairingLinkText = "";
    [ObservableProperty] private string _relayStatusText = "";
    [ObservableProperty] private bool _hasRemoteProblem;
    [ObservableProperty] private string _remoteProblem = "";
    [ObservableProperty] private bool _hasDevices;
    [ObservableProperty] private string _remoteAddressText = "";
    [ObservableProperty] private bool _pairingOpen;
    [ObservableProperty] private string _pairingCode = "";
    [ObservableProperty] private string _pairingQrText = "";
    [ObservableProperty] private string _pairingAddressText = "";
    [ObservableProperty] private string _pairingExpiryText = "";
    [ObservableProperty] private string _pairingFingerprintText = "";
    [ObservableProperty] private bool _hasPublicNetworkWarning;
    [ObservableProperty] private string _publicNetworkWarningText = "";
    [ObservableProperty] private string _networkAdapterKind = NetworkAdapterKinds.Unknown;
    [ObservableProperty] private string _firewallStatusText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFirewallStatus))]
    private bool _hasFirewallStatusBacking;

    public bool HasFirewallStatus => FirewallStatusText.Length > 0;

    partial void OnFirewallStatusTextChanged(string value) => OnPropertyChanged(nameof(HasFirewallStatus));

    /// <summary>Optional URI launcher override for tests; defaults to <see cref="AppServices.UriLauncher"/>.</summary>
    public Func<Uri, Task<bool>>? UriLauncher { get; set; }

    /// <summary>True while no device is paired (shows the hint).</summary>
    public bool NoDevices => !HasDevices;

    partial void OnHasDevicesChanged(bool value)
    {
        OnPropertyChanged(nameof(NoDevices));
        RefreshDevicesState();
    }

    /// <summary>True while the relay status has words to show (the pill is hidden otherwise).</summary>
    public bool HasRelayStatus => RelayStatusText.Length > 0;

    partial void OnRelayStatusTextChanged(string value) => OnPropertyChanged(nameof(HasRelayStatus));

    partial void OnRemoteEnabledChanged(bool value)
    {
        RefreshDevicesState();
        if (_loading) return;
        _ = SetRemoteEnabledAsync();
    }

    partial void OnRemoteRelayChanged(bool value)
    {
        RefreshDevicesState();
        if (_loading) return;
        _ = SetRemoteEnabledAsync();
    }

    partial void OnRelayAdmissionChanged(bool value)
    {
        RefreshDevicesState();
        if (_loading) return;
        _ = SetRemoteEnabledAsync();
    }

    /// <summary>Asks first: devices paired with the old key lose the relay (not the home network) until they pair again.</summary>
    [RelayCommand]
    private async Task RotateRelayKeyAsync()
    {
        var sure = await _dialogs.ConfirmAsync(_s.Get("Vm_RotateKeyTitle"), _s.Get("Vm_RotateKeyBody"),
            _s.Get("Vm_RotateKeyConfirm"), _s.Get("Vm_Cancel")).ConfigureAwait(false);
        if (!sure) return;
        try
        {
            await _shell.Host.RotateRelayKeyAsync().ConfigureAwait(false);
            await RefreshRemoteAsync().ConfigureAwait(false);
            _ui.Post(() => SayRemote(_s.Get("Vm_RotateKeyDone"), MessageSuccess));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => SayRemote(_s.Get("Vm_NoHostTitle"), MessageError));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => SayRemote(ex.Message, MessageError));
        }
    }

    partial void OnAllowReplaceModelsChanged(bool value)
    {
        if (_loading) return;
        _ = SetRemoteEnabledAsync();
    }

    private async Task SetRemoteEnabledAsync()
    {
        await SaveAsync().ConfigureAwait(false);
        await RefreshRemoteAsync().ConfigureAwait(false);
    }

    private void OnRemoteChanged() => _ = RefreshRemoteAsync();

    /// <summary>Reads the host's other-devices state and shows it. Quiet when the host is not reachable.</summary>
    public async Task RefreshRemoteAsync()
    {
        try
        {
            var status = await _shell.Host.GetRemoteAsync().ConfigureAwait(false);
            bool extOn = false;
            try { extOn = (await _shell.Host.GetBackendsAsync().ConfigureAwait(false)).Enabled; }
            catch (Exception ex) when (ex is HostUnavailableException or HostRequestException) { }
            _ui.Post(() =>
            {
                _externalBackendsEnabled = extOn;
                ShowRemote(status);
            });
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
        }
    }

    private void ShowRemote(RemoteStatus status)
    {
        var wasLoading = _loading;
        _loading = true;
        RemoteEnabled = status.Enabled;
        AllowReplaceModels = status.AllowReplaceModels;
        RelayAdmission = status.RelayAdmission;
        _loading = wasLoading;

        RelayStatusText = !status.Enabled ? "" : status.Relay switch
        {
            RelayStates.Connected => _s.Get("Vm_RelayAway"),
            RelayStates.Connecting => _s.Get("Vm_RelayConnecting"),
            RelayStates.Unreachable => _s.Get("Vm_RelayUnreachable"),
            _ => _s.Get("Vm_RelayHomeOnly"),
        };
        RemoteProblem = status.Problem ?? "";
        HasRemoteProblem = status.Problem is { Length: > 0 };
        RemoteAddressText = status.Listening && status.Addresses.Count > 0
            ? _s.Format("Vm_RemoteAddress", status.Addresses[0], status.Port)
            : "";

        HasPublicNetworkWarning = status.Enabled && string.Equals(status.NetworkProfile, NetworkProfileNames.Public, StringComparison.OrdinalIgnoreCase);
        PublicNetworkWarningText = HasPublicNetworkWarning ? _s.Get("Vm_LanPublicNetworkWarning") : "";
        NetworkAdapterKind = status.NetworkAdapterKind != NetworkAdapterKinds.Unknown
            ? status.NetworkAdapterKind
            : LanNetworkMonitor.InferActiveAdapterKind();
        FirewallStatusText = !status.Enabled ? ""
            : HasPublicNetworkWarning ? _s.Get("Vm_RemoteFirewallPublic")
            : string.Equals(status.FirewallStatus, FirewallRuleStatuses.Blocked, StringComparison.OrdinalIgnoreCase)
                ? _s.Format("Vm_RemoteFirewallBlocked", status.Port)
            : string.Equals(status.FirewallStatus, FirewallRuleStatuses.Allowed, StringComparison.OrdinalIgnoreCase)
                ? _s.Format("Vm_RemoteFirewallAllowed", status.Port)
            : "";

        Devices.Clear();
        bool clientMode = _shell.ClientLink.IsClientMode;
        bool mainExtOn = _externalBackendsEnabled;
        foreach (var d in status.Devices)
        {
            var seen = d.LastSeenAt is { } t ? _s.Format("Vm_RemoteLastSeen", t.LocalDateTime.ToString("g")) : _s.Get("Vm_RemoteNeverSeen");
            var loaded = status.LoadedModels.FirstOrDefault(m => m.DeviceId == d.DeviceId);
            var extState = DeviceExternalModelsStateModel.Evaluate(mainExtOn, clientMode, d.Paused, d.UseExternalModels);
            var extTip = _s.Get(extState.StatusKey) is { Length: > 0 } locTip ? locTip : extState.DefaultStatusText;
            var extAuto = _s.Format("Vm_AutoUseExternalModels", d.Name);
            Devices.Add(new DeviceRow(d.DeviceId, d.Name, seen, _s.Format("Vm_AutoRemoveDevice", d.Name),
                d.ModelControl, _s.Format("Vm_AutoModelControl", d.Name),
                loaded is null ? "" : _s.Format("Vm_LoadedBy", d.Name, loaded.DisplayName,
                    loaded.Placement switch { "gpu" => _s.Get("Vm_PlacementGpu"), "cpu" => _s.Get("Vm_PlacementCpu"), "cpu_only" => _s.Get("Vm_PlacementCpuOnly"), _ => _s.Get("Vm_PlacementAuto") }),
                loaded?.Kind ?? "chat", _s.Format("Vm_AutoTakeBack", d.Name),
                d.UseExternalModels, extState.ToggleEnabled, extTip, extAuto));
        }

        HasDevices = Devices.Count > 0;

        if (status.Pairing is { } offer)
        {
            ShowOffer(offer);
        }
        else
        {
            PairingOpen = false;
            PairingCode = "";
            PairingQrText = "";
            PairingLinkText = "";
        }

        RefreshDevicesState();
    }

    private void ShowOffer(PairingOfferInfo offer)
    {
        _pairingExpires = offer.ExpiresAt;
        PairingCode = offer.Code;
        PairingQrText = offer.QrText;
        PairingLinkText = offer.LinkText.Length > 0 ? offer.LinkText : offer.QrText;
        PairingAddressText = _s.Format("Vm_PairingAddress", offer.Address, offer.Port);
        PairingExpiryText = _s.Format("Vm_PairingExpires", offer.ExpiresAt.LocalDateTime.ToString("t"));
        PairingFingerprintText = _s.Format("Vm_PairingFingerprint", Short(offer.Fingerprint));
        PairingOpen = true;
        _ = CloseWhenExpiredAsync(offer.ExpiresAt);
    }

    /// <summary>First characters of the fingerprint in groups, for comparing by eye on the other device.</summary>
    internal static string Short(string fingerprint) =>
        fingerprint.Length <= 12 ? fingerprint : string.Join(' ', Enumerable.Range(0, 3).Select(i => fingerprint.Substring(i * 4, 4)));

    private async Task CloseWhenExpiredAsync(DateTimeOffset expires)
    {
        var wait = expires - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait).ConfigureAwait(false);
        }

        if (expires == _pairingExpires)
        {
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Opens Windows network settings (Ethernet or Wi-Fi) so the user can switch from Public to Private.</summary>
    [RelayCommand]
    private Task OpenNetworkSettingsAsync()
    {
        var uri = new Uri(LanNetworkMonitor.SettingsUriFor(NetworkAdapterKind));
        return (UriLauncher ?? LanNetworkMonitor.DefaultUriLauncher)(uri);
    }

    [RelayCommand]
    private async Task PairDeviceAsync()
    {
        try
        {
            var offer = await _shell.Host.StartPairingAsync().ConfigureAwait(false);
            _ui.Post(() =>
            {
                Message = "";
                ShowOffer(offer);
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), MessageError));
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, MessageError));
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private async Task CancelPairingAsync()
    {
        try
        {
            await _shell.Host.CancelPairingAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
        }

        _ui.Post(() =>
        {
            PairingOpen = false;
            PairingCode = "";
            PairingQrText = "";
        });
    }

    /// <summary>Turns Model control on or off for one device; the host applies it at once.</summary>
    public async Task SetModelControlAsync(string deviceId, bool enabled)
    {
        if (Devices.FirstOrDefault(d => d.DeviceId == deviceId) is { } row && row.ModelControl == enabled) return;
        try
        {
            await _shell.Host.SetModelControlAsync(deviceId, enabled).ConfigureAwait(false);
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), MessageError));
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, MessageError));
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Turns per-device external model access on or off; the host applies it at once.</summary>
    public async Task SetUseExternalModelsAsync(string deviceId, bool enabled)
    {
        if (Devices.FirstOrDefault(d => d.DeviceId == deviceId) is { } row && row.UseExternalModels == enabled) return;
        try
        {
            await _shell.Host.SetDeviceUseExternalModelsAsync(deviceId, enabled).ConfigureAwait(false);
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                Say(_s.Get("Vm_NoHostTitle"), MessageError);
                for (int i = 0; i < Devices.Count; i++)
                {
                    if (Devices[i].DeviceId == deviceId)
                    {
                        Devices[i] = Devices[i] with { UseExternalModels = !enabled };
                        break;
                    }
                }
            });
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                Say(ex.Message, MessageError);
                for (int i = 0; i < Devices.Count; i++)
                {
                    if (Devices[i].DeviceId == deviceId)
                    {
                        Devices[i] = Devices[i] with { UseExternalModels = !enabled };
                        break;
                    }
                }
            });
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Unloads the model a device loaded (memory only; no file is touched). The PC's own choice comes back.</summary>
    [RelayCommand]
    private async Task TakeBackAsync(string? kind)
    {
        try
        {
            await _shell.Host.TakeBackAsync(kind ?? "chat").ConfigureAwait(false);
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), MessageError));
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, MessageError));
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Asks first, then removes the device. Its access stops at once.</summary>
    [RelayCommand]
    private async Task RemoveDeviceAsync(string? deviceId)
    {
        var row = Devices.FirstOrDefault(d => d.DeviceId == deviceId);
        if (row is null) return;
        var sure = await _dialogs.ConfirmAsync(_s.Format("Vm_RemoveDeviceTitle", row.Name), _s.Format("Vm_RemoveDeviceBody", row.Name),
            _s.Get("Vm_RemoveDeviceConfirm"), _s.Get("Vm_Cancel")).ConfigureAwait(false);
        if (!sure) return;
        try
        {
            await _shell.Host.RemoveDeviceAsync(row.DeviceId).ConfigureAwait(false);
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), MessageError));
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, MessageError));
            await RefreshRemoteAsync().ConfigureAwait(false);
        }
    }
}
