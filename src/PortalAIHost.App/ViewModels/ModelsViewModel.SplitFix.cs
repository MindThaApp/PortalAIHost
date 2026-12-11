using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

public sealed partial class ModelsViewModel
{
    [ObservableProperty] private int _orphanSplitCount;
    [ObservableProperty] private bool _hasOrphanSplits;
    [ObservableProperty] private string _orphanSplitLine = "";
    [ObservableProperty] private string _orphanSplitFixedLine = "";
    [ObservableProperty] private bool _hasOrphanSplitFixed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFixOrphanSplits))]
    private bool _fixingOrphanSplits;

    public bool CanFixOrphanSplits => !FixingOrphanSplits;

    private void ApplyOrphanSplits(int count)
    {
        OrphanSplitCount = count;
        OrphanSplitLine = count > 0 ? _s.Format("Vm_OrphanSplitNotice", count) : "";
        HasOrphanSplits = count > 0;
    }

    [RelayCommand]
    private async Task FixOrphanSplitsAsync()
    {
        if (FixingOrphanSplits)
        {
            return;
        }

        FixingOrphanSplits = true;
        HasOrphanSplitFixed = false;
        OrphanSplitFixedLine = "";
        try
        {
            var result = await _shell.Host.GroupSplitModelsAsync().ConfigureAwait(false);
            await LoadAsync().ConfigureAwait(false);
            if (result.GroupedModelsCount > 0)
            {
                _ui.Post(() =>
                {
                    OrphanSplitFixedLine = _s.Format("Vm_OrphanSplitFixed", result.GroupedModelsCount);
                    HasOrphanSplitFixed = true;
                });
            }
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => ErrorLine = _s.Get("Vm_NoHostTitle"));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => ErrorLine = ex.Message);
        }
        finally
        {
            _ui.Post(() => FixingOrphanSplits = false);
        }
    }
}
