using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One search result as the list shows it, with the text a screen reader reads.</summary>
public sealed record SettingsSearchResult(SettingsSearchHit Hit, string Title, string PageTitle, string AutomationName);

/// <summary>One status card of the Settings home: where it leads, its title, its live sentence and its marks.</summary>
public sealed partial class SettingsCardViewModel : ObservableObject
{
    public SettingsCardViewModel(string page, string glyph, string title)
    {
        Page = page;
        Glyph = glyph;
        Title = title;
        _sentence = SettingsCardText.Placeholder;
        _automationName = title;
        _automationHelp = SettingsCardText.Placeholder;
    }

    /// <summary>The topic page this card opens.</summary>
    public string Page { get; }

    public string Glyph { get; }

    public string Title { get; }

    /// <summary>The release this topic arrived in while it is new, else null. The card shows a "New" tag for it.</summary>
    public string? NewSince => NewBadgeRule.SinceForPage(Page);

    /// <summary>True while the "New" tag shows on this card.</summary>
    public bool IsNew => NewBadgeRule.IsNew(NewSince);

    [ObservableProperty] private string _sentence;
    [ObservableProperty] private bool _isPlaceholder = true;
    [ObservableProperty] private string _pill = "";
    [ObservableProperty] private string _pillGlyph = "";
    [ObservableProperty] private bool _hasPill;
    [ObservableProperty] private bool _changed;
    [ObservableProperty] private string _changedText = "";
    [ObservableProperty] private string _automationName;
    [ObservableProperty] private string _automationHelp;
}

/// <summary>
/// The live Settings home ("Your AI at a glance"). It shows placeholders first and reads the Host off the window thread;
/// the answers come back through the dispatcher. It reads on page show, when a setting it shows changes, and when the
/// Host reports a change of devices or status. There is no timer.
/// </summary>
public sealed partial class SettingsHomeViewModel : ObservableObject, IDisposable
{
    private const string TickGlyph = "\uE73E";
    private const string PauseGlyph = "\uE769";

    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly SettingsViewModel _settings;
    private readonly HashSet<string> _watched;
    private readonly SettingsSearch _search;
    private SettingsFacts _hostFacts = new();
    private string _lastStatusKey = "";
    private bool _recomputeQueued;
    private bool _disposed;
    private int _generation;

