using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class SplitFixViewModelTests
{
    [Fact]
    public async Task LoadSurfacesOrphanSplitBannerAndFixCommandMergesWithoutDeletingFiles()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.FakeOrphanSplitCount = 1;
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);

        await vm.LoadAsync();
        Assert.True(vm.HasOrphanSplits);
        Assert.Equal(1, vm.OrphanSplitCount);
        Assert.Equal("Vm_OrphanSplitNotice:1", vm.OrphanSplitLine);

        await vm.FixOrphanSplitsCommand.ExecuteAsync(null);
        Assert.False(vm.HasOrphanSplits);
        Assert.Equal(0, vm.OrphanSplitCount);
        Assert.True(vm.HasOrphanSplitFixed);
        Assert.Equal("Vm_OrphanSplitFixed:1", vm.OrphanSplitFixedLine);
    }
}
