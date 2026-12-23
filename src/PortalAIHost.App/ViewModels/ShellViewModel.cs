using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Holds the live connection to the host for the whole window: latest status, the start-the-host attempt,
/// and the queue of access requests waiting for the user's answer.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly IHostControl _host;
    private readonly IHostLauncher _launcher;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _strings;
    private readonly Queue<PendingApproval> _queue = new();
    private readonly CancellationTokenSource _cts = new();
    private bool _pumping;
    private bool _crashChoiceMade;

    public ShellViewModel(IHostControl host, IHostLauncher launcher, IUiDispatcher ui, IStrings strings, IAppState state)
    {
        _host = host;
        _launcher = launcher;
        _ui = ui;
        _strings = strings;
        State = state;
        host.StatusChanged += s => _ui.Post(() => Apply(s));
        host.ApprovalPending += a => _ui.Post(() => Enqueue(a));
        CloudConfirm = new CloudConfirmCoordinator(host, _cts.Token);
        host.CloudConfirmPending += r => _ui.Post(() => CloudConfirm.Enqueue(r));
        ClientLink = new ClientLinkViewModel(host, ui, strings);
        host.DeviceAlerted += OnDeviceAlert;
    }

    /// <summary>Asks the owner to confirm the price of each cloud video job before it is sent.</summary>
    public CloudConfirmCoordinator CloudConfirm { get; }

    /// <summary>The link to the home PC (client mode), shared by Home, Models, Settings and the tray.</summary>
    public ClientLinkViewModel ClientLink { get; }

    /// <summary>A new device paired, or one connected from away: the line the window shows until it is closed. Empty when none.</summary>
    [ObservableProperty] private string _deviceNotice = "";

    public bool HasDeviceNotice => DeviceNotice.Length > 0;

    partial void OnDeviceNoticeChanged(string value)
    {
        OnPropertyChanged(nameof(HasDeviceNotice));
        OnPropertyChanged(nameof(ShellStatus));
    }

    /// <summary>
    /// The host raised a device alert. The Windows notification is the host's; here the window shows a quiet line,
    /// unless the Devices notification kind is muted. The settings are read off the UI thread.
    /// </summary>
    private void OnDeviceAlert(DeviceAlert alert) => _ = Task.Run(async () =>
    {
        try
        {
            var settings = await _host.GetSettingsAsync(_cts.Token).ConfigureAwait(false);
            if (settings.MutedNotifications?.Contains(NotificationKinds.Devices) == true) return;
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or OperationCanceledException or IOException)
        {
            return;
        }

        var key = alert.Kind == "paired" ? "Vm_DeviceAlertPaired" : "Vm_DeviceAlertRelay";
        _ui.Post(() => DeviceNotice = _strings.Format(key, alert.DeviceName));
    });

    public IAppState State { get; }
    public IHostControl Host => _host;

    /// <summary>The first-run window asked to open the pairing dialog as soon as the main window is ready.</summary>
    public bool PairOnStart { get; set; }

    [ObservableProperty]
    private HostSnapshot _snapshot = HostSnapshot.NoHost;

    [ObservableProperty]
    private bool _starting;

    [ObservableProperty]
    private bool _connecting;

    [ObservableProperty]
    private string _startMessage = "";

    /// <summary>True until first-run setup has been finished or skipped.</summary>
    [ObservableProperty]
    private bool _showFirstRun;

    public bool Connected => Snapshot.Connected;

    /// <summary>Explicit state model snapshot for the shell window.</summary>
    public ShellStatus ShellStatus => ShellStateModel.Evaluate(
        hostConnected: Connected,
        starting: Starting || Connecting,
        hasStartError: !Starting && !Connecting && !Connected && !string.IsNullOrWhiteSpace(StartMessage),
        showFirstRun: ShowFirstRun,
        pendingApprovalCount: PendingCount,
        hasDeviceNotice: HasDeviceNotice);

    partial void OnStartingChanged(bool value) => OnPropertyChanged(nameof(ShellStatus));

    partial void OnConnectingChanged(bool value) => OnPropertyChanged(nameof(ShellStatus));

    partial void OnStartMessageChanged(string value) => OnPropertyChanged(nameof(ShellStatus));

    partial void OnShowFirstRunChanged(bool value) => OnPropertyChanged(nameof(ShellStatus));

    partial void OnPendingCountChanged(int value) => OnPropertyChanged(nameof(ShellStatus));

    public event Action? SnapshotChanged;

    /// <summary>Raised after an access request was answered, so lists of connected apps can refresh at once.</summary>
    public event Action? ClientsChanged;

    /// <summary>Set by the window: shows the approval prompt. Returns true for Allow, false for Deny, null when closed without an answer.</summary>
    public Func<PendingApproval, Task<bool?>>? ApprovalPresenter { get; set; }

    /// <summary>Set by the app: starts or stops sending crash reports in this process at once.</summary>
    public Action<bool>? CrashReportsApplier { get; set; }

    /// <summary>Raised when crash-report preference or unreadable-settings status changes.</summary>
    public event Action? CrashReportsStateChanged;

    /// <summary>True when either local app state or host settings could not be read and crash reporting fell back to off.</summary>
    public bool CrashReportsReadFailed => State.CrashReportsReadFailed || (Snapshot.SettingsReadFailed && !_crashChoiceMade);

    /// <summary>Effective crash-report setting for this run (always false when settings could not be read).</summary>
    public bool EffectiveSendCrashReports => !CrashReportsReadFailed && State.SendCrashReports;

    /// <summary>Saves the person's crash-report choice, applies it here at once and tells the host. Never asks again.</summary>
    public async Task SetSendCrashReportsAsync(bool on)
    {
        _crashChoiceMade = true;
        State.SaveSendCrashReports(on);
        CrashReportsApplier?.Invoke(on);
        CrashReportsStateChanged?.Invoke();
        await SyncCrashReportsAsync(force: true).ConfigureAwait(false);
        ClientLink.Poke();
    }

    /// <summary>Makes the host follow the window's choice. The host being away is fine: it is synced on the next connect.</summary>
    public Task SyncCrashReportsAsync() => SyncCrashReportsAsync(force: false);

    private async Task SyncCrashReportsAsync(bool force)
    {
        if (!force && CrashReportsReadFailed)
        {
            return;
        }

        try
        {
            var s = await _host.GetSettingsAsync(_cts.Token).ConfigureAwait(false);
            if (s.SendCrashReports == State.SendCrashReports) return;
            s.SendCrashReports = State.SendCrashReports;
            await _host.SetSettingsAsync(s, _cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or OperationCanceledException or IOException)
        {
        }
    }

    /// <summary>Marks the shell as connecting before background initialization starts, so first paint does not show "host stopped".</summary>
    public void BeginInitializing() => _ui.Post(() => Connecting = true);

    public async Task InitializeAsync()
    {
        _ui.Post(() => Connecting = true);
        try
        {
            await RefreshAsync().ConfigureAwait(false);
            if (!Snapshot.Connected)
                await StartHostAsync().ConfigureAwait(false);
            _ui.Post(() =>
            {
                Connecting = false;
                ShowFirstRun = !State.FirstRunDone && NeedsSetup(Snapshot);
            });
            _ = SyncCrashReportsAsync().Observe("shell.sync_crash_reports");
            _ = PollAsync();
        }
        finally
        {
            _ui.Post(() => Connecting = false);
        }
    }

    private static bool NeedsSetup(HostSnapshot s) =>
        s.Connected && s.Status is { } st && !st.Models.Values.Any(m => m.State != Portal.AiHost.Contracts.ModelStates.NotInstalled);

    public async Task RefreshAsync()
    {
        HostSnapshot s;
        try
        {
            s = await _host.GetStatusAsync(_cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HostUnavailableException or IOException)
        {
            s = HostSnapshot.NoHost;
        }
        catch (Exception ex) when (ex is OperationCanceledException or HostRequestException)
        {
            return;
        }
        _ui.Post(() => Apply(s));
    }

    private async Task PollAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
                await RefreshAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Tries to start the host, then checks again. Safe to call when it is already running.</summary>
    public async Task StartHostAsync()
    {
        _ui.Post(() => { Starting = true; StartMessage = _strings.Get("Vm_Starting"); });
        var requested = false;
        try
        {
            requested = await _launcher.StartHostAsync(_cts.Token).ConfigureAwait(false);
            if (requested) await RefreshAsync().ConfigureAwait(false);
        }
        finally
        {
            _ui.Post(() =>
            {
                Starting = false;
                StartMessage = Snapshot.Connected ? "" : _strings.Get(_launcher.FailureKey ?? "Vm_StartFailed");
            });
        }
    }

    private void Apply(HostSnapshot s)
    {
        var wasConnected = Snapshot.Connected;
        var prevReadFailed = CrashReportsReadFailed;
        if (!wasConnected && !s.Connected && Equals(Snapshot, s))
        {
            return;
        }

        Snapshot = s;
        if (CrashReportsReadFailed && !prevReadFailed)
        {
            CrashReportsApplier?.Invoke(false);
        }

        if (CrashReportsReadFailed != prevReadFailed)
        {
            CrashReportsStateChanged?.Invoke();
        }

        OnPropertyChanged(nameof(Connected));
        OnPropertyChanged(nameof(ShellStatus));
        SnapshotChanged?.Invoke();
        if (s.Connected && !wasConnected)
        {
            _ = LoadPendingAsync();
            _ = CloudConfirm.LoadPendingAsync();
        }
    }

    private async Task LoadPendingAsync()
    {
        try
        {
            var list = await _host.ListApprovalsAsync(_cts.Token).ConfigureAwait(false);
            _ui.Post(() => { foreach (var a in list) Enqueue(a); });
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or OperationCanceledException or IOException)
        {
        }
    }

    private void Enqueue(PendingApproval a)
    {
        if (_queue.Any(q => q.RequestId == a.RequestId) || Current?.RequestId == a.RequestId) return;
        _queue.Enqueue(a);
        PendingCount = _queue.Count + (Current is null ? 0 : 1);
        _ = PumpApprovalsAsync();
    }

    public PendingApproval? Current { get; private set; }

    [ObservableProperty]
    private int _pendingCount;

    /// <summary>Shows one approval prompt at a time, in the order asked, and sends the answer to the host.</summary>
    public async Task PumpApprovalsAsync()
    {
        if (_pumping || ApprovalPresenter is null) return;
        _pumping = true;
        try
        {
            while (_queue.Count > 0)
            {
                var next = _queue.Dequeue();
                Current = next;
                PendingCount = _queue.Count + 1;
                if (next.ExpiresAt < DateTimeOffset.Now) continue;
                var answer = await ApprovalPresenter(next);
                try
                {
                    if (answer == true) await _host.ApproveAsync(next.RequestId, _cts.Token);
                    else if (answer == false) await _host.DenyAsync(next.RequestId, _cts.Token);
                }
                catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or OperationCanceledException or IOException)
                {
                }
            }
        }
        finally
        {
            Current = null;
            PendingCount = 0;
            _pumping = false;
        }
        await RefreshAsync();
        _ui.Post(() => ClientsChanged?.Invoke());
    }

    private readonly List<Func<Task>> _flushers = new();

    /// <summary>Registers work that must finish before the window closes (for example a removal still waiting to be sent).</summary>
    public void AddFlush(Func<Task> flush) { lock (_flushers) _flushers.Add(flush); }

    public void RemoveFlush(Func<Task> flush) { lock (_flushers) _flushers.Remove(flush); }

    /// <summary>Runs every registered flush. Failures are left to each flush to report.</summary>
    public async Task FlushAsync()
    {
        Func<Task>[] all;
        lock (_flushers) all = _flushers.ToArray();
        foreach (var f in all) await f().ConfigureAwait(false);
    }

    public void CompleteFirstRun()
    {
        State.MarkFirstRunDone();
        ShowFirstRun = false;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
