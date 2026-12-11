using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

internal sealed class FakeDiscoveryPicker(string? filePath = null, string? folderPath = null) : IModelFilePicker
{
    public int FolderAsked { get; private set; }
    public Task<string?> PickModelFileAsync() => Task.FromResult(filePath);
    public Task<string?> PickFolderAsync() { FolderAsked++; return Task.FromResult(folderPath); }
}

public class ModelDiscoveryViewModelTests
{
    [Fact]
    public async Task SearchForModelsShowsProgressAndCanBeCancelled()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.HoldDiscoveryScan = true;
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);

        await vm.SearchForModelsCommand.ExecuteAsync(null);
        Assert.True(vm.DiscoveryBusy);
        Assert.False(vm.CanStartDiscovery);
        Assert.Equal(50, vm.DiscoveryPercent);
        Assert.Equal(["<drives>"], rig.Host.DiscoveryScans);

        await vm.CancelDiscoveryCommand.ExecuteAsync(null);
        Assert.False(vm.DiscoveryBusy);
        Assert.True(vm.CanStartDiscovery);
        Assert.Equal(1, rig.Host.CancelDiscoveryCalls);
        Assert.Equal("Vm_DiscoveryCancelled", vm.DiscoveryResultLine);
    }

    [Fact]
    public async Task BrowseForModelsAddsWatchedFolderAndReloadsModels()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var picker = new FakeDiscoveryPicker(folderPath: @"D:\MyModels");
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, picker: picker);

        await vm.BrowseForModelsCommand.ExecuteAsync(null);

        Assert.Equal(1, picker.FolderAsked);
        var settings = await rig.Host.GetSettingsAsync();
        Assert.Contains(@"D:\MyModels", settings.WatchedModelFolders ?? []);
    }

    [Theory]
    [InlineData(DiscoveryUnsupportedReasons.CorruptGguf, "Vm_Unsupported_CorruptGguf")]
    [InlineData(DiscoveryUnsupportedReasons.SplitIncomplete, "Vm_Unsupported_SplitIncomplete")]
    [InlineData(DiscoveryUnsupportedReasons.SplitInvalid, "Vm_Unsupported_SplitInvalid")]
    public async Task UnsupportedRowShowsItsReasonInDetails(string reason, string expectedKey)
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.AddModel(new CatalogueModelSummary
        {
            Id = "ext-split",
            DisplayName = "Qwen3.5-122B",
            Kind = ModelKinds.Chat,
            SizeBytes = 70_000_000_000,
            Installed = true,
            ExistingCopy = true,
            SourceApp = DiscoverySources.Watched,
            UnsupportedReason = reason,
            FilePath = @"D:\Models\Qwen3.5-122B-00001-of-00003.gguf",
        });

        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        await vm.LoadAsync();

        var row = vm.Models.Single(m => m.Id == "ext-split");
        Assert.True(row.HasAdvice);
        Assert.Contains(expectedKey, row.AdviceText);
    }

    [Fact]
    public async Task DiscoveredRowsShowSourceBadgeUnsupportedGreyedOutAndMissingState()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.AddModel(new CatalogueModelSummary
        {
            Id = "ext-ollama-llama3",
            DisplayName = "llama3.2:latest",
            Kind = ModelKinds.Chat,
            SizeBytes = 2_000_000_000,
            Installed = true,
            ExistingCopy = true,
            FitsThisPc = true,
            SourceApp = DiscoverySources.Ollama,
            FilePath = @"C:\Users\Alex\.ollama\models\blobs\sha256-abc",
        });
        rig.Host.AddModel(new CatalogueModelSummary
        {
            Id = "ext-hf-safe",
            DisplayName = "qwen-weights",
            Kind = ModelKinds.Chat,
            SizeBytes = 4_000_000_000,
            Installed = true,
            ExistingCopy = true,
            FitsThisPc = false,
            SourceApp = DiscoverySources.HuggingFace,
            UnsupportedReason = DiscoveryUnsupportedReasons.Safetensors,
            FilePath = @"C:\Users\Alex\.cache\huggingface\hub\model.safetensors",
        });
        rig.Host.AddModel(new CatalogueModelSummary
        {
            Id = "ext-jan-missing",
            DisplayName = "missing-model",
            Kind = ModelKinds.Chat,
            SizeBytes = 1_500_000_000,
            Installed = true,
            ExistingCopy = true,
            FitsThisPc = false,
            SourceApp = DiscoverySources.Jan,
            Missing = true,
            FilePath = @"C:\Users\Alex\jan\models\gone.gguf",
        });

        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        await vm.LoadAsync();

        var ollama = vm.Models.Single(m => m.Id == "ext-ollama-llama3");
        Assert.True(ollama.HasSourceBadge);
        Assert.Equal("Vm_Source_Ollama", ollama.SourceBadge);
        Assert.Equal(1.0, ollama.RowOpacity);
        Assert.True(ollama.CanActivate);
        Assert.True(ollama.CanStopUsing);
        Assert.Null(ollama.UnsupportedTooltip);

        var unsupported = vm.Models.Single(m => m.Id == "ext-hf-safe");
        Assert.True(unsupported.IsUnsupported);
        Assert.Equal("Vm_Source_HuggingFace", unsupported.SourceBadge);
        Assert.Equal("Vm_UnsupportedBadge", unsupported.Badge);
        Assert.Equal(0.55, unsupported.RowOpacity);
        Assert.Equal("Vm_Unsupported_Safetensors", unsupported.UnsupportedTooltip);
        Assert.False(unsupported.CanActivate);
        Assert.True(unsupported.CanStopUsing);

        var missing = vm.Models.Single(m => m.Id == "ext-jan-missing");
        Assert.True(missing.Missing);
        Assert.Equal("Vm_Source_Jan", missing.SourceBadge);
        Assert.Equal("Vm_MissingBadge", missing.Badge);
        Assert.False(missing.IsLinked);
        Assert.True(missing.CanRelink);
        Assert.False(missing.CanCopyIntoStore);
        Assert.Equal(0.55, missing.RowOpacity);
        Assert.Equal("Vm_MissingTooltip", missing.UnsupportedTooltip);
        Assert.False(missing.CanActivate);
        Assert.False(missing.CanShowInFolder);
        Assert.True(missing.CanStopUsing);
    }

    [Fact]
    public async Task MissingLinkedRowCanBeRelinkedViaPicker()
    {
        using var rig = new Rig(FakeScenario.Linked);
        var picker = new FakeDiscoveryPicker(filePath: @"D:\Moved\vanished-new.gguf");
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, picker: picker);
        await vm.LoadAsync();

        var linked = vm.Models.Single(m => m.Id == "ext-store-qwen-72b");
        Assert.True(linked.IsLinked);
        Assert.Equal("Vm_Source_PortalStore", linked.SourceBadge);
        Assert.True(linked.CanCopyIntoStore);
        Assert.Equal("Vm_CopyIntoHostFormat:" + linked.SizeText, linked.CopyIntoHostText);

        var missing = vm.Models.Single(m => m.Id == "ext-jan-missing");
        Assert.True(missing.Missing);
        Assert.True(missing.CanRelink);

        await missing.RelinkCommand.ExecuteAsync(null);

        Assert.Equal([("ext-jan-missing", @"D:\Moved\vanished-new.gguf")], rig.Host.Relinks);
        var relinked = vm.Models.Single(m => m.Id == "ext-jan-missing");
        Assert.False(relinked.Missing);
        Assert.True(relinked.IsLinked);
        Assert.Equal(@"D:\Moved\vanished-new.gguf", relinked.FilePath);
    }

    [Fact]
    public async Task SettingsWatchedFoldersCanBeAddedListedAndRemovedAndPreservedOnBuild()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var picker = new FakeDiscoveryPicker(folderPath: @"E:\SharedModels");
        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, picker: picker);
        await vm.LoadAsync();

        Assert.False(vm.HasWatchedFolders);
        Assert.True(vm.NoWatchedFolders);

        await vm.AddWatchedFolderCommand.ExecuteAsync(null);
        Assert.True(vm.HasWatchedFolders);
        Assert.False(vm.NoWatchedFolders);
        var row = Assert.Single(vm.WatchedFolders);
        Assert.Equal(@"E:\SharedModels", row.Path);
        Assert.Contains(@"E:\SharedModels", vm.Build().WatchedModelFolders ?? []);

        await vm.RemoveWatchedFolderAsync(@"E:\SharedModels");
        Assert.False(vm.HasWatchedFolders);
        Assert.Empty(vm.WatchedFolders);
    }

    [Fact]
    public async Task Bug4And6_MissingUserAddedModel_CanBeRelinkedFromFileOrFolder_AndRemoveSaysNoFilesDeleted()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.AddModel(new CatalogueModelSummary
        {
            Id = "user-missing-1",
            DisplayName = "My Missing Model",
            Kind = ModelKinds.Chat,
            SizeBytes = 10_000_000_000,
            Installed = true,
            UserAdded = true,
            Missing = true,
            FilePath = @"C:\Missing\model.gguf",
        });

        var picker = new FakeDiscoveryPicker(filePath: @"D:\Relocated\model.gguf", folderPath: @"D:\RelocatedFolder");
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, picker: picker);
        await vm.LoadAsync();

        var missing = vm.Models.Single(m => m.Id == "user-missing-1");
        Assert.True(missing.CanRelink);
        Assert.True(missing.CanRelinkFromFolder);
        Assert.True(missing.CanRemoveMissing);
        Assert.Equal("", missing.FreesText);
        Assert.StartsWith("Vm_RemoveMissingBody:", missing.RemoveBody);

        await missing.RelinkFromFolderCommand.ExecuteAsync(null);
        Assert.Contains(("user-missing-1", @"D:\RelocatedFolder"), rig.Host.Relinks);

        rig.Dialogs.Answer = true;
        rig.Host.AddModel(new CatalogueModelSummary
        {
            Id = "user-missing-2",
            DisplayName = "Vanished Model",
            Kind = ModelKinds.Chat,
            SizeBytes = 10_000_000_000,
            Installed = true,
            UserAdded = true,
            Missing = true,
        });
        await vm.LoadAsync();
        var missing2 = vm.Models.Single(m => m.Id == "user-missing-2");
        await missing2.RemoveCommand.ExecuteAsync(null);
        Assert.True(vm.HasRemoveNotice);
        Assert.StartsWith("Vm_RemovedNoFilesDeleted:", vm.RemoveNotice);
    }
}
