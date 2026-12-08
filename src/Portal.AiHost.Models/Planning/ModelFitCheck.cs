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
public sealed record FitResult(string Level, string? Reason, bool UsesSharedMemory = false)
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

        if (model.Entry is { } entry && entry.Memory.WeightsBytes > 0 && entry.Memory.NLayers > 0)
        {
            return FromPlan(entry, PlacementPlanner.Plan(entry, budget, settings), budget, model.MinVramGb ?? entry.MinVramGb);
        }

        return BySize(model, budget);
    }

    /// <summary>The placement planner's own verdict mapped to a level.</summary>
    private static FitResult FromPlan(CatalogueEntry entry, PlanResult plan, MemoryBudget budget, double? minVramGb)
    {
        if (!plan.Fits || plan.Placement is null)
        {
            return new FitResult(FitLevels.No, budget.Gpu is null && minVramGb > 0 ? FitReasons.NeedsGpu
                : budget.Gpu is not null && minVramGb is { } min && budget.VramBudgetBytes < min * (1L << 30) ? FitReasons.VramShort
                : FitReasons.RamShort);
        }

        var p = plan.Placement;
        var hasGpu = budget.Gpu is not null && budget.VramBudgetBytes > 0;
        var fullyOnGpu = p.Backend != "cpu" && p.GpuLayers >= p.TotalLayers && (p.CpuMoeLayers ?? 0) == 0;
        var wantedContext = Math.Min(entry.ContextDefault, Math.Min(entry.ContextMax > 0 ? entry.ContextMax : int.MaxValue, 262_144));
        var reducedContext = wantedContext > 0 && p.ContextTokens < wantedContext;

        if (plan.UsesSharedMemory)
        {
            return new FitResult(FitLevels.Tight, FitReasons.RamShort, UsesSharedMemory: true);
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
    private static FitResult BySize(FitModel model, MemoryBudget budget)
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
            return new FitResult(FitLevels.No, budget.Gpu is null ? FitReasons.NeedsGpu : FitReasons.VramShort);
        }

        var usesShared = budget.Unified && budget.DedicatedVramBudgetBytes > 0 && need > budget.DedicatedVramBudgetBytes;

        if (gpu > 0 && need <= gpu * ComfortableShare)
        {
            return usesShared ? new FitResult(FitLevels.Yes, null, UsesSharedMemory: true) : FitResult.Yes;
        }

        if (gpu == 0 && need <= budget.RamBudgetBytes * ComfortableShare)
        {
            return FitResult.Yes;
        }

        if (need <= budget.RamBudgetBytes + (budget.Unified ? 0 : gpu))
        {
            return new FitResult(FitLevels.Tight, gpu > 0 ? FitReasons.VramShort : FitReasons.RamShort, UsesSharedMemory: usesShared);
        }

        return new FitResult(FitLevels.No, gpu > 0 ? FitReasons.VramShort : FitReasons.RamShort);
    }
}
