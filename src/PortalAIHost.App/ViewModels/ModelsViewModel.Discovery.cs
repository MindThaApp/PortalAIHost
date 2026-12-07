using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

public sealed partial class ModelsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartDiscovery))]
    [NotifyPropertyChangedFor(nameof(HasDiscoveryResult))]
    private bool _discoveryBusy;

    [ObservableProperty] private double _discoveryPercent;
    [ObservableProperty] private string _discoveryLine = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiscoveryResult))]
    private string _discoveryResultLine = "";

    public bool CanStartDiscovery => !DiscoveryBusy;
    public bool HasDiscoveryResult => DiscoveryResultLine.Length > 0 && !DiscoveryBusy;

    /// <summary>Starts the 60 s deep drive scan for .gguf and .safetensors models >= 100 MB.</summary>
    [RelayCommand]
    private async Task SearchForModelsAsync()
    {
        if (DiscoveryBusy) return;
        _ui.Post(() =>
        {
            DiscoveryBusy = true;
            DiscoveryPercent = 0;
            DiscoveryResultLine = "";
            DiscoveryLine = _s.Get("Vm_DiscoveryScanning");
        });

        var error = await TryAsync(() => _shell.Host.StartDiscoveryScanAsync(deepDriveScan: true));
        if (error is not null)
        {
            _ui.Post(() =>
            {
                DiscoveryBusy = false;
                DiscoveryResultLine = _s.Format("Vm_DiscoveryFailed", error);
            });
        }
    }

    /// <summary>Cancels the running deep drive scan; models found so far stay listed.</summary>
    [RelayCommand]
    private Task CancelDiscoveryAsync() => Run(() => _shell.Host.CancelDiscoveryScanAsync());

    /// <summary>Opens a folder picker and adds the folder to watched model locations (in place, never copied).</summary>
    [RelayCommand]
    private async Task BrowseForModelsAsync()
    {
        if (_picker is null) return;
        var folder = await _picker.PickFolderAsync();
        if (string.IsNullOrEmpty(folder)) return;
        var error = await TryAsync(() => _shell.Host.AddWatchedFolderAsync(folder));
        if (error is not null)
        {
            _ui.Post(() => ErrorLine = error);
            return;
        }

        _ui.Post(() => ErrorLine = "");
        await LoadAsync();
    }

    private void OnDiscoveryProgress(DiscoveryProgressEvent e) => _ui.Post(() =>
    {
        switch (e.State)
        {
            case StoreStates.Running:
                DiscoveryBusy = true;
                DiscoveryPercent = Math.Clamp(100 * e.Fraction, 0, 100);
                DiscoveryLine = e.FoundCount > 0
                    ? _s.Format("Vm_DiscoveryProgressFound", e.FoundCount)
                    : _s.Get("Vm_DiscoveryScanning");
                break;
            case StoreStates.Done:
                DiscoveryBusy = false;
                DiscoveryPercent = 100;
                DiscoveryResultLine = e.FoundCount > 0
                    ? _s.Format("Vm_DiscoveryDoneFound", e.FoundCount)
                    : _s.Get("Vm_DiscoveryDoneNone");
                _ = LoadAsync();
                break;
            case StoreStates.Cancelled:
                DiscoveryBusy = false;
                DiscoveryResultLine = e.FoundCount > 0
                    ? _s.Format("Vm_DiscoveryCancelledFound", e.FoundCount)
                    : _s.Get("Vm_DiscoveryCancelled");
                _ = LoadAsync();
                break;
            default:
                DiscoveryBusy = false;
                DiscoveryResultLine = _s.Format("Vm_DiscoveryFailed", e.Message ?? "");
                break;
        }
    });
}
