using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Planning;

/// <summary>Tunables for the planner and recommender. Defaults follow architecture section 5.</summary>
public sealed record PlannerSettings
{
    /// <summary>The host's models may use at most this share of total RAM (Settings "maximum memory use").</summary>
    public int MaxMemoryPercent { get; init; } = 80;

    /// <summary>
    /// When set, the most memory the models may use in total (Settings "Maximum memory for AI"); replaces the
    /// <see cref="MaxMemoryPercent"/> share.
    /// </summary>
    public long? MemoryLimitBytes { get; init; }

    /// <summary>Memory always left free for other programs; the larger of this and the usual headroom applies.</summary>
    public long KeepFreeBytes { get; init; }

    /// <summary>When set, the most graphics memory the models may use.</summary>
    public long? GpuMemoryLimitBytes { get; init; }

    /// <summary>auto, gpu, vulkan, cuda or cpu.</summary>
    public string Backend { get; init; } = "auto";

    /// <summary>RAM left free after loading: max(min(4 GB, 25 % of RAM), 15 % of RAM).</summary>
    public long MinRamHeadroomBytes { get; init; } = 4L << 30;
    public double RamHeadroomFraction { get; init; } = 0.15;

    /// <summary>Share of VRAM kept free.</summary>
    public double VramReserveFraction { get; init; } = 0.10;

    /// <summary>GPUs with less dedicated memory than this are ignored (integrated graphics).</summary>
    public long MinUsableVramBytes { get; init; } = 2L << 30;

    /// <summary>Share of RAM the GPU may use on unified-memory machines (Apple silicon default working set).</summary>
    public double UnifiedGpuFraction { get; init; } = 0.75;

    /// <summary>Host-side buffers when part of the model runs on the CPU.</summary>
    public long CpuBufferBytes { get; init; } = 512L << 20;

    public const int SafeAutoContextTokens = 32_768;
    public const int MaxAutoContextTokens = 65_536;
    public const int SafeAutoParallelSlots = 1;
    public const int MaxAutoParallelSlots = 2;
    public const double AutoParallelSpareFraction = 0.20;
    public const long DefaultUmaDesktopReserveMinBytes = 10L << 30;
    public const double DefaultUmaDesktopReserveFraction = 0.10;
    public const long DefaultDiscreteDesktopReserveBytes = (long)(1.5 * (1L << 30));

    public int MaxContextTokens { get; init; } = SafeAutoContextTokens;
    public int MaxTotalContextTokens { get; init; } = MaxAutoContextTokens;
    public int MinContextTokens { get; init; } = 2048;

    /// <summary>Above this, the KV cache uses q8_0.</summary>
    public int Q8KvAboveTokens { get; init; } = 32_768;

    public int MaxParallelSlots { get; init; } = MaxAutoParallelSlots;

    /// <summary>Minimum fraction of fit budget that must remain spare for auto mode to raise --parallel from 1 to 2.</summary>
    public double AutoParallelMinSpareFraction { get; init; } = AutoParallelSpareFraction;

    /// <summary>Minimum desktop / display reserve kept free on DEVICE_LOCAL memory for UMA / integrated GPUs.</summary>
    public long UmaDesktopReserveMinBytes { get; init; } = DefaultUmaDesktopReserveMinBytes;

    /// <summary>Share of DEVICE_LOCAL memory reserved for desktop / DWM on UMA / integrated GPUs.</summary>
    public double UmaDesktopReserveFraction { get; init; } = DefaultUmaDesktopReserveFraction;

    /// <summary>Desktop / display reserve kept free on discrete GPUs.</summary>
    public long DiscreteDesktopReserveBytes { get; init; } = DefaultDiscreteDesktopReserveBytes;

    /// <summary>Explicit user opt-in allowing spill into host/shared memory (heap0). Off by default.</summary>
    public bool AllowSharedMemorySpill { get; init; }

    /// <summary>Explicit per-slot context override chosen by the user; null uses safe auto defaults.</summary>
    public int? ExplicitContextTokens { get; init; }

    /// <summary>Explicit parallel slots override chosen by the user; null uses safe auto defaults (1, or 2 at >=20% spare).</summary>
    public int? ExplicitParallelSlots { get; init; }

    /// <summary>Measured UMA shared-memory slowdown factor (heap1 tok/s divided by partial-spill tok/s; measured default 1.89x), or null if explicitly unmeasured.</summary>
    public double? UmaSpillSlowdownFactor { get; init; } = SpillSpeedModel.DefaultMeasuredUmaSlowdownFactor;

    /// <summary>Effective memory bandwidth of system RAM for generation.</summary>
    public double CpuBandwidthBytesPerSecond { get; init; } = 60e9;

    /// <summary>Share of a GPU's nominal bandwidth reached during generation.</summary>
    public double GpuEfficiency { get; init; } = 0.7;

    /// <summary>
    /// Recommendations (what to download) assume at least this share of RAM is taken by Windows and other apps
    /// (minimum 2 GB), so they do not flip with whatever happens to be open. Load-time planning uses live memory.
    /// </summary>
    public double TypicalOtherUseFraction { get; init; } = 0.25;

    /// <summary>Chat models slower than this are not recommended.</summary>
    public double MinTokensPerSecond { get; init; } = 8;
}

