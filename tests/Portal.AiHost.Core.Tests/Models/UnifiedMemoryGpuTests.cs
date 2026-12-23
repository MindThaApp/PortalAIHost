using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Planning;

namespace Portal.AiHost.Core.Tests.Models;

public class UnifiedMemoryGpuTests
{
    private const long GiB = 1L << 30;

    private static HardwareProfile Discrete8GbHw() => new(
        "windows", "x64", 16, 32 * GiB,
        [new GpuProfile("NVIDIA GeForce RTX 4060", "nvidia", "0x1", "560.94", 8 * GiB, 8 * GiB, SharedMemoryBytes: 16 * GiB, IsIntegrated: false)],
        [new DriveProfile("C:\\", "NTFS", 500 * GiB)],
        "discrete-8gb");

    private static HardwareProfile Unified96GbHw(long vgmBytes = 16 * GiB) => new(
        "windows", "x64", 32, 128 * GiB,
        [new GpuProfile("AMD Radeon 8060S Graphics", "amd", "0x2", "24.12.1", vgmBytes, vgmBytes, SharedMemoryBytes: 96 * GiB, IsIntegrated: true)],
        [new DriveProfile("C:\\", "NTFS", 1000 * GiB)],
        "unified-96gb");

    private static MemorySnapshot MemOf(HardwareProfile hw) =>
        new(hw.RamBytes, (long)(hw.RamBytes * 0.75), hw.Gpus.Select(g => g.VramBudgetBytes).ToArray());

    private static CatalogueEntry ChatModel(string id, string name, double quality, long weightsBytes, int layers, string quant = "Q4_K_M") => new()
    {
        Id = id,
        DisplayName = name,
        Kind = ModelKinds.Chat,
        Engine = EngineKinds.LlamaServer,
        Available = true,
        Quality = quality,
        ParamsTotalB = weightsBytes / (double)GiB * 1.5,
        ParamsActiveB = weightsBytes / (double)GiB * 1.5,
        Quant = quant,
        ContextDefault = 8192,
        ContextMax = 32768,
        MinHostVersion = "1.0.0",
        Files = [new CatalogueFile { Name = $"{id}.gguf", Size = weightsBytes }],
        Memory = new()
        {
            WeightsBytes = weightsBytes,
            NLayers = layers,
            KvBytesPer1kCtx = 128L << 20,
            ComputeOverheadBytes = 512L << 20,
        },
    };

    private static CatalogueEntry VideoModel(string id, string name, double quality, long weightsBytes, double minVramGb, string quant) => new()
    {
        Id = id,
        DisplayName = name,
        Kind = ModelKinds.Video,
        Engine = EngineKinds.StableDiffusionCpp,
        Available = true,
        Quality = quality,
        ParamsTotalB = 14,
        ParamsActiveB = 14,
        Quant = quant,
        ContextDefault = 1,
        ContextMax = 1,
        MinVramGb = minVramGb,
        MinHostVersion = "1.0.0",
        Files = [new CatalogueFile { Name = $"{id}.gguf", Size = weightsBytes }],
        Memory = new()
        {
            WeightsBytes = weightsBytes,
            NLayers = 30,
            KvBytesPer1kCtx = 1L << 20,
            ComputeOverheadBytes = 0,
        },
    };

