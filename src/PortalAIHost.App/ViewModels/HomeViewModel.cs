using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Home page. Three situations: the host is not running, no model is installed yet (a guided panel with the
/// recommended model and a download button), and a model is installed (a status card).
/// </summary>
public sealed partial class HomeViewModel : ObservableObject, IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly Func<(bool PausedForGpu, IReadOnlyList<string> Titles)>? _eventsFeedSource;
    private readonly Dictionary<string, (string State, long Done, long Total)> _activeDownloads = new(StringComparer.Ordinal);
    private readonly SuiteAppService _suiteApps;
    private readonly LanNetworkMonitor? _networkMonitor;
    private CatalogueModelSummary? _rec;
    private int _loadVersion;
    private bool _loaded;
    private int _eventsFeedBusy;

    public HomeViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings,
        Func<(bool PausedForGpu, IReadOnlyList<string> Titles)>? eventsFeedSource = null,
        SuiteAppService? suiteApps = null,
        LanNetworkMonitor? networkMonitor = null)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _eventsFeedSource = eventsFeedSource;
        _suiteApps = suiteApps ?? SuiteAppService.CreateNoOp();
        _networkMonitor = networkMonitor;
        Live = new LiveViewModel(shell.Host, ui, strings);
        Health = new HealthViewModel(shell.Host, ui, strings);
        _shell.SnapshotChanged += OnSnapshot;
        Link.PropertyChanged += OnLinkChanged;
        _shell.ClientsChanged += OnClientsChanged;
        _shell.Host.DownloadProgress += OnProgress;
        _shell.State.ModelProfilesChanged += OnProfilesChanged;
        _suiteApps.StateChanged += OnSuiteAppsChanged;
        if (_networkMonitor is not null)
        {
            _networkMonitor.NetworkChanged += OnNetworkStatusChanged;
        }
        _shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ShellViewModel.Starting) or nameof(ShellViewModel.Connecting) or nameof(ShellViewModel.StartMessage)) Update();
        };
        Update();
        RefreshCompanionApps();
    }

    /// <summary>The link to the home PC: the status card, and which local-model blocks stay hidden in client mode.</summary>
    public ClientLinkViewModel Link => _shell.ClientLink;

    /// <summary>For the device notice line.</summary>
    public ShellViewModel Shell => _shell;

    private void OnLinkChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ClientLinkViewModel.HideLocalModel) or nameof(ClientLinkViewModel.IsClientMode)) Update();
    }

    /// <summary>Live activity, meters, Unload and Load, and the Today list.</summary>
    public LiveViewModel Live { get; }

    /// <summary>The "All good" / "N things need attention" card.</summary>
    public HealthViewModel Health { get; }

    // Which block is on screen (derived from HomeStateModel).
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTryIt))]
    private HomePageStatus _pageStatus = HomeStateModel.Evaluate(
        hostConnected: false,
        hostStarting: false,
        hideLocalModel: false,
        hasInstalledChatModel: false,
        loadingCatalogue: true,
        catalogueUnavailable: false,
        hasRecommendation: false);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTryIt))]
    private bool _noHost;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCompanionCard))]
    private bool _showOnboarding;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTryIt))]
    private bool _showInstalled;

    /// <summary>Compact Portal suite companion apps card shown on Home outside first-run onboarding.</summary>
    public System.Collections.ObjectModel.ObservableCollection<SuiteAppRowViewModel> CompanionApps { get; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCompanionCard))]
    private bool _hasCompanionApps;
    [ObservableProperty] private bool _hasCompanionError;
    [ObservableProperty] private string _companionError = "";

    public bool ShowCompanionCard => !ShowOnboarding && HasCompanionApps;

    public void RefreshCompanionApps()
    {
        var entries = _suiteApps.GetHomeCompanionApps(_shell.State.Appearance);
        CompanionApps.Clear();
        foreach (var entry in entries)
        {
            CompanionApps.Add(new SuiteAppRowViewModel(entry, _suiteApps, _ui, _s, showDescription: true, msg =>
            {
                CompanionError = msg;
                HasCompanionError = !string.IsNullOrEmpty(msg);
            }));
        }
        HasCompanionApps = CompanionApps.Count > 0;
    }

    private void OnSuiteAppsChanged() => _ui.Post(RefreshCompanionApps);

    /// <summary>The Try it button: a model is installed and the host is running.</summary>
    public bool CanTryIt => ShowInstalled && !NoHost;

    // Bars shared by every state.
    [ObservableProperty] private bool _safeMode;
    [ObservableProperty] private bool _hasStoreProblem;
    [ObservableProperty] private string _storeProblem = "";
    [ObservableProperty] private bool _upgradeAvailable;

    // Host not running.
    [ObservableProperty] private string _statusTitle = "";
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _startMessage = "";
    [ObservableProperty] private bool _canStart = true;

    // Installed status card.
    [ObservableProperty] private string _modelName = "";
    [ObservableProperty] private string _modelLine = "";
    [ObservableProperty] private string _idleLine = "";
    [ObservableProperty] private string _appsLine = "";
    [ObservableProperty] private string _queueLine = "";
    [ObservableProperty] private string _profileRouteBadge = "";
    [ObservableProperty] private string _profileRouteTip = "";
    [ObservableProperty] private bool _hasProfileRouteBadge;

    // Recent jobs & interactive GPU pause chip.
    public System.Collections.ObjectModel.ObservableCollection<string> RecentJobs { get; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoRecentJobs))]
    private bool _hasRecentJobs;
    public bool NoRecentJobs => !HasRecentJobs;
    [ObservableProperty] private bool _pausedForGpu;

    public void ApplyEventsFeed(bool pausedForGpu, IReadOnlyList<string> titles)
    {
        PausedForGpu = pausedForGpu;
        RecentJobs.Clear();
        foreach (var title in titles) RecentJobs.Add(title);
        HasRecentJobs = RecentJobs.Count > 0;
    }

    /// <summary>Pulls the latest titles-only events and GPU pause state from the host control channel.</summary>
    public async Task RefreshEventsFeedAsync(CancellationToken ct = default)
    {
        if (_eventsFeedSource is not null)
        {
            var (paused, titles) = _eventsFeedSource();
            _ui.Post(() => ApplyEventsFeed(paused, titles));
            return;
        }

        if (Interlocked.Exchange(ref _eventsFeedBusy, 1) == 1)
        {
            return;
        }

        try
        {
            var feed = await _shell.Host.GetEventsFeedAsync(ct).ConfigureAwait(false);
            _ui.Post(() => ApplyEventsFeed(feed.PausedForGpu, feed.Titles));
        }
        catch (Exception)
        {
            // Host offline or transient pipe error; keep current UI state.
        }
        finally
        {
            Volatile.Write(ref _eventsFeedBusy, 0);
        }
    }

    /// <summary>Synchronous wrapper for tests and snapshot updates.</summary>
    public void RefreshEventsFeed() => _ = RefreshEventsFeedAsync();

    private IReadOnlyList<CatalogueModelSummary> _catalogModels = [];

    // First-run panel.
    [ObservableProperty] private bool _catalogueUnavailable;
    [ObservableProperty] private bool _loadingCatalogue = true;
    [ObservableProperty] private bool _hasRecommendation;
    [ObservableProperty] private string _recName = "";
    [ObservableProperty] private string _recSize = "";
    [ObservableProperty] private string _recReason = "";

    // Live downloads summary chip (navigates to Models > Downloads).
    [ObservableProperty] private int _activeDownloadCount;
    [ObservableProperty] private bool _hasActiveDownloads;
    [ObservableProperty] private string _downloadsChipText = "";

    /// <summary>Reads the model list and the connected apps from the host. Call when the page opens.</summary>
    public async Task LoadAsync()
    {
        var version = Interlocked.Increment(ref _loadVersion);
        _ = _suiteApps.EnsureDetectedAsync();
        if (!_shell.Snapshot.Connected) return;
        _ = Health.RefreshAsync(force: true);
        _ = RefreshEventsFeedAsync();
        ModelCatalogView? view = null;
        int? apps = null;
        var failed = false;
        try
        {
            var modelsTask = _shell.Host.ListModelsAsync();
            var clientsTask = _shell.Host.ListClientsAsync();
            await Task.WhenAll(modelsTask, clientsTask).ConfigureAwait(false);
            view = await modelsTask;
            apps = (await clientsTask).Count;
        }
        catch (Exception ex) when (ex is HostUnavailableException or IOException or OperationCanceledException)
        {
            return;
        }
        catch (HostRequestException)
        {
            failed = true;
        }
        _ui.Post(() =>
        {
            if (version != _loadVersion) return;
            _loaded = true;
            LoadingCatalogue = false;
            if (apps is { } n) AppsLine = n == 0 ? _s.Get("Vm_HomeAppsNone") : n == 1 ? _s.Get("Vm_HomeApps1") : _s.Format("Vm_HomeApps", n);
            if (failed || view is null)
            {
                CatalogueUnavailable = true;
                HasRecommendation = false;
                RefreshPageStatus();
                return;
            }
            Fill(view);
        });
    }

    private void Fill(ModelCatalogView view)
    {
        _catalogModels = view.Models;
        UpdateProfileRouteBadge();
        CatalogueUnavailable = !view.CatalogueAvailable;
        _rec = view.CatalogueAvailable
            ? view.Models.FirstOrDefault(m => m.Recommended && !m.Installed)
                ?? view.Models.FirstOrDefault(m => m.FitsThisPc && !m.Installed)
            : null;
        HasRecommendation = _rec is not null;
        if (_rec is { } r)
        {
            RecName = r.DisplayName;
            RecSize = Fmt.Bytes(r.SizeBytes);
            RecReason = r.Reason ?? "";
        }

        _activeDownloads.Clear();
        foreach (var m in view.Models)
        {
            if (!m.Installed && m.DownloadState is "downloading" or "queued" or "verifying")
            {
                _activeDownloads[m.Id] = (m.DownloadState, m.BytesDone, m.SizeBytes);
            }
        }

        UpdateDownloadsChip();
        RefreshPageStatus();
    }

    private void UpdateDownloadsChip()
    {
        ActiveDownloadCount = _activeDownloads.Count;
        HasActiveDownloads = ActiveDownloadCount > 0;
        if (!HasActiveDownloads)
        {
            DownloadsChipText = "";
            return;
        }

        long done = 0;
        long total = 0;
        foreach (var entry in _activeDownloads.Values)
        {
            done += Math.Max(0, entry.Done);
            total += Math.Max(0, entry.Total);
        }

        var pct = total > 0 ? (int)Math.Clamp(Math.Round(100.0 * done / total), 0, 100) : 0;
        DownloadsChipText = _s.Format("Vm_HomeDownloadsChip", ActiveDownloadCount, pct);
    }

    [RelayCommand]
    private Task StartHostAsync() => _shell.StartHostAsync();

    [RelayCommand]
    private Task TryAgainAsync()
    {
        CatalogueUnavailable = false;
        LoadingCatalogue = true;
        RefreshPageStatus();
        return LoadAsync();
    }

    private void OnProgress(DownloadProgressEvent e) => _ui.Post(() =>
    {
        if (e.State is "downloading" or "queued" or "verifying")
        {
            _activeDownloads[e.CatalogueId] = (e.State, e.BytesDone, e.BytesTotal);
        }
        else
        {
            _activeDownloads.Remove(e.CatalogueId);
        }

        UpdateDownloadsChip();
        RefreshPageStatus();
    });

    /// <summary>An app was allowed or denied: read the connected apps again so the count is right straight away.</summary>
    private void OnClientsChanged() => _ = LoadAsync();

    private void OnSnapshot()
    {
        var hadModel = ShowInstalled;
        Update();
        if (_shell.Snapshot.Connected) _ = Health.RefreshAsync(); // at most every few seconds
        // A model appeared or went away: read the lists again so the card has the right apps count.
        // Also covers the page opening before the host answered: the first connected snapshot loads them.
        if (hadModel != ShowInstalled || (!_loaded && _shell.Snapshot.Connected)) _ = LoadAsync();
    }

    private void RefreshPageStatus()
    {
        var snap = _shell.Snapshot;
        var hasModel = false;
        if (snap.Status is { } st)
        {
            st.Models.TryGetValue(ModelKinds.Chat, out var chat);
            hasModel = chat is not null && chat.State != ModelStates.NotInstalled && !string.IsNullOrEmpty(chat.DisplayName);
        }

        var status = HomeStateModel.Evaluate(
            hostConnected: snap.Connected,
            hostStarting: _shell.Starting || _shell.Connecting,
            hideLocalModel: Link.HideLocalModel,
            hasInstalledChatModel: hasModel,
            loadingCatalogue: LoadingCatalogue,
            catalogueUnavailable: CatalogueUnavailable,
            hasRecommendation: HasRecommendation);

        PageStatus = status;
        NoHost = status.ShowNoHostCard;
        CanStart = status.CanStartHost;
        ShowOnboarding = status.ShowOnboardingCard;
        ShowInstalled = status.ShowInstalledCard;
    }

    private void Update()
    {
        var snap = _shell.Snapshot;
        if (snap.Connected || _eventsFeedSource is not null) RefreshEventsFeed();
        else if (_eventsFeedSource is null) ApplyEventsFeed(false, []);
        SafeMode = snap.Connected && snap.SafeMode;
        StoreProblem = snap.Connected ? snap.StoreProblem ?? "" : "";
        HasStoreProblem = StoreProblem.Length > 0;
        StartMessage = _shell.StartMessage;
        RefreshPageStatus();
        if (snap.Status is not { } st)
        {
            UpgradeAvailable = false;
            if (_shell.Starting || _shell.Connecting)
            {
                StatusTitle = _s.Get("Vm_Starting");
                StatusDetail = "";
            }
            else
            {
                StatusTitle = _s.Get("Vm_NoHostTitle");
                StatusDetail = _s.Get("Vm_NoHostBody");
            }

            return;
        }
        st.Models.TryGetValue(ModelKinds.Chat, out var chat);
        var hasModel = chat is not null && chat.State != ModelStates.NotInstalled && !string.IsNullOrEmpty(chat.DisplayName);
        UpgradeAvailable = hasModel && st.UpgradeAvailable;
        StatusTitle = _s.Get(st.State switch
        {
            HostStates.Ready => "Vm_StateReady",
            HostStates.Busy => "Vm_StateBusy",
            HostStates.Loading => "Vm_StateLoading",
            HostStates.Idle => "Vm_StateIdle",
            HostStates.NoModel => "Vm_StateNoModel",
            HostStates.Downloading => "Vm_StateDownloading",
            _ => "Vm_StateError",
        });
        StatusDetail = _s.Format("Vm_HostVersion", st.HostVersion);
        if (hasModel)
        {
            ModelName = chat!.DisplayName!;
            ModelLine = chat.State switch
            {
                ModelStates.Loaded => _s.Get("Vm_HomeLoaded"),
                ModelStates.Loading => _s.Get("Vm_HomeLoading"),
                ModelStates.Failed => HostErrorLocalizer.FormatLoadFailure(_s, chat.Error),
                _ => _s.Get("Vm_HomeUnloaded"),
            };
            IdleLine = chat.KeepLoaded
                ? _s.Get("Vm_HomeKeepLoaded")
                : chat.IdleUnloadSeconds > 0
                    ? _s.Format("Vm_HomeIdleUnload", Math.Max(1, chat.IdleUnloadSeconds / 60))
                    : "";
        }
        else
        {
            ModelName = "";
            ModelLine = "";
            IdleLine = "";
        }
        QueueLine = st.Queue.Running + st.Queue.Waiting == 0
            ? _s.Get("Vm_QueueEmpty")
            : _s.Format("Vm_QueueSome", st.Queue.Running, st.Queue.Waiting);
        if (hasModel && !_loaded && AppsLine.Length == 0)
        {
            AppsLine = _s.Get("Vm_HomeLoading");
        }
        UpdateProfileRouteBadge();
    }

    private void OnProfilesChanged() => _ui.Post(UpdateProfileRouteBadge);

    private void UpdateProfileRouteBadge()
    {
        var chatTier = ModelProfiles.GetTier(_shell.State.ModelProfiles, ModelProfiles.Chat);
        var tierText = _s.Get(ModelProfiles.TierLabelKey(chatTier));
        var picked = ModelProfiles.PickModel(ModelProfiles.Chat, chatTier, _catalogModels);
        var modelLabel = picked?.DisplayName ?? (ModelName.Length > 0 ? ModelName : null);
        ProfileRouteBadge = modelLabel is not null
            ? _s.Format("Vm_HomeProfileRouteBadge", tierText, modelLabel)
            : _s.Format("Vm_HomeProfileRouteBadgeTierOnly", tierText);

        var lines = new List<string>(ModelProfiles.Capabilities.Count);
        foreach (var cap in ModelProfiles.Capabilities)
        {
            var t = ModelProfiles.GetTier(_shell.State.ModelProfiles, cap.Id);
            var capLabel = _s.Get(cap.LabelKey);
            var tLabel = _s.Get(ModelProfiles.TierLabelKey(t));
            var capModel = ModelProfiles.PickModel(cap.Id, t, _catalogModels)?.DisplayName ?? _s.Get("Vm_ProfileNoInstalled");
            lines.Add(_s.Format("Vm_HomeProfileRouteTipRow", capLabel, tLabel, capModel));
        }

        ProfileRouteTip = string.Join("\n", lines);
        HasProfileRouteBadge = ShowInstalled && _loaded;
    }

    private void OnNetworkStatusChanged() => _ = Health.RefreshAsync(force: true);

    public void Dispose()
    {
        _shell.SnapshotChanged -= OnSnapshot;
        Link.PropertyChanged -= OnLinkChanged;
        _shell.ClientsChanged -= OnClientsChanged;
        _shell.Host.DownloadProgress -= OnProgress;
        _shell.State.ModelProfilesChanged -= OnProfilesChanged;
        _suiteApps.StateChanged -= OnSuiteAppsChanged;
        if (_networkMonitor is not null)
        {
            _networkMonitor.NetworkChanged -= OnNetworkStatusChanged;
        }
        Live.Dispose();
    }
}
