using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.HomeLab;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One service card: name, muted address, state as a dot plus text, and a tooltip with the detail.</summary>
public sealed partial class HomeLabCardViewModel : ObservableObject
{
    public HomeLabCardViewModel(HomeLabServiceStatusInfo status, IStrings strings, Func<DateTimeOffset> now)
    {
        Id = status.Service.Id;
        Update(status, strings, now);
    }

    public string Id { get; }

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _addressText = "";
    [ObservableProperty] private string _stateText = "";
    [ObservableProperty] private string _lastCheckText = "";
    [ObservableProperty] private string _tooltip = "";
    [ObservableProperty] private string _automationName = "";
    [ObservableProperty] private string _state = "unknown";

    public bool IsUp => State == "up";
    public bool IsSlow => State == "slow";
    public bool IsDown => State == "down";
    public bool IsOther => !IsUp && !IsSlow && !IsDown;

    partial void OnStateChanged(string value)
    {
        OnPropertyChanged(nameof(IsUp));
        OnPropertyChanged(nameof(IsSlow));
        OnPropertyChanged(nameof(IsDown));
        OnPropertyChanged(nameof(IsOther));
    }

    public void Update(HomeLabServiceStatusInfo s, IStrings strings, Func<DateTimeOffset> now)
    {
        Name = s.Service.Name;
        AddressText = HomeLabViewModel.AddressLine(s.Service);
        State = s.State;
        StateText = strings.Get(HomeLabViewModel.StateKey(s.State));
        LastCheckText = s.LastCheck is { } at
            ? strings.Format("Vm_HomeLabLastCheck", at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture))
            : "";
        var lines = new List<string> { StateText };
        if (s.State == "down")
        {
            lines.Add(strings.Get("Vm_HomeLabDownCalm"));
        }

        if (s.RoundTripMs is { } ms)
        {
            lines.Add(strings.Format("Vm_HomeLabRoundTrip", ms.ToString(CultureInfo.CurrentCulture)));
        }

        if (s.LastCheck is { } checkedAt)
        {
            lines.Add(strings.Format("Vm_HomeLabLastCheck", checkedAt.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)));
        }

        if (s.LastUp is { } up && s.State != "up")
        {
            lines.Add(strings.Format("Vm_HomeLabLastUp", up.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)));
        }

        Tooltip = string.Join(Environment.NewLine, lines);
        AutomationName = strings.Format("Vm_HomeLabCardAutomation", s.Service.Name, StateText);
    }
}

/// <summary>A group of cards (a label only).</summary>
public sealed class HomeLabGroupViewModel(string name, ObservableCollection<HomeLabCardViewModel> cards)
{
    public string Name { get; } = name;

    public ObservableCollection<HomeLabCardViewModel> Cards { get; } = cards;
}

/// <summary>The fields of the add/edit flyout.</summary>
public sealed partial class HomeLabDraft : ObservableObject
{
    public static readonly string[] Probes = [HomeLabProbeKinds.Http, HomeLabProbeKinds.Tcp, HomeLabProbeKinds.Ping];

    public string Id { get; set; } = "";
    public bool IsNew { get; set; } = true;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _group = "";
    [ObservableProperty] private int _probeIndex;
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _portText = "";
    [ObservableProperty] private string _expectText = "";
    [ObservableProperty] private bool _outsideHome;

    /// <summary>The port box is used by tcp, and by ping as the fallback.</summary>
    public bool ShowPort => ProbeIndex != 0;

    /// <summary>The expected text is used by http only.</summary>
    public bool ShowExpectText => ProbeIndex == 0;

    partial void OnProbeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(ShowPort));
        OnPropertyChanged(nameof(ShowExpectText));
    }
}

