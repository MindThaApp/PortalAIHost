using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Settings;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One watched folder row under Settings &gt; Models &gt; Other model folders.</summary>
public sealed class WatchedFolderRowViewModel(string path, IRelayCommand removeCommand, IStrings strings)
{
    public string Path { get; } = path;
    public IRelayCommand RemoveCommand { get; } = removeCommand;
    public string RemoveAutoName { get; } = strings.Format("Vm_RemoveWatchedFolderAuto", path);
}

/// <summary>Settings page. Every change applies straight away: it is checked, then saved. There is no Apply button.</summary>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    public const int KeepLoadedIndex = 0;
    public const int FiveMinutesIndex = 1;
    public const int TenMinutesIndex = 2;

    public const int MessageInfo = 0;
    public const int MessageSuccess = 1;
    public const int MessageWarning = 2;
    public const int MessageError = 3;

    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly IStartupControl _startup;
    private readonly IDialogService _dialogs;
    private string _moveTarget = "";
    private readonly IAppearanceApplier? _applier;
    private readonly IModelFilePicker? _picker;
    private readonly LanNetworkMonitor? _networkMonitor;
    private HostSettings _current = new();
    private long _saveVersion;
    private bool _loading;
    private bool _settingsLoaded;
    private bool _appearanceLoading;

    public SettingsViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings, IDialogService dialogs, IStartupControl? startup = null, IAppearanceApplier? applier = null, IEngineTipState? engineTip = null, IModelFilePicker? picker = null, LanNetworkMonitor? networkMonitor = null)
    {
        _engineTip = engineTip;
        _picker = picker;
        _networkMonitor = networkMonitor;
        _startup = startup ?? new UnavailableStartupControl();
        _applier = applier;
        _shell = shell;
        _ui = ui;
        _s = strings;
        _dialogs = dialogs;
        shell.Host.StoreProgress += OnStoreProgress;
        shell.Host.RemoteChanged += OnRemoteChanged;
        shell.CrashReportsStateChanged += OnCrashReportsStateChanged;
        shell.State.SaveRefusedChanged += OnSaveRefusedChanged;
        SettingsSaveRefused = shell.State.SaveRefused;
        if (_networkMonitor is not null)
        {
            _networkMonitor.NetworkChanged += OnRemoteChanged;
        }
        DensityPreference.Changed += OnDensityPreferenceChanged;
        IdleChoices = new[] { _s.Get("Vm_Idle_Keep"), _s.Get("Vm_Idle_5"), _s.Get("Vm_Idle_10") };
        ThemeChoices = Names("Vm_Theme_", "System", "Light", "Dark");
        MaterialChoices = Names("Vm_Material_", "Mica", "Acrylic", "Solid");
        CornerChoices = Names("Vm_Corners_", "Rounded", "Square", "ExtraRound");
        DensityChoices = Names("Vm_Density_", "Dense", "Compact", "Comfortable", "Spacious");
        TextChoices = Names("Vm_Text_", "Normal", "Larger", "Largest");
        MotionChoices = Names("Vm_Motion_", "Follow", "Reduced", "Off");
        _loading = true;
        SendCrashReports = shell.EffectiveSendCrashReports;
        CrashReportsReadFailed = shell.CrashReportsReadFailed;
        _loading = false;
        ShowAppearance(shell.State.Appearance);
        InitPerformance();
        InitHardwareAndMedia();
        InitLlamaFeatures();
        InitHomePc();
        InitEngines();
    }

    public void Dispose()
    {
        _shell.Host.StoreProgress -= OnStoreProgress;
        _shell.Host.RemoteChanged -= OnRemoteChanged;
        _shell.CrashReportsStateChanged -= OnCrashReportsStateChanged;
        _shell.State.SaveRefusedChanged -= OnSaveRefusedChanged;
        if (_networkMonitor is not null)
        {
            _networkMonitor.NetworkChanged -= OnRemoteChanged;
        }
        DensityPreference.Changed -= OnDensityPreferenceChanged;
        DisposeHomePc();
        DisposeEngines();
    }

    /// <summary>After a new models folder is saved: offers to move the models already downloaded into it.</summary>
    [ObservableProperty] private bool _moveOfferVisible;
    [ObservableProperty] private string _moveOfferText = "";
    [ObservableProperty] private bool _moving;
    [ObservableProperty] private double _movePercent;

    private async Task OfferMoveAsync(string folder)
    {
        long bytes;
        try
        {
            bytes = (await _shell.Host.ListModelsAsync().ConfigureAwait(false)).ModelsBytes;
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
            return;
        }

        _ui.Post(() =>
        {
            _moveTarget = folder;
            MoveOfferText = _s.Format("Vm_MoveOffer", Fmt.Bytes(bytes));
            MoveOfferVisible = bytes > 0;
        });
    }

    /// <summary>
    /// Moves the models into the chosen folder after a confirmation. The host copies, checks the copies, switches,
    /// and only then removes the old copies; it refuses when the drive has too little space and says how much is needed.
    /// </summary>
    [RelayCommand]
    private async Task MoveAsync()
    {
        if (_moveTarget.Length == 0) return;
        var target = Fmt.PrivatePath(Path.Combine(_moveTarget, HostFolders.ModelsSubfolder));
        var ok = await _dialogs.ConfirmAsync(_s.Get("Vm_MoveTitle"), _s.Format("Vm_MoveBody", target), _s.Get("Vm_MoveYes"), _s.Get("Vm_Cancel"));
        if (!ok) return;
        _ui.Post(() => { Moving = true; MovePercent = 0; });
        try
        {
            await _shell.Host.MoveStoreAsync(_moveTarget).ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => { Moving = false; Say(_s.Get("Vm_SaveFailed"), MessageError); });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => { Moving = false; Say(ex.Message, MessageError); });
        }
    }

    [RelayCommand]
    private async Task CancelMoveAsync()
    {
        try
        {
            await _shell.Host.CancelStoreOperationAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
        }
    }

    private void OnStoreProgress(StoreProgressEvent e) => _ui.Post(() =>
    {
        if (e.Operation != StoreOperations.Move) return;
        switch (e.State)
        {
            case StoreStates.Running:
                Moving = true;
                MovePercent = 100 * e.Fraction;
                Say(_s.Format("Vm_MoveSettingsRunning", (int)MovePercent), MessageInfo);
                break;
            case StoreStates.RemovingOld:
                Say(_s.Get("Vm_MoveRemovingOld"), MessageInfo);
                break;
            case StoreStates.Done:
                Moving = false;
                MoveOfferVisible = false;
                Say(e.Message ?? _s.Get("Vm_MoveDone"), MessageSuccess);
                break;
            case StoreStates.Cancelled:
                Moving = false;
                Say(_s.Get("Vm_MoveCancelled"), MessageInfo);
                break;
            default:
                Moving = false;
                Say(_s.Format("Vm_MoveFailed", e.Message ?? ""), MessageError);
                break;
        }
    });

    private string[] Names(string prefix, params string[] keys) => keys.Select(k => _s.Get(prefix + k)).ToArray();

    public IReadOnlyList<string> IdleChoices { get; }
    public IReadOnlyList<string> ThemeChoices { get; }
    public IReadOnlyList<string> MaterialChoices { get; }
    public IReadOnlyList<string> CornerChoices { get; }
    public IReadOnlyList<string> DensityChoices { get; }
    public IReadOnlyList<string> TextChoices { get; }
    public IReadOnlyList<string> MotionChoices { get; }

    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _sendCrashReports = true;
    [ObservableProperty] private bool _crashReportsReadFailed;
    public string CrashReportsReadFailedText => _s.Get("Vm_CrashReportsUnreadable");
    [ObservableProperty] private bool _settingsSaveRefused;
    public string SettingsSaveRefusedText => _s.Get("Vm_SettingsSaveRefused");
    [ObservableProperty] private bool _notifyDownloads = true;
    [ObservableProperty] private bool _notifyApprovals = true;
    [ObservableProperty] private bool _notifyProblems = true;
    [ObservableProperty] private bool _notifyDevices = true;
    [ObservableProperty] private int _idleIndex = TenMinutesIndex;
    [ObservableProperty] private string _modelsFolder = "";
    [ObservableProperty] private string _folderPlaceholder = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoWatchedFolders))]
    private bool _hasWatchedFolders;
    public bool NoWatchedFolders => !HasWatchedFolders;
    public System.Collections.ObjectModel.ObservableCollection<WatchedFolderRowViewModel> WatchedFolders { get; } = new();
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private int _messageKind;
    [ObservableProperty] private bool _hasMessage;
    [ObservableProperty] private bool _available;
    [ObservableProperty] private string _startupState = StartupStates.Unavailable;
    [ObservableProperty] private bool _startupChangeable;
    [ObservableProperty] private string _startupNote = "";
    [ObservableProperty] private int _themeIndex;
    [ObservableProperty] private int _materialIndex;
    [ObservableProperty] private int _cornersIndex;
    [ObservableProperty] private int _densityIndex;
    [ObservableProperty] private int _textIndex;
    [ObservableProperty] private int _motionIndex;

    partial void OnMessageChanged(string value)
    {
        HasMessage = value.Length > 0;
        OnPropertyChanged(nameof(HasPageMessage));
        OnPropertyChanged(nameof(HasRemoteMessage));
    }

    partial void OnMessageInRemoteChanged(bool value)
    {
        OnPropertyChanged(nameof(HasPageMessage));
        OnPropertyChanged(nameof(HasRemoteMessage));
    }

    /// <summary>True when the current message belongs to the "other devices" card and is shown there, next to the control used.</summary>
    [ObservableProperty] private bool _messageInRemote;

    /// <summary>The message shows in the bar at the top of the page.</summary>
    public bool HasPageMessage => HasMessage && !MessageInRemote;

    /// <summary>The message shows in the "other devices" card.</summary>
    public bool HasRemoteMessage => HasMessage && MessageInRemote;

    private void Say(string text, int kind)
    {
        MessageInRemote = false;
        MessageKind = kind;
        Message = text;
    }

    /// <summary>Same as <see cref="Say"/>, but the bar sits in the "other devices" card, where the user just acted.</summary>
    private void SayRemote(string text, int kind)
    {
        Say(text, kind);
        MessageInRemote = true;
    }

    private enum AppearanceField { Theme, Material, Corners, Density, TextStep, Motion }

    private void ShowAppearance(AppearancePrefs p)
    {
        _appearanceLoading = true;
        ThemeIndex = SettingsSelectionPolicy.MapEnumIndexToDisplay((int)p.Theme, 2);
        MaterialIndex = SettingsSelectionPolicy.MapEnumIndexToDisplay((int)p.Material, 2);
        CornersIndex = SettingsSelectionPolicy.MapEnumIndexToDisplay((int)p.Corners, 2);
        DensityIndex = SettingsSelectionPolicy.MapEnumIndexToDisplay((int)p.Density, 3);
        TextIndex = SettingsSelectionPolicy.MapEnumIndexToDisplay(p.TextStep, 2);
        MotionIndex = SettingsSelectionPolicy.MapEnumIndexToDisplay((int)p.Motion, 2);
        _appearanceLoading = false;
    }

    private void ApplyAppearanceField(AppearanceField field, int chosenIndex)
    {
        var saved = _shell.State.Appearance;
        var (maxIndex, currentVal) = field switch
        {
            AppearanceField.Theme => (2, (int)saved.Theme),
            AppearanceField.Material => (2, (int)saved.Material),
            AppearanceField.Corners => (2, (int)saved.Corners),
            AppearanceField.Density => (3, (int)saved.Density),
            AppearanceField.TextStep => (2, saved.TextStep),
            AppearanceField.Motion => (2, (int)saved.Motion),
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

        var decision = SettingsSelectionPolicy.DecideAppearanceIndexChange(!_appearanceLoading, chosenIndex, maxIndex, currentVal);
        if (!decision.ShouldWrite) return;

        var prefs = field switch
        {
            AppearanceField.Theme => saved with { Theme = (ThemeChoice)decision.ValueToWrite },
            AppearanceField.Material => saved with { Material = (MaterialChoice)decision.ValueToWrite },
            AppearanceField.Corners => saved with { Corners = (CornerChoice)decision.ValueToWrite },
            AppearanceField.Density => saved with { Density = (DensityChoice)decision.ValueToWrite, DensityVersion = AppearancePrefs.CurrentDensityVersion },
            AppearanceField.TextStep => saved with { TextStep = decision.ValueToWrite },
            AppearanceField.Motion => saved with { Motion = (MotionChoice)decision.ValueToWrite },
            _ => saved,
        };
        _shell.State.SaveAppearance(prefs);
        DensityPreference.Set(prefs.Density);
        _applier?.Apply(prefs);
    }

    private void OnDensityPreferenceChanged(object? sender, EventArgs e)
    {
        var index = (int)DensityPreference.Current;
        if (DensityIndex == index) return;
        _appearanceLoading = true;
        DensityIndex = index;
        _appearanceLoading = false;
    }

    partial void OnThemeIndexChanged(int value) => ApplyAppearanceField(AppearanceField.Theme, value);
    partial void OnMaterialIndexChanged(int value) => ApplyAppearanceField(AppearanceField.Material, value);
    partial void OnCornersIndexChanged(int value) => ApplyAppearanceField(AppearanceField.Corners, value);
    partial void OnDensityIndexChanged(int value) => ApplyAppearanceField(AppearanceField.Density, value);
    partial void OnTextIndexChanged(int value) => ApplyAppearanceField(AppearanceField.TextStep, value);
    partial void OnMotionIndexChanged(int value) => ApplyAppearanceField(AppearanceField.Motion, value);

    /// <summary>Puts every appearance choice back to the design defaults.</summary>
    [RelayCommand]
    private void ResetAppearance()
    {
        ShowAppearance(AppearancePrefs.Default);
        _shell.State.SaveAppearance(AppearancePrefs.Default);
        DensityPreference.Set(AppearancePrefs.Default.Density);
        _applier?.Apply(AppearancePrefs.Default);
    }

    /// <summary>Puts start with Windows and the idle time back to their defaults.</summary>
    [RelayCommand]
    private void ResetGeneral()
    {
        IdleIndex = TenMinutesIndex;
        StartWithWindows = false;
    }

    /// <summary>Goes back to the default models folder. Models already downloaded are not moved or deleted.</summary>
    [RelayCommand]
    private async Task ResetFolderAsync()
    {
        if (string.IsNullOrEmpty(_current.ModelsFolder) && ModelsFolder.Length == 0) return;
        ModelsFolder = "";
        await SaveAsync("");
    }

    private void ApplyStartup(string state)
    {
        StartupState = state;
        StartupChangeable = state is StartupStates.Enabled or StartupStates.Disabled;
        StartupNote = state switch
        {
            StartupStates.Unavailable => _s.Get("Vm_Startup_Unavailable"),
            StartupStates.DisabledByUser => _s.Get("Vm_Startup_DisabledByUser"),
            StartupStates.DisabledByPolicy or StartupStates.EnabledByPolicy => _s.Get("Vm_Startup_Policy"),
            _ => "",
        };
    }

    public async Task LoadAsync()
    {
        try
        {
            var s = await _shell.Host.GetSettingsAsync().ConfigureAwait(false);
            var startup = await _startup.GetStateAsync().ConfigureAwait(false);
            var shownFolder = "";
            IReadOnlyList<CatalogueModelSummary>? catalogModels = null;
            try
            {
                var catalog = await _shell.Host.ListModelsAsync().ConfigureAwait(false);
                shownFolder = catalog.StorageFolder;
                catalogModels = catalog.Models;
            }
            catch (Exception ex) when (ex is HostUnavailableException or HostRequestException) { }
            await LoadPerformanceAsync().ConfigureAwait(false);
            await LoadHardwareAsync(s, catalogModels: catalogModels).ConfigureAwait(false);
            _ui.Post(() =>
            {
                _loading = true;
                Interlocked.Increment(ref _saveVersion);
                _current = s;
                CaptureAutoBaseline();
                ApplyStartup(startup);
                // Windows owns the real state (Task Manager can turn it off); the saved value only mirrors it.
                StartWithWindows = startup is StartupStates.Unavailable ? s.StartWithWindows
                    : startup is StartupStates.Enabled or StartupStates.EnabledByPolicy;
                IdleIndex = IndexFor(s);
                SendCrashReports = _shell.EffectiveSendCrashReports;
                CrashReportsReadFailed = _shell.CrashReportsReadFailed;
                NotifyDownloads = IsOn(s, NotificationKinds.Downloads);
                NotifyApprovals = IsOn(s, NotificationKinds.Approvals);
                NotifyProblems = IsOn(s, NotificationKinds.Problems);
                NotifyDevices = IsOn(s, NotificationKinds.Devices);
                ModelsFolder = s.ModelsFolder ?? "";
                FolderPlaceholder = Fmt.PrivatePath(shownFolder);
                ApplyWatchedFolders(s.WatchedModelFolders);
                RemoteEnabled = s.Remote.Enabled;
                RemoteRelay = s.Remote.Relay;
                AllowReplaceModels = s.Remote.AllowReplaceModels;
                RelayAdmission = s.Remote.RelayAdmission;
                BatchPauseOnBattery = s.BatchPauseOnBattery;
                BatchPauseWhenGpuBusy = s.BatchPauseWhenGpuBusy;
                BatchOvernightOnly = s.BatchOvernightOnly;
                PauseMediaWhileGaming = s.PauseMediaJobsWhileGaming;
                BatchOvernightStartHour = Math.Clamp(s.BatchOvernightStartHour, 0, 23);
                BatchOvernightEndHour = Math.Clamp(s.BatchOvernightEndHour, 0, 23);
                SyncBatchPerformanceBaseline(s);
                Available = true;
                Message = "";
                _settingsLoaded = true;
                RefreshPerformanceEnabled();
                RefreshHardwareReadiness();
                _loading = false;
            });
            await RefreshRemoteAsync().ConfigureAwait(false);
            await LoadHomePcAsync().ConfigureAwait(false);
            await LoadEnginesAsync().ConfigureAwait(false);
            await LoadMusicAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => { Available = false; Say(_s.Get("Vm_NoHostTitle"), MessageError); });
        }
    }

    private static bool IsOn(HostSettings s, string kind) => s.MutedNotifications?.Contains(kind) != true;

    /// <summary>The notification kinds switched off, or null when all are on (the saved form).</summary>
    private List<string>? MutedKinds()
    {
        List<string> muted = [];
        if (!NotifyDownloads) muted.Add(NotificationKinds.Downloads);
        if (!NotifyApprovals) muted.Add(NotificationKinds.Approvals);
        if (!NotifyProblems) muted.Add(NotificationKinds.Problems);
        if (!NotifyDevices) muted.Add(NotificationKinds.Devices);
        // Names this version does not know stay as they were.
        muted.AddRange((_current.MutedNotifications ?? []).Where(k => !NotificationKinds.All.Contains(k)));
        return muted.Count == 0 ? null : muted;
    }

    partial void OnNotifyDownloadsChanged(bool value) { if (!_loading) _ = SaveAsync(); }
    partial void OnNotifyApprovalsChanged(bool value) { if (!_loading) _ = SaveAsync(); }
    partial void OnNotifyProblemsChanged(bool value) { if (!_loading) _ = SaveAsync(); }
    partial void OnNotifyDevicesChanged(bool value) { if (!_loading) _ = SaveAsync(); }

    /// <summary>Puts the notification choices back to their defaults (all on).</summary>
    [RelayCommand]
    private void ResetNotifications() => (NotifyDownloads, NotifyApprovals, NotifyProblems, NotifyDevices) = (true, true, true, true);

    private static int IndexFor(HostSettings s)
    {
        if (!s.Kinds.TryGetValue(ModelKinds.Chat, out var k)) return TenMinutesIndex;
        if (k.KeepLoaded) return KeepLoadedIndex;
        return k.IdleUnloadSeconds <= 300 ? FiveMinutesIndex : TenMinutesIndex;
    }

    partial void OnStartWithWindowsChanged(bool value) { if (!_loading) _ = ChangeStartupAsync(value); }

    private async Task ChangeStartupAsync(bool value)
    {
        var state = await _startup.SetEnabledAsync(value).ConfigureAwait(false);
        _ui.Post(() =>
        {
            ApplyStartup(state);
            if (state is not StartupStates.Unavailable && (state == StartupStates.Enabled) != value)
            {
                _loading = true;
                StartWithWindows = state == StartupStates.Enabled;
                _loading = false;
            }
        });
        await SaveAsync().ConfigureAwait(false);
    }

    private void OnSaveRefusedChanged() => _ui.Post(() => SettingsSaveRefused = _shell.State.SaveRefused);

    private void OnCrashReportsStateChanged() => _ui.Post(() =>
    {
        _loading = true;
        SendCrashReports = _shell.EffectiveSendCrashReports;
        CrashReportsReadFailed = _shell.CrashReportsReadFailed;
        _loading = false;
    });

    partial void OnSendCrashReportsChanged(bool value) { if (!_loading) _ = _shell.SetSendCrashReportsAsync(value); }

    /// <summary>Puts the privacy choices back to their defaults (crash reports on).</summary>
    [RelayCommand]
    private void ResetPrivacy() => SendCrashReports = true;

    partial void OnIdleIndexChanged(int value) { if (!_loading && value >= 0) _ = SaveAsync(); }

    /// <summary>Builds the settings to send: the current ones with only the changed fields replaced.</summary>
    public HostSettings Build(string? folder = null)
    {
        var kinds = new Dictionary<string, KindSettings>(_current.Kinds);
        kinds[ModelKinds.Chat] = new KindSettings
        {
            KeepLoaded = IdleIndex == KeepLoadedIndex,
            IdleUnloadSeconds = IdleIndex == FiveMinutesIndex ? 300 : 600,
        };
        var next = new HostSettings
        {
            StartWithWindows = StartWithWindows,
            Backend = _current.Backend,
            ModelsFolder = folder ?? _current.ModelsFolder,
            MaxMemoryPercent = _current.MaxMemoryPercent,
            Preset = _current.Preset,
            MemoryLimitBytes = _current.MemoryLimitBytes,
            KeepFreeBytes = _current.KeepFreeBytes,
            Compute = _current.Compute,
            GpuMemoryLimitBytes = _current.GpuMemoryLimitBytes,
            CpuThreads = _current.CpuThreads,
            Priority = _current.Priority,
            CpuCeilingPercent = _current.CpuCeilingPercent,
            EaseOff = _current.EaseOff is { } easeOff ? [.. easeOff] : [.. EaseOffReasons.Defaults],
            ContextTokensOverride = _current.ContextTokensOverride,
            ParallelSlotsOverride = _current.ParallelSlotsOverride,
            PreventSleepWhileDownloading = _current.PreventSleepWhileDownloading,
            SendCrashReports = _shell.EffectiveSendCrashReports,
            BandwidthCapBytesPerSecond = _current.BandwidthCapBytesPerSecond,
            BatchPauseOnBattery = _current.BatchPauseOnBattery,
            BatchPauseWhenGpuBusy = _current.BatchPauseWhenGpuBusy,
            BatchOvernightOnly = _current.BatchOvernightOnly,
            PauseMediaJobsWhileGaming = _current.PauseMediaJobsWhileGaming,
            BatchOvernightStartHour = _current.BatchOvernightStartHour,
            BatchOvernightEndHour = _current.BatchOvernightEndHour,
            MutedNotifications = MutedKinds(),
            Remote = new RemoteSettings
            {
                Enabled = RemoteEnabled, Port = _current.Remote.Port, Relay = RemoteRelay, RelayUrl = _current.Remote.RelayUrl,
                AllowReplaceModels = AllowReplaceModels, RelayAdmission = RelayAdmission,
            },
            Kinds = kinds,
            WatchedModelFolders = _current.WatchedModelFolders,
        };
        WritePerformance(next);
        WriteHardwareAndMedia(next);
        WriteLlamaFeatures(next);
        return next;
    }

    private async Task SaveAsync(string? folder = null)
    {
        var candidate = CaptureSaveCandidate(folder);
        var next = candidate.Settings;
        try
        {
            var saved = await _shell.Host.SetSettingsAsync(next).ConfigureAwait(false);
            _ui.Post(() =>
            {
                if (candidate.Version != Volatile.Read(ref _saveVersion)) return;
                var old = _current.ModelsFolder;
                AdoptSaveCandidate(candidate);
                if (saved.FolderRefused is { } refused)
                {
                    _current.ModelsFolder = old; // the host kept the old folder
                    ModelsFolder = old ?? "";
                    Say(_s.Format("Vm_FolderRefused", refused), MessageError);
                    return;
                }

                var target = string.IsNullOrEmpty(next.ModelsFolder)
                    ? _s.Get("Vm_DefaultFolder")
                    : Fmt.PrivatePath(Path.Combine(next.ModelsFolder, HostFolders.ModelsSubfolder));
                if (saved.ModelsFolderChanged)
                    Say(_s.Format("Vm_FolderSavedNote", string.IsNullOrEmpty(old) ? _s.Get("Vm_DefaultFolder") : Fmt.PrivatePath(Path.Combine(old, HostFolders.ModelsSubfolder)), target), MessageSuccess);
                else
                    Message = "";
            });
            if (candidate.Version != Volatile.Read(ref _saveVersion)) return;
            if (saved.FolderRefused is null && saved.ModelsFolderChanged && !string.IsNullOrEmpty(next.ModelsFolder))
                await OfferMoveAsync(next.ModelsFolder);
            else
                _ui.Post(() =>
                {
                    if (candidate.Version == Volatile.Read(ref _saveVersion))
                        MoveOfferVisible = false;
                });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                if (candidate.Version != Volatile.Read(ref _saveVersion)) return;
                Say(_s.Get("Vm_SaveFailed"), MessageError);
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                if (candidate.Version != Volatile.Read(ref _saveVersion)) return;
                Say(ex.Message, MessageError);
            });
        }
    }

    /// <summary>
    /// Applies the typed models folder straight away: checks that it is a full path, then asks the host, which checks
    /// it again and answers. The window never moves or deletes anything.
    /// </summary>
    [RelayCommand]
    private async Task CommitFolderAsync()
    {
        var folder = ModelsFolder.Trim();
        if (folder == (_current.ModelsFolder ?? "")) return;
        if (folder.Length > 0 && !Path.IsPathFullyQualified(folder))
        {
            Say(_s.Get("Vm_FolderNotFull"), MessageError);
            return;
        }
        await SaveAsync(folder);
    }

    private void ApplyWatchedFolders(IReadOnlyList<string>? folders)
    {
        WatchedFolders.Clear();
        foreach (var f in folders ?? [])
        {
            if (!string.IsNullOrWhiteSpace(f))
            {
                WatchedFolders.Add(new WatchedFolderRowViewModel(f, new RelayCommand(() => _ = RemoveWatchedFolderAsync(f)), _s));
            }
        }

        HasWatchedFolders = WatchedFolders.Count > 0;
    }

    [RelayCommand]
    private async Task AddWatchedFolderAsync()
    {
        if (_picker is null) return;
        var folder = await _picker.PickFolderAsync();
        if (string.IsNullOrEmpty(folder)) return;
        await AddWatchedFolderPathAsync(folder);
    }

    public async Task AddWatchedFolderPathAsync(string folder)
    {
        try
        {
            var updated = await _shell.Host.AddWatchedFolderAsync(folder).ConfigureAwait(false);
            _ui.Post(() =>
            {
                _current.WatchedModelFolders = [.. updated];
                ApplyWatchedFolders(updated);
                Message = "";
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_SaveFailed"), MessageError));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, MessageError));
        }
    }

    public async Task RemoveWatchedFolderAsync(string folder)
    {
        try
        {
            var updated = await _shell.Host.RemoveWatchedFolderAsync(folder).ConfigureAwait(false);
            _ui.Post(() =>
            {
                _current.WatchedModelFolders = updated.Count == 0 ? null : [.. updated];
                ApplyWatchedFolders(updated);
                Message = "";
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_SaveFailed"), MessageError));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, MessageError));
        }
    }
}