public sealed record PlanResult(
    bool Fits,
    Placement? Placement,
    string Reason,
    long GpuBytes,
    long CpuBytes,
    double TokensPerSecond,
    bool UsesSharedMemory = false,
    bool RequiresSharedMemoryOptIn = false,
    long SharedSpillBytes = 0,
    bool DesktopReserveExceeded = false,
    long DesktopReserveBytes = 0)
{
    /// <summary>Context each parallel slot gets (advertised to clients).</summary>
    public int PerSlotContext => Placement is null ? 0 : Placement.ContextTokens / Math.Max(1, Placement.ParallelSlots);
}

/// <summary>Result of validating a resolved placement against the GPU desktop / DWM reserve.</summary>
public sealed record DesktopReserveValidation(
    bool Safe,
    long RemainingGpuBytes,
    long RequiredReserveBytes,
    string? Reason);

/// <summary>
/// Memory already taken by engines the host runs (chat and embedding supervisors). DXGI usage figures only cover
/// the querying process, so the host passes what its engines hold and the planner subtracts it.
/// </summary>
public sealed record CommittedMemory(long RamBytes, IReadOnlyList<long> VramBytesPerGpu)
{
    public static CommittedMemory None { get; } = new(0, []);

    public long VramFor(int gpuIndex) => gpuIndex < VramBytesPerGpu.Count ? VramBytesPerGpu[gpuIndex] : 0;
}

