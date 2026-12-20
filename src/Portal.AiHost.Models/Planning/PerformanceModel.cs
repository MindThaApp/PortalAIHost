using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Planning;

/// <summary>The performance limits in force: the saved settings resolved against this PC's hardware.</summary>
public sealed record PerformanceLimits(
    string Preset,
    long MemoryLimitBytes,
    long KeepFreeBytes,
    string Compute,
    long? GpuMemoryLimitBytes,
    int CpuThreads,
    string Priority,
    bool GpuAvailable,
    long RamBytes,
    int LogicalCores,
    long GpuVramBytes,
    int CpuCeilingPercent = PerformanceModel.MaxCpuCeilingPercent,
    IReadOnlyList<string>? EaseOff = null,
    string ChatBackend = "auto",
    string GenerationBackend = "auto",
    int? ContextTokensOverride = null,
    int? ParallelSlotsOverride = null,
    bool AllowSharedMemorySpill = false,
    double? UmaSpillSlowdownFactor = null)
{
    /// <summary>The ease-off flags that are on (never null).</summary>
    public IReadOnlyList<string> EaseOffFlags => EaseOff ?? [];

    /// <summary>True when the engine should run at BELOW_NORMAL priority.</summary>
    public bool LowPriority => Priority == PerformancePriorities.Low;
}

/// <summary>
/// The shared performance settings model (performance-and-tuning sections 2 and 3): ranges, defaults, presets,
/// and how saved settings turn into planner inputs. Pure functions, no I/O.
/// </summary>
public static class PerformanceModel
{
    public const long Gb = 1L << 30;
    public const long MinMemoryLimitBytes = 2 * Gb;
    public const long MinKeepFreeBytes = 2 * Gb;
    public const long MinGpuLimitBytes = 1 * Gb;

    /// <summary>Smallest card the "Graphics card" choice is offered for.</summary>
    public const long MinGpuForChoiceBytes = 4 * Gb;

    public const long GpuReserveBytes = Gb / 2;

    public const int MinCpuCeilingPercent = 20;
    public const int MaxCpuCeilingPercent = 100;

    /// <summary>The ceiling while the host is easing off: half the processor, but never above the user's own ceiling.</summary>
    public const int EasedOffCeilingPercent = 50;

    public static int ClampCeiling(int percent) => Math.Clamp(percent, MinCpuCeilingPercent, MaxCpuCeilingPercent);

    /// <summary>The ceiling to apply now: the user's ceiling, or at most <see cref="EasedOffCeilingPercent"/> while easing off.</summary>
    public static int EffectiveCeiling(int ceilingPercent, bool easedOff)
    {
        var c = ClampCeiling(ceilingPercent);
        return easedOff ? Math.Min(c, EasedOffCeilingPercent) : c;
    }

    /// <summary>
    /// The job object CPU rate for a ceiling: hundredths of a percent of the whole PC (1 to 10000), or null for
    /// 100 percent, which needs no cap. The Windows rate is a share of all logical processors, which is what the
    /// setting means ("maximum processor use").
    /// </summary>
    public static int? CpuRateFor(int effectivePercent)
    {
        var p = ClampCeiling(effectivePercent);
        return p >= MaxCpuCeilingPercent ? null : p * 100;
    }

    /// <summary>
    /// The job object cap for a memory limit: the limit plus a margin of 1 GB or 10 %, whichever is larger, because
    /// the engine needs some memory besides what the planner counts.
    /// </summary>
    public static long CapFor(long memoryLimitBytes) => memoryLimitBytes + Math.Max(Gb, memoryLimitBytes / 10);

    public static long DefaultKeepFree(long ram) => ram >= 32 * Gb ? 8 * Gb : 4 * Gb;

    public static NumberRange KeepFreeRange(long ram) =>
        new() { Min = MinKeepFreeBytes, Max = Math.Max(MinKeepFreeBytes, ram / 2), Step = Gb };

