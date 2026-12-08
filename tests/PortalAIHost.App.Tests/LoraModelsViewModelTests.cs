using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class LoraModelsViewModelTests
{
    private static CatalogueModelSummary CommercialLora() => new()
    {
        Id = "sdxl-lightning-4step-lora",
        DisplayName = "SDXL-Lightning 4-Step LoRA",
        Kind = ModelKinds.Lora,
        Category = ModelCategories.Lora,
        Engine = EngineKinds.StableDiffusionCpp,
        SizeBytes = 393_855_608,
        FitsThisPc = true,
        LicenceName = "OpenRAIL++-M",
        CommercialOk = true,
        BaseModelFamily = LoraBaseFamilies.Sdxl,
    };

    private static CatalogueModelSummary NonCommercialLora() => new()
    {
        Id = "qwen-image-lightning-4step-lora",
        DisplayName = "Qwen-Image Lightning 4-Step LoRA",
        Kind = ModelKinds.Lora,
        Category = ModelCategories.Lora,
        Engine = EngineKinds.StableDiffusionCpp,
        SizeBytes = 410_000_000,
        FitsThisPc = true,
        LicenceName = "Qwen-Research",
        CommercialOk = false,
        BaseModelFamily = LoraBaseFamilies.QwenImage,
    };

    private static CatalogueModelSummary UnclearLicenceLora() => new()
    {
        Id = "mystery-lora",
        DisplayName = "Mystery LoRA",
        Kind = ModelKinds.Lora,
        Category = ModelCategories.Lora,
        Engine = EngineKinds.StableDiffusionCpp,
        SizeBytes = 100_000_000,
        FitsThisPc = true,
        LicenceName = null,
        CommercialOk = true,
        BaseModelFamily = LoraBaseFamilies.Sdxl,
    };

    [Fact]
    public void StoreBuildExcludesNonCommercialAndUnclearLicenceEntries()
    {
        Assert.True(ModelsViewModel.IsAllowedInBuild(CommercialLora(), isStoreBuild: true));
        Assert.False(ModelsViewModel.IsAllowedInBuild(NonCommercialLora(), isStoreBuild: true));
        Assert.False(ModelsViewModel.IsAllowedInBuild(UnclearLicenceLora(), isStoreBuild: true));

        Assert.True(ModelsViewModel.IsAllowedInBuild(CommercialLora(), isStoreBuild: false));
        Assert.True(ModelsViewModel.IsAllowedInBuild(NonCommercialLora(), isStoreBuild: false));
        Assert.True(ModelsViewModel.IsAllowedInBuild(UnclearLicenceLora(), isStoreBuild: false));
    }

    [Fact]
    public void ReadOnlyDiscoveredLoraCannotBeDeletedOrDownloadedAndShowsReadOnlyBadge()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, isStoreBuild: false);

        var discovered = new CatalogueModelSummary
        {
            Id = "lora:abc123",
            DisplayName = "sdxl_lightning_4step_lora",
            Kind = ModelKinds.Lora,
            Category = ModelCategories.Lora,
            Engine = EngineKinds.StableDiffusionCpp,
            SizeBytes = 393_855_608,
            Installed = true,
            ExistingCopy = true,
            ReadOnlyDiscovery = true,
            FilePath = @"C:\ComfyUI\models\loras\sdxl_lightning_4step_lora.safetensors",
            BaseModelFamily = LoraBaseFamilies.Sdxl,
            CommercialOk = true,
        };

        var row = new ModelRowViewModel(vm, rig.Strings, discovered, existingCopy: true);
        Assert.True(row.ReadOnlyDiscovery);
        Assert.Equal(ModelCategories.Lora, row.Category);
        Assert.False(row.CanDownload);
        Assert.False(row.CanRemove);
        Assert.False(row.CanStopUsing);
        Assert.False(row.CanActivate);
        Assert.Equal("Vm_LoraReadOnlyBadge", row.Badge);
        Assert.Contains("SDXL", row.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void FastLightningPresetAppearsOnlyForSupportedImageAndVideoModels()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, isStoreBuild: true);

        var wan22 = new CatalogueModelSummary
        {
            Id = "wan2.2-a14b-q4",
            DisplayName = "Wan 2.2 A14B (Q4)",
            Kind = ModelKinds.Video,
            Category = ModelCategories.Video,
            BaseModelFamily = LoraBaseFamilies.Wan22,
        };
        var wanRow = new ModelRowViewModel(vm, rig.Strings, wan22, existingCopy: false, isStoreBuild: true);
        Assert.True(wanRow.SupportsLightningPreset);
        Assert.Equal("Vm_FastLightningLabel", wanRow.LightningPresetLabel);
        Assert.Contains("Vm_FastLightningTip:4|1", wanRow.LightningPresetTooltip, StringComparison.Ordinal);

        wanRow.LightningPresetEnabled = true;
        Assert.True(vm.IsLightningPresetEnabled("wan2.2-a14b-q4"));

        var sd15 = new CatalogueModelSummary
        {
            Id = "sd1.5-base",
            DisplayName = "SD 1.5",
            Kind = ModelKinds.Image,
            Category = ModelCategories.Image,
            BaseModelFamily = LoraBaseFamilies.Sd15,
        };
        var sd15Row = new ModelRowViewModel(vm, rig.Strings, sd15, existingCopy: false, isStoreBuild: true);
        Assert.False(sd15Row.SupportsLightningPreset);

        // Localized mismatch error helper
        var mismatch = vm.FormatLoraMismatchError("my_sdxl_lora", LoraBaseFamilies.Sdxl, LoraBaseFamilies.Wan22);
        Assert.Equal("Vm_LoraMismatchError:my_sdxl_lora|SDXL|Wan 2.2", mismatch);
    }

    [Fact]
    public async Task LoraLightningFakeScenarioExposesLoraChipLightningToggleAndStoreFiltering()
    {
        using var storeRig = new Rig(FakeScenario.LoraLightning);
        using var storeVm = new ModelsViewModel(storeRig.Shell, storeRig.Ui, storeRig.Strings, storeRig.Dialogs, isStoreBuild: true);
        await storeVm.LoadAsync();

        Assert.Contains(storeVm.Chips, c => c.Id == ModelCategories.Lora);
        Assert.DoesNotContain(storeVm.Models, r => r.Id == "qwen-image-lightning-4step-lora");
        var sdxl = Assert.Single(storeVm.Models, r => r.Id == "sdxl-base");
        Assert.True(sdxl.SupportsLightningPreset);
        var loraRow = Assert.Single(storeVm.Models, r => r.Id == "lora:sdxl-lightning");
        Assert.True(loraRow.ReadOnlyDiscovery);
        Assert.False(loraRow.CanDownload);
        Assert.False(loraRow.CanRemove);

        using var personalRig = new Rig(FakeScenario.LoraLightning);
        using var personalVm = new ModelsViewModel(personalRig.Shell, personalRig.Ui, personalRig.Strings, personalRig.Dialogs, isStoreBuild: false);
        await personalVm.LoadAsync();
        Assert.Contains(personalVm.Models, r => r.Id == "qwen-image-lightning-4step-lora");
    }
}
