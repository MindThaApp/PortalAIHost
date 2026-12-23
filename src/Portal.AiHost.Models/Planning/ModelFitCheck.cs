using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Planning;

/// <summary>What the fit check needs to know about one model.</summary>
/// <param name="Kind">Model kind (chat, embedding, image, video, voice...).</param>
/// <param name="SizeBytes">Total size of the model's files; 0 or less means not known.</param>
/// <param name="Entry">Catalogue entry with memory figures, when there is one. Chat and embedding models plan through it.</param>
/// <param name="MinVramGb">Graphics memory the model needs at least (with offload), or null.</param>
public sealed record FitModel(string Kind, long SizeBytes, CatalogueEntry? Entry = null, double? MinVramGb = null);

/// <summary>Answer of <see cref="ModelFitCheck"/>: a <see cref="FitLevels"/> value and a <see cref="FitReasons"/> code (null for yes).</summary>
public sealed record FitResult(
    string Level,
    string? Reason,
    bool UsesSharedMemory = false,
    bool RequiresSharedMemoryOptIn = false,
    long SharedSpillBytes = 0)
{
    public static FitResult Yes { get; } = new(FitLevels.Yes, null);

    public static FitResult Unknown(string reason) => new(FitLevels.Unknown, reason);
}

/// <summary>
/// The one place that says whether a model fits this PC (<c>fits_this_pc</c>). Pure: hardware and memory figures in, a
/// level and a fixed reason code out. For models with memory figures it uses the same placement planner that decides
/// whether a load is refused, so <c>no</c> here means the load would be refused under typical free memory.
/// Like recommendations, it assumes typical free memory (not what happens to be open right now), so the answer does
/// not flip while the user works.
/// </summary>
public static class ModelFitCheck
{
    /// <summary>Share of a budget a model may use and still count as comfortable.</summary>
    public const double ComfortableShare = 0.85;

    public static FitResult Evaluate(FitModel model, HardwareProfile? hw, MemorySnapshot? mem, PlannerSettings? settings = null)
    {
        if (hw is null || hw.RamBytes <= 0)
        {
            return FitResult.Unknown(FitReasons.NoHardwareInfo);
        }

        settings ??= new PlannerSettings();
        var typical = Recommender.Typical(hw, mem ?? new MemorySnapshot(hw.RamBytes, 0, []), settings);
        var budget = MemoryBudget.From(hw, typical, settings);

        if (model.Entry is { } entry)
        {
            if (entry.Kind is ModelKinds.Image or ModelKinds.Video || entry.Engine == EngineKinds.StableDiffusionCpp)
            {
                var gen = GenerationPlanner.PlanForEntry(entry, budget, settings.Backend, gpuBuild: true);
                return FromGenerationPlan(entry, gen, budget, settings);
            }

            if (entry.Memory.WeightsBytes > 0 && entry.Memory.NLayers > 0)
            {
                return FromPlan(entry, PlacementPlanner.Plan(entry, budget, settings), budget, settings, model.MinVramGb ?? entry.MinVramGb);
            }
        }

        return BySize(model, budget, settings);
    }

    /// <summary>The generation planner's own verdict mapped to a level.</summary>
    private static FitResult FromGenerationPlan(CatalogueEntry entry, GenerationPlanner.EntryGenerationPlan gen, MemoryBudget budget, PlannerSettings settings)
    {
        var plan = gen.Plan;
        if (!plan.Fits || plan.Placement is null)
        {
            var spillAvailable = budget.Unified && !settings.AllowSharedMemorySpill && budget.SharedVramBudgetBytes > 0;
            if (spillAvailable)
            {
                var spillBudget = budget with { VramBudgetBytes = budget.DedicatedVramBudgetBytes + budget.SharedVramBudgetBytes };
                var spillPlan = GenerationPlanner.PlanForEntry(entry, spillBudget, settings.Backend, gpuBuild: true);
                if (spillPlan.Plan.Fits)
                {
                    var spill = Math.Max(0, spillPlan.Plan.GpuBytes - budget.DedicatedVramBudgetBytes);
                    return new FitResult(FitLevels.No, FitReasons.VramShort,
                        UsesSharedMemory: true, RequiresSharedMemoryOptIn: true, SharedSpillBytes: spill);
                }
            }

            return new FitResult(FitLevels.No, gen.FitReasonCode);
        }

        var p = plan.Placement;
        var usesShared = budget.Unified && budget.DedicatedVramBudgetBytes > 0 && plan.GpuBytes > budget.DedicatedVramBudgetBytes;
        var spillBytes = usesShared ? Math.Max(0, plan.GpuBytes - budget.DedicatedVramBudgetBytes) : 0;

        if (p.Backend == "cpu" && budget.Gpu is not null)
        {
            return new FitResult(FitLevels.Tight, FitReasons.VramShort, UsesSharedMemory: usesShared, SharedSpillBytes: spillBytes);
        }

        if (p.OffloadToCpu || p.ClipOnCpu || p.VaeOnCpu)
        {
            var reason = budget.RamBudgetBytes > 0 && plan.CpuBytes > budget.RamBudgetBytes * ComfortableShare
                ? FitReasons.RamShort
                : FitReasons.VramShort;
            return new FitResult(FitLevels.Tight, reason, UsesSharedMemory: usesShared, SharedSpillBytes: spillBytes);
        }

        if (usesShared)
        {
            return new FitResult(FitLevels.Tight, FitReasons.RamShort, UsesSharedMemory: true, SharedSpillBytes: spillBytes);
        }

        if (p.Backend != "cpu" && budget.VramBudgetBytes > 0 && plan.GpuBytes > budget.VramBudgetBytes * ComfortableShare)
        {
            return new FitResult(FitLevels.Tight, FitReasons.VramShort);
        }

        if (budget.RamBudgetBytes > 0 && plan.CpuBytes > budget.RamBudgetBytes * ComfortableShare)
        {
            return new FitResult(FitLevels.Tight, FitReasons.RamShort);
        }

        return FitResult.Yes;
    }

