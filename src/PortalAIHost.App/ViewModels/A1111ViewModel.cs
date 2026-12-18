using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One discovered Automatic1111 / Forge checkpoint model row shown in the Settings card.</summary>
public sealed class A1111ModelRow(A1111ModelSummary summary)
{
    public string Title => summary.Title;
    public string ModelName => summary.ModelName;
    public string EngineId => summary.EngineId;
}

/// <summary>
/// Settings ViewModel for the Automatic1111 / Forge generation backend card: URL (default http://127.0.0.1:7860),
/// enabled switch, Save and Test connection buttons, Online (N models) / Offline status, and discovered models.
/// </summary>
public sealed partial class A1111ViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private bool _loading;
    private string? _backendStatus;

    public A1111ViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _statusText = strings.Get("Vm_A1111StatusIdle");
        _offlineChipText = strings.Get("Vm_WwStatusOffline");
    }

    public ObservableCollection<A1111ModelRow> Models { get; } = [];

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _url = "http://127.0.0.1:7860";
    [ObservableProperty] private string _statusText;
    [ObservableProperty] private string _offlineChipText;
    [ObservableProperty] private bool _isOnline;
    [ObservableProperty] private bool _isOffline;
    [ObservableProperty] private bool _testing;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = "";

    public bool StatusIsGood => IsOnline;
    public bool StatusIsQuiet => !IsOnline;
    public bool HasModels => Models.Count > 0;
    public bool ShowNoModels => Models.Count == 0;
    public bool CanTest => !Testing;

    public A1111Status StateModel => A1111StateModel.Evaluate(
        hostConnected: _shell.Connected,
        enabled: Enabled,
        url: Url,
        testing: Testing,
        hasError: HasError,
        errorMessage: ErrorMessage,
        backendStatus: _backendStatus,
        modelCount: Models.Count);

    partial void OnEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(StateModel));
        if (_loading) return;
        _ = SaveAsync();
    }

    partial void OnUrlChanged(string value) => OnPropertyChanged(nameof(StateModel));

    partial void OnIsOnlineChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusIsGood));
        OnPropertyChanged(nameof(StatusIsQuiet));
    }

    partial void OnTestingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanTest));
        OnPropertyChanged(nameof(StateModel));
    }

    partial void OnHasErrorChanged(bool value) => OnPropertyChanged(nameof(StateModel));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(StateModel));

    public async Task LoadAsync()
    {
        try
        {
            var cfg = await _shell.Host.GetA1111Async().ConfigureAwait(false);
            Apply(cfg);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
            // Host unavailable is already surfaced by WorksWithViewModel.
        }
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        ClearError();
        try
        {
            var cfg = await _shell.Host.SaveA1111Async(new A1111SaveCommand
            {
                Enabled = Enabled,
                Url = Url,
            }).ConfigureAwait(false);
            Apply(cfg);
        }
        catch (HostRequestException ex)
        {
            SetError(string.IsNullOrWhiteSpace(ex.Message) ? _s.Get("Vm_A1111InvalidUrl") : ex.Message);
        }
        catch (HostUnavailableException)
        {
            SetError(_s.Get("Vm_NoHostTitle"));
        }
    }

    [RelayCommand]
    public async Task TestConnectionAsync()
    {
        ClearError();
        _ui.Post(() => Testing = true);
        try
        {
            var result = await _shell.Host.TestA1111Async(Url).ConfigureAwait(false);
            _ui.Post(() =>
            {
                Testing = false;
                if (result.Reachable)
                {
                    _backendStatus = BackendStatuses.Running;
                    IsOnline = true;
                    IsOffline = false;
                    StatusText = OnlineText(result.ModelCount);
                    ReplaceModels(result.Models);
                }
                else
                {
                    _backendStatus = result.Status;
                    IsOnline = false;
                    IsOffline = result.Status is BackendStatuses.NotRunning or BackendStatuses.Error;
                    StatusText = _s.Get("Vm_A1111StatusOffline");
                    ReplaceModels([]);
                    var friendly = FriendlyTestError(result);
                    if (!string.IsNullOrWhiteSpace(friendly))
                    {
                        SetError(friendly);
                    }
                }
                OnPropertyChanged(nameof(StateModel));
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                Testing = false;
                _backendStatus = BackendStatuses.Error;
                IsOnline = false;
                IsOffline = true;
                StatusText = _s.Get("Vm_A1111StatusOffline");
                SetError(ex.Message);
                OnPropertyChanged(nameof(StateModel));
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                Testing = false;
                SetError(_s.Get("Vm_NoHostTitle"));
            });
        }
    }

    private void Apply(A1111Config cfg)
    {
        _ui.Post(() =>
        {
            _loading = true;
            try
            {
                Enabled = cfg.Enabled;
                Url = cfg.Url;
                _backendStatus = cfg.Status;
                IsOnline = cfg.Enabled && cfg.Status == BackendStatuses.Running;
                IsOffline = cfg.Enabled && cfg.Status is BackendStatuses.NotRunning or BackendStatuses.Error;
                StatusText = !cfg.Enabled
                    ? _s.Get("Vm_A1111StatusDisabled")
                    : cfg.Status switch
                    {
                        BackendStatuses.Running => OnlineText(cfg.ModelCount),
                        BackendStatuses.NotRunning or BackendStatuses.Error => _s.Get("Vm_A1111StatusOffline"),
                        _ => _s.Get("Vm_A1111StatusIdle"),
                    };
                ReplaceModels(cfg.Models);
            }
            finally
            {
                _loading = false;
            }
        });
    }

    private void ReplaceModels(IReadOnlyList<A1111ModelSummary> models)
    {
        Models.Clear();
        foreach (var m in models)
        {
            Models.Add(new A1111ModelRow(m));
        }

        OnPropertyChanged(nameof(HasModels));
        OnPropertyChanged(nameof(ShowNoModels));
        OnPropertyChanged(nameof(StateModel));
    }

    private string OnlineText(int count) =>
        count == 1 ? _s.Get("Vm_A1111StatusOnline1") : _s.Format("Vm_A1111StatusOnlineN", count);

    private string? FriendlyTestError(A1111TestResult result) => result.ErrorCode switch
    {
        "invalid_url" => _s.Get("Vm_A1111InvalidUrl"),
        "http_error" => _s.Format("Vm_A1111ErrorHttp", result.Message ?? ""),
        "invalid_response" => _s.Get("Vm_A1111ErrorInvalidResponse"),
        "offline" => null,
        _ => result.Message,
    };

    private void ClearError() => _ui.Post(() =>
    {
        HasError = false;
        ErrorMessage = "";
    });

    private void SetError(string message) => _ui.Post(() =>
    {
        HasError = true;
        ErrorMessage = message;
    });
}