    public SettingsHomeViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings, SettingsViewModel settings)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _settings = settings;
        _search = new SettingsSearch(strings);
        foreach (var page in SettingsSections.Pages)
            Cards.Add(new SettingsCardViewModel(page, GlyphFor(page), strings.Get(SettingsSearchIndex.PageTitleUid(page) + "/Text")));
        _watched = new HashSet<string>(SettingsViewModel.RestorablePages.SelectMany(p => settings.InspectRestore(p).Select(i => i.Property)))
        {
            nameof(SettingsViewModel.Available), nameof(SettingsViewModel.HomePaired), nameof(SettingsViewModel.HomePcName),
            nameof(SettingsViewModel.PresetChoices), nameof(SettingsViewModel.MemoryGb), nameof(SettingsViewModel.EaseOffFullscreen),
            nameof(SettingsViewModel.CrashReportsReadFailed),
        };
        settings.PropertyChanged += OnSettingsChanged;
        shell.Host.RemoteChanged += OnRemoteChanged;
        shell.SnapshotChanged += OnSnapshotChanged;
        _lastStatusKey = StatusKey();
        Recompute();
    }

    public ObservableCollection<SettingsCardViewModel> Cards { get; } = [];

    /// <summary>True when the Host did not answer: the page says so and offers Try again.</summary>
    [ObservableProperty] private bool _unreachable;

    public string UnreachableTitle => _s.Get("Vm_Home_Unreachable");

    public string UnreachableDetail => _s.Get("Vm_Home_UnreachableDetail");

    /// <summary>A short line a screen reader announces after a search or a reload ("3 results").</summary>
    [ObservableProperty] private string _announcement = "";

    public SettingsCardViewModel Card(string page) => Cards.First(c => c.Page == page);

    public SettingsCardViewModel AiCard => Card(SettingsSections.Ai);
    public SettingsCardViewModel SpeedCard => Card(SettingsSections.Speed);
    public SettingsCardViewModel ModelsCard => Card(SettingsSections.Models);
    public SettingsCardViewModel WorksWithCard => Card(SettingsSections.WorksWith);
    public SettingsCardViewModel DevicesCard => Card(SettingsSections.Devices);
    public SettingsCardViewModel LookCard => Card(SettingsSections.Look);
    public SettingsCardViewModel PrivacyCard => Card(SettingsSections.Privacy);
    public SettingsCardViewModel ToolsCard => Card(SettingsSections.Tools);

    /// <summary>Finds settings by the words typed, in the current language, and announces how many were found.</summary>
    public IReadOnlyList<SettingsSearchResult> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            Announcement = "";
            return [];
        }

        var hits = _search.Find(query);
        AnnounceResults(hits.Count, query.Trim());
        return [.. hits.Select(h => new SettingsSearchResult(h, h.Title, h.PageTitle, _s.Format("Vm_Search_ResultName", h.Title, h.PageTitle)))];
    }

    public void Dispose()
    {
        _disposed = true;
        _settings.PropertyChanged -= OnSettingsChanged;
        _shell.Host.RemoteChanged -= OnRemoteChanged;
        _shell.SnapshotChanged -= OnSnapshotChanged;
    }

    private static string GlyphFor(string page) => page switch
    {
        SettingsSections.Ai => "\uE7F4",
        SettingsSections.Speed => "\uE9D9",
        SettingsSections.Models => "\uE8B7",
        SettingsSections.WorksWith => "\uE71B",
        SettingsSections.Devices => "\uE772",
        SettingsSections.Look => "\uE790",
        SettingsSections.Privacy => "\uE72E",
        _ => "\uE943",
    };

    private void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is { } name && _watched.Contains(name)) QueueRecompute();
        if (e.PropertyName == nameof(SettingsViewModel.RemoteEnabled) && _settings.Available) _ = RefreshAsync();
    }

    private void OnRemoteChanged() => _ = RefreshAsync();

    // The status changes often; the card only cares about the chat model and the home PC, so only a change of those redraws it.
    private void OnSnapshotChanged()
    {
        var key = StatusKey();
        if (key == _lastStatusKey) return;
        _lastStatusKey = key;
        QueueRecompute();
    }

    private string StatusKey()
    {
        var snap = _shell.Snapshot;
        var chat = snap.Status is { } st && st.Models.TryGetValue(ModelKinds.Chat, out var m) ? m : null;
        return $"{snap.Connected}|{snap.Status?.Mode}|{snap.Status?.Remote?.Name}|{chat?.State}|{chat?.DisplayName}";
    }

    /// <summary>
    /// Reads what only the Host knows (models, devices, tool access, apps it works with). Runs off the window thread;
    /// the answers are applied through the dispatcher. A host that is not running turns on the "Can't reach the Host" state.
    /// </summary>
    public async Task RefreshAsync()
    {
        var generation = Interlocked.Increment(ref _generation);
        var host = _shell.Host;
        SettingsFacts read = new() { Host = HostReach.Reachable };
        try
        {
            var models = await Try(() => host.ListModelsAsync()).ConfigureAwait(false);
            var remote = await Try(() => host.GetRemoteAsync()).ConfigureAwait(false);
            var tools = await Try(() => host.GetToolAccessAsync()).ConfigureAwait(false);
            var apps = await Try(() => host.GetBackendsAsync()).ConfigureAwait(false);
            read = read with
            {
                ModelCount = models?.Models.Count(m => m.Installed),
                ModelBytes = (models?.ModelsBytes ?? 0) + (models?.LinkedModelsBytes ?? 0),
                ModelFolder = models?.StorageFolder,
                RemoteEnabled = remote?.Enabled,
                DeviceCount = remote?.Devices.Count ?? 0,
                ToolsEnabled = tools?.Enabled,
                ToolCount = tools?.Tokens.Count(t => !t.Revoked && !t.Expired) ?? 0,
                WorksWithEnabled = apps?.Enabled,
                WorksWithNames = apps is null ? [] : [.. apps.Backends.Where(b => b.Enabled).Select(b => b.Name)],
            };
        }
        catch (HostUnavailableException)
        {
            read = new SettingsFacts { Host = HostReach.Unreachable };
        }

        _ui.Post(() =>
        {
            if (_disposed || generation != _generation) return;
            _hostFacts = read;
            Unreachable = read.Host == HostReach.Unreachable;
            Recompute();
            OnPropertyChanged(nameof(UnreachableTitle));
            OnPropertyChanged(nameof(UnreachableDetail));
        });
    }

    // One answer that fails with a plain host refusal leaves that card's value unread; only "not running" stops the rest.
    private static async Task<T?> Try<T>(Func<Task<T>> read) where T : class
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (HostRequestException)
        {
            return null;
        }
    }

    /// <summary>Asks the Host again after "Try again".</summary>
    [RelayCommand]
    private async Task RetryAsync()
    {
        await _settings.LoadAsync().ConfigureAwait(false);
        await RefreshAsync().ConfigureAwait(false);
    }

    private void QueueRecompute()
    {
        if (_recomputeQueued) return;
        _recomputeQueued = true;
        _ui.Post(() =>
        {
            _recomputeQueued = false;
            if (!_disposed) Recompute();
        });
    }

    /// <summary>Rebuilds every card from the facts held now. Cheap: no Host call, no wait.</summary>
    public void Recompute()
    {
        var facts = CurrentFacts();
        foreach (var card in Cards)
        {
            var text = SettingsCardText.For(card.Page, facts, _s);
            card.Sentence = text.Sentence;
            card.IsPlaceholder = text.IsPlaceholder;
            card.Pill = text.Pill ?? "";
            card.HasPill = text.Pill is not null;
            card.PillGlyph = text.Kind switch { PillKind.On => TickGlyph, PillKind.Off => PauseGlyph, _ => "" };
            card.Changed = _settings.Available && SettingsViewModel.RestorablePages.Contains(card.Page) && _settings.InspectRestore(card.Page).Any(i => !i.IsDefault);
            card.ChangedText = card.Changed ? _s.Get("Vm_Home_Changed") : "";
            card.AutomationName = card.IsNew ? _s.Format("Vm_NewBadgeName", card.Title) : card.Title;
            card.AutomationHelp = card.Changed ? text.Sentence + " " + _s.Get("Vm_Home_ChangedHelp") : text.Sentence;
        }
    }

    private SettingsFacts CurrentFacts()
    {
        var snap = _shell.Snapshot;
        var chat = snap.Status is { } st && st.Models.TryGetValue(ModelKinds.Chat, out var m) ? m : null;
        var loaded = chat is { State: ModelStates.Loaded } c ? c.DisplayName : null;
        var preset = _settings.PresetChoices.Count > 0 ? _settings.PresetChoices[Math.Clamp(_settings.PresetIndex, 0, _settings.PresetChoices.Count - 1)] : null;
        return _hostFacts with
        {
            HostRunning = snap.Connected && snap.Status is not null ? true : (_hostFacts.Host == HostReach.Reachable ? false : null),
            LoadedModel = loaded,
            HomePcName = snap.Status is { Mode: "client", Remote: { Name.Length: > 0 } r } ? r.Name : null,
            PresetName = _settings.Available ? preset : null,
            MemoryGb = _settings.Available ? _settings.MemoryGb : null,
            EaseOffForGames = _settings.EaseOffFullscreen,
            ThemeIndex = _settings.ThemeIndex,
            MaterialIndex = _settings.MaterialIndex,
            CrashReports = _settings.SendCrashReports,
            CrashReportsReadFailed = _settings.CrashReportsReadFailed,
            RemoteEnabled = _hostFacts.RemoteEnabled ?? (_settings.Available && _hostFacts.Host == HostReach.Reachable ? _settings.RemoteEnabled : null),
        };
    }

    /// <summary>Says how many results a search found, for the live region.</summary>
    public void AnnounceResults(int count, string query) =>
        Announcement = count == 0 ? _s.Format("Vm_Search_NoMatch", query) : count == 1 ? _s.Get("Vm_Search_Count1") : _s.Format("Vm_Search_CountN", count);
}
