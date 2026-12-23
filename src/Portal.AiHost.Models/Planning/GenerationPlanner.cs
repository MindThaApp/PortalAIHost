using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Planning;

/// <summary>Memory one generation run needs, by part. Bytes. Estimates (docs/media-and-agents-plan.md section 6).</summary>
public sealed record GenerationNeeds(
    long DiffusionBytes,
    long EncoderBytes,
    long VaeBytes,
    long ComputeBytes,
    bool Video,
    long CpuVaeDecodeBytes = 0)
{
    public long WeightsBytes => DiffusionBytes + EncoderBytes + VaeBytes;
}

/// <summary>The planner's answer: where the parts go, or why the run cannot start now.</summary>
public sealed record GenerationPlan(bool Fits, GenerationPlacement? Placement, string Reason, long GpuBytes, long CpuBytes)
{
    /// <summary>The parts moved off the graphics card, as wire words (text_encoder, vae, weights).</summary>
    public IReadOnlyList<string> OnCpu => Placement is not { } p
        ? []
        : p.Backend == "cpu"
            ? ["text_encoder", "vae", "weights"]
            : [.. new[] { p.ClipOnCpu ? "text_encoder" : null, p.VaeOnCpu ? "vae" : null, p.OffloadToCpu ? "weights" : null }
                .Where(x => x is not null).Select(x => x!)];
}

/// <summary>
/// Pure placement planner for the generation engine. Tries, in order: everything on the graphics card; text encoders
/// on the processor; encoders and VAE on the processor; weights kept in RAM and streamed to the card (offload);
/// processor only. The first that fits both the graphics memory and the RAM budget wins. Video never falls back to
/// processor only unless the user chose the processor, because a clip would take hours (plan section 6.3).
/// </summary>
public static class GenerationPlanner
{
    /// <summary>Host-side buffers of the engine process, always in RAM.</summary>
    public const long ProcessOverheadBytes = 512L << 20;

    /// <summary>
    /// With offload, the share of the diffusion weights assumed on the card at once. An estimate: the real figure
    /// depends on the runtime's offload granularity and is to be calibrated with scripts/measure-gen.ps1.
    /// </summary>
    public const double OffloadResidentFraction = 0.25;

    /// <summary>Pixels above which decoding uses tiles.</summary>
    public const long TilingAbovePixels = 1024L * 1024;

    /// <summary>Baseline pixel count (1024x1024) for <see cref="CpuVaeDecodeBytesAt1024"/>.</summary>
    public const long DefaultVaeDecodePixels = 1024L * 1024;

    /// <summary>System RAM needed for VAE decoding on the processor at 1024x1024 (~7.4 GB measured on sd.cpp).</summary>
    public const long CpuVaeDecodeBytesAt1024 = 7_400_000_000L;

    /// <summary>
    /// Estimates the needs of one run from the model's files and the requested size. A complete checkpoint (role
    /// <c>model</c>) is split into diffusion, encoder and VAE shares by family. <paramref name="catalogueCompute"/>, when
    /// set, is the compute figure at <paramref name="defaultPixels"/> and is scaled by the requested size.
    /// </summary>
    public static GenerationNeeds Estimate(IReadOnlyList<GenerationComponent> components, string family, bool video,
        int width, int height, int frames, long? catalogueCompute = null, long defaultPixels = 0)
    {
        long diffusion = 0, encoders = 0, vae = 0;
        foreach (var c in components)
        {
            var bytes = Math.Max(0, c.Bytes);
            switch (c.Role)
            {
                case GenerationFileRoles.Model:
                    var (encShare, vaeShare) = family switch
                    {
                        GenerationFamilies.Sdxl => (0.23, 0.03),
                        GenerationFamilies.Sd3 => (0.35, 0.03),
                        _ => (0.12, 0.08),
                    };
                    encoders += (long)(bytes * encShare);
                    vae += (long)(bytes * vaeShare);
                    diffusion += bytes - (long)(bytes * encShare) - (long)(bytes * vaeShare);
                    break;
                case GenerationFileRoles.Vae or GenerationFileRoles.AudioVae:
                    vae += bytes;
                    break;
                default:
                    if (GenerationFileRoles.IsEncoder(c.Role))
                    {
                        encoders += bytes;
                    }
                    else
                    {
                        diffusion += bytes;
                    }

                    break;
            }
        }

        var pixels = (long)Math.Max(1, width) * Math.Max(1, height);
        long compute;
        if (video)
        {
            // Wan-style VAEs compress time by 4: 33 frames are 9 latent frames.
            var latentFrames = (Math.Max(1, frames) - 1) / 4 + 1;
            compute = ProcessOverheadBytes + pixels * latentFrames * 450;
        }
        else
        {
            compute = ProcessOverheadBytes + pixels * 1600;
        }

        if (catalogueCompute is > 0)
        {
            var scaled = defaultPixels > 0 ? (long)(catalogueCompute.Value * ((double)pixels / defaultPixels)) : catalogueCompute.Value;
            compute = Math.Max(compute, scaled);
        }

        var cpuVaeDecode = (long)(CpuVaeDecodeBytesAt1024 * ((double)pixels / DefaultVaeDecodePixels));
        return new GenerationNeeds(diffusion, encoders, vae, compute, video, cpuVaeDecode);
    }

