using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One imported ComfyUI workflow row shown in the ComfyUI Settings card.</summary>
public sealed class ComfyUiWorkflowRow(ComfyUiWorkflowSummary summary)
{
    public string Id => summary.Id;
    public string ModelId => summary.ModelId;
    public string Name => summary.Name;
    public string Kind => summary.Kind;
}

/// <summary>
/// Settings ViewModel for the ComfyUI generation backend card: URL (default http://127.0.0.1:8188),
/// enabled switch, Test connection button, status text, and imported workflows (API-format JSON).
/// </summary>
public sealed partial class ComfyUiViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private bool _loading;

    public ComfyUiViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _statusText = strings.Get("Vm_ComfyStatusIdle");
    }

    public ObservableCollection<ComfyUiWorkflowRow> Workflows { get; } = [];

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _url = "http://127.0.0.1:8188";
    [ObservableProperty] private string _statusText;
    [ObservableProperty] private bool _testing;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = "";

    // Import form fields
    [ObservableProperty] private string _importName = "";
    [ObservableProperty] private string _importJson = "";
    [ObservableProperty] private string _promptNodeId = "";
    [ObservableProperty] private string _negativeNodeId = "";
    [ObservableProperty] private string _seedNodeId = "";
    [ObservableProperty] private string _sizeNodeId = "";
    [ObservableProperty] private string _stepsNodeId = "";
    [ObservableProperty] private string _inputImageNodeId = "";

    public bool HasWorkflows => Workflows.Count > 0;
    public bool ShowNoWorkflows => Workflows.Count == 0;
    public bool CanTest => !Testing;

    partial void OnEnabledChanged(bool value)
    {
        if (_loading) return;
        _ = SaveAsync();
    }

    partial void OnTestingChanged(bool value) => OnPropertyChanged(nameof(CanTest));

    public async Task LoadAsync()
    {
        try
        {
            var cfg = await _shell.Host.GetComfyUiAsync().ConfigureAwait(false);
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
            var cfg = await _shell.Host.SaveComfyUiAsync(new ComfyUiSaveCommand
            {
                Enabled = Enabled,
                Url = Url,
            }).ConfigureAwait(false);
            Apply(cfg);
        }
        catch (HostRequestException ex)
        {
            SetError(ex.Message);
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
            var result = await _shell.Host.TestComfyUiAsync(Url).ConfigureAwait(false);
            _ui.Post(() =>
            {
                Testing = false;
                if (result.Reachable)
                {
                    StatusText = _s.Get("Vm_ComfyStatusConnected");
                }
                else
                {
                    StatusText = _s.Get("Vm_ComfyStatusOffline");
                    if (!string.IsNullOrWhiteSpace(result.Message))
                    {
                        SetError(result.Message);
                    }
                }
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                Testing = false;
                StatusText = _s.Get("Vm_ComfyStatusOffline");
                SetError(ex.Message);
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

    [RelayCommand]
    public async Task ImportWorkflowAsync()
    {
        ClearError();
        try
        {
            var cfg = await _shell.Host.ImportComfyUiWorkflowAsync(new ComfyUiImportCommand
            {
                Name = ImportName,
                Kind = "image",
                WorkflowJson = ImportJson,
                Mapping = new ComfyUiWorkflowMappingDto
                {
                    PromptNodeId = NullIfBlank(PromptNodeId),
                    NegativeNodeId = NullIfBlank(NegativeNodeId),
                    SeedNodeId = NullIfBlank(SeedNodeId),
                    SizeNodeId = NullIfBlank(SizeNodeId),
                    StepsNodeId = NullIfBlank(StepsNodeId),
                    InputImageNodeId = NullIfBlank(InputImageNodeId),
                },
            }).ConfigureAwait(false);
            Apply(cfg);
            _ui.Post(() =>
            {
                ImportName = "";
                ImportJson = "";
                PromptNodeId = "";
                NegativeNodeId = "";
                SeedNodeId = "";
                SizeNodeId = "";
                StepsNodeId = "";
                InputImageNodeId = "";
            });
        }
        catch (HostRequestException)
        {
            SetError(_s.Get("Vm_ComfyInvalidWorkflow"));
        }
        catch (HostUnavailableException)
        {
            SetError(_s.Get("Vm_NoHostTitle"));
        }
    }

    [RelayCommand]
    public async Task RemoveWorkflowAsync(string id)
    {
        ClearError();
        try
        {
            var cfg = await _shell.Host.RemoveComfyUiWorkflowAsync(id).ConfigureAwait(false);
            Apply(cfg);
        }
        catch (HostRequestException ex)
        {
            SetError(ex.Message);
        }
        catch (HostUnavailableException)
        {
            SetError(_s.Get("Vm_NoHostTitle"));
        }
    }

    private void Apply(ComfyUiConfig cfg)
    {
        _ui.Post(() =>
        {
            _loading = true;
            try
            {
                Enabled = cfg.Enabled;
                Url = cfg.Url;
                StatusText = cfg.Status switch
                {
                    BackendStatuses.Running => _s.Get("Vm_ComfyStatusConnected"),
                    BackendStatuses.NotRunning or BackendStatuses.Error => _s.Get("Vm_ComfyStatusOffline"),
                    BackendStatuses.Disabled => _s.Get("Vm_ComfyStatusDisabled"),
                    _ => _s.Get("Vm_ComfyStatusIdle"),
                };
                Workflows.Clear();
                foreach (var w in cfg.Workflows)
                {
                    Workflows.Add(new ComfyUiWorkflowRow(w));
                }

                OnPropertyChanged(nameof(HasWorkflows));
                OnPropertyChanged(nameof(ShowNoWorkflows));
            }
            finally
            {
                _loading = false;
            }
        });
    }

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

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