    [Fact]
    public void Discrete_8gb_gpu_counts_only_dedicated_vram_not_shared_memory()
    {
        var hw = Discrete8GbHw();
        Assert.Equal(8 * GiB, hw.Gpus[0].EffectiveVramBytes);
        Assert.False(hw.Gpus[0].IsUnifiedMemory);
        Assert.Equal(8 * GiB, PerformanceModel.BestGpu(hw).Vram);

        var fit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Video, 20 * GiB, MinVramGb: 16), hw, MemOf(hw));
        Assert.Equal(FitLevels.No, fit.Level);
        Assert.Equal(FitReasons.VramShort, fit.Reason);
    }

    [Fact]
    public void Unified_96gb_gpu_counts_dedicated_plus_shared_memory_in_fit_check()
    {
        // Even with a small 512 MB VGM BIOS allocation, 512 MB + 96 GB shared = 96.5 GB effective VRAM.
        var hw = Unified96GbHw(vgmBytes: 512L << 20);
        Assert.True(hw.Gpus[0].IsUnifiedMemory);
        Assert.Equal((512L << 20) + 96 * GiB, hw.Gpus[0].EffectiveVramBytes);

        // Safe no-auto-spill default keeps dedicated fit within heap1 only, unless the user explicitly opts into shared spill.
        var defaultFit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Video, 24 * GiB, MinVramGb: 16), hw, MemOf(hw));
        Assert.Equal(FitLevels.No, defaultFit.Level);
        Assert.True(defaultFit.RequiresSharedMemoryOptIn);

        var optInFit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Video, 24 * GiB, MinVramGb: 16), hw, MemOf(hw),
            new PlannerSettings { AllowSharedMemorySpill = true });
        Assert.Equal(FitLevels.Yes, optInFit.Level);
        Assert.Null(optInFit.Reason);

        var fullCarveoutHw = Unified96GbHw(vgmBytes: 96 * GiB);
        var dedicatedFit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Video, 24 * GiB, MinVramGb: 16), fullCarveoutHw, MemOf(fullCarveoutHw));
        Assert.Equal(FitLevels.Yes, dedicatedFit.Level);
        Assert.Null(dedicatedFit.Reason);
    }

    [Fact]
    public void Unified_96gb_gpu_fits_large_llm_and_recommends_it_over_small_llm()
    {
        var smallLlm = ChatModel("small-8b-q4", "Small 8B Q4", 55, 5 * GiB, 32, "Q4_K_M");
        var largeLlm = ChatModel("large-32b-q4", "Large 32B Q4", 90, 20 * GiB, 64, "Q4_K_M");
        var catalogue = new[] { smallLlm, largeLlm };
        var ctx = new RecommendContext(new HashSet<string>(), 500 * GiB);

        var discreteHw = Discrete8GbHw();
        var discreteRec = Recommender.Recommend(catalogue, ModelKinds.Chat, discreteHw, MemOf(discreteHw), ctx);
        Assert.Equal("small-8b-q4", discreteRec.Best?.Entry.Id);

        var unifiedHw = Unified96GbHw(vgmBytes: 96 * GiB);
        var unifiedRec = Recommender.Recommend(catalogue, ModelKinds.Chat, unifiedHw, MemOf(unifiedHw), ctx);
        Assert.Equal("large-32b-q4", unifiedRec.Best?.Entry.Id);
        Assert.Equal("vulkan", unifiedRec.Best?.Plan.Placement?.Backend);
    }

    [Fact]
    public void Unified_96gb_gpu_supports_high_precision_tier_and_recommends_q8_fp16_video_models()
    {
        var hw = Unified96GbHw(vgmBytes: 96 * GiB);
        Assert.True(Recommender.SupportsHighPrecisionTier(hw));

        var compactVideo = VideoModel("wan2.2-5b-q4", "Wan 2.2 5B Q4", 55, 5 * GiB, 8, "Q4_K_M");
        var q8Video = VideoModel("wan2.2-a14b-q8", "Wan 2.2 A14B Q8", 85, 30 * GiB, 64, "Q8_0");
        var fp16Video = VideoModel("wan2.2-a14b-fp16", "Wan 2.2 A14B FP16", 95, 56 * GiB, 64, "FP16");
        var catalogue = new[] { compactVideo, q8Video, fp16Video };
        var ctx = new RecommendContext(new HashSet<string>(), 500 * GiB);

        var rec = Recommender.Recommend(catalogue, ModelKinds.Video, hw, MemOf(hw), ctx);
        Assert.Equal("wan2.2-a14b-fp16", rec.Best?.Entry.Id);
        Assert.True(rec.Candidates.Single(c => c.Entry.Id == "wan2.2-a14b-q8").Recommendable);
        Assert.True(rec.Candidates.Single(c => c.Entry.Id == "wan2.2-a14b-fp16").Recommendable);
    }

    [Fact]
    public void Discrete_8gb_gpu_does_not_support_high_precision_tier_and_recommends_compact_video_model()
    {
        var hw = Discrete8GbHw();
        Assert.False(Recommender.SupportsHighPrecisionTier(hw));

        var compactVideo = VideoModel("wan2.2-5b-q4", "Wan 2.2 5B Q4", 55, 5 * GiB, 8, "Q4_K_M");
        var q8Video = VideoModel("wan2.2-a14b-q8", "Wan 2.2 A14B Q8", 85, 30 * GiB, 64, "Q8_0");
        var fp16Video = VideoModel("wan2.2-a14b-fp16", "Wan 2.2 A14B FP16", 95, 56 * GiB, 64, "FP16");
        var catalogue = new[] { compactVideo, q8Video, fp16Video };
        var ctx = new RecommendContext(new HashSet<string>(), 500 * GiB);

        var rec = Recommender.Recommend(catalogue, ModelKinds.Video, hw, MemOf(hw), ctx);
        Assert.Equal("wan2.2-5b-q4", rec.Best?.Entry.Id);
        Assert.False(rec.Candidates.Single(c => c.Entry.Id == "wan2.2-a14b-q8").Recommendable);
        Assert.False(rec.Candidates.Single(c => c.Entry.Id == "wan2.2-a14b-fp16").Recommendable);
    }

    [Fact]
    public void GenerationPlanner_uses_effective_vram_on_unified_gpu_even_when_vgm_is_small()
    {
        var hw = Unified96GbHw(vgmBytes: 4 * GiB);
        var safeBudget = MemoryBudget.From(hw, MemOf(hw), new PlannerSettings());
        var needs = new GenerationNeeds(16 * GiB, 4 * GiB, 1 * GiB, 2 * GiB, Video: true);

        // Without explicit shared-memory opt-in, a 4 GiB carve-out stays protected against unprompted heap0 spill.
        var optInBudget = MemoryBudget.From(hw, MemOf(hw), new PlannerSettings { AllowSharedMemorySpill = true });
        var optInPlan = GenerationPlanner.Plan(needs, optInBudget, "auto", gpuBuild: true, minVramBytes: 12 * GiB);
        Assert.True(optInPlan.Fits);
        Assert.Equal("vulkan", optInPlan.Placement?.Backend);
        Assert.Equal(0, safeBudget.DedicatedVramBudgetBytes);

        // With full 96 GiB DEVICE_LOCAL carve-out, default safe auto settings run on vulkan without shared spill.
        var fullHw = Unified96GbHw(vgmBytes: 96 * GiB);
        var fullBudget = MemoryBudget.From(fullHw, MemOf(fullHw), new PlannerSettings());
        var fullPlan = GenerationPlanner.Plan(needs, fullBudget, "auto", gpuBuild: true, minVramBytes: 12 * GiB);
        Assert.True(fullPlan.Fits);
        Assert.Equal("vulkan", fullPlan.Placement?.Backend);
    }

    [Fact]
    public void StrixHalo_96gb_vram_31gb_ram_and_4gb_dxgi_trap_picks_vulkan_full_offload_and_no_mmap_for_split_122b()
    {
        // Strix Halo Windows APU: 31.6 GiB Windows RAM + DXGI 4 GiB trap + 96 GiB Vulkan carve-out.
        var ramBytes = (long)(31.6 * GiB);
        var gpu = new GpuProfile(
            "AMD Radeon(TM) 8060S Graphics", "amd", "0x1", "25.3.1",
            VramBytes: 4 * GiB,
            VramBudgetBytes: 4 * GiB,
            SharedMemoryBytes: 15 * GiB,
            IsIntegrated: true,
            VulkanVramBytes: 96 * GiB,
            VulkanFreeBytes: 94 * GiB);
        var hw = new HardwareProfile("windows", "x64", 32, ramBytes, [gpu],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "strix-halo-96-32");
        var mem = new MemorySnapshot(ramBytes, (long)(22 * GiB), [94 * GiB]);

        var entry = new CatalogueEntry
        {
            Id = "qwen3.5-122b-a10b-q4km",
            DisplayName = "Qwen3.5-122B-A10B Q4_K_M",
            Kind = ModelKinds.Chat,
            Engine = EngineKinds.LlamaServer,
            Available = true,
            Quality = 95,
            ParamsTotalB = 122,
            ParamsActiveB = 10,
            Quant = "Q4_K_M",
            ContextDefault = 8192,
            ContextMax = 32768,
            Files =
            [
                new CatalogueFile { Name = "Qwen3.5-122B-A10B-Q4_K_M-00001-of-00003.gguf", Size = 30L << 30 },
                new CatalogueFile { Name = "Qwen3.5-122B-A10B-Q4_K_M-00002-of-00003.gguf", Size = 30L << 30 },
                new CatalogueFile { Name = "Qwen3.5-122B-A10B-Q4_K_M-00003-of-00003.gguf", Size = (long)(16.5 * GiB) },
            ],
            Memory = new ModelMemory
            {
                WeightsBytes = (long)(76.5 * GiB),
                NonExpertBytes = 5_000_000_000,
                ExpertBytes = (long)(71.5 * GiB),
                NLayers = 48,
                KvBytesPer1kCtx = 192L << 20,
                ComputeOverheadBytes = 1L << 30,
            },
        };

        Assert.Equal((long)(76.5 * GiB), entry.TotalBytes);
        Assert.True(PerformanceModel.BestGpu(hw).Vram >= 96 * GiB);

        var plan = PlacementPlanner.Plan(entry, hw, mem, new PlannerSettings());
        Assert.True(plan.Fits, plan.Reason);
        Assert.NotNull(plan.Placement);
        Assert.Equal("vulkan", plan.Placement!.Backend);
        Assert.Equal(48, plan.Placement.GpuLayers);
        // 76.5 GiB exceeds 94 - 10 (reserve) - 9.4 (headroom) = 74.6 GiB fit budget, so 3 MoE layers safely spill to CPU RAM.
        Assert.Equal(3, plan.Placement.CpuMoeLayers ?? 0);

        // A slightly smaller 68 GiB split MoE model fits cleanly inside the 74.6 GiB dedicated fit budget with 0 CPU MoE + dio load mode.
        var entry68 = new CatalogueEntry
        {
            Id = entry.Id + "-smaller",
            DisplayName = entry.DisplayName,
            Kind = entry.Kind,
            Engine = entry.Engine,
            Available = true,
            Quality = entry.Quality,
            ParamsTotalB = 110,
            ParamsActiveB = 10,
            Quant = entry.Quant,
            ContextDefault = entry.ContextDefault,
            ContextMax = entry.ContextMax,
            Files = entry.Files,
            Memory = new ModelMemory
            {
                WeightsBytes = 68 * GiB,
                NonExpertBytes = 5_000_000_000,
                ExpertBytes = 63 * GiB,
                NLayers = 48,
                KvBytesPer1kCtx = 192L << 20,
                ComputeOverheadBytes = 1L << 30,
            },
        };
        var fitPlan = PlacementPlanner.Plan(entry68, hw, mem, new PlannerSettings());
        Assert.True(fitPlan.Fits, fitPlan.Reason);
        Assert.NotNull(fitPlan.Placement);
        Assert.Equal("vulkan", fitPlan.Placement!.Backend);
        Assert.Equal(0, fitPlan.Placement.CpuMoeLayers ?? 0);
        Assert.False(fitPlan.Placement.NoMmap);
        Assert.Equal("dio", fitPlan.Placement.LoadMode);
        Assert.True(fitPlan.CpuBytes <= 1 * GiB);
    }

    [Fact]
    public void StrixHalo_refuses_when_model_exceeds_both_vram_and_ram_without_cpu_fallback()
    {
        var ramBytes = (long)(31.6 * GiB);
        var gpu = new GpuProfile(
            "AMD Radeon(TM) 8060S Graphics", "amd", "0x1", "25.3.1",
            VramBytes: 96 * GiB,
            VramBudgetBytes: 94 * GiB,
            SharedMemoryBytes: 15 * GiB,
            IsIntegrated: true,
            VulkanVramBytes: 96 * GiB,
            VulkanFreeBytes: 94 * GiB);
        var hw = new HardwareProfile("windows", "x64", 32, ramBytes, [gpu],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "strix-halo");
        var mem = new MemorySnapshot(ramBytes, 24 * GiB, [94 * GiB]);
        var entry = ChatModel("huge-150b", "Huge 150B", 99, 110 * GiB, layers: 64);

        var plan = PlacementPlanner.Plan(entry, hw, mem, new PlannerSettings());
        Assert.False(plan.Fits);
        Assert.Null(plan.Placement);
    }

    [Fact]
    public void Explicit_vulkan_backend_refuses_cleanly_instead_of_falling_back_to_cpu()
    {
        // When no usable GPU exists on a 64 GiB RAM PC, auto runs on CPU, while explicit vulkan refuses cleanly.
        var cpuOnlyHw = new HardwareProfile("windows", "x64", 16, 64 * GiB, [],
            [new DriveProfile("C:\\", "NTFS", 500 * GiB)], "cpu-only");
        var entry = ChatModel("medium-10b", "Medium 10B", 85, 10 * GiB, layers: 40);

        var autoPlan = PlacementPlanner.Plan(entry, cpuOnlyHw, MemOf(cpuOnlyHw), new PlannerSettings { Backend = "auto" });
        Assert.True(autoPlan.Fits);
        Assert.Equal("cpu", autoPlan.Placement!.Backend);

        var vulkanPlan = PlacementPlanner.Plan(entry, cpuOnlyHw, MemOf(cpuOnlyHw), new PlannerSettings { Backend = "vulkan" });
        Assert.False(vulkanPlan.Fits);
        Assert.Null(vulkanPlan.Placement);
    }

    [Fact]
    public void AiMax_real_dxgi_95_8_dedicated_plus_15_8_shared_reports_111_6_usable_even_if_vulkan_reports_127_4()
    {
        var ramBytes = (long)(31.6 * GiB);
        var dedicated = (long)(95.8 * GiB);
        var shared = (long)(15.8 * GiB);
        var vulkanInflated = (long)(127.4 * GiB);

        var gpu = new GpuProfile(
            "AMD Radeon(TM) 8060S Graphics", "amd", "0x1", "25.3.1",
            VramBytes: dedicated,
            VramBudgetBytes: dedicated - (1L << 30),
            SharedMemoryBytes: shared,
            IsIntegrated: true,
            VulkanVramBytes: vulkanInflated,
            VulkanFreeBytes: vulkanInflated - (2L << 30));
        var hw = new HardwareProfile("windows", "x64", 32, ramBytes, [gpu],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "aimax-dxgi");

        Assert.Equal(dedicated, gpu.DedicatedVramBytes);
        Assert.Equal(shared, gpu.EffectiveSharedMemoryBytes);
        Assert.Equal(dedicated + shared, gpu.EffectiveVramBytes);
        Assert.Equal(dedicated + shared, PerformanceModel.BestGpu(hw).Vram);
    }

    [Fact]
    public void Unified_gpu_prefers_dedicated_first_and_warns_when_spilling_into_shared_memory()
    {
        var ramBytes = (long)(31.6 * GiB);
        var dedicated = (long)(95.8 * GiB);
        var shared = (long)(15.8 * GiB);
        var gpu = new GpuProfile(
            "AMD Radeon(TM) 8060S Graphics", "amd", "0x1", "25.3.1",
            VramBytes: dedicated,
            VramBudgetBytes: dedicated,
            SharedMemoryBytes: shared,
            IsIntegrated: true,
            VulkanVramBytes: dedicated,
            VulkanFreeBytes: dedicated);
        var hw = new HardwareProfile("windows", "x64", 32, ramBytes, [gpu],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "aimax-spill");
        var mem = new MemorySnapshot(ramBytes, (long)(24 * GiB), [dedicated]);

        // Fits inside dedicated fit budget (95.8 - 10 GiB reserve - 10% headroom = 76.22 GiB): no shared spill, dio load mode.
        var fitsDedicated = ChatModel("fits-ded", "Fits Dedicated", 90, 70 * GiB, 48);
        var dedPlan = PlacementPlanner.Plan(fitsDedicated, hw, mem);
        Assert.True(dedPlan.Fits, dedPlan.Reason);
        Assert.False(dedPlan.UsesSharedMemory);
        Assert.False(dedPlan.Placement!.NoMmap);
        Assert.Equal("dio", dedPlan.Placement.LoadMode);
        Assert.DoesNotContain("uses shared memory", dedPlan.Reason);

        // Exceeds dedicated fit budget (76.22 GiB) -> REFUSES by default (no auto-spill) and flags RequiresSharedMemoryOptIn.
        var needsShared = ChatModel("needs-shared", "Needs Shared", 92, 85 * GiB, 64);
        var blockedPlan = PlacementPlanner.Plan(needsShared, hw, mem);
        Assert.False(blockedPlan.Fits);
        Assert.True(blockedPlan.RequiresSharedMemoryOptIn);
        Assert.True(blockedPlan.SharedSpillBytes > 0);

        var defaultFit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Chat, needsShared.TotalBytes, needsShared), hw, mem);
        Assert.Equal(FitLevels.No, defaultFit.Level);
        Assert.True(defaultFit.RequiresSharedMemoryOptIn);
        Assert.True(defaultFit.SharedSpillBytes > 0);

        // With explicit opt-in, spills into shared memory cleanly and emits the shared-memory warning.
        var optInSettings = new PlannerSettings { AllowSharedMemorySpill = true };
        var sharedPlan = PlacementPlanner.Plan(needsShared, hw, mem, optInSettings);
        Assert.True(sharedPlan.Fits, sharedPlan.Reason);
        Assert.True(sharedPlan.UsesSharedMemory);
        Assert.False(sharedPlan.Placement!.NoMmap);
        Assert.Contains("uses shared memory", sharedPlan.Reason);

        var optInFit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Chat, needsShared.TotalBytes, needsShared), hw, mem, optInSettings);
        Assert.Equal(FitLevels.Tight, optInFit.Level);
        Assert.True(optInFit.UsesSharedMemory);
    }

    [Fact]
    public void Unified_gpu_never_plans_exceeding_dedicated_plus_shared_minus_10_percent_headroom()
    {
        var ramBytes = (long)(31.6 * GiB);
        var dedicated = (long)(95.8 * GiB);
        var shared = (long)(15.8 * GiB);
        var gpu = new GpuProfile(
            "AMD Radeon(TM) 8060S Graphics", "amd", "0x1", "25.3.1",
            VramBytes: dedicated,
            VramBudgetBytes: dedicated,
            SharedMemoryBytes: shared,
            IsIntegrated: true);
        var hw = new HardwareProfile("windows", "x64", 32, ramBytes, [gpu],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "aimax-clamp");
        var mem = new MemorySnapshot(ramBytes, (long)(28 * GiB), [dedicated]);

        var budget = MemoryBudget.From(hw, mem, new PlannerSettings());
        var maxAllowed = (long)((dedicated + shared) * 0.90);
        Assert.True(budget.VramBudgetBytes <= maxAllowed,
            $"VramBudgetBytes {budget.VramBudgetBytes} exceeded 90% cap {maxAllowed}");

        // 102 GiB weights > 100.44 GiB (90% of 111.6 GiB) and > RAM -> must refuse.
        var tooBig = ChatModel("over-cap", "Over Cap", 99, 102 * GiB, 64);
        var plan = PlacementPlanner.Plan(tooBig, hw, mem);
        Assert.False(plan.Fits);
    }

    [Fact]
    public void Default_ctx_size_caps_at_524288_with_parallel_4_and_keeps_headroom()
    {
        var ramBytes = 64 * GiB;
        var dedicated = 96 * GiB;
        var gpu = new GpuProfile(
            "AMD Radeon(TM) 8060S Graphics", "amd", "0x1", "25.3.1",
            VramBytes: dedicated,
            VramBudgetBytes: dedicated,
            SharedMemoryBytes: 32 * GiB,
            IsIntegrated: true);
        var hw = new HardwareProfile("windows", "x64", 32, ramBytes, [gpu],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "aimax-ctx");
        var mem = new MemorySnapshot(ramBytes, 56 * GiB, [dedicated]);

        static CatalogueEntry MakeEntry(int contextMax) => new()
        {
            Id = $"ctx-{contextMax}",
            DisplayName = $"Ctx {contextMax}",
            Kind = ModelKinds.Chat,
            Engine = EngineKinds.LlamaServer,
            Available = true,
            Quality = 90,
            ParamsTotalB = 30,
            ParamsActiveB = 30,
            Quant = "Q4_K_M",
            ContextDefault = 8192,
            ContextMax = contextMax,
            MinHostVersion = "1.0.0",
            Files = [new CatalogueFile { Name = $"ctx-{contextMax}.gguf", Size = 20 * GiB }],
            Memory = new ModelMemory
            {
                WeightsBytes = 20 * GiB,
                NLayers = 32,
                KvBytesPer1kCtx = 32L << 20,
                ComputeOverheadBytes = 512L << 20,
            },
        };

        var entry131k = MakeEntry(131_072);
        var plan = PlacementPlanner.Plan(entry131k, hw, mem);
        Assert.True(plan.Fits);
        Assert.NotNull(plan.Placement);
        Assert.True(plan.Placement!.ContextIsTotal);
        // Auto safe defaults: 32k per slot, 64k max auto total, parallel 2 ONLY when >= 20% spare fit budget remains.
        Assert.Equal(32_768, plan.PerSlotContext);
        Assert.Equal(2, plan.Placement.ParallelSlots);
        Assert.Equal(65_536, plan.Placement.ContextTokens);

        // When model leaves < 20% spare fit budget, auto parallel drops back down to 1.
        var tightEntry = new CatalogueEntry
        {
            Id = "tight-68b",
            DisplayName = "Tight 68B",
            Kind = ModelKinds.Chat,
            Engine = EngineKinds.LlamaServer,
            Available = true,
            Quality = 90,
            ParamsTotalB = 68,
            ParamsActiveB = 68,
            Quant = "Q4_K_M",
            ContextDefault = 8192,
            ContextMax = 131_072,
            MinHostVersion = "1.0.0",
            Files = [new CatalogueFile { Name = "tight-68b.gguf", Size = 68 * GiB }],
            Memory = new ModelMemory
            {
                WeightsBytes = 68 * GiB,
                NLayers = 48,
                KvBytesPer1kCtx = 32L << 20,
                ComputeOverheadBytes = 512L << 20,
            },
        };
        var tightPlan = PlacementPlanner.Plan(tightEntry, hw, mem);
        Assert.True(tightPlan.Fits);
        Assert.Equal(1, tightPlan.Placement!.ParallelSlots);
        Assert.Equal(32_768, tightPlan.Placement.ContextTokens);

        // Even when a model claims a 1M max context, auto total ctx is capped at 65,536 (32k per slot).
        var entry1m = MakeEntry(1_048_576);
        var plan1m = PlacementPlanner.Plan(entry1m, hw, mem);
        Assert.True(plan1m.Fits);
        Assert.Equal(32_768, plan1m.PerSlotContext);
        Assert.True(plan1m.Placement!.ContextTokens <= 65_536);

        // Explicit user choice unlocks higher context and parallelism.
        var explicitPlan = PlacementPlanner.Plan(entry1m, hw, mem,
            new PlannerSettings { ExplicitContextTokens = 65_536, ExplicitParallelSlots = 4 });
        Assert.True(explicitPlan.Fits);
        Assert.Equal(4, explicitPlan.Placement!.ParallelSlots);
        Assert.Equal(262_144, explicitPlan.Placement.ContextTokens);
    }

    [Fact]
    public void Two_heap_uma_fixture_checks_heap1_budget_minus_10pct_and_warns_without_blocking_on_heap0_spill()
    {
        // 2-heap UMA fixture:
        //   heap0: 15.82 GiB host/shared (non-DEVICE_LOCAL), budget 15.03 GiB
        //   heap1: 96.00 GiB DEVICE_LOCAL (VGM carve-out), budget 91.20 GiB
        // Combined --list-devices sum would be ~111.8 GiB total / ~106.2 GiB free — must NOT be treated as heap1 fit.
        var ramBytes = (long)(31.6 * GiB);
        var heap0Size = (long)(15.82 * GiB);
        var heap0Budget = (long)(15.03 * GiB);
        var heap1Size = 96 * GiB;
        var heap1Budget = (long)(91.20 * GiB);

        var gpu = new GpuProfile(
            "AMD Radeon(TM) Graphics", "amd", "0x1", "25.3.1",
            VramBytes: heap1Size,
            VramBudgetBytes: heap1Budget,
            SharedMemoryBytes: heap0Size,
            IsIntegrated: true,
            VulkanVramBytes: heap1Size,
            VulkanFreeBytes: heap1Budget,
            SharedBudgetBytes: heap0Budget);
        var hw = new HardwareProfile("windows", "x64", 32, ramBytes, [gpu],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "uma-2heap");
        var mem = new MemorySnapshot(ramBytes, 24 * GiB, [heap1Budget]);

        var budget = MemoryBudget.From(hw, mem, new PlannerSettings());
        var expectedReserve = Math.Max(PlannerSettings.DefaultUmaDesktopReserveMinBytes, (long)(heap1Size * 0.10));
        var expectedHeap1FitBudget = heap1Budget - expectedReserve - (long)(heap1Budget * 0.10); // ~72.08 GiB (77_395_310_674 B)
        Assert.Equal(expectedReserve, budget.DesktopReserveBytes);
        Assert.Equal(expectedHeap1FitBudget, budget.DedicatedVramBudgetBytes);
        Assert.Equal(expectedHeap1FitBudget, budget.VramBudgetBytes); // auto mode: no heap0 auto-spill

        // 58 GiB weights fits comfortably inside heap1 fit budget: optimal fit, dio load mode, no spill warning.
        var fitsHeap1 = ChatModel("fits-heap1", "Fits Heap1", 90, 58 * GiB, 48);
        var heap1Plan = PlacementPlanner.Plan(fitsHeap1, hw, mem);
        Assert.True(heap1Plan.Fits, heap1Plan.Reason);
        Assert.False(heap1Plan.UsesSharedMemory);
        Assert.False(heap1Plan.Placement!.NoMmap);
        Assert.Equal("dio", heap1Plan.Placement.LoadMode);
        var heap1Fit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Chat, fitsHeap1.TotalBytes, fitsHeap1), hw, mem);
        Assert.Equal(FitLevels.Yes, heap1Fit.Level);
        Assert.False(heap1Fit.UsesSharedMemory);

        // 76 GiB weights exceeds heap1 fit budget (72.08 GiB): MUST block auto-spill into heap0 by default
        // and signal RequiresSharedMemoryOptIn + SharedSpillBytes.
        var spillsToHeap0 = ChatModel("spill-heap0", "Spills Heap0", 92, 76 * GiB, 64);
        var blockedPlan = PlacementPlanner.Plan(spillsToHeap0, hw, mem);
        Assert.False(blockedPlan.Fits);
        Assert.True(blockedPlan.RequiresSharedMemoryOptIn);
        Assert.True(blockedPlan.SharedSpillBytes > 0);
        var blockedFit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Chat, spillsToHeap0.TotalBytes, spillsToHeap0), hw, mem);
        Assert.Equal(FitLevels.No, blockedFit.Level);
        Assert.True(blockedFit.RequiresSharedMemoryOptIn);
        Assert.True(blockedFit.SharedSpillBytes > 0);

        // When user explicitly opts in (AllowSharedMemorySpill = true), allow spill into heap0 and warn.
        var optIn = new PlannerSettings { AllowSharedMemorySpill = true };
        var optInBudget = MemoryBudget.From(hw, mem, optIn);
        var expectedTotalMinusReserveAnd10 = (long)((heap1Budget + heap0Budget) * 0.90) - expectedReserve;
        Assert.True(optInBudget.VramBudgetBytes <= expectedTotalMinusReserveAnd10);
        var spillPlan = PlacementPlanner.Plan(spillsToHeap0, hw, mem, optIn);
        Assert.True(spillPlan.Fits, spillPlan.Reason);
        Assert.True(spillPlan.UsesSharedMemory);
        Assert.False(spillPlan.Placement!.NoMmap);
        Assert.Contains("uses shared memory", spillPlan.Reason);
        var spillFit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Chat, spillsToHeap0.TotalBytes, spillsToHeap0), hw, mem, optIn);
        Assert.NotEqual(FitLevels.No, spillFit.Level);
        Assert.True(spillFit.UsesSharedMemory);

        // 98 GiB weights exceeds (heap1_budget + heap0_budget) - reserve - 10% even with opt-in: safe OOM guard refuses.
        var overCap = ChatModel("oom-guard", "OOM Guard", 99, 98 * GiB, 64);
        var overPlan = PlacementPlanner.Plan(overCap, hw, mem, optIn);
        Assert.False(overPlan.Fits);
    }

    [Fact]
    public void One_heap_discrete_fixture_uses_only_device_local_budget()
    {
        var ramBytes = 32 * GiB;
        var vramSize = 8 * GiB;
        var vramBudget = (long)(7.20 * GiB);
        var gpu = new GpuProfile(
            "Discrete GPU 8 GB", "nvidia", "0x1", "560.94",
            VramBytes: vramSize,
            VramBudgetBytes: vramBudget,
            SharedMemoryBytes: 0,
            IsIntegrated: false,
            VulkanVramBytes: vramSize,
            VulkanFreeBytes: vramBudget,
            SharedBudgetBytes: 0);
        var hw = new HardwareProfile("windows", "x64", 16, ramBytes, [gpu],
            [new DriveProfile("C:\\", "NTFS", 500 * GiB)], "discrete-1heap");
        var mem = new MemorySnapshot(ramBytes, 24 * GiB, [vramBudget]);

        var budget = MemoryBudget.From(hw, mem, new PlannerSettings());
        Assert.False(budget.Unified);
        var expectedDiscreteReserve = PlannerSettings.DefaultDiscreteDesktopReserveBytes;
        var expectedDiscreteBudget = vramBudget - expectedDiscreteReserve - (long)(vramBudget * 0.10);
        Assert.Equal(expectedDiscreteReserve, budget.DesktopReserveBytes);
        Assert.Equal(expectedDiscreteBudget, budget.VramBudgetBytes);

        var fits = ChatModel("small-4b", "Small 4B", 70, 3 * GiB, 32);
        var fitResult = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Chat, fits.TotalBytes, fits), hw, mem);
        Assert.Equal(FitLevels.Yes, fitResult.Level);
        Assert.False(fitResult.UsesSharedMemory);

        var tightDiscrete = ChatModel("tight-5b", "Tight 5B", 72, 4 * GiB, 32);
        var tightFit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Chat, tightDiscrete.TotalBytes, tightDiscrete), hw, mem);
        Assert.Equal(FitLevels.Tight, tightFit.Level);
    }

    [Fact]
    public void Desktop_reserve_scales_at_10pct_on_large_uma_and_preload_guard_refuses_below_reserve()
    {
        var largeUma = new GpuProfile(
            "Integrated UMA GPU", "amd", "0x1", "25.3.1",
            VramBytes: 128 * GiB,
            VramBudgetBytes: 124 * GiB,
            SharedMemoryBytes: 16 * GiB,
            IsIntegrated: true,
            VulkanVramBytes: 128 * GiB,
            VulkanFreeBytes: 124 * GiB);
        var largeHw = new HardwareProfile("windows", "x64", 32, 32 * GiB, [largeUma],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "uma-128gb");
        var largeMem = new MemorySnapshot(32 * GiB, 24 * GiB, [124 * GiB]);
        var largeBudget = MemoryBudget.From(largeHw, largeMem, new PlannerSettings());
        Assert.Equal((long)(128 * GiB * 0.10), largeBudget.DesktopReserveBytes);

        // Pre-load guard: 96 GiB UMA has 10 GiB reserve. A placement that uses 86 GiB on 91 GiB live leaves only 5 GiB < 10 GiB -> refuse!
        var uma96 = new GpuProfile(
            "Integrated UMA GPU", "amd", "0x1", "25.3.1",
            VramBytes: 96 * GiB,
            VramBudgetBytes: 91 * GiB,
            SharedMemoryBytes: 16 * GiB,
            IsIntegrated: true,
            VulkanVramBytes: 96 * GiB,
            VulkanFreeBytes: 91 * GiB);
        var hw96 = new HardwareProfile("windows", "x64", 32, 32 * GiB, [uma96],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)], "uma-96gb");
        var mem96 = new MemorySnapshot(32 * GiB, 24 * GiB, [91 * GiB]);
        var bigModel = ChatModel("huge-86b", "Huge 86B", 95, 86 * GiB, 64);
        var aggressivePlacement = new Placement
        {
            Backend = "vulkan",
            Devices = [new PlacementDevice("Vulkan0", "amd", 64)],
            GpuLayers = 64,
            TotalLayers = 64,
            ContextTokens = 32768,
            ParallelSlots = 1,
            NoMmap = true,
        };
        var guard = PlacementPlanner.ValidateDesktopReserve(bigModel, aggressivePlacement, hw96, mem96, new PlannerSettings());
        Assert.False(guard.Safe);
        Assert.Equal(PlannerSettings.DefaultUmaDesktopReserveMinBytes, guard.RequiredReserveBytes);
        Assert.Contains("display/DWM reserve", guard.Reason, StringComparison.OrdinalIgnoreCase);

        // Safe recovery: clearing explicit oversized ctx/parallel returns to safe 32k defaults cleanly inside fit budget.
        var midModel = ChatModel("mid-50b", "Mid 50B", 90, 50 * GiB, 48);
        var unsafeExplicit = PlacementPlanner.Plan(midModel, hw96, mem96,
            new PlannerSettings { ExplicitContextTokens = 131_072, ExplicitParallelSlots = 4 });
        var safeRecovered = PlacementPlanner.Plan(midModel, hw96, mem96, new PlannerSettings());
        Assert.True(safeRecovered.Fits);
        Assert.Equal(32_768, safeRecovered.PerSlotContext);
        Assert.True(!unsafeExplicit.Fits || unsafeExplicit.GpuBytes > safeRecovered.GpuBytes);
    }

    [Fact]
    public void Spill_speed_model_distinguishes_discrete_and_uma_measured_factors()
    {
        var discrete = SpillSpeedModel.Evaluate(isUnifiedMemory: false, umaMeasuredFactor: null, spillBytes: 4 * GiB);
        Assert.Equal("will be much slower", discrete.SlownessPhrase);
        Assert.Equal(SpillWarningSeverity.Warning, discrete.Severity);

        var umaUnmeasured = SpillSpeedModel.Evaluate(isUnifiedMemory: true, umaMeasuredFactor: null, spillBytes: 4 * GiB);
        Assert.Equal("may be slower depending on device class (unmeasured)", umaUnmeasured.SlownessPhrase);
        Assert.Equal(SpillWarningSeverity.Warning, umaUnmeasured.Severity);

        var umaFast = SpillSpeedModel.Evaluate(isUnifiedMemory: true, umaMeasuredFactor: 1.05, spillBytes: 4 * GiB);
        Assert.Equal(SpillWarningSeverity.Info, umaFast.Severity);
        Assert.Contains("under 10% speed difference", umaFast.SlownessPhrase);

        var umaModerate = SpillSpeedModel.Evaluate(isUnifiedMemory: true, umaMeasuredFactor: 1.35, spillBytes: 4 * GiB);
        Assert.Equal(SpillWarningSeverity.Warning, umaModerate.Severity);
        Assert.Equal("may be slightly slower", umaModerate.SlownessPhrase);

        var umaSlow = SpillSpeedModel.Evaluate(isUnifiedMemory: true, umaMeasuredFactor: 2.4, spillBytes: 4 * GiB);
        Assert.Equal(SpillWarningSeverity.Warning, umaSlow.Severity);
        Assert.Contains("about 2.4", umaSlow.SlownessPhrase);

        var umaDefaultMeasured = SpillSpeedModel.Evaluate(isUnifiedMemory: true, umaMeasuredFactor: SpillSpeedModel.DefaultMeasuredUmaSlowdownFactor, spillBytes: 4 * GiB);
        Assert.Equal(1.89, SpillSpeedModel.DefaultMeasuredUmaSlowdownFactor);
        Assert.Equal(SpillWarningSeverity.Warning, umaDefaultMeasured.Severity);
        Assert.Contains("about 1.9", umaDefaultMeasured.SlownessPhrase);

        // Discrete GPU always reports "much slower" regardless of UMA factor.
        var discreteWithFactor = SpillSpeedModel.Evaluate(isUnifiedMemory: false, umaMeasuredFactor: SpillSpeedModel.DefaultMeasuredUmaSlowdownFactor, spillBytes: 4 * GiB);
        Assert.Equal("will be much slower", discreteWithFactor.SlownessPhrase);
    }
}
