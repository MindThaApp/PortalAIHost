using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Settings;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// The "Home PC" card (docs/client-mode-v1.md 1.4): the mode, the paired PC and how it is reached, what happens while
/// it is unreachable, the relay policy and Unpair. The host owns every value; a change that fails is shown again as the
/// host has it.
/// </summary>
public sealed partial class SettingsViewModel
{
    public const int ModeThisPc = 0;
    public const int ModeHomePc = 1;

    private static readonly string[] HomeModeValues = [HostModes.Server, HostModes.Client];
    private static readonly string[] HomeFallbackValues = [ClientFallbackModes.None, ClientFallbackModes.Local];
    private static readonly string[] HomeRelayModeValues = [RelayModes.Auto, RelayModes.Manual];

    private bool _homeLoading;
    private bool _homeLoaded;
    private bool _homeSubscribed;
    private string _savedHomeMode = HostModes.Server;
    private string _savedHomeFallback = ClientFallbackModes.None;
    private string _savedHomeRelayMode = RelayModes.Auto;
    private bool _savedHomeUseRelay;

    public IReadOnlyList<string> ModeChoices { get; private set; } = [];
    public IReadOnlyList<string> FallbackChoices { get; private set; } = [];
    public IReadOnlyList<string> RelayModeChoices { get; private set; } = [];

    [ObservableProperty] private int _modeIndex;
    [ObservableProperty] private bool _homePaired;
    [ObservableProperty] private string _homePcName = "";
    [ObservableProperty] private string _homeRouteText = "";
    [ObservableProperty] private string _homeLastSeenText = "";
    [ObservableProperty] private int _fallbackIndex;
    [ObservableProperty] private int _relayModeIndex;
    [ObservableProperty] private bool _useRelay;
    [ObservableProperty] private bool _homeBusy;
    [ObservableProperty] private string _homeMessage = "";

    /// <summary>The laptop is using the home PC now (fallback and relay rows apply).</summary>
    [ObservableProperty] private bool _homeInClientMode;

    /// <summary>The session "Use relay" switch only matters with a manual relay policy.</summary>
    public bool ShowUseRelay => HomeInClientMode && RelayModeIndex == 1;

    public bool HasHomeMessage => HomeMessage.Length > 0;

    /// <summary>Raised when the pairing dialog should open (no PC is paired, or Change PC).</summary>
    public event Action? PairRequested;

    partial void OnHomeMessageChanged(string value) => OnPropertyChanged(nameof(HasHomeMessage));

    partial void OnHomeInClientModeChanged(bool value) => OnPropertyChanged(nameof(ShowUseRelay));

    private void InitHomePc()
    {
        ModeChoices = [_s.Get("Vm_HomeModeThisPc"), _s.Get("Vm_HomeModeHomePc")];
        FallbackChoices = [_s.Get("Vm_HomeFallbackNone"), _s.Get("Vm_HomeFallbackLocal")];
        RelayModeChoices = [_s.Get("Vm_HomeRelayAuto"), _s.Get("Vm_HomeRelayManual")];
        if (!_homeSubscribed)
        {
            _homeSubscribed = true;
            _shell.ClientLink.Applied += ShowHomePc;
        }
    }

    private void DisposeHomePc()
    {
        if (_homeSubscribed) _shell.ClientLink.Applied -= ShowHomePc;
        _homeSubscribed = false;
    }

    /// <summary>Reads the host's client-mode answer for the card (called when the page opens).</summary>
    public Task LoadHomePcAsync() => _shell.ClientLink.RefreshAsync();

    // Edits made while an answer is being applied are kept (latest per setting), shown instead of the host's
    // older value, and sent once the apply is done.
    private readonly object _homeGate = new();
    private readonly Dictionary<string, Func<CancellationToken, Task<ClientModeStatus>>> _pendingEdits = new();
    private readonly Dictionary<string, object> _pendingValues = new();
    private int _applyThreadId;

    /// <summary>True when the change comes from the apply itself; otherwise a user edit during apply is queued.</summary>
    private bool IgnoreOrQueue(string key, object value, Func<CancellationToken, Task<ClientModeStatus>> send)
    {
        lock (_homeGate)
        {
            if (!_homeLoading) return false;
            if (_applyThreadId == Environment.CurrentManagedThreadId) return true;
            _pendingEdits[key] = send;
            _pendingValues[key] = value;
            return true;
        }
    }

