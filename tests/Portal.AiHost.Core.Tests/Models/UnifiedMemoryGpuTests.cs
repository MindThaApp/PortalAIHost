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
}