/// <summary>Memory budgets for one machine at one moment.</summary>
public sealed record MemoryBudget(
    long RamBudgetBytes,
    GpuProfile? Gpu,
    long VramBudgetBytes,
    bool Unified,
    double GpuBandwidth,
    long DedicatedVramBudgetBytes = 0,
    long TotalRamBytes = 0,
    long GpuTotalBytes = 0,
    long DesktopReserveBytes = 0,
    long DedicatedLiveBudgetBytes = 0,
    long SharedVramBudgetBytes = 0)
{
    /// <summary>Share of VRAM assumed free when the live figure is unknown (the desktop uses some).</summary>
    public const double UnknownVramFreeFraction = 0.8;

    public static MemoryBudget From(HardwareProfile hw, MemorySnapshot mem, PlannerSettings s, CommittedMemory? committed = null)
    {
        committed ??= CommittedMemory.None;
        var total = hw.RamBytes;
        var headroom = Math.Max(Math.Max(Math.Min(s.MinRamHeadroomBytes, total / 4), (long)(total * s.RamHeadroomFraction)), s.KeepFreeBytes);

        // Unknown free RAM (0) is never read as "all free": use the conservative typical figure instead.
        var typical = total - Math.Max(2L << 30, (long)(total * s.TypicalOtherUseFraction));
        var available = mem.AvailableRamBytes > 0 ? Math.Min(mem.AvailableRamBytes, total) : typical;
        var cap = s.MemoryLimitBytes ?? total * s.MaxMemoryPercent / 100;
        var ram = Math.Max(0, Math.Min(available - headroom, cap - committed.RamBytes));

        if (string.Equals(s.Backend, "cpu", StringComparison.OrdinalIgnoreCase))
        {
            return new MemoryBudget(ram, null, 0, false, 0, TotalRamBytes: total);
        }

        // Prefer a discrete GPU with real dedicated VRAM, unless an integrated/unified-memory GPU has a larger
        // unified pool (>= 32 GB) or no usable discrete GPU is present (e.g. Apple Silicon or large UMA devices).
        var bestDiscrete = -1;
        var bestUnified = -1;
        for (var i = 0; i < hw.Gpus.Count; i++)
        {
            var g = hw.Gpus[i];
            if (g.IsUnifiedMemory)
            {
                if ((g.Vendor.Equals("apple", StringComparison.OrdinalIgnoreCase) || g.EffectiveVramBytes >= s.MinUsableVramBytes)
                    && (bestUnified < 0 || g.EffectiveVramBytes > hw.Gpus[bestUnified].EffectiveVramBytes))
                {
                    bestUnified = i;
                }
            }
            else
            {
                var discreteVram = g.VramBytes > 0 ? g.VramBytes : g.VulkanVramBytes;
                if (discreteVram >= s.MinUsableVramBytes
                    && (bestDiscrete < 0 || discreteVram > (hw.Gpus[bestDiscrete].VramBytes > 0 ? hw.Gpus[bestDiscrete].VramBytes : hw.Gpus[bestDiscrete].VulkanVramBytes)))
                {
                    bestDiscrete = i;
                }
            }
        }

        var useUnified = bestUnified >= 0 && (
            hw.Gpus[bestUnified].Vendor.Equals("apple", StringComparison.OrdinalIgnoreCase)
            || bestDiscrete < 0
            || (hw.Gpus[bestUnified].EffectiveVramBytes >= 32L << 30
                && hw.Gpus[bestUnified].EffectiveVramBytes > (hw.Gpus[bestDiscrete].VramBytes > 0 ? hw.Gpus[bestDiscrete].VramBytes : hw.Gpus[bestDiscrete].VulkanVramBytes)));

        if (useUnified)
        {
            var unifiedGpu = hw.Gpus[bestUnified];
            var isApple = unifiedGpu.Vendor.Equals("apple", StringComparison.OrdinalIgnoreCase);
            long unifiedVram;
            long dedicatedBudget;
            long desktopReserve = 0;
            long dedicatedLiveAfterCommit = 0;
            long sharedBudgetCap = 0;
            if (isApple)
            {
                var gpuShare = (long)(total * s.UnifiedGpuFraction) - (total - available) - committed.VramFor(bestUnified);
                unifiedVram = Math.Max(0, Math.Min(ram, gpuShare));
                dedicatedBudget = unifiedVram;
                dedicatedLiveAfterCommit = unifiedVram;
            }
            else
            {
                // Windows integrated/unified-memory GPU:
                // heap1 (DEVICE_LOCAL / DedicatedVideoMemory) is separate from Windows TotalPhys (hw.RamBytes),
                // and heap0 (host/shared non-DEVICE_LOCAL / SharedSystemMemory) is the shared pool.
                // Fit budget = heap1 budget - desktop reserve (max(10 GiB, 10%)) - 10% headroom.
                // Never auto-spill into heap0: shared memory is only included when AllowSharedMemorySpill is explicitly enabled.
                var dedicatedPhysical = unifiedGpu.DedicatedVramBytes;
                var liveFree = bestUnified < mem.FreeVramBytesPerGpu.Length && mem.FreeVramBytesPerGpu[bestUnified] > 0
                    ? mem.FreeVramBytesPerGpu[bestUnified]
                    : (unifiedGpu.VramBudgetBytes > 0 ? unifiedGpu.VramBudgetBytes
                        : unifiedGpu.VulkanFreeBytes > 0 ? unifiedGpu.VulkanFreeBytes
                        : dedicatedPhysical);
                var dedicatedLiveBudget = dedicatedPhysical > 0 ? Math.Min(liveFree, dedicatedPhysical) : liveFree;
                var deviceLocalBase = dedicatedPhysical > 0 ? dedicatedPhysical : dedicatedLiveBudget;
                desktopReserve = Math.Max(s.UmaDesktopReserveMinBytes, (long)(deviceLocalBase * s.UmaDesktopReserveFraction));
                var reserveHeadroom = (long)(dedicatedLiveBudget * s.VramReserveFraction);
                var committedVram = committed.VramFor(bestUnified);
                dedicatedLiveAfterCommit = Math.Max(0, dedicatedLiveBudget - committedVram);
                dedicatedBudget = Math.Max(0, dedicatedLiveBudget - desktopReserve - reserveHeadroom - committedVram);

                var sharedLiveBudget = unifiedGpu.EffectiveSharedBudgetBytes;
                var sharedUsable = Math.Min(sharedLiveBudget, ram);
                var sharedReserve = (long)(sharedLiveBudget * s.VramReserveFraction);
                var sharedBudget = Math.Max(0, Math.Min(sharedUsable, sharedLiveBudget - sharedReserve));
                var totalPoolCap = Math.Max(0, (long)((dedicatedLiveBudget + sharedLiveBudget) * (1.0 - s.VramReserveFraction)) - desktopReserve - committedVram);
                var spillCommitted = Math.Max(0, committedVram - Math.Max(0, dedicatedLiveBudget - desktopReserve - reserveHeadroom));
                sharedBudgetCap = Math.Max(0, Math.Min(totalPoolCap - dedicatedBudget, Math.Max(0, sharedBudget - spillCommitted)));
                unifiedVram = s.AllowSharedMemorySpill
                    ? Math.Min(totalPoolCap, Math.Max(0, dedicatedBudget + sharedBudgetCap))
                    : dedicatedBudget;
            }

            var bw = isApple
                ? (total >= 64L << 30 ? 400e9 : 250e9)
                : (unifiedGpu.EffectiveVramBytes >= 64L << 30 ? 256e9 : 128e9);
            if (s.GpuMemoryLimitBytes is { } unifiedCap)
            {
                var capAfterCommit = Math.Max(0, unifiedCap - committed.VramFor(bestUnified));
                unifiedVram = Math.Min(unifiedVram, capAfterCommit);
                dedicatedBudget = Math.Min(dedicatedBudget, unifiedVram);
            }

            return new MemoryBudget(ram, unifiedGpu, unifiedVram, true, bw, dedicatedBudget, total,
                isApple ? total : unifiedGpu.EffectiveVramBytes,
                DesktopReserveBytes: desktopReserve,
                DedicatedLiveBudgetBytes: dedicatedLiveAfterCommit,
                SharedVramBudgetBytes: sharedBudgetCap);
        }

        var best = bestDiscrete;
        if (best < 0)
        {
            return new MemoryBudget(ram, null, 0, false, 0, TotalRamBytes: total);
        }

        var gpu = hw.Gpus[best];
        var physicalVram = gpu.VramBytes > 0 ? gpu.VramBytes : gpu.VulkanVramBytes;
        var unknownFree = (long)(physicalVram * UnknownVramFreeFraction);
        var free = best < mem.FreeVramBytesPerGpu.Length && mem.FreeVramBytesPerGpu[best] > 0
            ? mem.FreeVramBytesPerGpu[best]
            : gpu.VramBudgetBytes > 0 ? gpu.VramBudgetBytes
            : gpu.VulkanFreeBytes > 0 ? gpu.VulkanFreeBytes
            : unknownFree;
        var liveBudget = Math.Min(free, physicalVram);
        var discreteDesktopReserve = s.DiscreteDesktopReserveBytes;
        var discreteHeadroom = (long)(liveBudget * s.VramReserveFraction);
        var discreteCommitted = committed.VramFor(best);
        var discreteLiveAfterCommit = Math.Max(0, liveBudget - discreteCommitted);
        var vram = Math.Max(0, liveBudget - discreteDesktopReserve - discreteHeadroom - discreteCommitted);
        if (s.GpuMemoryLimitBytes is { } gpuCap)
        {
            vram = Math.Min(vram, Math.Max(0, gpuCap - discreteCommitted));
        }
        return new MemoryBudget(ram, gpu, vram, false, GuessGpuBandwidth(physicalVram), vram, total, physicalVram,
            DesktopReserveBytes: discreteDesktopReserve,
            DedicatedLiveBudgetBytes: discreteLiveAfterCommit);
    }

    /// <summary>Rough nominal bandwidth by VRAM class (DXGI does not report bandwidth).</summary>
    private static double GuessGpuBandwidth(long vram) => (vram >> 30) switch
    {
        < 6 => 150e9,
        < 12 => 250e9,
        < 20 => 450e9,
        < 28 => 900e9,
        _ => 1500e9,
    };
}