    private void ShowHomePc(ClientModeStatus status)
    {
        List<Func<CancellationToken, Task<ClientModeStatus>>> toSend;
        lock (_homeGate)
        {
            _homeLoading = true;
            _homeLoaded = true;
            _applyThreadId = Environment.CurrentManagedThreadId;
        }
        try
        {
            var link = _shell.ClientLink;
            _savedHomeMode = status.Mode ?? HostModes.Server;
            HomeInClientMode = status.Mode == HostModes.Client;
            ModeIndex = Array.IndexOf(HomeModeValues, _savedHomeMode);
            HomePaired = status.Paired;
            HomePcName = status.PcName ?? "";
            HomeRouteText = HomeInClientMode ? link.ChipText : "";
            HomeLastSeenText = link.LastSeenText;
            _savedHomeFallback = status.ClientFallback ?? ClientFallbackModes.None;
            FallbackIndex = Array.IndexOf(HomeFallbackValues, _savedHomeFallback);
            _savedHomeRelayMode = status.RelayMode ?? RelayModes.Auto;
            RelayModeIndex = Array.IndexOf(HomeRelayModeValues, _savedHomeRelayMode);
            _savedHomeUseRelay = status.UseRelay;
            UseRelay = status.UseRelay;
        }
        finally
        {
            lock (_homeGate)
            {
                // Show the user's latest value, not the host's older one, then send it.
                foreach (var (key, value) in _pendingValues)
                {
                    switch (key)
                    {
                        case nameof(ModeIndex):
                            ModeIndex = (int)value;
                            if (ModeIndex >= 0 && ModeIndex < HomeModeValues.Length) _savedHomeMode = HomeModeValues[ModeIndex];
                            break;
                        case nameof(FallbackIndex):
                            FallbackIndex = (int)value;
                            if (FallbackIndex >= 0 && FallbackIndex < HomeFallbackValues.Length) _savedHomeFallback = HomeFallbackValues[FallbackIndex];
                            break;
                        case nameof(RelayModeIndex):
                            RelayModeIndex = (int)value;
                            if (RelayModeIndex >= 0 && RelayModeIndex < HomeRelayModeValues.Length) _savedHomeRelayMode = HomeRelayModeValues[RelayModeIndex];
                            break;
                        case nameof(UseRelay):
                            UseRelay = (bool)value;
                            _savedHomeUseRelay = UseRelay;
                            break;
                    }
                }
                toSend = [.. _pendingEdits.Values];
                _pendingEdits.Clear();
                _pendingValues.Clear();
                _applyThreadId = 0;
                _homeLoading = false;
            }
        }
        foreach (var send in toSend) _ = HomeCallAsync(send);
    }

    // One command at a time: each answer is posted to the UI before the next command runs, so a slow answer
    // can never overwrite the card with a value older than a later change.
    private readonly SemaphoreSlim _homeCalls = new(1, 1);

    private async Task HomeCallAsync(Func<CancellationToken, Task<ClientModeStatus>> call)
    {
        HomeBusy = true;
        HomeMessage = "";
        await _homeCalls.WaitAsync().ConfigureAwait(false);
        try
        {
            var status = await Task.Run(() => call(CancellationToken.None)).ConfigureAwait(false);
            _ui.Post(() =>
            {
                _shell.ClientLink.Apply(status);
                if (status.Refused is not null)
                {
                    HomeMessage = _s.Get("Vm_HomeNeedsPair");
                    PairRequested?.Invoke();
                }
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => HomeMessage = _s.Get("Vm_NoHostTitle"));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => HomeMessage = ex.Message);
        }
        finally
        {
            _homeCalls.Release();
            _ui.Post(() => HomeBusy = false);
            // Whatever the answer was, the card shows what the host has.
            _ = _shell.ClientLink.RefreshAsync();
        }
    }

    private bool IsHomeApplyThread()
    {
        lock (_homeGate)
        {
            return _homeLoading && _applyThreadId == Environment.CurrentManagedThreadId;
        }
    }