    /// <summary>Share of the catalogue's min_vram_gb a card must have: cards sold as N GB report slightly under N GiB.</summary>
    public const double MarketedSizeSlack = 0.95;

    /// <summary>
    /// Plans one run. <paramref name="backend"/> is the user's choice (auto, gpu or cpu); <paramref name="gpuBuild"/> says
    /// whether a graphics-card build of the engine is installed. <paramref name="minVramBytes"/> is the catalogue's
    /// min_vram_gb: a card with less dedicated memory is not used for this model.
    /// </summary>
    public static GenerationPlan Plan(GenerationNeeds needs, MemoryBudget budget, string backend, bool gpuBuild, long pixels = 0,
        long minVramBytes = 0)
    {
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(budget);
        var ram = budget.RamBudgetBytes;
        var vram = budget.VramBudgetBytes;
        var d = needs.DiffusionBytes;
        var t = needs.EncoderBytes;
        var v = needs.VaeBytes;
        var c = needs.ComputeBytes;
        var cpuVae = needs.CpuVaeDecodeBytes > 0
            ? needs.CpuVaeDecodeBytes
            : pixels > 0
                ? (long)(CpuVaeDecodeBytesAt1024 * ((double)pixels / DefaultVaeDecodePixels))
                : 0;
        var tiling = needs.Video || pixels > TilingAbovePixels;
        var wantCpu = string.Equals(backend, "cpu", StringComparison.OrdinalIgnoreCase);
        // A card sold as "8 GB" reports about 7.9 GiB, so the catalogue's minimum is met with a few percent of slack.
        var cardTooSmall = budget.Gpu is { } card && minVramBytes > 0 && card.EffectiveVramBytes < (long)(minVramBytes * MarketedSizeSlack);
        var canGpu = !wantCpu && gpuBuild && budget.Gpu is not null && vram > 0 && !cardTooSmall;

        if (canGpu)
        {
            // (GPU bytes, RAM bytes, placement) in order of preference.
            var options = new (long Gpu, long Cpu, GenerationPlacement Placement)[]
            {
                (d + t + v + c, ProcessOverheadBytes, new GenerationPlacement { Backend = "vulkan", VaeTiling = tiling }),
                (d + v + c, t + ProcessOverheadBytes, new GenerationPlacement { Backend = "vulkan", ClipOnCpu = true, VaeTiling = tiling }),
                (d + c, t + v + ProcessOverheadBytes + cpuVae,
                    new GenerationPlacement { Backend = "vulkan", ClipOnCpu = true, VaeOnCpu = true, VaeTiling = true }),
                ((long)(d * OffloadResidentFraction) + c, d + t + v + ProcessOverheadBytes + cpuVae,
                    new GenerationPlacement { Backend = "vulkan", ClipOnCpu = true, VaeOnCpu = true, OffloadToCpu = true, VaeTiling = true }),
            };
            foreach (var (gpu, cpu, placement) in options)
            {
                if (gpu <= vram && cpu <= ram)
                {
                    // Flash attention on the card: the runtime's "auto" probe is noisy (it picked "off" on a cold first run, 2x slower).
                    // Not on AMD cards: measured on an RX 6600 (Vulkan, Wan 2.1 1.3B, 832x480, 17 frames) it ran 9x slower and
                    // at 33 frames the card reset (device lost); without it the same clip took 14.6 s a step.
                    var amd = string.Equals(budget.Gpu?.Vendor, "amd", StringComparison.OrdinalIgnoreCase);
                    var p = placement with { FlashAttention = !amd, MaxVramBytes = vram };
                    return new GenerationPlan(true, p, "", gpu, cpu);
                }
            }
        }

        // Processor only: always for "cpu"; for pictures also when the card cannot hold the run.
        var cpuOnly = d + t + v + c + ProcessOverheadBytes + cpuVae;
        if ((wantCpu || !needs.Video) && cpuOnly <= ram)
        {
            return new GenerationPlan(true, new GenerationPlacement
            {
                Backend = "cpu", VaeTiling = tiling, FlashAttention = needs.Video,
            }, "", 0, cpuOnly);
        }

        var reason = cardTooSmall && !wantCpu
            ? $"This model needs a graphics card with at least {minVramBytes / (double)(1L << 30):0.#} GB."
            : needs.Video && !wantCpu && !canGpu
                ? "Video needs a graphics card with enough free memory."
                : "The model cannot run in the memory available now.";
        return new GenerationPlan(false, null, reason, 0, 0);
    }