/// <summary>
/// Pure placement planner: where a model's layers, experts and KV cache go, and how much context fits.
/// Dense: as many layers on the GPU as fit. MoE: non-expert tensors and KV on the GPU, experts of the first K
/// layers on the CPU (--n-cpu-moe K), smallest K that fits. Context then doubles up to context_max while the
/// GPU share does not shrink; parallel slots grow last.
/// </summary>
public static class PlacementPlanner
{
    public static PlanResult Plan(
        CatalogueEntry model, HardwareProfile hw, MemorySnapshot mem, PlannerSettings? settings = null, CommittedMemory? committed = null)
    {
        settings ??= new PlannerSettings();
        return Plan(model, MemoryBudget.From(hw, mem, settings, committed), settings);
    }

    public static PlanResult Plan(CatalogueEntry model, MemoryBudget budget, PlannerSettings settings)
    {
        var effectiveMax = model.ContextMax > 0 ? model.ContextMax : 4096;
        var effectiveDefault = model.ContextDefault > 0 ? model.ContextDefault : effectiveMax;
        var maxTotalCtx = settings.MaxTotalContextTokens > 0 ? settings.MaxTotalContextTokens : int.MaxValue;

        if (settings.ExplicitContextTokens is not null || settings.ExplicitParallelSlots is not null)
        {
            return PlanExplicit(model, budget, settings, effectiveMax, effectiveDefault, maxTotalCtx);
        }

        var ctxMax = Math.Min(Math.Min(effectiveMax, settings.MaxContextTokens), maxTotalCtx);
        var ctx = Math.Min(effectiveDefault, ctxMax);
        var first = Place(model, budget, settings, ctx, 1);
        while (first is null && ctx / 2 >= Math.Min(settings.MinContextTokens, effectiveDefault) && ctx / 2 > 0)
        {
            ctx /= 2;
            first = Place(model, budget, settings, ctx, 1);
        }

        if (first is null)
        {
            return BuildRefusalResult(model, budget, settings, ctx, 1);
        }

        var best = first;
        while (ctx > 0 && ctx * 2 <= ctxMax)
        {
            var next = Place(model, budget, settings, ctx * 2, 1);
            if (next is null || !KeepsGpuShare(next, first))
            {
                break;
            }

            ctx *= 2;
            best = next;
        }

        for (var slots = 2; slots <= settings.MaxParallelSlots; slots *= 2)
        {
            var totalCtx = (long)ctx * slots;
            if (totalCtx > maxTotalCtx)
            {
                break;
            }

            var next = Place(model, budget, settings, (int)totalCtx, slots);
            if (next is null || next.UsesSharedMemory || !KeepsGpuShare(next, first) || !HasAutoParallelSpare(next, budget, settings))
            {
                break;
            }

            best = next;
        }

        return best;
    }

    private static PlanResult PlanExplicit(
        CatalogueEntry model, MemoryBudget budget, PlannerSettings settings,
        int effectiveMax, int effectiveDefault, int maxTotalCtx)
    {
        var slots = settings.ExplicitParallelSlots is { } ep ? Math.Clamp(ep, 1, 8) : 1;
        int perSlotCtx;
        if (settings.ExplicitContextTokens is { } ec)
        {
            var minCtx = Math.Min(settings.MinContextTokens, effectiveMax);
            perSlotCtx = Math.Clamp(ec, minCtx, effectiveMax);
        }
        else
        {
            var ctxMax = Math.Min(Math.Min(effectiveMax, settings.MaxContextTokens), maxTotalCtx / Math.Max(1, slots));
            perSlotCtx = Math.Min(effectiveDefault, Math.Max(settings.MinContextTokens, ctxMax));
            while (perSlotCtx * 2 <= ctxMax)
            {
                var probeTotal = (long)perSlotCtx * 2 * slots;
                if (probeTotal > maxTotalCtx)
                {
                    break;
                }

                var probe = Place(model, budget, settings, (int)probeTotal, slots);
                if (probe is null)
                {
                    break;
                }

                perSlotCtx *= 2;
            }
        }

        var totalCtxLong = (long)perSlotCtx * slots;
        var totalCtx = (int)Math.Min(totalCtxLong, int.MaxValue);
        var plan = Place(model, budget, settings, totalCtx, slots);
        if (plan is not null && plan.Placement is not null)
        {
            var reserveCheck = ValidateDesktopReserve(model, plan.Placement, budget, settings);
            if (reserveCheck.Safe)
            {
                return plan;
            }

            return new PlanResult(false, null, reserveCheck.Reason!, 0, 0, 0,
                DesktopReserveExceeded: true, DesktopReserveBytes: budget.DesktopReserveBytes);
        }

        // Check whether the requested explicit settings would violate the desktop reserve on DEVICE_LOCAL.
        if (budget.Gpu is not null && budget.DesktopReserveBytes > 0)
        {
            var needBytes = EstimateFullGpuNeedBytes(model, totalCtx, slots, settings);
            var safeLimit = Math.Max(0, budget.DedicatedLiveBudgetBytes - budget.DesktopReserveBytes);
            if (needBytes > safeLimit)
            {
                var reserveCheck = ValidateExplicitNeedAgainstDesktopReserve(model, needBytes, budget);
                if (!reserveCheck.Safe)
                {
                    return new PlanResult(false, null, reserveCheck.Reason!, 0, 0, 0,
                        DesktopReserveExceeded: true, DesktopReserveBytes: budget.DesktopReserveBytes);
                }
            }
        }

        return BuildRefusalResult(model, budget, settings, totalCtx, slots);
    }

