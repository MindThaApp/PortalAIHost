using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Planning;

/// <summary>Why a candidate is or is not recommendable. Apps map these to their own wording.</summary>
public enum ReasonCode
{
    /// <summary>Fits in memory, on disk and runs fast enough.</summary>
    Recommendable,

    /// <summary>Not enough memory (RAM plus graphics memory) even for the smallest working setup.</summary>
    NotEnoughMemory,

    /// <summary>Would fit but chat speed is below the minimum words per second.</summary>
    TooSlow,

    /// <summary>Not enough free space on the store drive for the download plus headroom.</summary>
    NotEnoughDisk,
}

/// <summary>
/// One catalogue entry planned on this PC. <paramref name="NeededBytes"/> is the memory the smallest working setup
/// needs, <paramref name="AvailableBytes"/> is what the PC can give it, and <paramref name="DriveFreeBytes"/> is the
/// free space on the store drive. <paramref name="ReasonCode"/> is the stable machine-readable verdict; Reason is
/// display text.
/// </summary>
public sealed record Candidate(
    CatalogueEntry Entry,
    PlanResult Plan,
    bool Installed,
    bool FitsOnDisk,
    bool Recommendable,
    string Reason,
    ReasonCode ReasonCode = ReasonCode.Recommendable,
    long NeededBytes = 0,
    long AvailableBytes = 0,
    long DriveFreeBytes = 0);

public sealed record Recommendation(Candidate? Best, IReadOnlyList<Candidate> Candidates);

/// <summary>What the recommender needs besides the catalogue and hardware.</summary>
public sealed record RecommendContext(
    IReadOnlySet<string> InstalledIds,
    long StoreFreeBytes,
    string StoreDriveName = "this drive",
    PlannerSettings? Settings = null,
    CommittedMemory? Committed = null);

/// <summary>
/// Pure recommender: for each catalogue entry of the wanted kind, plan it on this hardware, keep those that fit in
/// memory (with headroom), on disk, and run fast enough, then pick the highest quality (ties: faster).
/// Bigger hardware needs no code change: larger entries simply start to fit.
/// </summary>
public static class Recommender
{
    public const long DiskFixedHeadroom = 2L << 30;

    /// <summary>Effective GPU memory threshold (64 GB) for recommending large Q8/FP16 models and high-precision video variants.</summary>
    public const long HighPrecisionVramThresholdBytes = 64L << 30;

    /// <summary>True when the PC's best GPU has at least 64 GB of effective memory (dedicated, or dedicated + shared on unified-memory GPUs).</summary>
    public static bool SupportsHighPrecisionTier(HardwareProfile? hw) =>
        hw is not null && PerformanceModel.BestGpu(hw).Vram >= HighPrecisionVramThresholdBytes;

    /// <summary>True when a catalogue entry is a high-precision (Q8 / FP16 / BF16) variant.</summary>
    public static bool IsHighPrecisionVariant(CatalogueEntry entry) =>
        entry.Quant.Contains("q8", StringComparison.OrdinalIgnoreCase)
        || entry.Quant.Contains("fp16", StringComparison.OrdinalIgnoreCase)
        || entry.Quant.Contains("bf16", StringComparison.OrdinalIgnoreCase)
        || entry.Id.EndsWith("-q8", StringComparison.OrdinalIgnoreCase)
        || entry.Id.EndsWith("-fp16", StringComparison.OrdinalIgnoreCase);