    /// <summary>Result of planning a catalogue image or video entry on one budget.</summary>
    public sealed record EntryGenerationPlan(
        GenerationNeeds Needs,
        GenerationPlan Plan,
        string FitReasonCode,
        long NeededBytes,
        long AvailableBytes);

    /// <summary>
    /// Plans one catalogue image or video entry using its default dimensions and component roles so catalogue fit,
    /// recommendations and job creation use the exact same planner.
    /// </summary>
    public static EntryGenerationPlan PlanForEntry(CatalogueEntry entry, MemoryBudget budget, string backend, bool gpuBuild = true)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(budget);
        var video = entry.Kind == ModelKinds.Video;
        var family = GenerationFamilies.Normalize(entry.Family, entry.Id + " " + entry.DisplayName)
            ?? (video ? GenerationFamilies.Wan : GenerationFamilies.Sd15);
        var defaults = GenerationDefaults.ForFamily(family);
        var g = entry.Generation;
        var width = g?.DefaultWidth ?? defaults.Width;
        var height = g?.DefaultHeight ?? defaults.Height;
        var frames = video ? g?.DefaultFrames ?? defaults.Frames : 1;
        var components = entry.Files
            .Select(f => new GenerationComponent(GenerationFileRoles.FromCatalogue(f.Role, f.Name, entry.Files.Count), f.Name, f.Size))
            .ToList();
        var compute = g?.ComputeBytes ?? (entry.Memory.ComputeOverheadBytes is > 0 ? entry.Memory.ComputeOverheadBytes : null);
        var defaultPixels = (long)width * height;
        var needs = Estimate(components, family, video, width, height, frames, compute, defaultPixels);
        var minVramBytes = entry.MinVramGb is { } gb && gb > 0 ? (long)(gb * (1L << 30)) : 0;
        var plan = Plan(needs, budget, backend, gpuBuild, defaultPixels, minVramBytes);

        if (plan.Fits)
        {
            var available = plan.GpuBytes > 0 ? budget.VramBudgetBytes + budget.RamBudgetBytes : budget.RamBudgetBytes;
            return new EntryGenerationPlan(needs, plan, "", plan.GpuBytes + plan.CpuBytes, available);
        }

        var d = needs.DiffusionBytes;
        var t = needs.EncoderBytes;
        var v = needs.VaeBytes;
        var c = needs.ComputeBytes;
        var cpuVae = needs.CpuVaeDecodeBytes;
        var wantCpu = string.Equals(backend, "cpu", StringComparison.OrdinalIgnoreCase);
        var cardTooSmall = budget.Gpu is { } card && minVramBytes > 0 && card.EffectiveVramBytes < (long)(minVramBytes * MarketedSizeSlack);
        var canGpu = !wantCpu && gpuBuild && budget.Gpu is not null && budget.VramBudgetBytes > 0 && !cardTooSmall;

        if (budget.Gpu is null && minVramBytes > 0 && !wantCpu)
        {
            return new EntryGenerationPlan(needs, plan, FitReasons.NeedsGpu, needs.WeightsBytes + c, budget.RamBudgetBytes);
        }

        if (cardTooSmall && !wantCpu)
        {
            return new EntryGenerationPlan(needs, plan, FitReasons.VramShort, minVramBytes, budget.Gpu!.EffectiveVramBytes);
        }

        if (canGpu)
        {
            var gpuOptions = new (long Gpu, long Cpu)[]
            {
                (d + t + v + c, ProcessOverheadBytes),
                (d + v + c, t + ProcessOverheadBytes),
                (d + c, t + v + ProcessOverheadBytes + cpuVae),
                ((long)(d * OffloadResidentFraction) + c, d + t + v + ProcessOverheadBytes + cpuVae),
            };
            var fittingVram = gpuOptions.Where(o => o.Gpu <= budget.VramBudgetBytes).ToList();
            if (fittingVram.Count > 0)
            {
                return new EntryGenerationPlan(needs, plan, FitReasons.RamShort, fittingVram.Min(o => o.Cpu), budget.RamBudgetBytes);
            }

            if (video)
            {
                return new EntryGenerationPlan(needs, plan, FitReasons.VramShort, gpuOptions.Min(o => o.Gpu), budget.VramBudgetBytes);
            }

            var cpuNeeded = d + t + v + c + ProcessOverheadBytes + cpuVae;
            return new EntryGenerationPlan(needs, plan, FitReasons.RamShort, cpuNeeded, budget.RamBudgetBytes);
        }

        if (video && !wantCpu)
        {
            return new EntryGenerationPlan(needs, plan, FitReasons.NeedsGpu,
                minVramBytes > 0 ? minVramBytes : d + c, 0);
        }

        return new EntryGenerationPlan(needs, plan, FitReasons.RamShort,
            d + t + v + c + ProcessOverheadBytes + cpuVae, budget.RamBudgetBytes);
    }
}
