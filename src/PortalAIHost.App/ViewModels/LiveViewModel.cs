using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One line of the "Today" list: an app, its request count and when it was last seen.</summary>
public sealed record TodayRow(string Name, string Detail);

/// <summary>
/// What is happening in the host right now: who is generating, the queue, memory use, and today's per-app counts.
/// Shared by the Home page and the tray pop-up. It reads from the host only while <see cref="Start"/> is active
/// (every 1.5 s), so a hidden page or pop-up costs nothing.
/// Unload and Load follow "visual first, work after": the pending state shows in the same frame, the host call
/// runs after, and a failure rolls the state back and shows the reason.
/// </summary>
public sealed partial class LiveViewModel : ObservableObject, IDisposable
{
    /// <summary>How often the host is read while the page or pop-up is visible.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(1500);

    private const double WordsPerToken = 0.75;

    private readonly IHostControl _host;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private CancellationTokenSource? _loop;
    private int _refreshVersion;

    public LiveViewModel(IHostControl host, IUiDispatcher ui, IStrings strings, TimeProvider? time = null, TimeSpan? interval = null)
    {
        _host = host;
        _ui = ui;
        _s = strings;
        _time = time ?? TimeProvider.System;
        _interval = interval ?? RefreshInterval;
        ApplyOffline();
    }

    /// <summary>Latest status the host sent, or null when it is not running.</summary>
    public HostStatus? Status { get; private set; }

    public ObservableCollection<TodayRow> Today { get; } = new();

    /// <summary>Raised after every refresh, on the UI thread.</summary>
    public event Action? Updated;

    /// <summary>The app seen most recently today, or null.</summary>
    public AppActivity? LastRequest { get; private set; }

    // Activity card.
    [ObservableProperty] private bool _isGenerating;
    [ObservableProperty] private string _activityTitle = "";

    /// <summary>Names of the apps generating now, joined; empty when none.</summary>
    public string ActivityTitleApps { get; private set; } = "";
    [ObservableProperty] private string _speedLine = "";
    [ObservableProperty] private bool _hasSpeed;
    [ObservableProperty] private string _queueLine = "";

    // Active job row (tray pop-up & quick controls).
    [ObservableProperty] private bool _hasActiveJob;
    [ObservableProperty] private string? _activeJobAppId;
    [ObservableProperty] private string _activeJobAppName = "";
    [ObservableProperty] private string _activeJobTitle = "";
    [ObservableProperty] private string _activeJobDetail = "";
    [ObservableProperty] private bool _canPauseActiveApp;
    [ObservableProperty] private bool _canCancelActiveJob;

    // Meters: the engine's share of the PC's memory and graphics memory.
    [ObservableProperty] private bool _hasMemory;
    [ObservableProperty] private double _ramPercent;
    [ObservableProperty] private string _ramLine = "";
    [ObservableProperty] private bool _hasVram;
    [ObservableProperty] private double _vramPercent;
    [ObservableProperty] private string _vramLine = "";
    [ObservableProperty] private string _ramName = "";
    [ObservableProperty] private string _vramName = "";
    [ObservableProperty] private bool _hasGpuMemorySummary;
    [ObservableProperty] private string _gpuMemorySummary = "";

