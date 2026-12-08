using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

internal sealed class FakePicker(string? path, IReadOnlyList<string>? multiPaths = null) : IModelFilePicker
{
    public int Asked { get; private set; }
    public Task<string?> PickModelFileAsync() { Asked++; return Task.FromResult(path); }
    public Task<IReadOnlyList<string>> PickModelFilesAsync()
    {
        Asked++;
        if (multiPaths is not null) return Task.FromResult(multiPaths);
        return Task.FromResult<IReadOnlyList<string>>(string.IsNullOrEmpty(path) ? [] : [path]);
    }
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

    [Fact]
    public async Task MultiFilePicker_PickingPart2_OrAllThree_GroupsIntoOneSplitCard_AndShowsMissingPart3WithFindIt()
    {
        using var rig1 = new Rig(FakeScenario.Loaded);
        var p1 = @"D:\Models\Qwen3.5-00001-of-00003.gguf";
        var p2 = @"D:\Models\Qwen3.5-00002-of-00003.gguf";
        var p3 = @"D:\Models\Qwen3.5-00003-of-00003.gguf";

        // Case 1: Pick only part 2 -> one batch, card shows 3 parts & missing 1 and 3 from fake single-arg batch.
        var vm1 = Make(rig1, new FakePicker(null, [p2]));
        await vm1.AddOwnModelCommand.ExecuteAsync(null);
        Assert.Single(rig1.Host.ImportBatches);
        await vm1.LoadAsync();
        var partial = vm1.Models.Single(m => m.FilePath == p1);
        Assert.Contains("Vm_SplitPartsSize:3|", partial.SizeText);
        Assert.True(partial.HasMissingParts);
        Assert.True(partial.CanFindMissingParts);
        Assert.True(partial.CanRemoveMissing);
        Assert.Contains("Vm_PartsMissing:", partial.MissingPartsText);

        // Case 2: Pick all 3 parts -> one grouped batch, complete split card with "N parts, size" and no missing parts.
        using var rig2 = new Rig(FakeScenario.Loaded);
        var vm2 = Make(rig2, new FakePicker(null, [p2, p3, p1]));
        await vm2.AddOwnModelCommand.ExecuteAsync(null);
        Assert.Single(rig2.Host.ImportBatches);
        Assert.Equal(3, rig2.Host.ImportBatches[0].Count);
        await vm2.LoadAsync();
        var complete = vm2.Models.Single(m => m.FilePath == p1);
        Assert.False(complete.HasMissingParts);
        Assert.Contains("Vm_SplitPartsSize:3|", complete.SizeText);

        // Case 3: Pick part 1 + part 2 with part 3 missing -> says part 3 of 3 missing.
        using var rig3 = new Rig(FakeScenario.Loaded);
        var vm3 = Make(rig3, new FakePicker(null, [p1, p2]));
        await vm3.AddOwnModelCommand.ExecuteAsync(null);
        await vm3.LoadAsync();
        var missing3 = vm3.Models.Single(m => m.FilePath == p1);
        Assert.True(missing3.HasMissingParts);
        Assert.Equal([3], missing3.MissingParts);
        Assert.Equal("Vm_PartsMissing:3|3", missing3.MissingPartsText);
    }
}