    private static PlanResult BuildRefusalResult(CatalogueEntry model, MemoryBudget budget, PlannerSettings settings, int ctx, int slots)
    {
        if (!settings.AllowSharedMemorySpill && budget.Unified && budget.SharedVramBudgetBytes > 0 && budget.Gpu is not null)
        {
            var spillSettings = settings with { AllowSharedMemorySpill = true };
            var spillBudget = budget with { VramBudgetBytes = Math.Max(budget.VramBudgetBytes, budget.DedicatedVramBudgetBytes + budget.SharedVramBudgetBytes) };
            var tryCtx = Math.Min(ctx, Math.Min(model.ContextMax > 0 ? model.ContextMax : 4096, spillSettings.MaxContextTokens));
            var spillPlan = Place(model, spillBudget, spillSettings, tryCtx, slots);
            while (spillPlan is null && tryCtx / 2 >= Math.Min(spillSettings.MinContextTokens, model.ContextDefault) && tryCtx / 2 > 0)
            {
                tryCtx /= 2;
                spillPlan = Place(model, spillBudget, spillSettings, tryCtx, slots);
            }

            if (spillPlan is { Fits: true, UsesSharedMemory: true, SharedSpillBytes: > 0 })
            {
                var guidance = SpillSpeedModel.Evaluate(isUnifiedMemory: true, settings.UmaSpillSlowdownFactor, spillPlan.SharedSpillBytes);
                return new PlanResult(false, null, guidance.Body, 0, 0, 0,
                    UsesSharedMemory: true, RequiresSharedMemoryOptIn: true, SharedSpillBytes: spillPlan.SharedSpillBytes);
            }
        }

        return new PlanResult(false, null, NoFitReason(model, budget, settings), 0, 0, 0);
    }

    private static bool HasAutoParallelSpare(PlanResult next, MemoryBudget budget, PlannerSettings settings)
    {
        if (next.Placement is null)
        {
            return false;
        }

        if (next.Placement.Backend == "cpu")
        {
            return budget.RamBudgetBytes > 0
                && (budget.RamBudgetBytes - next.CpuBytes) >= (long)(budget.RamBudgetBytes * settings.AutoParallelMinSpareFraction);
        }

        var fitBudget = budget.DedicatedVramBudgetBytes > 0 ? budget.DedicatedVramBudgetBytes : budget.VramBudgetBytes;
        return fitBudget > 0 && (fitBudget - next.GpuBytes) >= (long)(fitBudget * settings.AutoParallelMinSpareFraction);
    }

    /// <summary>Estimates total GPU bytes needed if all layers of <paramref name="model"/> run on GPU for the given context and slots.</summary>
    public static long EstimateFullGpuNeedBytes(CatalogueEntry model, int ctxTotal, int slots, PlannerSettings? settings = null)
    {
        settings ??= new PlannerSettings();
        var m = model.Memory;
        var q8 = ctxTotal / Math.Max(1, slots) > settings.Q8KvAboveTokens;
        var kv = (long)(m.KvBytesPer1kCtx * (ctxTotal / 1024.0) * (q8 ? 8.5 / 16 : 1));
        return m.WeightsBytes + kv + m.ComputeOverheadBytes;
    }

    /// <summary>
    /// Pre-load guard: validates a resolved placement against the GPU desktop / DWM reserve.
    /// Refuses ANY plan that would leave less than <see cref="MemoryBudget.DesktopReserveBytes"/> free on DEVICE_LOCAL.
    /// </summary>
    public static DesktopReserveValidation ValidateDesktopReserve(
        CatalogueEntry model,
        Placement placement,
        HardwareProfile hw,
        MemorySnapshot mem,
        PlannerSettings? settings = null,
        CommittedMemory? committed = null)
    {
        settings ??= new PlannerSettings();
        var budget = MemoryBudget.From(hw, mem, settings, committed);
        return ValidateDesktopReserve(model, placement, budget, settings);
    }