/// <summary>"HomeLab": a read-only status board of the services the owner runs at home.</summary>
public sealed partial class HomeLabViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly IDialogService _dialogs;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<string> _newId;
    private List<HomeLabServiceStatusInfo> _services = [];
    private string _signature = "";
    private bool _hostUnavailable;
    private bool _fileRejected;
    private bool _loadFailed;

    public HomeLabViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings, IDialogService dialogs,
        Func<DateTimeOffset>? now = null, Func<string>? newId = null)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _dialogs = dialogs;
        _now = now ?? (() => DateTimeOffset.Now);
        _newId = newId ?? (() => Guid.NewGuid().ToString("N")[..12]);
        RefreshState();
    }

    public ObservableCollection<HomeLabGroupViewModel> Groups { get; } = [];

    public HomeLabDraft Draft { get; private set; } = new();

    [ObservableProperty] private string _summaryLine = "";
    [ObservableProperty] private string _errorLine = "";
    [ObservableProperty] private string _draftError = "";
    [ObservableProperty] private bool _hasServices;
    [ObservableProperty] private bool _isChecking;
    [ObservableProperty] private HomeLabPageStatus _pageStatus = HomeLabStateModel.Evaluate(false, false, false, false, false);

    public HomeLabPageState PageState => PageStatus.State;
    public bool CanAdd => PageStatus.CanAdd;
    public bool CanCheckNow => PageStatus.CanCheckNow;
    public bool ShowCheckNow => PageStatus.ShowCheckNow;
    public bool ShowRetry => PageStatus.ShowRetry;
    public bool ShowGroups => PageStatus.ShowGroups;
    public bool ShowEmpty => PageStatus.ShowEmpty && !HasError;
    public bool HasError => ErrorLine.Length > 0;
    public bool HasDraftError => DraftError.Length > 0;

    partial void OnHasServicesChanged(bool value) => RefreshState();

    partial void OnIsCheckingChanged(bool value) => RefreshState();

    partial void OnErrorLineChanged(string value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    partial void OnDraftErrorChanged(string value) => OnPropertyChanged(nameof(HasDraftError));

    partial void OnPageStatusChanged(HomeLabPageStatus value)
    {
        OnPropertyChanged(nameof(PageState));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(CanCheckNow));
        OnPropertyChanged(nameof(ShowCheckNow));
        OnPropertyChanged(nameof(ShowRetry));
        OnPropertyChanged(nameof(ShowGroups));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    private void RefreshState() =>
        PageStatus = HomeLabStateModel.Evaluate(_hostUnavailable, _fileRejected, _loadFailed, HasServices, IsChecking);

    public static string StateKey(string state) => state switch
    {
        "up" => "Vm_HomeLabStateUp",
        "slow" => "Vm_HomeLabStateSlow",
        "down" => "Vm_HomeLabStateDown",
        "paused" => "Vm_HomeLabStatePaused",
        _ => "Vm_HomeLabStateUnknown",
    };

    public static string AddressLine(HomeLabServiceInfo s) =>
        s.Probe == HomeLabProbeKinds.Http || s.Port is null ? s.Address : $"{s.Address}:{s.Port}";

    private static int Rank(string state) => state switch
    {
        "down" => 0,
        "slow" => 1,
        "unknown" => 2,
        "paused" => 3,
        _ => 4,
    };

    /// <summary>Reads the list and the last known states from the host.</summary>
    public async Task LoadAsync()
    {
        try
        {
            Show(await _shell.Host.GetHomeLabAsync().ConfigureAwait(false));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                _hostUnavailable = true;
                _fileRejected = false;
                _loadFailed = false;
                RefreshState();
                ErrorLine = _s.Get(PageStatus.StatusKey);
            });
        }
        catch (HostRequestException)
        {
            _ui.Post(() =>
            {
                _hostUnavailable = false;
                _fileRejected = false;
                _loadFailed = true;
                RefreshState();
                ErrorLine = _s.Get(PageStatus.StatusKey);
            });
        }
    }

    /// <summary>Primary action in error states: tries loading the HomeLab list again.</summary>
    [RelayCommand]
    private Task RetryAsync() => LoadAsync();

    /// <summary>The "Check now" button.</summary>
    [RelayCommand]
    private async Task CheckNowAsync()
    {
        if (!CanCheckNow) return;
        _ui.Post(() => IsChecking = true);
        try
        {
            Show(await _shell.Host.ProbeHomeLabNowAsync().ConfigureAwait(false));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                _hostUnavailable = true;
                _fileRejected = false;
                _loadFailed = false;
                RefreshState();
                ErrorLine = _s.Get(PageStatus.StatusKey);
            });
        }
        catch (HostRequestException)
        {
            _ui.Post(() =>
            {
                _hostUnavailable = false;
                _fileRejected = false;
                _loadFailed = true;
                RefreshState();
                ErrorLine = _s.Get(PageStatus.StatusKey);
            });
        }
        finally
        {
            _ui.Post(() => IsChecking = false);
        }
    }

    /// <summary>Shows a listing. Cards that are already there are updated in place, so focus and scroll stay.</summary>
    public void Show(HomeLabListing listing)
    {
        _ui.Post(() =>
        {
            _services = listing.Services.ToList();
            _hostUnavailable = false;
            _loadFailed = false;
            _fileRejected = listing.LoadError is { Length: > 0 };
            HasServices = _services.Count > 0;
            RefreshState();
            ErrorLine = _fileRejected ? _s.Get(PageStatus.StatusKey) : "";
            var order = _services
                .Select((s, i) => (s, i))
                .GroupBy(t => GroupName(t.s.Service))
                .Select(g => (Name: g.Key, Items: g.OrderBy(t => t.i).Select(t => t.s).ToList(),
                    Worst: g.Min(t => Rank(t.s.State)), First: g.Min(t => t.i)))
                .OrderBy(g => g.Worst)
                .ThenBy(g => g.First)
                .ToList();
            var signature = string.Join("|", order.Select(g => g.Name + ":" + string.Join(",", g.Items.Select(i => i.Service.Id))));
            if (signature == _signature)
            {
                var byId = _services.ToDictionary(s => s.Service.Id, StringComparer.Ordinal);
                foreach (var card in Groups.SelectMany(g => g.Cards))
                {
                    card.Update(byId[card.Id], _s, _now);
                }
            }
            else
            {
                Groups.Clear();
                foreach (var g in order)
                {
                    Groups.Add(new HomeLabGroupViewModel(g.Name,
                        new ObservableCollection<HomeLabCardViewModel>(g.Items.Select(i => new HomeLabCardViewModel(i, _s, _now)))));
                }

                _signature = signature;
            }

            SummaryLine = Summary(_services);
        });
    }

    private string GroupName(HomeLabServiceInfo s) => string.IsNullOrWhiteSpace(s.Group) ? _s.Get("Vm_HomeLabGroupOther") : s.Group.Trim();

    private string Summary(IReadOnlyList<HomeLabServiceStatusInfo> list)
    {
        if (list.Count == 0)
        {
            return "";
        }

        if (list.All(s => s.State == "paused"))
        {
            return _s.Get("Vm_HomeLabSummaryPaused");
        }

        if (list.All(s => s.State == "unknown"))
        {
            return _s.Get("Vm_HomeLabSummaryChecking");
        }

        var up = list.Count(s => s.State is "up" or "slow");
        var down = list.Count(s => s.State == "down");
        var line = _s.Format("Vm_HomeLabSummary", up, list.Count);
        return down > 0 ? line + " " + _s.Format("Vm_HomeLabSummaryDown", down) : line;
    }

    // ----- the add/edit flyout -----

    public void BeginAdd()
    {
        Draft = new HomeLabDraft { Id = _newId(), IsNew = true };
        DraftError = "";
        OnPropertyChanged(nameof(Draft));
    }

    public bool BeginEdit(string id)
    {
        var s = _services.FirstOrDefault(x => x.Service.Id == id)?.Service;
        if (s is null)
        {
            return false;
        }

        Draft = new HomeLabDraft
        {
            Id = s.Id,
            IsNew = false,
            Name = s.Name,
            Group = s.Group,
            ProbeIndex = Math.Max(0, Array.IndexOf(HomeLabDraft.Probes, s.Probe)),
            Address = s.Address,
            PortText = s.Port?.ToString(CultureInfo.InvariantCulture) ?? "",
            ExpectText = s.ExpectText ?? "",
            OutsideHome = s.OutsideHome,
        };
        DraftError = "";
        OnPropertyChanged(nameof(Draft));
        return true;
    }

    /// <summary>Checks the draft with the same rules the host uses and says what is wrong in the person's language.</summary>
    public string? CheckDraft(out HomeLabServiceInfo info)
    {
        info = ToInfo(Draft, out var portOk);
        if (!portOk)
        {
            return _s.Get("Vm_HomeLabProblemBadPort");
        }

        try
        {
            new HomeLabService
            {
                Id = info.Id, Name = info.Name, Group = info.Group, Probe = info.Probe, Address = info.Address,
                Port = info.Port, ExpectText = info.ExpectText, OutsideHome = info.OutsideHome,
            }.Validate();
            return null;
        }
        catch (HomeLabException ex)
        {
            return _s.Get(ex.Problem switch
            {
                HomeLabProblem.NoName => "Vm_HomeLabProblemNoName",
                HomeLabProblem.GroupTooLong => "Vm_HomeLabProblemOther",
                HomeLabProblem.NoAddress => "Vm_HomeLabProblemNoAddress",
                HomeLabProblem.BadPort => "Vm_HomeLabProblemBadPort",
                HomeLabProblem.PortRequired => "Vm_HomeLabProblemBadPort",
                HomeLabProblem.BadHost => "Vm_HomeLabProblemBadAddress",
                HomeLabProblem.SecretInAddress or HomeLabProblem.SecretField => "Vm_HomeLabProblemSecret",
                HomeLabProblem.NotHome => "Vm_HomeLabProblemNotHome",
                _ => "Vm_HomeLabProblemOther",
            });
        }
    }

    private static HomeLabServiceInfo ToInfo(HomeLabDraft d, out bool portOk)
    {
        portOk = true;
        int? port = null;
        var text = d.PortText.Trim();
        if (text.Length > 0)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var p))
            {
                port = p;
            }
            else
            {
                portOk = false;
            }
        }

        var probe = HomeLabDraft.Probes[Math.Clamp(d.ProbeIndex, 0, HomeLabDraft.Probes.Length - 1)];
        return new HomeLabServiceInfo
        {
            Id = d.Id,
            Name = d.Name.Trim(),
            Group = d.Group.Trim(),
            Probe = probe,
            Address = d.Address.Trim(),
            Port = probe == HomeLabProbeKinds.Http ? null : port,
            ExpectText = probe == HomeLabProbeKinds.Http && d.ExpectText.Length > 0 ? d.ExpectText : null,
            OutsideHome = d.OutsideHome,
        };
    }

    /// <summary>Saves the draft. True when it was saved (the flyout may close); false with <see cref="DraftError"/> set.</summary>
    public async Task<bool> SaveDraftAsync()
    {
        if (CheckDraft(out var info) is { } problem)
        {
            DraftError = problem;
            return false;
        }

        var list = _services.Select(s => s.Service).ToList();
        var at = list.FindIndex(s => s.Id == info.Id);
        if (at >= 0)
        {
            list[at] = info;
        }
        else
        {
            list.Add(info);
        }

        return await SaveListAsync(list, forDraft: true).ConfigureAwait(false);
    }

    /// <summary>Removes the service being edited, after asking. False when the person said no or it failed.</summary>
    public async Task<bool> DeleteDraftAsync() => await RemoveAsync(Draft.Id, forDraft: true).ConfigureAwait(false);

    /// <summary>Removes one service after asking (the Delete key on a card).</summary>
    public async Task<bool> RemoveAsync(string id, bool forDraft = false)
    {
        var target = _services.FirstOrDefault(s => s.Service.Id == id);
        if (target is null)
        {
            return false;
        }

        var yes = await _dialogs.ConfirmAsync(
            _s.Format("Vm_HomeLabRemoveTitle", target.Service.Name),
            _s.Get("Vm_HomeLabRemoveBody"),
            _s.Get("Vm_HomeLabRemoveConfirm"),
            _s.Get("Vm_HomeLabRemoveCancel")).ConfigureAwait(false);
        if (!yes)
        {
            return false;
        }

        return await SaveListAsync(_services.Where(s => s.Service.Id != id).Select(s => s.Service).ToList(), forDraft).ConfigureAwait(false);
    }

    /// <summary>Moves a service one place earlier (-1) or later (+1) in the list. Keyboard: Alt+Up and Alt+Down.</summary>
    public async Task<bool> MoveAsync(string id, int delta)
    {
        var list = _services.Select(s => s.Service).ToList();
        var from = list.FindIndex(s => s.Id == id);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= list.Count)
        {
            return false;
        }

        (list[from], list[to]) = (list[to], list[from]);
        return await SaveListAsync(list, forDraft: false).ConfigureAwait(false);
    }

    private async Task<bool> SaveListAsync(List<HomeLabServiceInfo> list, bool forDraft)
    {
        try
        {
            Show(await _shell.Host.SaveHomeLabAsync(list).ConfigureAwait(false));
            return true;
        }
        catch (HostUnavailableException)
        {
            Fail(forDraft, _s.Get("Vm_NoHostTitle"));
        }
        catch (HostRequestException)
        {
            Fail(forDraft, _s.Get("Vm_HomeLabSaveFailed"));
        }

        return false;
    }

    private void Fail(bool forDraft, string text) => _ui.Post(() =>
    {
        if (forDraft)
        {
            DraftError = text;
        }
        else
        {
            ErrorLine = text;
        }
    });
}