    // Unload, Load, Progress & Cancel.
    [ObservableProperty] private bool _canUnload;
    [ObservableProperty] private bool _canLoad;
    [ObservableProperty] private bool _canCancelLoad;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPendingRing))]
    [NotifyPropertyChangedFor(nameof(ShowPendingText))]
    private bool _actionPending;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPendingText))]
    private string _pendingText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPendingRing))]
    [NotifyPropertyChangedFor(nameof(ShowPendingText))]
    private bool _isLoadingModel;
    [ObservableProperty] private double _loadProgressPercent;
    [ObservableProperty] private bool _isLoadIndeterminate = true;
    [ObservableProperty] private string _loadProgressText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCopyDetails))]
    private bool _hasActionError;
    [ObservableProperty] private string _actionError = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCopyDetails))]
    private string _errorDetails = "";
    [ObservableProperty] private bool _hasDesktopReserveWarning;
    [ObservableProperty] private string _desktopReserveWarningMessage = "";
    [ObservableProperty] private bool _hasTeardownStalledWarning;
    [ObservableProperty] private string _teardownStalledMessage = "";
    [ObservableProperty] private LiveStatus _liveStatus = LiveStateModel.Evaluate(
        hostConnected: false,
        chatModelState: null,
        isLoadingModel: false,
        actionPending: false,
        isGenerating: false,
        hasActiveJob: false,
        hasActiveJobAppId: false,
        hasMemory: false,
        hasActionError: false,
        hasErrorDetails: false,
        hasDesktopReserveWarning: false,
        hasTeardownStalledWarning: false,
        canCancelLoad: false);

    private volatile bool _loadCancelledByUser;
    private volatile bool _cancellingLoad;

    public bool ShowPendingRing => ActionPending && !IsLoadingModel;
    public bool ShowPendingText => ActionPending && !IsLoadingModel && PendingText.Length > 0;
    public bool HasCopyDetails => HasActionError && !string.IsNullOrWhiteSpace(ErrorDetails);

    /// <summary>Set by the view: copies diagnostic details to the clipboard.</summary>
    public Action<string>? CopyToClipboard { get; set; }

    // Today list.
    [ObservableProperty] private bool _hasToday;
    [ObservableProperty] private bool _noToday = true;
    [ObservableProperty] private string _todayEmptyText = "";

    /// <summary>Starts reading every 1.5 s. Safe to call twice.</summary>
    public void Start()
    {
        if (_loop is not null) return;
        var cts = new CancellationTokenSource();
        _loop = cts;
        _ = RunAsync(cts.Token);
    }

    /// <summary>Stops reading. Call when the page or pop-up is hidden.</summary>
    public void Stop()
    {
        var cts = Interlocked.Exchange(ref _loop, null);
        cts?.Cancel();
        cts?.Dispose();
    }

    public bool IsRunning => Volatile.Read(ref _loop) is not null;

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(_interval, _time);
            do
            {
                await RefreshAsync().ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Reads status and today's activity once and updates every property.</summary>
    public async Task RefreshAsync()
    {
        var version = Interlocked.Increment(ref _refreshVersion);
        HostSnapshot snap;
        IReadOnlyList<AppActivity> activity = [];
        try
        {
            snap = await _host.GetStatusAsync().ConfigureAwait(false);
            if (snap.Connected) activity = await _host.GetActivityAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            snap = HostSnapshot.NoHost;
        }
        catch (HostRequestException)
        {
            return; // keep what is on screen
        }
        _ui.Post(() =>
        {
            if (version != Volatile.Read(ref _refreshVersion)) return;
            Apply(snap.Status, activity);
        });
    }

    private void ApplyOffline() => Apply(null, []);

    internal void Apply(HostStatus? status, IReadOnlyList<AppActivity> activity)
    {
        Status = status;
        var generating = activity.Where(a => a.Running > 0).ToList();
        var chat = ChatOf(status);

        IsGenerating = generating.Count > 0;
        ActivityTitleApps = string.Join(", ", generating.Select(a => a.AppName));
        ActivityTitle = generating.Count > 0
            ? _s.Format("Vm_LiveGenerating", string.Join(", ", generating.Select(a => a.AppName)))
            : status is { Queue.Running: > 0 } ? _s.Get("Vm_LiveBusy") : _s.Get("Vm_LiveIdle");
        var tps = status?.Usage?.GenerationTokensPerSecond;
        HasSpeed = generating.Count > 0 && tps is > 0;
        SpeedLine = HasSpeed ? _s.Format("Vm_LiveSpeed", Math.Max(1, (int)Math.Round(tps!.Value * WordsPerToken))) : "";
        QueueLine = status is null || status.Queue.Running + status.Queue.Waiting == 0
            ? _s.Get("Vm_QueueEmpty")
            : _s.Format("Vm_QueueSome", status.Queue.Running, status.Queue.Waiting);

        var primaryActive = generating.FirstOrDefault();
        var activeRunning = generating.Count > 0 || status is { Queue.Running: > 0 };
        HasActiveJob = activeRunning;
        ActiveJobAppId = primaryActive?.AppId;
        ActiveJobAppName = primaryActive?.AppName ?? "";
        ActiveJobTitle = primaryActive is not null
            ? _s.Format("Vm_TrayActiveJob", primaryActive.AppName)
            : activeRunning ? _s.Get("Vm_LiveBusy") : "";
        ActiveJobDetail = HasSpeed
            ? _s.Format("Vm_TrayActiveJobDetail", SpeedLine, QueueLine)
            : QueueLine;
        CanPauseActiveApp = !ActionPending && activeRunning && !string.IsNullOrEmpty(ActiveJobAppId);
        CanCancelActiveJob = !ActionPending && activeRunning;

        var ramTotal = status?.Hardware.RamBytes ?? 0;
        var ramUsed = status?.Usage?.RamUsedBytes ?? 0;
        HasMemory = status?.Usage is not null && chat?.State is ModelStates.Loaded or ModelStates.Loading;
        RamPercent = Share(ramUsed, ramTotal);
        RamLine = ramTotal > 0
            ? _s.Format("Vm_LiveMemory", Fmt.Bytes(ramUsed), Fmt.Bytes(ramTotal))
            : _s.Format("Vm_LiveMemoryNoTotal", Fmt.Bytes(ramUsed));

        var vramTotal = status?.Memory?.VramTotalBytes is > 0 and var memVram
            ? memVram
            : status?.Hardware.Gpus.Sum(g => g.VramBytes) ?? 0;
        var vramUsed = status?.Usage?.VramUsedBytes ?? 0;
        HasVram = HasMemory && vramTotal > 0;
        VramPercent = Share(vramUsed, vramTotal);
        VramLine = _s.Format("Vm_LiveMemory", Fmt.Bytes(vramUsed), Fmt.Bytes(vramTotal));
        RamName = _s.Format("Vm_LiveRamName", RamLine);
        VramName = _s.Format("Vm_LiveVramName", VramLine);
        GpuMemorySummary = status?.Memory is { } memStatus && (memStatus.DedicatedVramBytes > 0 || memStatus.VramTotalBytes > 0)
            ? GpuMemorySummaryFormatter.Format(_s, memStatus)
            : GpuMemorySummaryFormatter.Format(_s, status?.Hardware.Gpus.FirstOrDefault());
        HasGpuMemorySummary = GpuMemorySummary.Length > 0;

        var hasModel = chat is not null && chat.State != ModelStates.NotInstalled;
        var isLoadingNow = chat?.State == ModelStates.Loading;
        if (!_cancellingLoad)
        {
            if (isLoadingNow)
            {
                IsLoadingModel = true;
                CanCancelLoad = true;
                CanLoad = false;
                CanUnload = false;
                UpdateLoadProgressDisplay(chat!);
            }
            else if (!ActionPending)
            {
                IsLoadingModel = false;
                CanCancelLoad = false;
                LoadProgressPercent = 0;
                IsLoadIndeterminate = true;
                LoadProgressText = "";
            }
        }

        if (chat?.TeardownStalled == true || chat?.Error?.Contains("graphics driver is still freeing memory", StringComparison.OrdinalIgnoreCase) == true)
        {
            HasTeardownStalledWarning = true;
            TeardownStalledMessage = _s.Get("Vm_TeardownStalled");
        }
        else if (chat?.State is ModelStates.Loaded or ModelStates.Loading)
        {
            HasTeardownStalledWarning = false;
            TeardownStalledMessage = "";
        }

        if (!ActionPending)
        {
            CanUnload = chat?.State == ModelStates.Loaded;
            CanLoad = hasModel && chat!.State is ModelStates.Unloaded or ModelStates.Failed;
            if (chat?.State == ModelStates.Failed)
            {
                var isStalled = chat.TeardownStalled || (chat.Error?.Contains("graphics driver is still freeing memory", StringComparison.OrdinalIgnoreCase) == true);
                var isReserve = (chat.Error?.Contains("DWM reserve", StringComparison.OrdinalIgnoreCase) == true)
                    || (chat.Error?.Contains("desktop", StringComparison.OrdinalIgnoreCase) == true && chat.Error.Contains("reserve", StringComparison.OrdinalIgnoreCase))
                    || (chat.ErrorDetails?.Contains("DWM reserve", StringComparison.OrdinalIgnoreCase) == true);
                HasDesktopReserveWarning = isReserve;
                DesktopReserveWarningMessage = isReserve ? (chat.Error ?? _s.Get("Vm_DesktopReserveWarningGeneric")) : "";
                ActionError = HostErrorLocalizer.FormatLoadFailure(_s, chat.Error);
                ErrorDetails = !string.IsNullOrWhiteSpace(chat.ErrorDetails)
                    ? chat.ErrorDetails
                    : ActionError;
                HasActionError = !isReserve && !isStalled;
            }
            else if (chat?.State is ModelStates.Loaded or ModelStates.Loading)
            {
                HasDesktopReserveWarning = false;
                DesktopReserveWarningMessage = "";
                ActionError = "";
                ErrorDetails = "";
                HasActionError = false;
            }
        }

        Today.Clear();
        foreach (var a in activity.Where(a => a.Requests > 0).OrderByDescending(a => a.LastSeen))
            Today.Add(new TodayRow(a.AppName, TodayDetail(a)));
        HasToday = Today.Count > 0;
        NoToday = !HasToday;
        TodayEmptyText = _s.Get("Vm_TodayNone");
        LastRequest = activity.Where(a => a.Requests > 0 && a.LastSeen is not null).MaxBy(a => a.LastSeen);
        UpdateLiveStatus();
        Updated?.Invoke();
    }

    private void UpdateLiveStatus()
    {
        var chat = ChatOf(Status);
        LiveStatus = LiveStateModel.Evaluate(
            hostConnected: Status is not null,
            chatModelState: chat?.State,
            isLoadingModel: IsLoadingModel,
            actionPending: ActionPending,
            isGenerating: IsGenerating,
            hasActiveJob: HasActiveJob,
            hasActiveJobAppId: !string.IsNullOrEmpty(ActiveJobAppId),
            hasMemory: HasMemory,
            hasActionError: HasActionError,
            hasErrorDetails: !string.IsNullOrWhiteSpace(ErrorDetails),
            hasDesktopReserveWarning: HasDesktopReserveWarning,
            hasTeardownStalledWarning: HasTeardownStalledWarning,
            canCancelLoad: CanCancelLoad);
    }

    private static ModelStatus? ChatOf(HostStatus? status) =>
        status is not null && status.Models.TryGetValue(ModelKinds.Chat, out var m) ? m : null;

    private static double Share(long used, long total) => total <= 0 ? 0 : Math.Clamp(100.0 * used / total, 0, 100);

    private string TodayDetail(AppActivity a) => _s.Format(a.Requests == 1 ? "Vm_TodayRow1" : "Vm_TodayRow", a.Requests, SeenText(a.LastSeen));

    /// <summary>"just now", "5 min ago" or "3 h ago".</summary>
    public string SeenText(DateTimeOffset? seen)
    {
        if (seen is not { } at) return _s.Get("Vm_SeenNever");
        var age = _time.GetUtcNow() - at;
        if (age < TimeSpan.FromMinutes(1)) return _s.Get("Vm_SeenNow");
        if (age < TimeSpan.FromHours(1)) return _s.Format("Vm_SeenMinutes", (int)age.TotalMinutes);
        return _s.Format("Vm_SeenHours", (int)age.TotalHours);
    }

    [RelayCommand]
    private async Task UseSafeSettingsAsync()
    {
        try
        {
            var settings = await _host.GetSettingsAsync().ConfigureAwait(false);
            settings.ContextTokensOverride = null;
            settings.ParallelSlotsOverride = null;
            await _host.SetSettingsAsync(settings).ConfigureAwait(false);
            _ui.Post(() =>
            {
                HasDesktopReserveWarning = false;
                DesktopReserveWarningMessage = "";
                HasActionError = false;
                ActionError = "";
            });
            await RefreshAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
        }
    }

    [RelayCommand]
    private void CopyErrorDetails()
    {
        if (!string.IsNullOrWhiteSpace(ErrorDetails))
        {
            CopyToClipboard?.Invoke(ErrorDetails);
        }
    }

    private void UpdateLoadProgressDisplay(ModelStatus chat)
    {
        if (chat.LoadBytesTotal is { } total && total > 0)
        {
            var read = Math.Clamp(chat.LoadBytesRead ?? 0, 0, total);
            var pct = (int)Math.Clamp(Math.Round(100.0 * read / total), 0, 99);
            IsLoadIndeterminate = false;
            LoadProgressPercent = pct;
            LoadProgressText = _s.Format("Vm_LiveLoadingBytes", Fmt.Bytes(read), Fmt.Bytes(total), pct);
            return;
        }

        if (chat.LoadProgress > 0)
        {
            var pct = (int)Math.Clamp(Math.Round(chat.LoadProgress * 100.0), 1, 99);
            IsLoadIndeterminate = false;
            LoadProgressPercent = pct;
            LoadProgressText = _s.Format("Vm_LiveLoadingPercent", pct);
            return;
        }

        IsLoadIndeterminate = true;
        LoadProgressPercent = 0;
        LoadProgressText = _s.Get("Vm_LivePendingLoad");
    }

    [RelayCommand]
    private Task UnloadAsync() => EngineActionAsync(load: false);

    [RelayCommand]
    private Task LoadAsync() => EngineActionAsync(load: true);

    [RelayCommand]
    private async Task CancelLoadAsync()
    {
        if (_cancellingLoad || !CanCancelLoad) return;
        _loadCancelledByUser = true;
        _cancellingLoad = true;
        CanCancelLoad = false;
        IsLoadingModel = false;
        ActionPending = true;
        PendingText = _s.Get("Vm_LivePendingCancel");
        string? failure = null;
        try
        {
            await Task.Yield();
            await _host.CancelLoadEngineAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            failure = _s.Get("Vm_NoHostTitle");
        }
        catch (HostRequestException ex)
        {
            failure = ex.Message;
        }

        _cancellingLoad = false;
        _ui.Post(() =>
        {
            ActionPending = false;
            PendingText = "";
            if (failure is not null)
            {
                if (failure.Contains("graphics driver is still freeing memory", StringComparison.OrdinalIgnoreCase))
                {
                    HasTeardownStalledWarning = true;
                    TeardownStalledMessage = _s.Get("Vm_TeardownStalled");
                }
                else
                {
                    ActionError = _s.Format("Vm_LiveUnloadFailed", HostErrorLocalizer.FormatEngineReason(_s, failure));
                    HasActionError = true;
                }
            }
        });
        if (failure is null) await RefreshAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task PauseActiveAppAsync()
    {
        var appId = ActiveJobAppId;
        if (ActionPending || string.IsNullOrEmpty(appId)) return;
        ActionPending = true;
        CanPauseActiveApp = false;
        CanCancelActiveJob = false;
        PendingText = _s.Get("Vm_LivePendingPause");
        HasActionError = false;
        ActionError = "";
        string? failure = null;
        try
        {
            await Task.Yield();
            await _host.SetAppControlAsync(appId, paused: true, priority: null).ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            failure = _s.Get("Vm_NoHostTitle");
        }
        catch (HostRequestException ex)
        {
            failure = ex.Message;
        }

        _ui.Post(() =>
        {
            ActionPending = false;
            PendingText = "";
            if (failure is not null)
            {
                ActionError = _s.Format("Vm_LivePauseFailed", failure);
                HasActionError = true;
            }
        });
        if (failure is null) await RefreshAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task CancelActiveJobAsync()
    {
        if (ActionPending || !HasActiveJob) return;
        ActionPending = true;
        CanPauseActiveApp = false;
        CanCancelActiveJob = false;
        PendingText = _s.Get("Vm_LivePendingCancel");
        HasActionError = false;
        ActionError = "";
        string? failure = null;
        try
        {
            await Task.Yield();
            if (string.IsNullOrEmpty(ActiveJobAppId) || string.Equals(ActiveJobAppId, "tryit", StringComparison.OrdinalIgnoreCase))
            {
                await _host.CancelTryItAsync().ConfigureAwait(false);
            }
            else
            {
                await _host.UnloadEngineAsync().ConfigureAwait(false);
            }
        }
        catch (HostUnavailableException)
        {
            failure = _s.Get("Vm_NoHostTitle");
        }
        catch (HostRequestException ex)
        {
            failure = ex.Message;
        }

        _ui.Post(() =>
        {
            ActionPending = false;
            PendingText = "";
            if (failure is not null)
            {
                ActionError = _s.Format("Vm_LiveCancelFailed", failure);
                HasActionError = true;
            }
        });
        if (failure is null) await RefreshAsync().ConfigureAwait(false);
    }

    private async Task EngineActionAsync(bool load)
    {
        if (ActionPending || (load ? !CanLoad : !CanUnload)) return;
        // Same frame: the buttons go pending before any work starts.
        var wasUnload = CanUnload;
        var wasLoad = CanLoad;
        if (load) _loadCancelledByUser = false;
        ActionPending = true;
        CanUnload = false;
        CanLoad = false;
        if (load)
        {
            IsLoadingModel = true;
            CanCancelLoad = true;
            IsLoadIndeterminate = true;
            LoadProgressPercent = 0;
            LoadProgressText = _s.Get("Vm_LivePendingLoad");
            HasTeardownStalledWarning = false;
            TeardownStalledMessage = "";
        }

        PendingText = _s.Get(load ? "Vm_LivePendingLoad" : "Vm_LivePendingUnload");
        HasActionError = false;
        ActionError = "";
        ErrorDetails = "";
        string? failure = null;
        string? details = null;
        try
        {
            await Task.Yield(); // let the pending state render before the call goes out
            if (load) await _host.LoadEngineAsync().ConfigureAwait(false);
            else await _host.UnloadEngineAsync().ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            failure = _s.Get("Vm_NoHostTitle");
        }
        catch (HostRequestException ex)
        {
            failure = ex.Message;
            try
            {
                var snap = await _host.GetStatusAsync(CancellationToken.None).ConfigureAwait(false);
                if (snap.Status?.Models.TryGetValue(ModelKinds.Chat, out var chat) == true)
                {
                    details = chat.ErrorDetails;
                }
            }
            catch (Exception refreshedEx) when (refreshedEx is HostUnavailableException or HostRequestException)
            {
            }
        }

        var cancelledByUser = load && _loadCancelledByUser;
        _ui.Post(() =>
        {
            ActionPending = false;
            PendingText = "";
            if (load)
            {
                IsLoadingModel = false;
                CanCancelLoad = false;
            }

            if (failure is not null && !cancelledByUser)
            {
                // Roll back to what was shown before, and say why.
                CanUnload = wasUnload;
                CanLoad = wasLoad;
                var localized = HostErrorLocalizer.FormatEngineReason(_s, failure);
                if (failure.Contains("graphics driver is still freeing memory", StringComparison.OrdinalIgnoreCase))
                {
                    HasTeardownStalledWarning = true;
                    TeardownStalledMessage = _s.Get("Vm_TeardownStalled");
                }
                else
                {
                    ActionError = _s.Format(load ? "Vm_LiveLoadFailed" : "Vm_LiveUnloadFailed", localized);
                    ErrorDetails = !string.IsNullOrWhiteSpace(details) ? details : ActionError;
                    HasActionError = true;
                }
            }
        });
        if (failure is null || cancelledByUser) await RefreshAsync().ConfigureAwait(false);
    }

    public void Dispose() => Stop();
}
