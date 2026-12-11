using System.Collections.Concurrent;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Planning;

namespace Portal.AiHost.Core.Runtime;

/// <summary>
/// The GPU residency budget: a share of the GPU-visible memory that resident models may hold together
/// (docs/specs/host-multi-model.md 3.2). Pure arithmetic over the hardware reading and the user's limits.
/// </summary>
/// <param name="EffectiveTotalBytes">GPU-visible memory (<see cref="PerformanceModel.BestGpu"/>; unified memory capped at RAM).</param>
/// <param name="Percent">The budget in percent after clamping.</param>
/// <param name="BudgetBytes">The budget in bytes after the safe floor and ceiling.</param>
/// <param name="IsUnified">True when video and system memory are one pool.</param>
/// <param name="Explicit">True when the user chose <paramref name="Percent"/> (it is then enforced).</param>
public sealed record GpuResidencyBudget(long EffectiveTotalBytes, int Percent, long BudgetBytes, bool IsUnified, bool Explicit)
{
    public const int DefaultPercent = 70;
    public const int MinPercent = 25;
    public const int MaxPercent = 90;
    public const int PercentStep = 5;

    /// <summary>Share of GPU-visible memory always left for the display, driver and other programs.</summary>
    public const double ReserveFraction = 0.10;

    public static int ClampPercent(int percent) => Math.Clamp(percent, MinPercent, MaxPercent);

    /// <summary>
    /// The percent in force: the user's choice, else the share an older saved byte limit gives (rounded, clamped), else
    /// <see cref="DefaultPercent"/>.
    /// </summary>
    public static int ResolvePercent(int? chosenPercent, long? legacyLimitBytes, long effectiveTotalBytes)
    {
        if (chosenPercent is { } chosen)
        {
            return ClampPercent(chosen);
        }

        if (legacyLimitBytes is > 0 && effectiveTotalBytes > 0)
        {
            return ClampPercent((int)Math.Round(legacyLimitBytes.Value * 100.0 / effectiveTotalBytes, MidpointRounding.AwayFromZero));
        }

        return DefaultPercent;
    }

    /// <summary>
    /// Bytes for a percent: <c>total * percent / 100</c>, at least 1 GB, at most the total minus the larger of 0.5 GB and
    /// 10%; on unified memory also at most the RAM limit, since the same memory serves both.
    /// </summary>
    public static long BytesFor(long effectiveTotalBytes, int percent, bool isUnified, long ramLimitBytes)
    {
        if (effectiveTotalBytes <= 0)
        {
            return 0;
        }

        var p = ClampPercent(percent);
        var raw = (long)(effectiveTotalBytes * (decimal)p / 100m);
        var reserve = Math.Max(PerformanceModel.GpuReserveBytes, (long)(effectiveTotalBytes * ReserveFraction));
        var maxSafe = Math.Max(PerformanceModel.MinGpuLimitBytes, effectiveTotalBytes - reserve);
        var floor = Math.Min(PerformanceModel.MinGpuLimitBytes, maxSafe);
        var bytes = Math.Clamp(raw, floor, maxSafe);
        if (isUnified && ramLimitBytes > 0)
        {
            bytes = Math.Min(bytes, ramLimitBytes);
        }

        return bytes;
    }

    /// <summary>The budget of this PC, or null when it has no graphics card the host can use.</summary>
    public static GpuResidencyBudget? Compute(HardwareProfile hw, int? chosenPercent, long? legacyLimitBytes, long ramLimitBytes)
    {
        ArgumentNullException.ThrowIfNull(hw);
        var (_, total) = PerformanceModel.BestGpu(hw);
        if (total <= 0)
        {
            return null;
        }

        var unified = PerformanceModel.BestGpuProfile(hw) is { IsUnifiedMemory: true };
        var percent = ResolvePercent(chosenPercent, legacyLimitBytes, total);
        return new GpuResidencyBudget(total, percent, BytesFor(total, percent, unified, ramLimitBytes), unified, chosenPercent is not null);
    }
}

/// <summary>
/// One resident engine as the eviction logic sees it. <see cref="Evictable"/> is false for engines the pool may never
/// stop to make room (a device's second slot, models of other apps); <see cref="Pinned"/> marks a model kept loaded.
/// </summary>
public sealed record ResidentModel(
    string Slot,
    string? ModelId,
    long VramBytes,
    long RamBytes,
    DateTimeOffset LoadedSince,
    DateTimeOffset LastUsedAt,
    int ActiveRequests,
    bool Ready = true,
    bool Pinned = false,
    bool Evictable = true);