    /// <summary>Validates a resolved placement against an already-computed <see cref="MemoryBudget"/>.</summary>
    public static DesktopReserveValidation ValidateDesktopReserve(
        CatalogueEntry model,
        Placement placement,
        MemoryBudget budget,
        PlannerSettings? settings = null)
    {
        settings ??= new PlannerSettings();
        if (budget.Gpu is null || budget.DesktopReserveBytes <= 0 || string.Equals(placement.Backend, "cpu", StringComparison.OrdinalIgnoreCase))
        {
            return new DesktopReserveValidation(true, budget.DedicatedLiveBudgetBytes, budget.DesktopReserveBytes, null);
        }

        var m = model.Memory;
        var n = Math.Max(1, m.NLayers);
        var slots = Math.Max(1, placement.ParallelSlots);
        var ctxTotal = placement.ContextIsTotal ? placement.ContextTokens : placement.ContextTokens * slots;
        var q8 = ctxTotal / slots > settings.Q8KvAboveTokens || string.Equals(placement.KvType, "q8_0", StringComparison.OrdinalIgnoreCase);
        var kv = (long)(m.KvBytesPer1kCtx * (ctxTotal / 1024.0) * (q8 ? 8.5 / 16 : 1));

        long gpuNeed;
        if (placement.GpuLayers >= n && (placement.CpuMoeLayers ?? 0) == 0)
        {
            gpuNeed = m.WeightsBytes + kv + m.ComputeOverheadBytes;
        }
        else if (model.IsMoe && placement.CpuMoeLayers is { } cpuMoe)
        {
            var onGpu = Math.Max(0, n - cpuMoe);
            gpuNeed = m.NonExpertBytes + kv + m.ComputeOverheadBytes + (long)((double)m.ExpertBytes * onGpu / n);
        }
        else
        {
            var embedOut = m.EmbedOutputBytes ?? m.WeightsBytes / 20;
            var layerBytes = (double)(m.WeightsBytes - embedOut) / n;
            var kvPerLayer = (double)kv / n;
            var g = Math.Clamp(placement.GpuLayers, 0, n);
            gpuNeed = g == 0 ? 0 : embedOut + m.ComputeOverheadBytes + (long)(g * (layerBytes + kvPerLayer));
        }

        var deviceLocalUsed = !placement.NoMmap && budget.Unified && settings.AllowSharedMemorySpill && budget.DedicatedVramBudgetBytes > 0
            ? Math.Min(gpuNeed, budget.DedicatedVramBudgetBytes)
            : gpuNeed;

        return ValidateExplicitNeedAgainstDesktopReserve(model, deviceLocalUsed, budget);
    }