    public static Recommendation Recommend(
        IEnumerable<CatalogueEntry> catalogue, string kind, HardwareProfile hw, MemorySnapshot mem, RecommendContext ctx)
    {
        var settings = ctx.Settings ?? new PlannerSettings();
        var budget = MemoryBudget.From(hw, Typical(hw, mem, settings), settings, ctx.Committed);
        var highPrecisionEligible = SupportsHighPrecisionTier(hw);
        var candidates = new List<Candidate>();
        foreach (var e in catalogue.Where(e => e.Kind == kind && IsRecommendableKind(e, kind)))
        {
            var installed = ctx.InstalledIds.Contains(e.Id);
            var diskNeed = e.TotalBytes + (long)(e.TotalBytes * 0.02) + DiskFixedHeadroom;
            var onDisk = installed || ctx.StoreFreeBytes >= diskNeed;

            if (kind is ModelKinds.Image or ModelKinds.Video)
            {
                var gen = GenerationPlanner.PlanForEntry(e, budget, settings.Backend, gpuBuild: true);
                var minVramBytes = e.MinVramGb is { } minGb && minGb > 0 ? (long)(minGb * (1L << 30)) : 0;
                var tierAllowed = kind != ModelKinds.Video || !IsHighPrecisionVariant(e) || minVramBytes < HighPrecisionVramThresholdBytes || highPrecisionEligible;
                var fits = gen.Plan.Fits && tierAllowed;
                var reason = !fits
                    ? (gen.Plan.Fits
                        ? $"{e.DisplayName} needs at least {e.MinVramGb:0.#} GB of graphics memory"
                        : gen.FitReasonCode == FitReasons.RamShort
                            ? $"{e.DisplayName} needs about {gen.NeededBytes / 1e9:0.#} GB of memory; this PC can give it about {gen.AvailableBytes / 1e9:0.#} GB"
                            : gen.Plan.Reason)
                    : !onDisk
                        ? $"{e.DisplayName} needs {diskNeed / 1e9:0} GB; {ctx.StoreDriveName} has {ctx.StoreFreeBytes / 1e9:0} GB free"
                        : gen.Plan.Placement is { Backend: "cpu" }
                            ? $"Runs on your processor (needs about {gen.NeededBytes / 1e9:0.#} GB of memory)"
                            : gen.Plan.Placement is { VaeOnCpu: true }
                                ? $"Runs on your graphics card with text encoder and picture decode in RAM (about {gen.Plan.CpuBytes / 1e9:0.#} GB RAM)"
                                : gen.Plan.Placement is { ClipOnCpu: true }
                                    ? $"Runs on your graphics card with text encoder in RAM (about {gen.Plan.CpuBytes / 1e9:0.#} GB RAM)"
                                    : "Runs on your graphics card";
                var code = !fits ? ReasonCode.NotEnoughMemory
                    : !onDisk ? ReasonCode.NotEnoughDisk
                    : ReasonCode.Recommendable;
                var planResult = new PlanResult(
                    fits,
                    null,
                    reason,
                    gen.Plan.GpuBytes,
                    gen.Plan.CpuBytes,
                    0,
                    UsesSharedMemory: budget.Unified && budget.DedicatedVramBudgetBytes > 0 && gen.Plan.GpuBytes > budget.DedicatedVramBudgetBytes,
                    SharedSpillBytes: budget.Unified && budget.DedicatedVramBudgetBytes > 0 && gen.Plan.GpuBytes > budget.DedicatedVramBudgetBytes
                        ? gen.Plan.GpuBytes - budget.DedicatedVramBudgetBytes
                        : 0);
                candidates.Add(new Candidate(e, planResult, installed, onDisk, fits && onDisk, reason, code,
                    gen.NeededBytes, gen.AvailableBytes, ctx.StoreFreeBytes));
                continue;
            }

            var plan = PlacementPlanner.Plan(e, budget, settings);
            var minChatVramBytes = e.MinVramGb is { } minChatGb && minChatGb > 0 ? (long)(minChatGb * (1L << 30)) : 0;
            var meetsMinVram = minChatVramBytes == 0 || (budget.Gpu is not null && budget.Gpu.EffectiveVramBytes >= minChatVramBytes);
            var chatFits = plan.Fits && meetsMinVram;
            var fastEnough = kind != ModelKinds.Chat || plan.TokensPerSecond >= settings.MinTokensPerSecond;
            var chatReason = !chatFits ? (plan.Fits ? $"{e.DisplayName} needs at least {e.MinVramGb:0.#} GB of graphics memory" : plan.Reason)
                : !fastEnough ? $"{e.DisplayName} would fit but run at about {plan.TokensPerSecond:0} words/s, too slow"
                : !onDisk ? $"{e.DisplayName} needs {diskNeed / 1e9:0} GB; {ctx.StoreDriveName} has {ctx.StoreFreeBytes / 1e9:0} GB free"
                : plan.Reason;
            var chatCode = !chatFits ? ReasonCode.NotEnoughMemory
                : !fastEnough ? ReasonCode.TooSlow
                : !onDisk ? ReasonCode.NotEnoughDisk
                : ReasonCode.Recommendable;
            var (need, give) = PlacementPlanner.MinimumMemory(e, budget, settings);
            candidates.Add(new Candidate(e, chatFits ? plan : plan with { Fits = false, Reason = chatReason }, installed, onDisk,
                chatFits && fastEnough && onDisk, chatReason, chatCode, need, give, ctx.StoreFreeBytes));
        }

        var best = candidates
            .Where(c => c.Recommendable)
            .OrderByDescending(c => c.Entry.Quality)
            .ThenByDescending(c => c.Plan.TokensPerSecond)
            .ThenBy(c => c.Entry.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        return new Recommendation(best, candidates);
    }

    private static bool IsRecommendableKind(CatalogueEntry e, string kind) =>
        CatalogueValidator.IsSupported(e)
        || (kind is ModelKinds.Image or ModelKinds.Video && e.Engine == EngineKinds.StableDiffusionCpp && e.Available);

    /// <summary>
    /// The memory a recommendation counts on: total RAM minus what Windows and other apps typically use, and the
    /// whole card for graphics memory. Live free memory is deliberately ignored, so the answer is the same however
    /// much happens to be open. Loading a model still plans on live memory.
    /// </summary>
    public static MemorySnapshot Typical(HardwareProfile hw, MemorySnapshot mem, PlannerSettings settings)
    {
        var reserve = Math.Max(2L << 30, (long)(hw.RamBytes * settings.TypicalOtherUseFraction));
        return mem with { AvailableRamBytes = Math.Max(0, hw.RamBytes - reserve), FreeVramBytesPerGpu = [] };
    }
}

public sealed record UpgradeOffer(
    string FromModelId, string ToModelId, string ToDisplayName, double ToQuality, long DownloadBytes, string Message);

public sealed record RecheckResult(
    bool FingerprintChanged, PlanResult? ActivePlan, UpgradeOffer? Upgrade, Recommendation Recommendation);

/// <summary>
/// "Re-check hardware": re-plans the active model (no download) and offers an upgrade when a better model now
/// fits. It never removes anything; the old model stays until the new one is verified and the user agrees.
/// </summary>
public static class HardwareRecheck
{
    public static RecheckResult Run(
        string? previousFingerprint,
        HardwareProfile hw,
        MemorySnapshot mem,
        IReadOnlyList<CatalogueEntry> catalogue,
        string kind,
        string? activeModelId,
        RecommendContext ctx)
    {
        var rec = Recommender.Recommend(catalogue, kind, hw, mem, ctx);
        var active = activeModelId is null ? null : catalogue.FirstOrDefault(e => e.Id == activeModelId);
        var activePlan = active is null ? null : PlacementPlanner.Plan(active, hw, mem, ctx.Settings, ctx.Committed);
        UpgradeOffer? offer = null;
        if (rec.Best is { } best && best.Entry.Id != activeModelId && (active is null || best.Entry.Quality > active.Quality))
        {
            var download = best.Installed ? 0 : best.Entry.TotalBytes;
            offer = new UpgradeOffer(activeModelId ?? "", best.Entry.Id, best.Entry.DisplayName, best.Entry.Quality, download,
                download > 0
                    ? $"Upgrade available: {best.Entry.DisplayName}, {download / 1e9:0} GB download"
                    : $"Upgrade available: {best.Entry.DisplayName} (already downloaded)");
        }

        return new RecheckResult(!string.Equals(previousFingerprint, hw.Fingerprint, StringComparison.Ordinal), activePlan, offer, rec);
    }
}

public sealed record UpgradeSwitch(string ActiveModelId, string KeptModelId);

/// <summary>
/// Guards the switch to an upgraded model: only once every file of the new model is stored and verified and the
/// new model has passed its test load and probe prompt. The old model is kept; removing it is a separate user action.
/// </summary>
public sealed class UpgradeFlow(IModelStore store)
{
    public async Task<bool> CanSwitchAsync(UpgradeOffer offer, bool probePassed, CancellationToken ct)
    {
        if (!probePassed)
        {
            return false;
        }

        var next = await store.GetAsync(offer.ToModelId, ct).ConfigureAwait(false);
        return next is { IsComplete: true } && next.Files.All(f => f.State != StoredFileState.Partial);
    }

    public async Task<UpgradeSwitch> SwitchAsync(UpgradeOffer offer, bool probePassed, CancellationToken ct)
    {
        if (!await CanSwitchAsync(offer, probePassed, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                $"'{offer.ToModelId}' is not verified and tested yet; '{offer.FromModelId}' stays active.");
        }

        return new UpgradeSwitch(offer.ToModelId, offer.FromModelId);
    }
}