    public static NumberRange MemoryRange(long ram, long keepFree)
    {
        var max = Math.Max(MinMemoryLimitBytes, ram - keepFree);
        return new NumberRange { Min = MinMemoryLimitBytes, Max = max, Step = Gb };
    }

    public static NumberRange ThreadRange(int logical) => new() { Min = 1, Max = Math.Max(1, logical - 1) };

    public static NumberRange? GpuRange(long vram) => vram >= MinGpuForChoiceBytes
        ? new NumberRange { Min = MinGpuLimitBytes, Max = Math.Max(MinGpuLimitBytes, vram - GpuReserveBytes), Step = Gb / 2 }
        : null;

    /// <summary>The largest card and its effective graphics memory.</summary>
    public static (string? Name, long Vram) BestGpu(HardwareProfile hw)
    {
        var best = BestGpuProfile(hw);
        if (best is null)
        {
            return (null, 0);
        }

        var vram = best.IsUnifiedMemory
            ? BestUnifiedGpuBytes(best, hw.RamBytes)
            : best.EffectiveVramBytes;
        return (best.Name, vram);
    }

    private static long BestUnifiedGpuBytes(GpuProfile best, long ramBytes)
    {
        var dedicated = best.DedicatedVramBytes;
        var shared = best.EffectiveSharedMemoryBytes;
        if (ramBytes > 0)
        {
            shared = Math.Min(shared, ramBytes);
        }

        return dedicated + shared;
    }

    /// <summary>The best GPU profile on this PC, preferring discrete GPUs unless a unified-memory GPU is larger (>= 32 GB) or no discrete GPU exists.</summary>
    public static GpuProfile? BestGpuProfile(HardwareProfile hw)
    {
        var bestDiscrete = hw.Gpus.Where(g => !g.IsUnifiedMemory).OrderByDescending(g => g.VramBytes).FirstOrDefault();
        // A small integrated GPU (a desktop CPU's 2 GiB graphics) can report half the system RAM as device-local on Windows.
        // It must not outrank a real card: an integrated GPU counts as a big-memory machine only with a real dedicated
        // carve-out (4 GiB or more, as on Strix Halo) or on Apple silicon.
        var bestUnified = hw.Gpus
            .Where(g => g.IsUnifiedMemory && (g.Vendor.Equals("apple", StringComparison.OrdinalIgnoreCase) || g.VramBytes >= 4 * Gb || hw.Gpus.All(x => x.IsUnifiedMemory)))
            .OrderByDescending(g => g.EffectiveVramBytes).FirstOrDefault();
        if (bestUnified is not null && (
            bestUnified.Vendor.Equals("apple", StringComparison.OrdinalIgnoreCase)
            || bestDiscrete is null
            || (bestUnified.EffectiveVramBytes >= 32 * Gb && bestUnified.EffectiveVramBytes > bestDiscrete.VramBytes)))
        {
            return bestUnified;
        }

        return bestDiscrete ?? bestUnified;
    }

    /// <summary>Values of a preset on this PC.</summary>
    public static PerformancePresetValues PresetValues(string preset, long ram, int logical)
    {
        var keepFree = DefaultKeepFree(ram);
        var memRange = MemoryRange(ram, keepFree);
        var threads = ThreadRange(logical);
        (long mem, int cores, string priority) = preset switch
        {
            PerformancePresets.Quiet => (ram / 2, logical / 2, PerformancePriorities.Low),
            PerformancePresets.Fast => (ram - keepFree, logical - 1, PerformancePriorities.Normal),
            _ => (ram * 80 / 100, logical - 2, PerformancePriorities.Low),
        };
        return new PerformancePresetValues
        {
            MemoryLimitBytes = Math.Clamp(mem, memRange.Min, memRange.Max),
            CpuThreads = (int)Math.Clamp(cores, threads.Min, threads.Max),
            Priority = priority,
        };
    }

    public static string NormalizePreset(string? preset) => preset switch
    {
        PerformancePresets.Quiet => PerformancePresets.Quiet,
        PerformancePresets.Fast => PerformancePresets.Fast,
        PerformancePresets.Custom => PerformancePresets.Custom,
        _ => PerformancePresets.Balanced,
    };

