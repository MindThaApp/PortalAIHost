using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>The add dialog of the Works with page. The Windows implementation lives with the other dialogs.</summary>
public interface IBackendDialogs
{
    /// <summary>
    /// Asks for the app's name, address and optional key. The Add button is the approval; it only enables once the
    /// address has the right shape, and <see cref="BackendDraft.Error"/> (the host's last answer) is shown inside.
    /// False when cancelled.
    /// </summary>
    Task<bool> ShowAddAsync(BackendDraft draft);

    /// <summary>Asks for a pairing link (or address, port and code) to pair with another Portal AI Host.</summary>
    Task<bool> ShowPairPeerAsync(PeerHostDraft draft);
}

/// <summary>
/// "Works with": the main switch, the apps found on this PC, and the apps the user added with their models.
/// Nothing here scans in the background: the probe runs only when the user asks. An API key is passed straight to the
/// host and never kept in a property or a message.
/// </summary>
public sealed partial class WorksWithViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly IDialogService _dialogs;
    private readonly IBackendDialogs _backendDialogs;
    private List<BackendProbeResult> _probe = [];
    private List<BackendProfileSummary> _profiles = [];
    private bool _loading;

    public WorksWithViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings, IDialogService dialogs, IBackendDialogs backendDialogs)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _dialogs = dialogs;
        _backendDialogs = backendDialogs;
        _titleText = strings.Get("Vm_WwTitlePlain");
        _detectedNote = strings.Get("Vm_WwProbeIdle");
        ComfyUi = new ComfyUiViewModel(shell, ui, strings);
        A1111 = new A1111ViewModel(shell, ui, strings);
        RefreshPeerSectionState();
    }

    public ComfyUiViewModel ComfyUi { get; }

    public A1111ViewModel A1111 { get; }

    public ObservableCollection<BackendRowViewModel> Backends { get; } = [];

    public ObservableCollection<PeerHostRowViewModel> PeerHosts { get; } = [];

    public ObservableCollection<DetectedAppRow> Detected { get; } = [];

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _fallbackToLocal;
    [ObservableProperty] private bool _available = true;
    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private bool _probing;
    [ObservableProperty] private bool _hasMessage;
    [ObservableProperty] private bool _messageIsError;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _titleText;
    [ObservableProperty] private string _detectedNote;
    [ObservableProperty] private bool _isPairingPeer;
    [ObservableProperty] private PeerPairingState _peerSectionState = PeerPairingState.Unpaired;
    [ObservableProperty] private string _peerSectionStatusText = "";
    [ObservableProperty] private bool _peerSectionIsGood;
    [ObservableProperty] private bool _peerSectionNeedsAttention;
    [ObservableProperty] private bool _peerSectionIsError;
    [ObservableProperty] private bool _peerSectionIsQuiet = true;
    [ObservableProperty] private PeerPairingPrimaryAction _peerPrimaryAction = PeerPairingPrimaryAction.PairHost;
    [ObservableProperty] private string _peerPrimaryActionLabel = "";
    [ObservableProperty] private string _peerPrimaryActionTooltip = "";
    [ObservableProperty] private bool _peerPrimaryActionEnabled = true;

    private List<PeerHostSummary> _lastPeers = [];
    private string? _peerPairingError;

    /// <summary>True while the switch is off (shows what that means).</summary>
    public bool IsOff => !Enabled;

    /// <summary>The page body is drawn once the first answer is in.</summary>
    public bool IsReady => !IsLoading;

    /// <summary>The empty state: loaded, the host answers, and no app added yet.</summary>
    public bool ShowEmpty => !IsLoading && Available && Backends.Count == 0;

    public bool HasPeerHosts => PeerHosts.Count > 0;

    public bool ShowNoPeers => !IsLoading && Available && PeerHosts.Count == 0;

    public bool HasDetected => Detected.Count > 0;

    /// <summary>The line that says what to do (or that nothing answered) while no app is listed.</summary>
    public bool ShowDetectedNote => !HasDetected;

    public bool CanProbe => Available && !Probing;

    partial void OnEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(IsOff));
        if (_loading) return;
        _ = SetEnabledAsync(value);
    }

    partial void OnFallbackToLocalChanged(bool value)
    {
        if (_loading) return;
        _ = SetFallbackToLocalAsync(value);
    }

    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowNoPeers));
    }

    partial void OnAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowNoPeers));
        OnPropertyChanged(nameof(CanProbe));
        RefreshPeerSectionState();
    }

    partial void OnIsPairingPeerChanged(bool value) => RefreshPeerSectionState();

    partial void OnProbingChanged(bool value) => OnPropertyChanged(nameof(CanProbe));

    /// <summary>"1 model" or "3 models".</summary>
    internal static string CountText(IStrings s, int count) => count == 1 ? s.Get("Vm_WwModels1") : s.Format("Vm_WwModelsN", count);

    /// <summary>Reads the switch and the saved apps from the host (no network call to the apps themselves).</summary>
    public async Task LoadAsync()
    {
        try
        {
            Show(await _shell.Host.GetBackendsAsync().ConfigureAwait(false));
            ShowPeers(await _shell.Host.GetPeerHostsAsync().ConfigureAwait(false));
            await ComfyUi.LoadAsync().ConfigureAwait(false);
            await A1111.LoadAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                Available = false;
                IsLoading = false;
                Say(_s.Get("Vm_NoHostTitle"), true);
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                IsLoading = false;
                Say(ex.Message, true);
            });
        }
    }

    /// <summary>Looks at the known apps' own ports on this PC, once, because the user asked. Saves nothing.</summary>
    [RelayCommand]
    private async Task ProbeAsync()
    {
        if (!CanProbe) return;
        _ui.Post(() => Probing = true);
        try
        {
            var found = await _shell.Host.ProbeBackendsAsync().ConfigureAwait(false);
            _ui.Post(() =>
            {
                _probe = found.Results.Where(r => r.Found).ToList();
                DetectedNote = _s.Get(_probe.Count == 0 ? "Vm_WwProbeNone" : "Vm_WwProbeIdle");
                RebuildDetected();
                RebuildTitle();
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), true));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, true));
        }
        finally
        {
            _ui.Post(() => Probing = false);
        }
    }

    /// <summary>
    /// Adds an app that answered the probe, by its address (one app per address; two profiles can share a port).
    /// An app that wants a key opens the add dialog filled in, so the key can be typed.
    /// </summary>
    [RelayCommand]
    private async Task AddDetectedAsync(string? address)
    {
        var result = _probe.FirstOrDefault(r => string.Equals(r.Address, address, StringComparison.OrdinalIgnoreCase));
        if (result is null) return;
        if (result.Status == BackendStatuses.NeedsKey)
        {
            await AddWithDialogAsync(new BackendDraft { ProfileId = result.ProfileId, Name = result.Name, Address = result.Address }).ConfigureAwait(false);
            return;
        }

        try
        {
            Show(await _shell.Host.AddBackendAsync(new BackendAddCommand { ProfileId = result.ProfileId, Address = result.Address }).ConfigureAwait(false));
            _ui.Post(() => Say(_s.Format("Vm_WwAdded", result.Name), false));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), true));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, true));
        }
    }

    /// <summary>"Add manually": the dialog is the approval. If the host says no, the dialog opens again with its words.</summary>
    [RelayCommand]
    private Task AddManualAsync()
    {
        var generic = _profiles.FirstOrDefault(p => p.Ports.Count == 0)?.Id ?? "openai";
        return AddWithDialogAsync(new BackendDraft { ProfileId = generic });
    }

    private async Task AddWithDialogAsync(BackendDraft draft)
    {
        try
        {
            while (await _backendDialogs.ShowAddAsync(draft).ConfigureAwait(false))
            {
                if (draft.Problem(_s) is { } problem)
                {
                    draft.Error = problem;
                    continue;
                }

                try
                {
                    var command = draft.ToCommand();
                    Show(await _shell.Host.AddBackendAsync(command).ConfigureAwait(false));
                    var name = command.Name ?? NameOfProfile(draft.ProfileId);
                    _ui.Post(() => Say(_s.Format("Vm_WwAdded", name), false));
                    return;
                }
                catch (HostRequestException ex)
                {
                    draft.Error = ex.Message; // shown inside the dialog, which opens again
                }
                catch (HostUnavailableException)
                {
                    _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), true));
                    return;
                }
            }
        }
        finally
        {
            draft.Clear();
        }
    }

    private string NameOfProfile(string profileId) => _profiles.FirstOrDefault(p => p.Id == profileId)?.Name ?? profileId;

    private async Task SetEnabledAsync(bool on)
    {
        if (!await CallAsync(() => _shell.Host.SetBackendEnabledAsync(null, on)).ConfigureAwait(false)) await LoadAsync().ConfigureAwait(false);
    }

    private async Task SetFallbackToLocalAsync(bool on)
    {
        if (!await CallAsync(() => _shell.Host.SetBackendFallbackAsync(on)).ConfigureAwait(false)) await LoadAsync().ConfigureAwait(false);
    }

    internal async Task SetBackendEnabledAsync(BackendRowViewModel row, bool on)
    {
        if (!await CallAsync(() => _shell.Host.SetBackendEnabledAsync(row.Id, on)).ConfigureAwait(false)) await LoadAsync().ConfigureAwait(false);
    }

    /// <summary>Test: asks the app now and says what was found. Refresh models: the same check, a shorter answer.</summary>
    internal async Task TestAsync(BackendRowViewModel row)
    {
        var listing = await CheckAsync(row).ConfigureAwait(false);
        if (listing?.Backends.FirstOrDefault(b => b.Id == row.Id) is not { } b) return;
        _ui.Post(() => Say(b.Status == BackendStatuses.Running
            ? _s.Format("Vm_WwTestOk", b.Name, CountText(_s, b.Models.Count))
            : _s.Format("Vm_WwTestNot", b.Name, StatusWords(b.Status)), b.Status != BackendStatuses.Running));
    }

    internal async Task RefreshAsync(BackendRowViewModel row)
    {
        var listing = await CheckAsync(row).ConfigureAwait(false);
        if (listing?.Backends.FirstOrDefault(b => b.Id == row.Id) is not { } b) return;
        _ui.Post(() => Say(b.Status == BackendStatuses.Running
            ? _s.Format("Vm_WwRefreshed", b.Name, CountText(_s, b.Models.Count))
            : _s.Format("Vm_WwTestNot", b.Name, StatusWords(b.Status)), b.Status != BackendStatuses.Running));
    }

    private async Task<BackendListing?> CheckAsync(BackendRowViewModel row)
    {
        _ui.Post(() => row.Busy = true);
        try
        {
            BackendListing? result = null;
            await CallAsync(async () =>
            {
                var listing = await _shell.Host.RefreshBackendsAsync(row.Id).ConfigureAwait(false);
                result = listing;
                return listing;
            }).ConfigureAwait(false);
            return result;
        }
        finally
        {
            _ui.Post(() => row.Busy = false);
        }
    }

    private string StatusWords(string status) => _s.Get(status switch
    {
        BackendStatuses.NotRunning => "Vm_WwStatusNotRunning",
        BackendStatuses.Disabled => "Vm_WwStatusOff",
        BackendStatuses.NeedsKey => "Vm_WwStatusNeedsKey",
        BackendStatuses.Error => "Vm_WwStatusError",
        _ => "Vm_WwStatusUnknown",
    });

    /// <summary>Asks first, then forgets the connection. Nothing is deleted from the other app.</summary>
    internal async Task RemoveAsync(BackendRowViewModel row)
    {
        var name = row.Name;
        var sure = await _dialogs.ConfirmAsync(_s.Format("Vm_WwRemoveTitle", name), _s.Format("Vm_WwRemoveBody", name),
            _s.Get("Vm_WwRemoveConfirm"), _s.Get("Vm_Cancel")).ConfigureAwait(false);
        if (!sure) return;
        if (await CallAsync(() => _shell.Host.RemoveBackendAsync(row.Id)).ConfigureAwait(false)) _ui.Post(() => Say(_s.Format("Vm_WwRemoved", name), false));
    }

    /// <summary>Saves a key, or removes the saved one when <paramref name="key"/> is empty. The key stays in this call only.</summary>
    internal async Task SetKeyAsync(BackendRowViewModel row, string? key)
    {
        var remove = string.IsNullOrEmpty(key);
        if (!remove && key!.Trim().Length == 0) return;
        if (await CallAsync(() => _shell.Host.SetBackendKeyAsync(row.Id, remove ? null : key)).ConfigureAwait(false))
            _ui.Post(() => Say(_s.Format(remove ? "Vm_WwKeyRemovedMsg" : "Vm_WwKeySavedMsg", row.Name), false));
    }

    internal async Task SetModelFlagsAsync(BackendModelFlagsCommand command)
    {
        if (!await CallAsync(() => _shell.Host.SetBackendModelFlagsAsync(command)).ConfigureAwait(false)) await LoadAsync().ConfigureAwait(false);
    }

    /// <summary>Runs a host call that answers with the listing. False (with the reason shown) when it failed.</summary>
    private async Task<bool> CallAsync(Func<Task<BackendListing>> call)
    {
        try
        {
            Show(await call().ConfigureAwait(false));
            return true;
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), true));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, true));
        }

        return false;
    }

    private void Show(BackendListing listing) => _ui.Post(() =>
    {
        _loading = true;
        Available = true;
        Enabled = listing.Enabled;
        FallbackToLocal = listing.FallbackToLocal;
        _loading = false;
        _profiles = listing.Profiles;
        var kept = Backends.ToDictionary(b => b.Id);
        var next = new List<BackendRowViewModel>();
        foreach (var b in listing.Backends)
        {
            if (kept.TryGetValue(b.Id, out var row)) row.Apply(b);
            else row = new BackendRowViewModel(this, _s, b);
            next.Add(row);
        }

        if (!Backends.SequenceEqual(next))
        {
            Backends.Clear();
            foreach (var row in next) Backends.Add(row);
        }

        IsLoading = false;
        OnPropertyChanged(nameof(ShowEmpty));
        RebuildDetected();
        RebuildTitle();
    });

    private void RebuildDetected()
    {
        Detected.Clear();
        foreach (var r in _probe)
        {
            var added = r.AlreadyAdded || Backends.Any(b => string.Equals(b.Address, r.Address, StringComparison.OrdinalIgnoreCase));
            var status = added ? _s.Get("Vm_WwChipAdded")
                : r.Status == BackendStatuses.Running ? _s.Get("Vm_WwChipRunning")
                : r.Status == BackendStatuses.NeedsKey ? _s.Get("Vm_WwChipNeedsKey")
                : _s.Get("Vm_WwChipOther");
            Detected.Add(new DetectedAppRow(r.ProfileId, r.Name, r.Address, status, !added, _s.Format("Vm_WwAutoAdd", r.Name)));
        }

        OnPropertyChanged(nameof(HasDetected));
        OnPropertyChanged(nameof(ShowDetectedNote));
    }

    /// <summary>"Works with Ollama, LM Studio and Jan", from the apps added and the apps found. Plain "Works with" when there are none.</summary>
    private void RebuildTitle()
    {
        var names = new List<string>();
        // A server found without a fingerprint has no app name to show in the title.
        var generic = _profiles.FirstOrDefault(p => p.Ports.Count == 0)?.Id;
        foreach (var n in Backends.Select(b => b.Name).Concat(_probe.Where(r => r.ProfileId != generic).Select(r => r.Name)))
            if (n.Length > 0 && !names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
        TitleText = names.Count == 0 ? _s.Get("Vm_WwTitlePlain") : _s.Format("Vm_WwTitle", JoinNames(names));
    }

    private string JoinNames(List<string> names)
    {
        if (names.Count == 1) return names[0];
        var head = string.Join(_s.Get("Vm_WwListSeparator"), names.Take(names.Count - 1));
        return _s.Format("Vm_WwAnd", head, names[^1]);
    }

    private void Say(string text, bool error)
    {
        Message = text;
        MessageIsError = error;
        HasMessage = text.Length > 0;
    }

    [RelayCommand]
    private Task PeerPrimaryActionAsync() => PeerPrimaryAction switch
    {
        PeerPairingPrimaryAction.PairHost or PeerPairingPrimaryAction.PairAnother => PairPeerHostAsync(),
        PeerPairingPrimaryAction.RetryConnection or PeerPairingPrimaryAction.FixError => RetryPeerHostsAsync(),
        _ => Task.CompletedTask,
    };

    private async Task RetryPeerHostsAsync()
    {
        var targets = PeerHosts.Where(p => p.IsOn && p.State is PeerPairingState.Offline or PeerPairingState.Error or PeerPairingState.Pairing).ToList();
        if (targets.Count == 0)
        {
            await PairPeerHostAsync().ConfigureAwait(false);
            return;
        }

        foreach (var row in targets)
        {
            await TestPeerHostAsync(row).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private async Task PairPeerHostAsync()
    {
        var draft = new PeerHostDraft();
        try
        {
            while (await _backendDialogs.ShowPairPeerAsync(draft).ConfigureAwait(false))
            {
                if (draft.Problem(_s) is { } problem)
                {
                    draft.Error = problem;
                    continue;
                }

                _ui.Post(() =>
                {
                    _peerPairingError = null;
                    IsPairingPeer = true;
                });

                try
                {
                    var listing = await _shell.Host.PairPeerHostAsync(draft.ToCommand()).ConfigureAwait(false);
                    _ui.Post(() =>
                    {
                        _peerPairingError = null;
                        IsPairingPeer = false;
                    });
                    ShowPeers(listing);
                    var added = listing.Peers.LastOrDefault()?.Name ?? "";
                    _ui.Post(() => Say(_s.Format("Vm_WwPeerAdded", added), false));
                    return;
                }
                catch (HostRequestException ex)
                {
                    draft.Error = ex.Message;
                    _ui.Post(() =>
                    {
                        _peerPairingError = ex.Message;
                        IsPairingPeer = false;
                    });
                }
                catch (HostUnavailableException)
                {
                    _ui.Post(() =>
                    {
                        _peerPairingError = _s.Get("Vm_NoHostTitle");
                        IsPairingPeer = false;
                        Say(_s.Get("Vm_NoHostTitle"), true);
                    });
                    return;
                }
            }
        }
        finally
        {
            draft.Clear();
            _ui.Post(() => IsPairingPeer = false);
        }
    }

    internal async Task SetPeerHostEnabledAsync(PeerHostRowViewModel row, bool on)
    {
        if (!await CallPeersAsync(() => _shell.Host.SetPeerHostEnabledAsync(row.Id, on)).ConfigureAwait(false))
        {
            await LoadAsync().ConfigureAwait(false);
        }
    }

    internal async Task TestPeerHostAsync(PeerHostRowViewModel row)
    {
        _ui.Post(() => row.Busy = true);
        try
        {
            PeerHostListing? listing = null;
            await CallPeersAsync(async () =>
            {
                listing = await _shell.Host.TestPeerHostAsync(row.Id).ConfigureAwait(false);
                return listing;
            }).ConfigureAwait(false);

            if (listing?.Peers.FirstOrDefault(p => p.Id == row.Id) is not { } p) return;
            _ui.Post(() =>
            {
                if (p.Status == BackendStatuses.Running)
                {
                    var caps = row.CapabilitiesText.Length > 0 ? row.CapabilitiesText : _s.Get("Vm_WwStatusRunning");
                    Say(_s.Format("Vm_WwPeerTestOk", p.Name, caps), false);
                }
                else if (p.Status == BackendStatuses.NeedsKey)
                {
                    Say(_s.Format("Vm_WwPeerTestPending", p.Name), true);
                }
                else
                {
                    Say(_s.Format("Vm_WwPeerTestNot", p.Name, StatusWords(p.Status)), true);
                }
            });
        }
        finally
        {
            _ui.Post(() => row.Busy = false);
        }
    }

    internal async Task RemovePeerHostAsync(PeerHostRowViewModel row)
    {
        var name = row.Name;
        var sure = await _dialogs.ConfirmAsync(_s.Format("Vm_WwPeerRemoveTitle", name), _s.Format("Vm_WwPeerRemoveBody", name),
            _s.Get("Vm_WwPeerRemoveConfirm"), _s.Get("Vm_Cancel")).ConfigureAwait(false);
        if (!sure) return;
        if (await CallPeersAsync(() => _shell.Host.RemovePeerHostAsync(row.Id)).ConfigureAwait(false))
        {
            _ui.Post(() => Say(_s.Format("Vm_WwPeerRemoved", name), false));
        }
    }

    private async Task<bool> CallPeersAsync(Func<Task<PeerHostListing>> call)
    {
        try
        {
            ShowPeers(await call().ConfigureAwait(false));
            return true;
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), true));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, true));
        }

        return false;
    }

    private void ShowPeers(PeerHostListing listing) => _ui.Post(() =>
    {
        _lastPeers = listing.Peers.ToList();
        var kept = PeerHosts.ToDictionary(p => p.Id);
        var next = new List<PeerHostRowViewModel>();
        foreach (var p in listing.Peers)
        {
            if (kept.TryGetValue(p.Id, out var row)) row.Apply(p);
            else row = new PeerHostRowViewModel(this, _s, p);
            next.Add(row);
        }

        if (!PeerHosts.SequenceEqual(next))
        {
            PeerHosts.Clear();
            foreach (var row in next) PeerHosts.Add(row);
        }

        OnPropertyChanged(nameof(HasPeerHosts));
        OnPropertyChanged(nameof(ShowNoPeers));
        RefreshPeerSectionState();
    });

    private void RefreshPeerSectionState()
    {
        var eval = PeerPairingStateModel.EvaluateSection(_lastPeers, IsPairingPeer, Available, _peerPairingError, _s);
        PeerSectionState = eval.State;
        PeerSectionStatusText = eval.StatusText;
        PeerSectionIsGood = eval.StatusIsGood;
        PeerSectionNeedsAttention = eval.StatusNeedsAttention;
        PeerSectionIsError = eval.StatusIsError;
        PeerSectionIsQuiet = eval.StatusIsQuiet;
        PeerPrimaryAction = eval.PrimaryAction;
        PeerPrimaryActionLabel = eval.PrimaryActionLabel;
        PeerPrimaryActionTooltip = eval.PrimaryActionTooltip;
        PeerPrimaryActionEnabled = eval.PrimaryActionEnabled;
    }
}
