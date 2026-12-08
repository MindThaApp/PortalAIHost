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

        var fit = ModelFitCheck.Evaluate(new FitModel(ModelKinds.Video, 24 * GiB, MinVramGb: 16), hw, MemOf(hw));
        Assert.Equal(FitLevels.Yes, fit.Level);
        Assert.Null(fit.Reason);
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

        var unifiedHw = Unified96GbHw();
        var unifiedRec = Recommender.Recommend(catalogue, ModelKinds.Chat, unifiedHw, MemOf(unifiedHw), ctx);
        Assert.Equal("large-32b-q4", unifiedRec.Best?.Entry.Id);
        Assert.Equal("vulkan", unifiedRec.Best?.Plan.Placement?.Backend);
    }

    [Fact]
    public void Unified_96gb_gpu_supports_high_precision_tier_and_recommends_q8_fp16_video_models()
    {
        var hw = Unified96GbHw();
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
        var budget = MemoryBudget.From(hw, MemOf(hw), new PlannerSettings());
        var needs = new GenerationNeeds(16 * GiB, 4 * GiB, 1 * GiB, 2 * GiB, Video: true);

        var plan = GenerationPlanner.Plan(needs, budget, "auto", gpuBuild: true, minVramBytes: 12 * GiB);
        Assert.True(plan.Fits);
        Assert.Equal("vulkan", plan.Placement?.Backend);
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
        Assert.Equal(0, plan.Placement.CpuMoeLayers ?? 0);
        Assert.True(plan.Placement.NoMmap);
        Assert.True(plan.CpuBytes <= 1 * GiB);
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
}