    partial void OnModeIndexChanged(int value)
    {
        if (IsHomeApplyThread()) return;
        var decision = SettingsSelectionPolicy.DecideHomePcChoiceChange(_homeLoaded, _savedHomeMode, value, HomeModeValues);
        if (!decision.ShouldWrite) return;

        if (value == ModeHomePc && !HomePaired)
        {
            // Nothing to use yet: show the pairing dialog; the switch goes back until a PC is paired.
            lock (_homeGate) { _homeLoading = true; _applyThreadId = Environment.CurrentManagedThreadId; }
            ModeIndex = ModeThisPc;
            lock (_homeGate) { _homeLoading = false; _applyThreadId = 0; }
            PairRequested?.Invoke();
            return;
        }

        var chosenMode = decision.ValueToWrite;
        Func<CancellationToken, Task<ClientModeStatus>> send = ct => Host.SetClientModeAsync(chosenMode, ct);
        if (IgnoreOrQueue(nameof(ModeIndex), value, send)) return;
        _savedHomeMode = chosenMode;
        _ = HomeCallAsync(send);
    }

    partial void OnFallbackIndexChanged(int value)
    {
        if (IsHomeApplyThread()) return;
        var decision = SettingsSelectionPolicy.DecideHomePcChoiceChange(_homeLoaded, _savedHomeFallback, value, HomeFallbackValues);
        if (!decision.ShouldWrite) return;

        var chosenFallback = decision.ValueToWrite;
        Func<CancellationToken, Task<ClientModeStatus>> send = ct => Host.SetClientFallbackAsync(chosenFallback, ct);
        if (IgnoreOrQueue(nameof(FallbackIndex), value, send)) return;
        _savedHomeFallback = chosenFallback;
        _ = HomeCallAsync(send);
    }

    partial void OnRelayModeIndexChanged(int oldValue, int newValue)
    {
        OnPropertyChanged(nameof(ShowUseRelay));
        RelayChangedCore(newValue);
    }

    private void RelayChangedCore(int newValue)
    {
        if (IsHomeApplyThread()) return;
        var decision = SettingsSelectionPolicy.DecideHomePcChoiceChange(_homeLoaded, _savedHomeRelayMode, newValue, HomeRelayModeValues);
        if (!decision.ShouldWrite) return;

        var chosenRelayMode = decision.ValueToWrite;
        Func<CancellationToken, Task<ClientModeStatus>> send = ct => Host.SetRelayModeAsync(chosenRelayMode, ct);
        if (IgnoreOrQueue(nameof(RelayModeIndex), newValue, send)) return;
        _savedHomeRelayMode = chosenRelayMode;
        _ = HomeCallAsync(send);
    }

    partial void OnUseRelayChanged(bool value)
    {
        if (IsHomeApplyThread()) return;
        var decision = SettingsSelectionPolicy.DecideBoolChange(_homeLoaded, _savedHomeUseRelay, value);
        if (!decision.ShouldWrite) return;

        var chosenUseRelay = decision.ValueToWrite;
        Func<CancellationToken, Task<ClientModeStatus>> send = ct => Host.SetUseRelayAsync(chosenUseRelay, ct);
        if (IgnoreOrQueue(nameof(UseRelay), value, send)) return;
        _savedHomeUseRelay = chosenUseRelay;
        _ = HomeCallAsync(send);
    }

    private IHostControl Host => _shell.Host;

    /// <summary>Opens the pairing dialog (Pair a PC, or Change PC: the old PC is forgotten first).</summary>
    [RelayCommand]
    private void PairHomePc() => PairRequested?.Invoke();

    /// <summary>Forgets the paired PC after a question. Only this app's own pairing files go; models and downloads stay.</summary>
    [RelayCommand]
    private async Task UnpairAsync()
    {
        var ok = await _dialogs.ConfirmAsync(_s.Get("Vm_UnpairTitle"), _s.Format("Vm_UnpairBody", HomePcName),
            _s.Get("Vm_UnpairConfirm"), _s.Get("Vm_UnpairCancel")).ConfigureAwait(false);
        if (!ok) return;
        await HomeCallAsync(ct => Host.UnpairClientAsync(ct)).ConfigureAwait(false);
    }
}