/// <summary>Deterministic least-recently-used eviction (docs/specs/host-multi-model.md 4.1 and 4.2). Pure functions.</summary>
public static class LruEviction
{
    /// <summary>
    /// The engines that may be stopped to make room for <paramref name="targetSlot"/>, least recently used first: ready,
    /// idle (no running request), not pinned, evictable and not the target itself. Ties go to the one loaded first, then
    /// to the slot key in ordinal order.
    /// </summary>
    public static IReadOnlyList<ResidentModel> Candidates(IEnumerable<ResidentModel> residents, string targetSlot)
    {
        ArgumentNullException.ThrowIfNull(residents);
        return residents
            .Where(e => !string.Equals(e.Slot, targetSlot, StringComparison.Ordinal)
                && e.Ready && e.ActiveRequests == 0 && !e.Pinned && e.Evictable)
            .OrderBy(e => e.LastUsedAt)
            .ThenBy(e => e.LoadedSince)
            .ThenBy(e => e.Slot, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The shortest least-recently-used prefix of the candidates that frees the deficits, or null when even all of them
    /// would not (then nothing should be stopped). On unified memory video and system memory are one pool, so freed
    /// bytes of either kind count against the sum of both deficits.
    /// </summary>
    public static IReadOnlyList<ResidentModel>? SelectForDeficit(
        IEnumerable<ResidentModel> residents, string targetSlot, long deficitVram, long deficitRam, bool unified)
    {
        var needVram = Math.Max(0, deficitVram);
        var needRam = Math.Max(0, deficitRam);
        if (needVram == 0 && needRam == 0)
        {
            return [];
        }

        var chosen = new List<ResidentModel>();
        long freedVram = 0, freedRam = 0;
        foreach (var e in Candidates(residents, targetSlot))
        {
            chosen.Add(e);
            freedVram += Math.Max(0, e.VramBytes);
            freedRam += Math.Max(0, e.RamBytes);
            var enough = unified
                ? freedVram + freedRam >= needVram + needRam
                : freedVram >= needVram && freedRam >= needRam;
            if (enough)
            {
                return chosen;
            }
        }

        return null;
    }

    /// <summary>
    /// The shortest least-recently-used prefix of the candidates after whose removal <paramref name="fitsWithout"/> says
    /// the target fits, or null when it does not fit even with every candidate gone (no-fit protection: nothing is
    /// stopped for a model larger than the whole budget). The predicate is a dry run and must not change anything.
    /// </summary>
    public static IReadOnlyList<ResidentModel>? SelectUntilFits(
        IEnumerable<ResidentModel> residents, string targetSlot, Func<IReadOnlyCollection<string>, bool> fitsWithout)
    {
        ArgumentNullException.ThrowIfNull(fitsWithout);
        var order = Candidates(residents, targetSlot);
        var ignored = new List<string>();
        for (var i = 0; i < order.Count; i++)
        {
            ignored.Add(order[i].Slot);
            if (fitsWithout(ignored.AsReadOnly()))
            {
                return order.Take(i + 1).ToList();
            }
        }

        return null;
    }
}

/// <summary>
/// Live residency bookkeeping of the host's own engines: when each slot was last used, how many requests run on it, and
/// the per-model safety margins learnt from out-of-memory starts. Memory only (reset on restart, ratified answer 4).
/// Thread-safe. Never stores prompts, replies or file paths.
/// </summary>
public sealed class ModelResidencyPool(TimeProvider time)
{
    /// <summary>Extra margin learnt from one out-of-memory start: 10% of the planned bytes, at least 512 MB.</summary>
    public const long MinOomMarginBytes = 512L << 20;

    /// <summary>Most margin one model can collect.</summary>
    public const long MaxOomMarginBytes = 8L << 30;

    private readonly ConcurrentDictionary<string, SlotUse> _slots = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _margins = new(StringComparer.Ordinal);
    private long _evictions;
    private long _oomRetries;

    public TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>Engines stopped by the pool to make room since start.</summary>
    public long Evictions => Interlocked.Read(ref _evictions);

    /// <summary>Loads retried after an out-of-memory start since start.</summary>
    public long OomRetries => Interlocked.Read(ref _oomRetries);

    /// <summary>Marks a slot used at <paramref name="at"/>, or now (a load finished, a request started or ended).</summary>
    public void Touch(string slot, DateTimeOffset? at = null) => Use(slot).LastUsedTicks = (at ?? Time.GetUtcNow()).UtcTicks;

    /// <summary>A request starts on <paramref name="slot"/>; dispose the result when it ends.</summary>
    public IDisposable BeginRequest(string slot)
    {
        var use = Use(slot);
        Interlocked.Increment(ref use.Active);
        use.LastUsedTicks = Time.GetUtcNow().UtcTicks;
        return new RequestScope(this, use);
    }

    /// <summary>Requests running on the slot now.</summary>
    public int ActiveRequests(string slot) => _slots.TryGetValue(slot, out var u) ? Math.Max(0, Volatile.Read(ref u.Active)) : 0;

    /// <summary>When the slot was last used, or null when never.</summary>
    public DateTimeOffset? LastUsed(string slot) =>
        _slots.TryGetValue(slot, out var u) && Interlocked.Read(ref u.LastUsedTicks) is var t and > 0
            ? new DateTimeOffset(t, TimeSpan.Zero)
            : null;

    /// <summary>Counts one eviction.</summary>
    public void RecordEviction() => Interlocked.Increment(ref _evictions);

    /// <summary>
    /// Records that <paramref name="modelId"/> failed to start for lack of memory although the planner said it fits:
    /// its margin grows by 10% of the planned bytes (at least 512 MB, capped at 8 GB). Returns the new margin.
    /// </summary>
    public long RecordOom(string modelId, long plannedBytes)
    {
        ArgumentNullException.ThrowIfNull(modelId);
        Interlocked.Increment(ref _oomRetries);
        var step = Math.Max(MinOomMarginBytes, Math.Max(0, plannedBytes) / 10);
        return _margins.AddOrUpdate(modelId, Math.Min(step, MaxOomMarginBytes), (_, old) => Math.Min(MaxOomMarginBytes, old + step));
    }

    /// <summary>The margin learnt for a model (0 when none).</summary>
    public long OomMargin(string? modelId) => modelId is not null && _margins.TryGetValue(modelId, out var m) ? m : 0;

    private SlotUse Use(string slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return _slots.GetOrAdd(slot, static _ => new SlotUse());
    }

    private sealed class SlotUse
    {
        public int Active;
        public long LastUsedTicks;
    }

    private sealed class RequestScope(ModelResidencyPool pool, SlotUse use) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                Interlocked.Decrement(ref use.Active);
                use.LastUsedTicks = pool.Time.GetUtcNow().UtcTicks;
            }
        }
    }
}