    /// <summary>
    /// Resolves saved settings against the hardware, clamping every value to its range. Order of precedence for
    /// memory: the saved byte limit, then an older percentage that is not the default, then the preset.
    /// </summary>
    public static PerformanceLimits Resolve(HostSettings s, HardwareProfile hw)
    {
        var ram = Math.Max(hw.RamBytes, MinMemoryLimitBytes);
        var logical = Math.Max(1, hw.CpuCores);
        var preset = NormalizePreset(s.Preset);
        var presetValues = PresetValues(preset == PerformancePresets.Custom ? PerformancePresets.Balanced : preset, ram, logical);

        var keepRange = KeepFreeRange(ram);
        var keepFree = Math.Clamp(s.KeepFreeBytes ?? DefaultKeepFree(ram), keepRange.Min, keepRange.Max);

        var memRange = MemoryRange(ram, keepFree);
        long memory;
        if (s.MemoryLimitBytes is { } explicitLimit)
        {
            memory = explicitLimit;
        }
        else if (s.MaxMemoryPercent is > 0 and < 100 && s.MaxMemoryPercent != 80)
        {
            memory = ram * s.MaxMemoryPercent / 100;
        }
        else
        {
            memory = presetValues.MemoryLimitBytes;
        }

        memory = Math.Clamp(memory, memRange.Min, memRange.Max);

        var bestProfile = BestGpuProfile(hw);
        var (_, vram) = BestGpu(hw);
        var dedicatedForRange = bestProfile is { IsUnifiedMemory: true, DedicatedVramBytes: > 0 }
            ? bestProfile.DedicatedVramBytes
            : vram;
        var gpuAvailable = vram >= MinGpuForChoiceBytes
            || hw.Gpus.Any(g => g.IsUnifiedMemory);
        var chatBackend = NormalizeBackend(s.ChatBackend);
        var genBackend = NormalizeBackend(s.GenerationBackend);
        var compute = s.Compute is "gpu" or "cpu" ? s.Compute : s.Backend is "gpu" or "cpu" ? s.Backend : "auto";
        if (chatBackend is "cuda" or "vulkan")
        {
            compute = "gpu";
        }
        else if (chatBackend == "cpu" && compute == "auto")
        {
            compute = "cpu";
        }

        if (compute == "gpu" && !gpuAvailable)
        {
            compute = "cpu"; // asked for a graphics card this PC does not have
            if (chatBackend is "cuda" or "vulkan")
            {
                chatBackend = "cpu";
            }
        }

        long? gpuLimit = null;
        if (GpuRange(dedicatedForRange) is { } gr)
        {
            gpuLimit = Math.Clamp(s.GpuMemoryLimitBytes ?? gr.Max, gr.Min, gr.Max);
        }

        var tr = ThreadRange(logical);
        var threads = (int)Math.Clamp(s.CpuThreads ?? presetValues.CpuThreads, tr.Min, tr.Max);
        var priority = s.Priority == PerformancePriorities.Normal ? PerformancePriorities.Normal
            : s.Priority == PerformancePriorities.Low ? PerformancePriorities.Low
            : presetValues.Priority;
        var ctxOverride = s.ContextTokensOverride is > 0 ? Math.Clamp(s.ContextTokensOverride.Value, 2048, 524_288) : (int?)null;
        var parallelOverride = s.ParallelSlotsOverride is > 0 ? Math.Clamp(s.ParallelSlotsOverride.Value, 1, 8) : (int?)null;
        return new PerformanceLimits(preset, memory, keepFree, compute, gpuLimit, threads, priority, gpuAvailable, ram,
            logical, vram, ClampCeiling(s.CpuCeilingPercent), EaseOffReasons.Normalize(s.EaseOff),
            chatBackend, genBackend, ctxOverride, parallelOverride, s.AllowSharedMemorySpill,
            s.UmaSpillSlowdownFactor ?? SpillSpeedModel.DefaultMeasuredUmaSlowdownFactor);
    }

