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
    bool Evictable = true,
    int ActiveLeases = 0,
    bool CooldownProtected = false);

/// <summary>Deterministic least-recently-used eviction (docs/specs/host-multi-model.md 4.1 and 4.2). Pure functions.</summary>
public static class LruEviction
{
    /// <summary>
    /// The engines that may be stopped to make room for <paramref name="targetSlot"/>, least recently used first: ready,
    /// idle (no running request), not pinned, evictable, not held by an app's model lease, not inside the swap cooldown
    /// against this requester (docs/specs/model-negotiation.md 3.2) and not the target itself. Ties go to the one loaded
    /// first, then to the slot key in ordinal order.
    /// </summary>
    public static IReadOnlyList<ResidentModel> Candidates(IEnumerable<ResidentModel> residents, string targetSlot)
    {
        ArgumentNullException.ThrowIfNull(residents);
        return residents
            .Where(e => !string.Equals(e.Slot, targetSlot, StringComparison.Ordinal)
                && e.Ready && e.ActiveRequests == 0 && !e.Pinned && e.Evictable && e.ActiveLeases == 0 && !e.CooldownProtected)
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

    /// <summary>Default sliding window over which repeated evictions indicate pool thrashing.</summary>
    public static readonly TimeSpan DefaultThrashWindow = TimeSpan.FromMinutes(5);

    /// <summary>Minimum evictions within the thrash window to report thrashing.</summary>
    public const int DefaultThrashThreshold = 3;

    private readonly ConcurrentDictionary<string, SlotUse> _slots = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _margins = new(StringComparer.Ordinal);
    private readonly object _evictionGate = new();
    private readonly Queue<long> _recentEvictionTicks = new();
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

    /// <summary>Counts one eviction and records its timestamp for thrash detection.</summary>
    public void RecordEviction()
    {
        Interlocked.Increment(ref _evictions);
        var now = Time.GetUtcNow().UtcTicks;
        var cutoff = now - DefaultThrashWindow.Ticks;
        lock (_evictionGate)
        {
            _recentEvictionTicks.Enqueue(now);
            while (_recentEvictionTicks.Count > 0 && _recentEvictionTicks.Peek() < cutoff)
            {
                _recentEvictionTicks.Dequeue();
            }
        }
    }

    /// <summary>Number of pool evictions recorded within <paramref name="window"/> (default 5 minutes).</summary>
    public int RecentEvictions(TimeSpan? window = null)
    {
        var span = window ?? DefaultThrashWindow;
        if (span <= TimeSpan.Zero)
        {
            return 0;
        }

        var now = Time.GetUtcNow().UtcTicks;
        var cutoff = now - span.Ticks;
        var pruneCutoff = now - DefaultThrashWindow.Ticks;
        lock (_evictionGate)
        {
            while (_recentEvictionTicks.Count > 0 && _recentEvictionTicks.Peek() < pruneCutoff)
            {
                _recentEvictionTicks.Dequeue();
            }

            if (span >= DefaultThrashWindow)
            {
                return _recentEvictionTicks.Count;
            }

            var count = 0;
            foreach (var tick in _recentEvictionTicks)
            {
                if (tick >= cutoff)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>True when at least <paramref name="threshold"/> evictions happened within <paramref name="window"/>.</summary>
    public bool IsThrashing(TimeSpan? window = null, int threshold = DefaultThrashThreshold) =>
        threshold > 0 && RecentEvictions(window) >= threshold;

    /// <summary>Pins or unpins <paramref name="slot"/> so LRU eviction skips it while pinned.</summary>
    public void SetPinned(string slot, bool pinned) => Volatile.Write(ref Use(slot).Pinned, pinned);

    /// <summary>True when <paramref name="slot"/> is explicitly pinned in the pool.</summary>
    public bool IsPinned(string slot) => _slots.TryGetValue(slot, out var u) && Volatile.Read(ref u.Pinned);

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

    // ---- model leases and the swap cooldown (docs/specs/model-negotiation.md 3.2, 3.3) -----------------------------

    /// <summary>An app's model lease starts on <paramref name="slot"/>; dispose the result when the lease ends or expires.</summary>
    public IDisposable HoldLease(string slot)
    {
        var use = Use(slot);
        Interlocked.Increment(ref use.Leases);
        return new LeaseScope(this, use);
    }

    /// <summary>Model leases held on the slot now.</summary>
    public int ActiveLeases(string slot) => _slots.TryGetValue(slot, out var u) ? Math.Max(0, Volatile.Read(ref u.Leases)) : 0;

    /// <summary>
    /// True while a lease holds the slot, and for <paramref name="idle"/> after the last lease ended: the idle unload
    /// countdown starts again when the last lease ends (spec 3.3).
    /// </summary>
    public bool HeldByLease(string slot, TimeSpan idle)
    {
        if (!_slots.TryGetValue(slot, out var u))
        {
            return false;
        }

        if (Volatile.Read(ref u.Leases) > 0)
        {
            return true;
        }

        var ended = Interlocked.Read(ref u.LeaseEndedTicks);
        return ended > 0 && Time.GetUtcNow().UtcTicks - ended < idle.Ticks;
    }

    /// <summary>Records that a negotiation loaded the slot for a caller of this rank (see <c>NegotiationFairness</c>).</summary>
    public void MarkLoadedFor(string slot, int rank, DateTimeOffset? at = null)
    {
        var use = Use(slot);
        lock (use)
        {
            use.HolderRank = rank;
            use.HolderSince = at ?? Time.GetUtcNow();
        }
    }

    /// <summary>
    /// The PC owner picked or loaded the model in <paramref name="slot"/> in the host window: starts the swap cooldown
    /// against it, so an app's negotiated load cannot evict it for <c>NegotiationFairness.SwapCooldown</c>. Only the
    /// owner's own (first) slots are marked; a second slot is the apps' and devices' space.
    /// </summary>
    public void MarkOwnerChoice(string slot, DateTimeOffset? at = null)
    {
        if (!Portal.AiHost.Contracts.ModelSlots.IsSecond(slot))
        {
            MarkLoadedFor(slot, Negotiation.NegotiationFairness.OwnerRank, at);
        }
    }

    /// <summary>The rank and time of the negotiation that last loaded the slot, or null when it was loaded otherwise.</summary>
    public (int Rank, DateTimeOffset Since)? HolderOf(string slot)
    {
        if (!_slots.TryGetValue(slot, out var u))
        {
            return null;
        }

        lock (u)
        {
            return u.HolderRank is { } r ? (r, u.HolderSince) : null;
        }
    }

    /// <summary>Forgets who loaded the slot (its engine stopped or another model took it over).</summary>
    public void ClearHolder(string slot)
    {
        if (_slots.TryGetValue(slot, out var u))
        {
            lock (u)
            {
                u.HolderRank = null;
            }
        }
    }

    /// <summary>
    /// While a negotiation loads <paramref name="slot"/>, the rank it loads for. Eviction for that load respects the swap
    /// cooldown against it; any other load (the PC owner's, an app's plain request) is not limited by the cooldown.
    /// </summary>
    public void SetLoadRequester(string slot, int? rank)
    {
        var use = Use(slot);
        lock (use)
        {
            use.RequesterRank = rank;
        }
    }

    /// <summary>The rank a negotiation is loading the slot for now, or null.</summary>
    public int? LoadRequester(string slot)
    {
        if (!_slots.TryGetValue(slot, out var u))
        {
            return null;
        }

        lock (u)
        {
            return u.RequesterRank;
        }
    }

    private SlotUse Use(string slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return _slots.GetOrAdd(slot, static _ => new SlotUse());
    }

    private sealed class SlotUse
    {
        public int Active;
        public long LastUsedTicks;
        public int Leases;
        public long LeaseEndedTicks;
        public int? HolderRank;
        public DateTimeOffset HolderSince;
        public int? RequesterRank;
        public bool Pinned;
    }

    private sealed class LeaseScope(ModelResidencyPool pool, SlotUse use) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                Interlocked.Decrement(ref use.Leases);
                var now = pool.Time.GetUtcNow().UtcTicks;
                Interlocked.Exchange(ref use.LeaseEndedTicks, now);
                use.LastUsedTicks = now;
            }
        }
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
