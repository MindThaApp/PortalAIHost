using System.Xml.Linq;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class LlamaFeaturesAndPagefileUiTests
{
    private sealed class StubSystemDriveSpaceProbe(SystemDriveSpaceInfo? info) : ISystemDriveSpaceProbe
    {
        public SystemDriveSpaceInfo? TryGetSystemDriveFreeBytes() => info;
    }

    private static CatalogueModelSummary LargeUmaModel() => new()
    {
        Id = "large-uma-122b",
        DisplayName = "Large UMA 122B",
        Kind = ModelKinds.Chat,
        SizeBytes = 73L << 30,
        Installed = true,
        FitsThisPc = true,
        Quality = 95,
    };

    private static void SetUmaSnapshot(FakeHostControl host, long osRamBytes)
    {
        host.StatusOverride = new HostStatus
        {
            State = HostStates.Idle,
            Hardware = new HardwareInfo
            {
                CpuCores = 16,
                RamBytes = osRamBytes,
                Gpus =
                [
                    new GpuInfo
                    {
                        Name = "Integrated UMA GPU",
                        Vendor = "amd",
                        VramBytes = 96L << 30,
                        DedicatedVramBytes = 96L << 30,
                        DedicatedVramFreeBytes = 91L << 30,
                        SharedVramBytes = 16L << 30,
                        IsUnifiedMemory = true,
                        Backend = "vulkan",
                    },
                ],
            },
            Memory = new MemoryBudgetStatus
            {
                RamLimitBytes = 25L << 30,
                VramTotalBytes = 96L << 30,
                VramFreeBytes = 91L << 30,
                DedicatedVramBytes = 96L << 30,
                DedicatedVramFreeBytes = 91L << 30,
                IsUnifiedMemory = true,
            },
        };
    }

    [Fact]
    public void SystemDrivePagefileWarningPolicy_distinguishes_below_and_at_or_above_20GiB()
    {
        const long twentyGiB = 20L * 1024 * 1024 * 1024;
        const long osRam = 32L * 1024 * 1024 * 1024;
        const long largeModel = 73L * 1024 * 1024 * 1024;
        const long smallModel = 8L * 1024 * 1024 * 1024;

        Assert.True(SystemDrivePagefileWarningPolicy.ShouldWarn(
            isUnifiedMemory: true, isCpuOnly: false, osRam, largeModel, new SystemDriveSpaceInfo(@"C:\", twentyGiB - 1)));
        Assert.False(SystemDrivePagefileWarningPolicy.ShouldWarn(
            isUnifiedMemory: true, isCpuOnly: false, osRam, largeModel, new SystemDriveSpaceInfo(@"C:\", twentyGiB)));
        Assert.False(SystemDrivePagefileWarningPolicy.ShouldWarn(
            isUnifiedMemory: true, isCpuOnly: false, osRam, largeModel, new SystemDriveSpaceInfo(@"C:\", 50L << 30)));
        Assert.False(SystemDrivePagefileWarningPolicy.ShouldWarn(
            isUnifiedMemory: false, isCpuOnly: false, osRam, largeModel, new SystemDriveSpaceInfo(@"C:\", 5L << 30)));
        Assert.False(SystemDrivePagefileWarningPolicy.ShouldWarn(
            isUnifiedMemory: true, isCpuOnly: true, osRam, largeModel, new SystemDriveSpaceInfo(@"C:\", 5L << 30)));
        Assert.False(SystemDrivePagefileWarningPolicy.ShouldWarn(
            isUnifiedMemory: true, isCpuOnly: false, osRam, smallModel, new SystemDriveSpaceInfo(@"C:\", 5L << 30)));
    }

    [Fact]
    public async Task ModelsViewModel_emits_non_modal_pagefile_warning_below_20GiB_and_clears_at_20GiB_or_above()
    {
        // < 20 GiB -> non-modal inline Warning InfoBar opens without any blocking dialog
        using (var rigLow = new Rig(FakeScenario.Loaded))
        {
            SetUmaSnapshot(rigLow.Host, 32L << 30);
            await rigLow.Shell.RefreshAsync();
            var lowVm = new ModelsViewModel(
                rigLow.Shell,
                rigLow.Ui,
                rigLow.Strings,
                rigLow.Dialogs,
                systemDriveSpace: new StubSystemDriveSpaceProbe(new SystemDriveSpaceInfo(@"C:\", 15L << 30)));
            await lowVm.LoadAsync();
            var row = new ModelRowViewModel(lowVm, rigLow.Strings, LargeUmaModel(), existingCopy: false);

            await lowVm.ActivateAsync(row);

            Assert.True(lowVm.HasSystemDrivePagefileWarning);
            Assert.Equal("Vm_SystemDrivePagefileTitle", lowVm.SystemDrivePagefileWarningTitle);
            Assert.Contains("C:\\", lowVm.SystemDrivePagefileWarningMessage);
            Assert.Contains("20 GB", lowVm.SystemDrivePagefileWarningMessage);
            Assert.Equal(0, rigLow.Dialogs.Asked);
        }

        // >= 20 GiB -> no warning
        using (var rigOk = new Rig(FakeScenario.Loaded))
        {
            SetUmaSnapshot(rigOk.Host, 32L << 30);
            await rigOk.Shell.RefreshAsync();
            var okVm = new ModelsViewModel(
                rigOk.Shell,
                rigOk.Ui,
                rigOk.Strings,
                rigOk.Dialogs,
                systemDriveSpace: new StubSystemDriveSpaceProbe(new SystemDriveSpaceInfo(@"C:\", 20L << 30)));
            await okVm.LoadAsync();
            var row = new ModelRowViewModel(okVm, rigOk.Strings, LargeUmaModel(), existingCopy: false);

            await okVm.ActivateAsync(row);

            Assert.False(okVm.HasSystemDrivePagefileWarning);
            Assert.Equal("", okVm.SystemDrivePagefileWarningMessage);
        }
    }

    [Fact]
    public async Task SettingsViewModel_loads_saves_gates_and_restores_all_five_llama_features()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();

        // Initial defaults + all 5 supported in FakeHostControl
        Assert.True(vm.LlamaVisionSupported);
        Assert.True(vm.LlamaToolsGrammarSupported);
        Assert.True(vm.LlamaEmbeddingsRerankSupported);
        Assert.True(vm.LlamaRouterModeSupported);
        Assert.True(vm.LlamaSpeculativeSupported);
        Assert.False(vm.HasLlamaFeaturesUnsupportedNote);

        Assert.True(vm.LlamaVisionEnabled);
        Assert.True(vm.LlamaToolsGrammarEnabled);
        Assert.True(vm.LlamaEmbeddingsRerankEnabled);
        Assert.False(vm.LlamaRouterModeEnabled);
        Assert.False(vm.LlamaSpeculativeEnabled);

        // Toggle all 5 features and verify HostSettings.Llama persists
        vm.LlamaVisionEnabled = false;
        vm.LlamaToolsGrammarEnabled = false;
        vm.LlamaEmbeddingsRerankEnabled = false;
        vm.LlamaRouterModeEnabled = true;
        vm.LlamaSpeculativeEnabled = true;
        await Task.Delay(50);

        var saved = await rig.Host.GetSettingsAsync();
        Assert.NotNull(saved.Llama);
        Assert.False(saved.Llama!.VisionProjector);
        Assert.False(saved.Llama.ToolCallingAndGrammar);
        Assert.False(saved.Llama.EmbeddingsAndRerank);
        Assert.True(saved.Llama.RouterMode);
        Assert.True(saved.Llama.SpeculativeDecoding);

        // Restore speed page restores all 5 back to defaults
        Assert.NotEmpty(vm.ChangedFromDefault(SettingsSections.Speed));
        await vm.RestorePageNowAsync(SettingsSections.Speed);
        var restored = await rig.Host.GetSettingsAsync();
        Assert.NotNull(restored.Llama);
        Assert.True(restored.Llama!.VisionProjector);
        Assert.True(restored.Llama.ToolCallingAndGrammar);
        Assert.True(restored.Llama.EmbeddingsAndRerank);
        Assert.False(restored.Llama.RouterMode);
        Assert.False(restored.Llama.SpeculativeDecoding);

        // Legacy binary lacking router/speculative disables only those toggles cleanly
        rig.Host.LlamaFeatures = new LlamaEngineFeatureCapabilities
        {
            Probed = true,
            VisionMmproj = true,
            ToolCallingAndGrammar = true,
            Embeddings = true,
            Rerank = false,
            EmbeddingsAndRerank = false,
            RouterMode = false,
            SpeculativeDecoding = false,
        };
        await vm.LoadAsync();
        Assert.True(vm.LlamaVisionSupported);
        Assert.True(vm.LlamaToolsGrammarSupported);
        Assert.True(vm.LlamaEmbeddingsRerankSupported); // Embeddings still supported even if Rerank isn't
        Assert.False(vm.LlamaRouterModeSupported);
        Assert.False(vm.LlamaSpeculativeSupported);
        Assert.True(vm.HasLlamaFeaturesUnsupportedNote);
    }

    [Fact]
    public async Task SettingsViewModel_missing_draft_model_shows_missing_entry_instead_of_automatic()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var cur = await rig.Host.GetSettingsAsync();
        cur.Llama = new LlamaFeatureSettings
        {
            SpeculativeDecoding = true,
            DraftModelId = "deleted-draft-id",
        };
        await rig.Host.SetSettingsAsync(cur);

        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();

        // Must NOT silently reset DraftModelIndex to 0 ("Automatic").
        Assert.NotEqual(0, vm.DraftModelIndex);
        Assert.Contains("deleted-draft-id", vm.DraftModelChoices[vm.DraftModelIndex]);
        Assert.True(vm.HasLlamaDraftMissingNote);
        Assert.Contains("deleted-draft-id", vm.LlamaDraftMissingNote);

        // Toggling an unrelated Llama feature must preserve the saved DraftModelId rather than overwriting it.
        vm.LlamaVisionEnabled = false;
        await Task.Delay(50);
        var saved = await rig.Host.GetSettingsAsync();
        Assert.Equal("deleted-draft-id", saved.Llama?.DraftModelId);

        // Choosing Automatic clears the missing note and clears DraftModelId.
        vm.DraftModelIndex = 0;
        await Task.Delay(50);
        Assert.False(vm.HasLlamaDraftMissingNote);
        saved = await rig.Host.GetSettingsAsync();
        Assert.Null(saved.Llama?.DraftModelId);
    }

    [Fact]
    public void All_new_llama_and_pagefile_keys_exist_and_are_translated_in_all_20_locales()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "PortalAIHost.App")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var stringsRoot = Path.Combine(dir!.FullName, "src", "PortalAIHost.App", "Strings");
        var locales = Directory.GetDirectories(stringsRoot).Select(Path.GetFileName).Where(l => l is not null).ToList();
        Assert.Equal(20, locales.Count);

        static Dictionary<string, string> Load(string stringsDir, string lang) =>
            XDocument.Load(Path.Combine(stringsDir, lang, "Resources.resw")).Root!.Elements("data")
                .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

        var en = Load(stringsRoot, "en-US");
        string[] requiredKeys =
        [
            "Vm_SystemDrivePagefileTitle",
            "Vm_SystemDrivePagefileBody",
            "SettingsLlamaFeaturesHeader.Text",
            "SettingsLlamaFeaturesHelp.Text",
            "Vm_LlamaFeaturesUnsupported",
            "SettingsLlamaVision.Header",
            "SettingsLlamaVisionHelp.Text",
            "SettingsLlamaToolsGrammar.Header",
            "SettingsLlamaToolsGrammarHelp.Text",
            "SettingsLlamaEmbeddingsRerank.Header",
            "SettingsLlamaEmbeddingsRerankHelp.Text",
            "SettingsLlamaRouterMode.Header",
            "SettingsLlamaRouterModeHelp.Text",
            "SettingsLlamaSpeculative.Header",
            "SettingsLlamaSpeculativeHelp.Text",
            "SettingsLlamaDraftModel.Header",
            "Vm_LlamaDraft_Auto",
            "Vm_LlamaDraft_Missing",
            "Vm_LlamaDraftMissingNote",
            "Vm_AppModelUnavailable",
            "Vm_AppModelsUnavailableNote",
        ];

        foreach (var lang in locales)
        {
            var dict = Load(stringsRoot, lang!);
            foreach (var key in requiredKeys)
            {
                Assert.True(dict.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val), $"{lang}: missing {key}");
                if (lang != "en-US")
                {
                    Assert.NotEqual(en[key], val);
                }
            }
        }
    }
}