    private static DesktopReserveValidation ValidateExplicitNeedAgainstDesktopReserve(
        CatalogueEntry model, long deviceLocalNeedBytes, MemoryBudget budget)
    {
        var remaining = budget.DedicatedLiveBudgetBytes - deviceLocalNeedBytes;
        if (remaining >= budget.DesktopReserveBytes)
        {
            return new DesktopReserveValidation(true, remaining, budget.DesktopReserveBytes, null);
        }

        var reserveGb = (budget.DesktopReserveBytes / (double)(1L << 30)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        var needGb = (deviceLocalNeedBytes / (double)(1L << 30)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        var reason = $"{model.DisplayName} would need about {needGb} GB of GPU memory and leave less than the {reserveGb} GB Windows display/DWM reserve free, which can freeze the desktop. Use safe settings or pick a smaller model or shorter context.";
        return new DesktopReserveValidation(false, Math.Max(0, remaining), budget.DesktopReserveBytes, reason);
    }

    private static bool KeepsGpuShare(PlanResult next, PlanResult first) =>
        next.Placement!.GpuLayers >= first.Placement!.GpuLayers
        && (next.Placement.CpuMoeLayers ?? 0) <= (first.Placement.CpuMoeLayers ?? 0)
        && next.Placement.Backend == first.Placement.Backend
        && (!first.Placement.NoMmap || next.Placement.NoMmap);

    private static bool AllowsCpuFallback(PlannerSettings s) =>
        !string.Equals(s.Backend, "gpu", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(s.Backend, "vulkan", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(s.Backend, "cuda", StringComparison.OrdinalIgnoreCase);

    private static PlanResult? Place(CatalogueEntry model, MemoryBudget b, PlannerSettings s, int ctxTotal, int slots)
    {
        var m = model.Memory;
        var n = m.NLayers;
        var q8 = ctxTotal / slots > s.Q8KvAboveTokens;
        var kv = (long)(m.KvBytesPer1kCtx * (ctxTotal / 1024.0) * (q8 ? 8.5 / 16 : 1));
        var kvType = q8 ? "q8_0" : "f16";
        var perToken = ActiveBytesPerToken(model);

        if (b.Gpu is not null && b.Unified)
        {
            var need = m.WeightsBytes + kv + m.ComputeOverheadBytes;
            var isApple = b.Gpu.Vendor.Equals("apple", StringComparison.OrdinalIgnoreCase);
            if (isApple)
            {
                if (need <= b.VramBudgetBytes && need <= b.RamBudgetBytes)
                {
                    return Result(model, "metal", b.Gpu, n, n, null, ctxTotal, slots, kvType, need, 0,
                        perToken.Total / (b.GpuBandwidth * s.GpuEfficiency));
                }

                return AllowsCpuFallback(s) ? CpuOnly(model, b, s, ctxTotal, slots, kv, kvType, perToken) : null;
            }

            var dedicatedCap = b.DedicatedVramBudgetBytes > 0
                ? b.DedicatedVramBudgetBytes
                : Math.Min(b.VramBudgetBytes, b.Gpu.DedicatedVramBytes);
            var spill = Math.Max(0, need - dedicatedCap);
            var hostBuffer = spill > 0 ? s.CpuBufferBytes : Math.Min(s.CpuBufferBytes, b.RamBudgetBytes);
            var cpuNeeded = spill + hostBuffer;
            if ((spill == 0 || s.AllowSharedMemorySpill) && need <= b.VramBudgetBytes && cpuNeeded <= b.RamBudgetBytes)
            {
                // Prefer --load-mode dio (falling back to none -> mmap -> auto in LlamaServerArgs) on b12600+ UMA/discrete builds:
                // measured b12600 UMA loads took 28.3s (dio, 1.15 GB WS) and 34.3s (none, 0.96 GB WS) vs 116.9-127.7s (mmap, 21.9 GB WS).
                return Result(model, "vulkan", b.Gpu, n, n, null, ctxTotal, slots, kvType, need, cpuNeeded,
                    perToken.Total / (b.GpuBandwidth * s.GpuEfficiency), noMmap: false, loadMode: "dio",
                    usesSharedMemory: spill > 0, sharedSpillBytes: spill, umaMeasuredFactor: s.UmaSpillSlowdownFactor);
            }

            if (model.IsMoe && b.VramBudgetBytes > 0)
            {
                var gpuBase = m.NonExpertBytes + kv + m.ComputeOverheadBytes;
                if (gpuBase <= b.VramBudgetBytes)
                {
                    var perLayer = (double)m.ExpertBytes / n;
                    var onGpu = (int)Math.Clamp(Math.Floor((b.VramBudgetBytes - gpuBase) / perLayer), 0, n);
                    var k = n - onGpu;
                    var cpu = (long)(k * perLayer) + (k > 0 ? s.CpuBufferBytes : 0);
                    if (onGpu > 0 && cpu <= b.RamBudgetBytes)
                    {
                        var gpuBytes = gpuBase + (long)(onGpu * perLayer);
                        var moeSpill = Math.Max(0, gpuBytes - dedicatedCap);
                        if (moeSpill == 0 || s.AllowSharedMemorySpill)
                        {
                            var seconds = (perToken.NonExpert + perToken.Expert * onGpu / n) / (b.GpuBandwidth * s.GpuEfficiency)
                                + perToken.Expert * k / n / s.CpuBandwidthBytesPerSecond;
                            return Result(model, "vulkan", b.Gpu, n, n, k, ctxTotal, slots, kvType, gpuBytes, cpu, seconds,
                                loadMode: "dio", usesSharedMemory: moeSpill > 0, sharedSpillBytes: moeSpill, umaMeasuredFactor: s.UmaSpillSlowdownFactor);
                        }
                    }
                }
            }

            return AllowsCpuFallback(s) ? CpuOnly(model, b, s, ctxTotal, slots, kv, kvType, perToken) : null;
        }

        if (b.Gpu is not null && b.VramBudgetBytes > 0)
        {
            if (model.IsMoe)
            {
                var gpuBase = m.NonExpertBytes + kv + m.ComputeOverheadBytes;
                if (gpuBase <= b.VramBudgetBytes)
                {
                    var perLayer = (double)m.ExpertBytes / n;
                    var onGpu = (int)Math.Clamp(Math.Floor((b.VramBudgetBytes - gpuBase) / perLayer), 0, n);
                    var k = n - onGpu;
                    var cpu = (long)(k * perLayer) + (k > 0 ? s.CpuBufferBytes : 0);
                    if (cpu > b.RamBudgetBytes)
                    {
                        return null;
                    }

                    var gpuBytes = gpuBase + (long)(onGpu * perLayer);
                    var seconds = (perToken.NonExpert + perToken.Expert * onGpu / n) / (b.GpuBandwidth * s.GpuEfficiency)
                        + perToken.Expert * k / n / s.CpuBandwidthBytesPerSecond;
                    return Result(model, "vulkan", b.Gpu, n, n, k, ctxTotal, slots, kvType, gpuBytes, cpu, seconds, loadMode: "dio");
                }
            }

            var embedOut = m.EmbedOutputBytes ?? m.WeightsBytes / 20;
            var layerBytes = (double)(m.WeightsBytes - embedOut) / n;
            var kvPerLayer = (double)kv / n;
            var room = b.VramBudgetBytes - embedOut - m.ComputeOverheadBytes;
            var g = room <= 0 ? 0 : (int)Math.Clamp(Math.Floor(room / (layerBytes + kvPerLayer)), 0, n);
            if (g > 0)
            {
                var cpu = g == n ? 0 : (long)((n - g) * (layerBytes + kvPerLayer)) + s.CpuBufferBytes;
                if (cpu > b.RamBudgetBytes)
                {
                    return null;
                }

                var gpuBytes = embedOut + m.ComputeOverheadBytes + (long)(g * (layerBytes + kvPerLayer));
                var seconds = perToken.Total * ((double)g / n) / (b.GpuBandwidth * s.GpuEfficiency)
                    + perToken.Total * ((double)(n - g) / n) / s.CpuBandwidthBytesPerSecond;
                return Result(model, "vulkan", b.Gpu, g, n, null, ctxTotal, slots, kvType, gpuBytes, cpu, seconds, loadMode: "dio");
            }
        }

        return AllowsCpuFallback(s) ? CpuOnly(model, b, s, ctxTotal, slots, kv, kvType, perToken) : null;
    }

    private static PlanResult? CpuOnly(
        CatalogueEntry model, MemoryBudget b, PlannerSettings s, int ctxTotal, int slots, long kv, string kvType, PerToken perToken)
    {
        var m = model.Memory;
        var need = m.WeightsBytes + kv + m.ComputeOverheadBytes + s.CpuBufferBytes;
        if (need > b.RamBudgetBytes)
        {
            return null;
        }

        return Result(model, "cpu", null, 0, m.NLayers, null, ctxTotal, slots, kvType, 0, need,
            perToken.Total / s.CpuBandwidthBytesPerSecond);
    }

    private static PlanResult Result(
        CatalogueEntry model, string backend, GpuProfile? gpu, int gpuLayers, int n, int? cpuMoe, int ctx, int slots,
        string kvType, long gpuBytes, long cpuBytes, double secondsPerToken, bool noMmap = false,
        string? loadMode = null, bool usesSharedMemory = false, long sharedSpillBytes = 0, double? umaMeasuredFactor = null)
    {
        var placement = new Placement
        {
            Backend = backend,
            Devices = gpu is null ? [] : [new PlacementDevice(gpu.Name, gpu.Vendor, gpuLayers)],
            GpuLayers = gpuLayers,
            TotalLayers = n,
            CpuMoeLayers = cpuMoe,
            ContextTokens = ctx,
            ParallelSlots = slots,
            ContextIsTotal = true,
            KvType = kvType,
            NoMmap = noMmap,
            LoadMode = loadMode,
        };
        var tps = secondsPerToken > 0 ? 1 / secondsPerToken : 0;
        // Plain words for people, no layer or expert talk: where it runs and roughly how fast.
        var where = backend switch
        {
            "cpu" => "Runs on your processor",
            "metal" => "Runs well on your graphics chip",
            _ when cpuMoe is > 0 || gpuLayers < n => "Runs well on your graphics card and memory",
            _ => "Runs well on your graphics card",
        };
        string reason;
        if (usesSharedMemory)
        {
            var isUnified = gpu?.IsUnifiedMemory == true;
            var guidance = SpillSpeedModel.Evaluate(isUnified, umaMeasuredFactor, sharedSpillBytes);
            reason = $"{where}, about {tps:0} words a second — uses shared memory ({guidance.SlownessPhrase}); leaves less RAM for Windows/apps";
        }
        else
        {
            reason = $"{where}, about {tps:0} words a second";
        }

        return new PlanResult(true, placement, reason, gpuBytes, cpuBytes, tps, usesSharedMemory,
            RequiresSharedMemoryOptIn: false, SharedSpillBytes: sharedSpillBytes);
    }

    /// <summary>
    /// Compares like with like: the memory the smallest working setup needs (weights, the shortest context,
    /// engine buffers) against the same budget the planner used, so the verdict and the text never disagree.
    /// </summary>
    internal static (long Need, long Give) MinimumMemory(CatalogueEntry model, MemoryBudget b, PlannerSettings s)
    {
        var m = model.Memory;
        var minCtx = Math.Min(s.MinContextTokens, model.ContextDefault);
        var need = m.WeightsBytes + (long)(m.KvBytesPer1kCtx * (minCtx / 1024.0)) + m.ComputeOverheadBytes + s.CpuBufferBytes;
        long give;
        if (!AllowsCpuFallback(s))
        {
            give = b.VramBudgetBytes;
        }
        else if (b.Unified)
        {
            var isApple = b.Gpu?.Vendor.Equals("apple", StringComparison.OrdinalIgnoreCase) == true;
            give = isApple ? b.RamBudgetBytes
                : s.AllowSharedMemorySpill ? Math.Max(b.VramBudgetBytes, b.DedicatedVramBudgetBytes + b.RamBudgetBytes)
                : Math.Max(b.DedicatedVramBudgetBytes, b.RamBudgetBytes);
        }
        else
        {
            give = b.RamBudgetBytes + b.VramBudgetBytes;
        }

        return (need, give);
    }

    private static string NoFitReason(CatalogueEntry model, MemoryBudget b, PlannerSettings s)
    {
        var (need, give) = MinimumMemory(model, b, s);
        var gpuAvail = b.Gpu is null ? 0 : (b.GpuTotalBytes > 0 ? b.GpuTotalBytes : b.VramBudgetBytes);
        var ramAvail = b.TotalRamBytes > 0 ? b.TotalRamBytes : b.RamBudgetBytes;
        return need > give
            ? $"{model.DisplayName} needs about {need / 1e9:0.#} GB; this PC can give it about {give / 1e9:0.#} GB (GPU {gpuAvail / 1e9:0.#} GB, RAM {ramAvail / 1e9:0.#} GB)"
            : $"{model.DisplayName} is too big to split well between the graphics card and memory on this PC (GPU {gpuAvail / 1e9:0.#} GB, RAM {ramAvail / 1e9:0.#} GB, about {give / 1e9:0.#} GB available)";
    }

    private readonly record struct PerToken(double NonExpert, double Expert)
    {
        public double Total => NonExpert + Expert;
    }

    /// <summary>Bytes read per generated token: all non-expert weights plus the active share of the experts.</summary>
    private static PerToken ActiveBytesPerToken(CatalogueEntry model)
    {
        var m = model.Memory;
        if (!model.IsMoe)
        {
            return new PerToken(m.WeightsBytes, 0);
        }

        var nonExpertParams = model.ParamsTotalB * m.NonExpertBytes / m.WeightsBytes;
        var expertShare = Math.Clamp((model.ParamsActiveB - nonExpertParams) / (model.ParamsTotalB - nonExpertParams), 0.01, 1);
        return new PerToken(m.NonExpertBytes, m.ExpertBytes * expertShare);
    }
}
