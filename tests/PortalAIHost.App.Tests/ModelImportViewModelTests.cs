using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

internal sealed class FakePicker(string? path) : IModelFilePicker
{
    public int Asked { get; private set; }
    public Task<string?> PickModelFileAsync() { Asked++; return Task.FromResult(path); }
}

public class ModelImportViewModelTests
{
    private static ModelsViewModel Make(Rig rig, IModelFilePicker picker) =>
        new(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, null, null, picker);

    [Fact]
    public async Task Cancelling_the_picker_asks_nothing_of_the_host()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var picker = new FakePicker(null);
        var vm = Make(rig, picker);
        await vm.AddOwnModelCommand.ExecuteAsync(null);
        Assert.Equal(1, picker.Asked);
        Assert.Empty(rig.Host.Imports);
        Assert.False(vm.StoreBusy);
    }

    [Fact]
    public async Task A_picked_file_is_linked_in_place_by_default_and_can_be_explicitly_copied()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig, new FakePicker(@"C:\Temp\my-model.gguf"));
        await vm.LoadAsync();
        await vm.AddOwnModelCommand.ExecuteAsync(null);

        Assert.Equal([(@"C:\Temp\my-model.gguf", false)], rig.Host.ImportCalls);
        await vm.LoadAsync();
        var linked = vm.Models.Single(m => m.ExistingCopy);
        Assert.True(linked.Installed);
        Assert.True(linked.IsLinked);
        Assert.Equal("Vm_LinkedBadge", linked.LinkedBadgeText);
        Assert.Equal("", linked.Badge);
        Assert.True(linked.CanStopUsing);
        Assert.False(linked.CanRemove);
        Assert.True(linked.CanCopyIntoStore);
        Assert.Equal("Vm_CopyIntoHostFormat:" + linked.SizeText, linked.CopyIntoHostText);
        Assert.True(linked.CanActivate);
        Assert.StartsWith("Vm_StopUsingBody", linked.RemoveBody);
        Assert.False(vm.StoreBusy);

        // Explicit secondary opt-in: Copy into Host's folder.
        rig.Dialogs.Answer = true;
        await linked.CopyIntoHostCommand.ExecuteAsync(null);
        Assert.Equal(1, rig.Dialogs.Asked);
        Assert.Contains((@"C:\Temp\my-model.gguf", true), rig.Host.ImportCalls);
        await vm.LoadAsync();
        var copied = vm.Models.Single(m => m.UserAdded);
        Assert.True(copied.Installed);
        Assert.False(copied.IsLinked);
        Assert.Equal("Vm_UserAddedBadge", copied.Badge);
        Assert.True(copied.CanRemove);
        Assert.False(copied.CanCopyIntoStore);
    }

    [Fact]
    public async Task A_refused_file_shows_the_reason_and_no_progress_stays()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.RefuseImport = "This is not a GGUF model file.";
        var vm = Make(rig, new FakePicker(@"C:\Temp\notes.gguf"));
        await vm.AddOwnModelCommand.ExecuteAsync(null);
        Assert.False(vm.StoreBusy);
        Assert.Contains("This is not a GGUF model file.", vm.StoreBusyLine);
        Assert.Empty(rig.Host.Imports);
    }

    [Fact]
    public async Task A_running_import_can_be_cancelled_and_leaves_no_model()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.HoldImport = true;
        var vm = Make(rig, new FakePicker(@"C:\Temp\big.gguf"));
        await vm.LoadAsync();
        var before = vm.Models.Count;
        await vm.AddOwnModelCommand.ExecuteAsync(null);
        Assert.True(vm.StoreBusy);
        Assert.Equal(50, vm.StoreBusyPercent);

        await vm.CancelMoveCommand.ExecuteAsync(null);

        Assert.False(vm.StoreBusy);
        await vm.LoadAsync();
        Assert.Equal(before, vm.Models.Count);
    }
}
