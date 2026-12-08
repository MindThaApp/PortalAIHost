using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class Beta3FixesUiTests
{
    private const long Gb = 1L << 30;

    [Fact]
    public async Task ModelsViewModel_shows_linked_size_total_instead_of_0_MB()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var linkedSize = 71_300_000_000L;
        rig.Host.SeedModels([
            new CatalogueModelSummary
            {
                Id = "linked-only-71g",
                DisplayName = "Linked 71G Model",
                Kind = ModelKinds.Chat,
                Engine = EngineKinds.LlamaServer,
                SizeBytes = linkedSize,
                Installed = true,
                ExistingCopy = true,
                FilePath = @"C:\Models\linked-71g.gguf",
            },
        ]);

        var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        await vm.LoadAsync();

        Assert.StartsWith("Vm_StorageLineLinkedOnly:", vm.StorageLine);
        Assert.Contains(Fmt.Bytes(linkedSize), vm.StorageLine);
        Assert.DoesNotContain("0 MB", vm.StorageLine, StringComparison.OrdinalIgnoreCase);

        // Mixed catalogue + linked uses Vm_StorageLineWithLinked.
        rig.Host.SeedModels([
            new CatalogueModelSummary
            {
                Id = "cat-4g",
                DisplayName = "Catalogue 4G",
                Kind = ModelKinds.Chat,
                Engine = EngineKinds.LlamaServer,
                SizeBytes = 4 * Gb,
                Installed = true,
                ExistingCopy = false,
            },
            new CatalogueModelSummary
            {
                Id = "linked-only-71g",
                DisplayName = "Linked 71G Model",
                Kind = ModelKinds.Chat,
                Engine = EngineKinds.LlamaServer,
                SizeBytes = linkedSize,
                Installed = true,
                ExistingCopy = true,
            },
        ]);
        await vm.LoadAsync();
        Assert.StartsWith("Vm_StorageLineWithLinked:", vm.StorageLine);
        Assert.Contains(Fmt.Bytes(4 * Gb), vm.StorageLine);
        Assert.Contains(Fmt.Bytes(linkedSize), vm.StorageLine);
    }

    [Fact]
    public async Task Settings_FineTune_computes_live_memory_cost_when_context_or_parallel_changes()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 5000 };
        await vm.LoadAsync();

        var view = await rig.Host.GetPerformanceAsync();
        var base32k = SettingsViewModel.EstimateGpuBytesFor(view, 32_768, 1);
        var large128k2 = SettingsViewModel.EstimateGpuBytesFor(view, 131_072, 2);
        Assert.True(large128k2 > base32k);

        // Changing ContextChoiceIndex and ParallelChoiceIndex immediately updates live memory cost before debounce completes.
        vm.ContextChoiceIndex = 5; // 128k
        vm.ParallelChoiceIndex = 2; // 2 parallel chats
        Assert.Contains("Vm_Perf_CtxCostExplicit:", vm.ContextMemoryCostText);
        Assert.Contains("262,144", vm.ContextMemoryCostText);
        Assert.Contains(Fmt.Bytes(large128k2), vm.ContextMemoryCostText);
        Assert.True(vm.HasDesktopReserveWarning);

        // Search index includes both Context length and Parallel chats.
        Assert.Contains(SettingsSearchIndex.Entries, e => e.TitleUid == "SettingsContextLength" && e.Anchor == "context");
        Assert.Contains(SettingsSearchIndex.Entries, e => e.TitleUid == "SettingsParallelRequests" && e.Anchor == "parallel");
    }

    [Fact]
    public async Task LiveViewModel_shows_load_byte_progress_cancel_button_timeout_and_teardown_stalled_warning()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var live = new LiveViewModel(rig.Host, rig.Ui, rig.Strings);

        // 1. Loading state shows byte progress + Cancel button.
        var loadingStatus = new HostStatus
        {
            State = HostStates.Loading,
            Hardware = new HardwareInfo { RamBytes = 64 * Gb, Gpus = [] },
            Queue = new QueueStatus(),
            Models = new Dictionary<string, ModelStatus>
            {
                [ModelKinds.Chat] = new ModelStatus
                {
                    Id = "chat-big",
                    DisplayName = "Big Model",
                    State = ModelStates.Loading,
                    LoadProgress = 0.5,
                    LoadBytesRead = 35L << 30,
                    LoadBytesTotal = 70L << 30,
                },
            },
        };
        live.Apply(loadingStatus, []);
        Assert.True(live.IsLoadingModel);
        Assert.True(live.CanCancelLoad);
        Assert.False(live.IsLoadIndeterminate);
        Assert.Equal(50, live.LoadProgressPercent);
        Assert.StartsWith("Vm_LiveLoadingBytes:", live.LoadProgressText);

        // 2. Clicking Cancel sends CancelLoadEngineAsync cleanly.
        await live.CancelLoadCommand.ExecuteAsync(null);
        Assert.Equal(1, rig.Host.CancelLoadCalls);

        // 3. Timeout error localizes clearly.
        Assert.Equal("Vm_EngineLoadTimedOut:90", HostErrorLocalizer.FormatEngineReason(rig.Strings, "Model load timed out after 90s before the engine became ready."));

        // 4. Stalled teardown shows clear localized warning message.
        var stalledStatus = new HostStatus
        {
            State = HostStates.Error,
            Hardware = new HardwareInfo { RamBytes = 64 * Gb, Gpus = [] },
            Queue = new QueueStatus(),
            Models = new Dictionary<string, ModelStatus>
            {
                [ModelKinds.Chat] = new ModelStatus
                {
                    Id = "chat-big",
                    DisplayName = "Big Model",
                    State = ModelStates.Failed,
                    TeardownStalled = true,
                    Error = "The graphics driver is still freeing memory; restart Windows if it doesn't clear",
                },
            },
        };
        live.Apply(stalledStatus, []);
        Assert.True(live.HasTeardownStalledWarning);
        Assert.Equal("Vm_TeardownStalled", live.TeardownStalledMessage);
        Assert.False(live.HasActionError);
    }
}