    private static string NormalizeBackend(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "cuda" => "cuda",
            "vulkan" => "vulkan",
            "cpu" => "cpu",
            _ => "auto",
        };

    /// <summary>Planner inputs for these limits. The planner stays the one place that decides placement.</summary>
    public static PlannerSettings ToPlanner(PerformanceLimits l, PlannerSettings? basis = null) =>
        (basis ?? new PlannerSettings()) with
        {
            MemoryLimitBytes = l.MemoryLimitBytes,
            KeepFreeBytes = l.KeepFreeBytes,
            GpuMemoryLimitBytes = l.GpuMemoryLimitBytes,
            Backend = l.ChatBackend is "cuda" or "vulkan" or "cpu" ? l.ChatBackend : l.Compute,
            ExplicitContextTokens = l.ContextTokensOverride,
            ExplicitParallelSlots = l.ParallelSlotsOverride,
            AllowSharedMemorySpill = l.AllowSharedMemorySpill,
            UmaSpillSlowdownFactor = l.UmaSpillSlowdownFactor,
        };

    /// <summary>Convenience for callers that only have settings: planner inputs for this hardware.</summary>
    public static PlannerSettings PlannerFor(HostSettings s, HardwareProfile hw) => ToPlanner(Resolve(s, hw));

    /// <summary>gpu when the model would use the graphics card under these limits, otherwise cpu.</summary>
    public static string EffectiveCompute(PerformanceLimits l, PlanResult? plan)
    {
        if (l.Compute == "cpu")
        {
            return "cpu";
        }

        if (plan is { Fits: true, Placement: { } p })
        {
            return p.Backend == "cpu" ? "cpu" : "gpu";
        }

        return l.GpuAvailable ? "gpu" : "cpu";
    }

    /// <summary>The fit word for a plan, or needs_smaller_model / too_big when it does not fit.</summary>
    public static string Classify(PlanResult plan, bool smallerModelFits)
    {
        if (!plan.Fits || plan.Placement is null)
        {
            return smallerModelFits ? PerformanceFits.NeedsSmallerModel : PerformanceFits.TooBig;
        }

        var p = plan.Placement;
        if (p.Backend == "cpu")
        {
            return PerformanceFits.CpuOnly;
        }

        return p.GpuLayers >= p.TotalLayers && (p.CpuMoeLayers ?? 0) == 0
            ? PerformanceFits.FitsFully
            : PerformanceFits.FitsPartial;
    }

    /// <summary>
    /// The best chat model (highest quality, then faster) that plans on this PC under the given planner settings,
    /// or null. Uses typical free memory, like recommendations, so the answer does not flip with open programs.
    /// </summary>
    public static (CatalogueEntry Entry, PlanResult Plan)? BestFit(
        IEnumerable<CatalogueEntry> catalogue, HardwareProfile hw, MemorySnapshot mem, PlannerSettings settings)
    {
        var rec = Recommender.Recommend(catalogue, ModelKinds.Chat, hw, mem,
            new RecommendContext(new HashSet<string>(), long.MaxValue, Settings: settings));
        return rec.Best is null ? null : (rec.Best.Entry, rec.Best.Plan);
    }

    /// <summary>Slider stops from 2 GB up to the range maximum, in 1 GB steps, each with what fits there.</summary>
    public static List<MemoryStop> MemoryStops(
        IReadOnlyList<CatalogueEntry> catalogue, HardwareProfile hw, MemorySnapshot mem, PerformanceLimits l)
    {
        var range = MemoryRange(l.RamBytes, l.KeepFreeBytes);
        var stops = new List<MemoryStop>();
        for (var bytes = range.Min; bytes <= range.Max; bytes += Gb)
        {
            var settings = ToPlanner(l with { MemoryLimitBytes = bytes });
            var best = BestFit(catalogue, hw, mem, settings);
            stops.Add(new MemoryStop
            {
                Bytes = bytes,
                FitsModel = best?.Entry.DisplayName,
                Fit = best is null ? null : Classify(best.Value.Plan, true),
            });
        }

        return stops;
    }
}