    /// <summary>The placement planner's own verdict mapped to a level.</summary>
    private static FitResult FromPlan(CatalogueEntry entry, PlanResult plan, MemoryBudget budget, PlannerSettings settings, double? minVramGb)
    {
        if (!plan.Fits || plan.Placement is null)
        {
            var reasonCode = budget.Gpu is null && minVramGb > 0 ? FitReasons.NeedsGpu
                : budget.Gpu is not null && (plan.RequiresSharedMemoryOptIn || (minVramGb is { } min && budget.VramBudgetBytes < min * (1L << 30))) ? FitReasons.VramShort
                : FitReasons.RamShort;
            return new FitResult(FitLevels.No, reasonCode,
                UsesSharedMemory: plan.UsesSharedMemory,
                RequiresSharedMemoryOptIn: plan.RequiresSharedMemoryOptIn,
                SharedSpillBytes: plan.SharedSpillBytes);
        }

        var p = plan.Placement;
        var hasGpu = budget.Gpu is not null && budget.VramBudgetBytes > 0;
        var fullyOnGpu = p.Backend != "cpu" && p.GpuLayers >= p.TotalLayers && (p.CpuMoeLayers ?? 0) == 0;
        var wantedContext = Math.Min(entry.ContextDefault, Math.Min(entry.ContextMax > 0 ? entry.ContextMax : int.MaxValue, settings.MaxContextTokens));
        var reducedContext = wantedContext > 0 && p.ContextTokens < wantedContext;

        if (plan.UsesSharedMemory)
        {
            return new FitResult(FitLevels.Tight, FitReasons.RamShort, UsesSharedMemory: true,
                RequiresSharedMemoryOptIn: false, SharedSpillBytes: plan.SharedSpillBytes);
        }

        if (hasGpu && !fullyOnGpu)
        {
            return new FitResult(FitLevels.Tight, FitReasons.VramShort);
        }

        if (reducedContext)
        {
            return new FitResult(FitLevels.Tight, hasGpu ? FitReasons.VramShort : FitReasons.RamShort);
        }

        // The planner grows the context until the budget is used up, so its totals say nothing about headroom: compare
        // the weights themselves with the budget they must live in.
        var (limit, reason) = fullyOnGpu
            ? (budget.VramBudgetBytes, FitReasons.VramShort)
            : (budget.RamBudgetBytes, FitReasons.RamShort);
        return limit > 0 && entry.Memory.WeightsBytes > limit * ComfortableShare ? new FitResult(FitLevels.Tight, reason) : FitResult.Yes;
    }

    /// <summary>Models without memory figures: the file size plus a margin against the budgets.</summary>
    private static FitResult BySize(FitModel model, MemoryBudget budget, PlannerSettings settings)
    {
        if (model.SizeBytes <= 0)
        {
            return FitResult.Unknown(FitReasons.SizeUnknown);
        }

        var need = model.SizeBytes + Math.Max(512L << 20, model.SizeBytes / 10);
        var gpu = budget.Gpu is not null ? budget.VramBudgetBytes : 0;
        var min = model.MinVramGb is { } gb && gb > 0 ? (long)(gb * (1L << 30)) : 0;
        if (min > 0 && gpu < min)
        {
            var spillAvailable = budget.Unified && budget.SharedVramBudgetBytes > 0 && !settings.AllowSharedMemorySpill
                && budget.DedicatedVramBudgetBytes + budget.SharedVramBudgetBytes >= min
                && budget.DedicatedVramBudgetBytes + budget.SharedVramBudgetBytes >= need;
            var estSpill = spillAvailable ? Math.Max(0, need - budget.DedicatedVramBudgetBytes) : 0;
            return new FitResult(FitLevels.No, budget.Gpu is null ? FitReasons.NeedsGpu : FitReasons.VramShort,
                UsesSharedMemory: spillAvailable, RequiresSharedMemoryOptIn: spillAvailable, SharedSpillBytes: estSpill);
        }

        var usesShared = budget.Unified && budget.DedicatedVramBudgetBytes > 0 && need > budget.DedicatedVramBudgetBytes;
        var spillBytes = usesShared ? Math.Max(0, need - budget.DedicatedVramBudgetBytes) : 0;

        if (gpu > 0 && need <= gpu * ComfortableShare)
        {
            return usesShared
                ? new FitResult(FitLevels.Yes, null, UsesSharedMemory: true, SharedSpillBytes: spillBytes)
                : FitResult.Yes;
        }

        if (gpu == 0 && need <= budget.RamBudgetBytes * ComfortableShare)
        {
            return FitResult.Yes;
        }

        if (need <= budget.RamBudgetBytes + (budget.Unified ? 0 : gpu))
        {
            return new FitResult(FitLevels.Tight, gpu > 0 ? FitReasons.VramShort : FitReasons.RamShort,
                UsesSharedMemory: usesShared, SharedSpillBytes: spillBytes);
        }

        if (budget.Unified && !settings.AllowSharedMemorySpill && budget.SharedVramBudgetBytes > 0
            && need <= budget.DedicatedVramBudgetBytes + budget.SharedVramBudgetBytes)
        {
            return new FitResult(FitLevels.No, FitReasons.VramShort,
                UsesSharedMemory: true, RequiresSharedMemoryOptIn: true, SharedSpillBytes: spillBytes);
        }

        return new FitResult(FitLevels.No, gpu > 0 ? FitReasons.VramShort : FitReasons.RamShort);
    }
}
