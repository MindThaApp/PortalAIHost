using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// The tray pop-up: a state-first header, tiles (model, memory, last request, queue) and text buttons.
/// All numbers come from <see cref="LiveViewModel"/>, which reads the host only while the pop-up is shown.
/// </summary>
public sealed partial class TrayPopupViewModel : ObservableObject, IDisposable
{
    private readonly IStrings _s;

    public TrayPopupViewModel(IHostControl host, IUiDispatcher ui, IStrings strings, TimeProvider? time = null, TimeSpan? interval = null, ClientLinkViewModel? link = null)
    {
        _s = strings;
        Link = link;
        if (link is not null) link.PropertyChanged += OnLinkChanged;
        Live = new LiveViewModel(host, ui, strings, time, interval);
        Live.Updated += Update;
        Update();
    }

    public LiveViewModel Live { get; }

    /// <summary>The home PC link (client mode), or null when the pop-up runs without one.</summary>
    public ClientLinkViewModel? Link { get; }

    /// <summary>"Connected - home network", "Not reachable" and so on; empty outside client mode.</summary>
    [ObservableProperty] private string _linkLine = "";
    [ObservableProperty] private bool _hasLinkLine;

    private void OnLinkChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Update();

    /// <summary>Set by the window: opens the main window and closes the pop-up.</summary>
    public Action? OpenApp { get; set; }

    [ObservableProperty] private string _header = "";
    [ObservableProperty] private bool _isOff;
    [ObservableProperty] private string _modelName = "";
    [ObservableProperty] private string _memoryLine = "";
    [ObservableProperty] private string _lastRequestLine = "";
    [ObservableProperty] private string _queueLine = "";
    [ObservableProperty] private bool _hasActiveJob;
    [ObservableProperty] private string _activeJobTitle = "";
    [ObservableProperty] private string _activeJobDetail = "";
    [ObservableProperty] private bool _canPauseActiveApp;
    [ObservableProperty] private bool _canCancelActiveJob;
    [ObservableProperty] private string _pauseActiveAppTip = "";
    [ObservableProperty] private string _cancelActiveJobTip = "";
    [ObservableProperty] private TrayPopupStatus _popupStatus = TrayPopupStateModel.Evaluate(
        hostConnected: false,
        hostState: null,
        chatModelFailed: false,
        isLoadingModel: false,
        hasActiveJob: false,
        canLoad: false,
        canUnload: false,
        canCancelLoad: false,
        canPauseActiveApp: false,
        canCancelActiveJob: false,
        isClientMode: false);

    /// <summary>Starts reading the host (every 1.5 s). Call when the pop-up is shown.</summary>
    public void Show() => Live.Start();

    /// <summary>Stops reading. Call when the pop-up hides.</summary>
    public void Hide() => Live.Stop();

    [RelayCommand]
    private void Open() => OpenApp?.Invoke();

    private void Update()
    {
        UpdateLink();
        UpdateHost();
    }

    private void UpdateLink()
    {
        var link = Link;
        var on = link is { IsClientMode: true };
        LinkLine = !on ? "" : link!.UsingLaptopModel ? link.UsingLaptopText : _s.Format("Vm_TrayLink", link.PcName, link.ChipText);
        HasLinkLine = LinkLine.Length > 0;
    }

    private void UpdateHost()
    {
        var status = Live.Status;
        IsOff = status is null;
        HasActiveJob = Live.HasActiveJob;
        ActiveJobTitle = Live.ActiveJobTitle;
        ActiveJobDetail = Live.ActiveJobDetail;
        CanPauseActiveApp = Live.CanPauseActiveApp;
        CanCancelActiveJob = Live.CanCancelActiveJob;
        PauseActiveAppTip = !string.IsNullOrEmpty(Live.ActiveJobAppName)
            ? _s.Format("Vm_TrayPauseAppTip", Live.ActiveJobAppName)
            : _s.Get("Vm_TrayPauseGenericTip");
        CancelActiveJobTip = _s.Get("Vm_TrayCancelJobTip");
        if (status is null)
        {
            PopupStatus = TrayPopupStateModel.Evaluate(
                hostConnected: false,
                hostState: null,
                chatModelFailed: false,
                isLoadingModel: false,
                hasActiveJob: false,
                canLoad: false,
                canUnload: false,
                canCancelLoad: false,
                canPauseActiveApp: false,
                canCancelActiveJob: false,
                isClientMode: Link is { IsClientMode: true });
            Header = _s.Get("Vm_TrayOff");
            ModelName = "";
            MemoryLine = "";
            LastRequestLine = _s.Get("Vm_TrayLastNone");
            QueueLine = Live.QueueLine;
            return;
        }

        status.Models.TryGetValue(ModelKinds.Chat, out var chat);
        var chatFailed = chat?.State == ModelStates.Failed && !string.IsNullOrWhiteSpace(chat.Error);
        PopupStatus = TrayPopupStateModel.Evaluate(
            hostConnected: true,
            hostState: status.State,
            chatModelFailed: chatFailed,
            isLoadingModel: Live.IsLoadingModel,
            hasActiveJob: Live.HasActiveJob,
            canLoad: Live.CanLoad,
            canUnload: Live.CanUnload,
            canCancelLoad: Live.CanCancelLoad,
            canPauseActiveApp: Live.CanPauseActiveApp,
            canCancelActiveJob: Live.CanCancelActiveJob,
            isClientMode: Link is { IsClientMode: true });
        var name = chat?.DisplayName ?? "";
        var busyApps = Live.IsGenerating ? Live.ActivityTitleApps : "";
        Header = status.State switch
        {
            HostStates.Busy => busyApps.Length > 0 ? _s.Format("Vm_TrayBusy", busyApps) : _s.Get("Vm_TrayBusyOther"),
            HostStates.Ready => _s.Format("Vm_TrayReady", name),
            HostStates.Loading => _s.Format("Vm_TrayLoading", name),
            HostStates.Idle => chat?.State == ModelStates.Failed && !string.IsNullOrWhiteSpace(chat.Error)
                ? _s.Format("Vm_TrayFailed", name, chat.Error)
                : _s.Format("Vm_TrayIdle", name),
            HostStates.NoModel or HostStates.Downloading => _s.Get("Vm_TrayNoModel"),
            _ => chat is not null && !string.IsNullOrWhiteSpace(chat.Error)
                ? _s.Format("Vm_TrayFailed", name, chat.Error)
                : _s.Get("Vm_StateError"),
        };
        ModelName = name;
        MemoryLine = Live.HasMemory ? Live.RamLine : "";
        QueueLine = Live.QueueLine;
        LastRequestLine = Live.LastRequest is { } last
            ? _s.Format("Vm_TrayLast", last.AppName, Live.SeenText(last.LastSeen))
            : _s.Get("Vm_TrayLastNone");
    }

    public void Dispose()
    {
        Live.Updated -= Update;
        if (Link is not null) Link.PropertyChanged -= OnLinkChanged;
        Live.Dispose();
    }
}
