using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Planning;

namespace Portal.AiHost.Core.Runtime;

/// <summary>
/// Multi-model residency pool, phase 1 (docs/specs/host-multi-model.md, docs/design/multi-model-pool-core.md): the GPU
/// budget, the resident-model list, least-recently-used eviction of idle engines this host loaded, and unload by model.
/// Eviction stops engine processes only; model files are never touched. Engines of other apps ("Works with") are not in
/// the supervisor set and are never stopped here.
/// </summary>
public sealed partial class AiHostRuntime
{
    private readonly ModelResidencyPool _pool;

    /// <summary>Usage bookkeeping of the pool (last use, running requests, learnt out-of-memory margins).</summary>
    public ModelResidencyPool Residency => _pool;

    /// <summary>The GPU budget of this PC under the saved settings, or null without hardware or a usable graphics card.</summary>
    public GpuResidencyBudget? CurrentGpuBudget(HardwareProfile? hw = null)
    {
        hw ??= _hardwareProfile;
        if (hw is null)
        {
            return null;
        }

        var settings = _o.Settings?.Invoke();
        return GpuResidencyBudget.Compute(hw, settings?.GpuMemoryBudgetPercent, settings?.GpuMemoryLimitBytes, RamLimitBytes(hw.RamBytes));
    }

    /// <summary>Bytes a budget percent gives on this PC (0 while the hardware is unknown or without a graphics card).</summary>
    public long GpuBudgetBytesFor(int percent)
    {
        var hw = _hardwareProfile;
        if (hw is null)
        {
            return 0;
        }

        var (_, total) = PerformanceModel.BestGpu(hw);
        var unified = PerformanceModel.BestGpuProfile(hw) is { IsUnifiedMemory: true };
        return GpuResidencyBudget.BytesFor(total, percent, unified, RamLimitBytes(hw.RamBytes));
    }

    /// <summary>The models resident now: every engine slot that is loading, ready or stopping, then a running generation job.</summary>
    public List<ResidentModelInfo> BuildLoadedModels()
    {
        var list = new List<ResidentModelInfo>();
        foreach (var (slot, ks) in _kinds.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var sup = Supervisor(slot);
            var plan = ks.Reserved ?? (sup?.State is EngineState.Stopped or EngineState.Failed or null ? null : ks.LastPlan);
            var state = sup?.State;
            if (state is null or EngineState.Stopped or EngineState.Failed && ks.Reserved is null)
            {
                continue;
            }

            var active = _pool.ActiveRequests(slot);
            var loading = ks.Reserved is not null || state is EngineState.Starting or EngineState.Loading;
            var current = sup?.Current;
            var model = GetActive(slot);
            list.Add(new ResidentModelInfo
            {
                Slot = slot,
                ModelId = current?.ModelId ?? model?.ModelId,
                DisplayName = current?.DisplayName ?? model?.DisplayName,
                Kind = ModelSlots.KindOf(slot),
                State = state == EngineState.Stopping ? LoadedModelStates.Stopping
                    : loading ? LoadedModelStates.Loading
                    : active > 0 ? LoadedModelStates.Busy
                    : LoadedModelStates.Ready,
                VramBytes = plan?.GpuBytes ?? 0,
                RamBytes = plan?.CpuBytes ?? 0,
                LoadedSince = loading ? null : ks.LoadedSince,
                LastUsedAt = loading ? null : LastUsedOf(slot, ks),
                ActiveRequests = active,
                Pinned = KeptLoaded(slot),
            });
        }

        foreach (var (plan, modelId) in _generationReserved.Values)
        {
            list.Add(new ResidentModelInfo
            {
                Slot = GenerationSlot,
                ModelId = modelId,
                Kind = GenerationSlot,
                State = LoadedModelStates.Busy,
                VramBytes = plan.GpuBytes,
                RamBytes = plan.CpuBytes,
                ActiveRequests = 1,
            });
        }

        return list;
    }

    /// <summary>GET /host/models/loaded and the pipe's models.residency.</summary>
    public ResidencyStatus BuildResidency(HardwareProfile? hw = null)
    {
        hw ??= _hardwareProfile;
        var loaded = BuildLoadedModels();
        var budget = CurrentGpuBudget(hw);
        long ramPlanned = _leases.ReservedBytes;
        long vramPlanned = 0;
        foreach (var m in loaded)
        {
            ramPlanned += m.RamBytes;
            vramPlanned += m.VramBytes;
        }

        return new ResidencyStatus
        {
            GpuBudgetPercent = budget?.Percent,
            VramBudgetBytes = budget?.BudgetBytes,
            VramEffectiveTotalBytes = budget?.EffectiveTotalBytes,
            VramPlannedBytes = vramPlanned,
            RamLimitBytes = hw is null ? 0 : RamLimitBytes(hw.RamBytes),
            RamPlannedBytes = ramPlanned,
            IsUnifiedMemory = budget?.IsUnified ?? false,
            GpuBudgetEnforced = budget?.Explicit ?? false,
            RecentEvictions = _pool.RecentEvictions(),
            IsThrashing = _pool.IsThrashing(),
            LoadedModels = loaded,
        };
    }

    private Task LoadedModelsAsync(ApiContext ctx) =>
        ctx.WriteJsonAsync(200, BuildResidency(), AiHostJsonContext.Default.ResidencyStatus);

    /// <summary>
    /// Unloads one resident model, by slot or by model id (admin pipe models.unload). Stops the engine process only; model
    /// files are never touched. A model with running requests is refused with model_conflict unless
    /// <paramref name="force"/>. Returns the slot that was unloaded.
    /// </summary>
    public async Task<string> UnloadModelAsync(string? slot, string? modelId, bool force, CancellationToken ct)
    {
        var target = !string.IsNullOrWhiteSpace(slot)
            ? (_kinds.ContainsKey(slot) ? slot : null)
            : BuildLoadedModels().FirstOrDefault(m => m.Slot != GenerationSlot &&
                string.Equals(m.ModelId, modelId, StringComparison.Ordinal))?.Slot;
        if (target is null || Supervisor(target) is not { } sup || sup.State is EngineState.Stopped && _kinds[target].Reserved is null)
        {
            throw new ApiException(ErrorCodes.NotFound, "That model is not loaded.");
        }

        if (!force && _pool.ActiveRequests(target) > 0)
        {
            throw new ApiException(ErrorCodes.ModelConflict, "The model is answering a request now. Try again when it is done.");
        }

        await UnloadAsync(target, ct).ConfigureAwait(false);
        return target;
    }

    /// <summary>
    /// After a lower GPU budget: stops idle engines, least recently used first, until the planned video memory fits
    /// <paramref name="budgetBytes"/> or no idle engine is left. Busy, kept-loaded and device engines stay. Returns the
    /// model ids that were stopped.
    /// </summary>
    public async Task<IReadOnlyList<string>> EnforceGpuBudgetAsync(long budgetBytes, CancellationToken ct)
    {
        var evicted = new List<string>();
        if (budgetBytes <= 0)
        {
            return evicted;
        }

        await _placeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var planned = BuildLoadedModels().Sum(m => m.VramBytes);
            var deficit = planned - budgetBytes;
            foreach (var victim in LruEviction.Candidates(ResidentsForEviction(), targetSlot: ""))
            {
                if (deficit <= 0)
                {
                    break;
                }

                if (victim.VramBytes <= 0)
                {
                    continue; // stopping an engine that holds no video memory frees nothing here
                }

                if (await StopForEvictionAsync(victim, "gpu budget", ct).ConfigureAwait(false))
                {
                    deficit -= victim.VramBytes;
                    if (victim.ModelId is { } id)
                    {
                        evicted.Add(id);
                    }
                }
            }
        }
        finally
        {
            _placeGate.Release();
        }

        return evicted;
    }

    /// <summary>The engines this host loaded, as the eviction logic sees them (for the negotiation's unload preview).</summary>
    public IReadOnlyList<ResidentModel> ResidentsSnapshot() => ResidentsForEviction();

    /// <summary>
    /// The engines this host loaded, as the eviction logic sees them. A device's second slot is never evictable: once
    /// stopped, its model is gone for that device (it is only replaced by the owner's own load, see LoadCoreAsync).
    /// </summary>
    private List<ResidentModel> ResidentsForEviction(string? forSlot = null)
    {
        // A negotiated load respects the swap cooldown of models other negotiations loaded (model-negotiation.md 3.2).
        var requester = forSlot is null ? null : _pool.LoadRequester(forSlot);
        var now = _pool.Time.GetUtcNow();
        var list = new List<ResidentModel>();
        foreach (var (slot, ks) in _kinds)
        {
            if (Supervisor(slot) is not { } sup || sup.State is EngineState.Stopped or EngineState.Failed || ks.LastPlan is not { } plan)
            {
                continue;
            }

            var loadedSince = ks.LoadedSince ?? DateTimeOffset.MinValue;
            list.Add(new ResidentModel(
                slot,
                sup.Current?.ModelId ?? GetActive(slot)?.ModelId,
                plan.GpuBytes,
                plan.CpuBytes,
                loadedSince,
                LastUsedOf(slot, ks) ?? loadedSince,
                _pool.ActiveRequests(slot),
                Ready: sup.State == EngineState.Ready && ks.Reserved is null && ks.Load is null or { IsCompleted: true },
                Pinned: KeptLoaded(slot),
                // A device's second model is never evicted; one an app on this PC negotiated there (no device claim) is.
                Evictable: !ModelSlots.IsSecond(slot) || (_pool.HolderOf(slot) is not null && HasDeviceClaim?.Invoke(slot) != true),
                ActiveLeases: _pool.ActiveLeases(slot),
                CooldownProtected: _pool.HolderOf(slot) is { } holder &&
                    Negotiation.NegotiationFairness.IsCooldownProtected(holder.Rank, holder.Since, requester, now)));
        }

        return list;
    }

    /// <summary>
    /// The placement gate is held. Finds the shortest least-recently-used set of idle engines after whose stop the model
    /// fits (dry run), stops them and returns the new decision; null when no such set exists (nothing is stopped).
    /// </summary>
    private async Task<(Placement Placement, PlanResult? Plan)?> EvictLruForAsync(string kind, ActiveModel model, CancellationToken ct)
    {
        var residents = ResidentsForEviction(kind);
        if (LruEviction.Candidates(residents, kind).Count == 0)
        {
            return null;
        }

        (Placement Placement, PlanResult? Plan)? dryRun = null;
        var victims = await SelectUntilFitsAsync(residents, kind, async ignore =>
        {
            try
            {
                dryRun = await DecidePlacementIgnoringAsync(model, ignore, ct).ConfigureAwait(false);
                return true;
            }
            catch (ApiException ex) when (ex.Code == ErrorCodes.InsufficientMemory)
            {
                return false;
            }
        }).ConfigureAwait(false);
        if (victims is null || dryRun is null)
        {
            _o.EngineLog?.Invoke("pool", $"no-evict target={model.ModelId} reason=does_not_fit_even_alone");
            return null;
        }

        // A request may have started on a victim since the snapshot: then stop nothing and keep the refusal.
        if (victims.Any(v => _pool.ActiveRequests(v.Slot) > 0 || _pool.ActiveLeases(v.Slot) > 0 || Supervisor(v.Slot)?.State != EngineState.Ready))
        {
            return null;
        }

        foreach (var victim in victims)
        {
            await StopForEvictionAsync(victim, $"for {model.ModelId}", ct).ConfigureAwait(false);
        }

        return dryRun;
    }

    /// <summary>The async twin of <see cref="LruEviction.SelectUntilFits"/> (the dry run awaits the hardware probe).</summary>
    private static async Task<IReadOnlyList<ResidentModel>?> SelectUntilFitsAsync(
        IReadOnlyList<ResidentModel> residents, string targetSlot, Func<IReadOnlyCollection<string>, Task<bool>> fitsWithout)
    {
        var order = LruEviction.Candidates(residents, targetSlot);
        var ignored = new List<string>();
        for (var i = 0; i < order.Count; i++)
        {
            ignored.Add(order[i].Slot);
            if (await fitsWithout(ignored.ToArray()).ConfigureAwait(false))
            {
                return order.Take(i + 1).ToList();
            }
        }

        return null;
    }

    /// <summary>
    /// The placement gate is held. A model that ran out of memory before gets its learnt margin: when the planned
    /// memory plus the margin would pass the RAM limit (or the GPU budget), idle engines are stopped first, least
    /// recently used first, but only when that covers the whole shortfall.
    /// </summary>
    private async Task MakeRoomForMarginAsync(string kind, ActiveModel model, PlanResult plan, CancellationToken ct)
    {
        var margin = _pool.OomMargin(model.ModelId);
        if (margin <= 0 || _hardwareProfile is not { } hw)
        {
            return;
        }

        var committed = CommittedExcept(kind);
        var ramShort = committed.RamBytes + plan.CpuBytes + margin - RamLimitBytes(hw.RamBytes);
        var budget = CurrentGpuBudget(hw);
        var vramShort = budget is null || plan.GpuBytes <= 0 ? 0 : committed.VramFor(0) + plan.GpuBytes + margin - budget.BudgetBytes;
        if (ramShort <= 0 && vramShort <= 0)
        {
            return;
        }

        var victims = LruEviction.SelectForDeficit(ResidentsForEviction(kind), kind, vramShort, ramShort, budget?.IsUnified ?? false);
        foreach (var victim in victims ?? [])
        {
            await StopForEvictionAsync(victim, $"margin for {model.ModelId}", ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// After an out-of-memory start: records the margin and stops the least recently used idle engine. False when there
    /// is none (the caller then keeps the original error).
    /// </summary>
    private async Task<bool> EvictOneAfterOomAsync(string kind, ActiveModel model, PlanResult? plan, CancellationToken ct)
    {
        _pool.RecordOom(model.ModelId, (plan?.GpuBytes ?? 0) + (plan?.CpuBytes ?? 0));
        await _placeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var victim = LruEviction.Candidates(ResidentsForEviction(kind), kind).FirstOrDefault();
            return victim is not null && await StopForEvictionAsync(victim, $"after out of memory for {model.ModelId}", ct).ConfigureAwait(false);
        }
        finally
        {
            _placeGate.Release();
        }
    }

    /// <summary>Stops one engine for the pool (engine process only; files untouched). False when it became busy meanwhile.</summary>
    private async Task<bool> StopForEvictionAsync(ResidentModel victim, string reason, CancellationToken ct)
    {
        if (Supervisor(victim.Slot) is not { } sup || _pool.ActiveRequests(victim.Slot) > 0 || _pool.ActiveLeases(victim.Slot) > 0)
        {
            return false;
        }

        _o.EngineLog?.Invoke("pool",
            $"evict lru {victim.Slot} ({victim.ModelId}): freed {Gb(victim.VramBytes)} GB VRAM / {Gb(victim.RamBytes)} GB RAM {reason}");
        await sup.StopAsync(ct).ConfigureAwait(false); // engine stop only: model files are never touched
        if (_kinds.TryGetValue(victim.Slot, out var ks) && sup.TeardownStalled)
        {
            ks.TeardownStalled = true;
            ks.LastFailureCode = ErrorCodes.EngineError;
            ks.LastFailureReason = EngineMessages.StalledTeardown;
            ks.LastFailureDetails = sup.LastErrorDetails ?? EngineMessages.StalledTeardown;
        }

        _pool.RecordEviction();
        _pool.ClearHolder(victim.Slot);
        Interlocked.Increment(ref _revision);
        return true;
    }

    private DateTimeOffset? LastUsedOf(string slot, KindState ks)
    {
        var used = _pool.LastUsed(slot);
        return used is { } u && (ks.LoadedSince is not { } since || u >= since) ? u : ks.LoadedSince;
    }

    private bool KeptLoaded(string slot) => _o.IdlePolicy?.Invoke(slot) is { KeepLoaded: true } || _pool.IsPinned(slot);

    /// <summary>Takes a queue slot and counts the request as running on its engine slot until the lease ends.</summary>
    private async Task<ISchedulerLease> AcquireTrackedAsync(SchedulingRequest request, IProgress<QueueEvent>? progress, CancellationToken ct)
    {
        var lease = await _o.Scheduler.AcquireAsync(request, progress, ct).ConfigureAwait(false);
        return new TrackedLease(lease, _pool.BeginRequest(request.Kind));
    }

    private sealed class TrackedLease(ISchedulerLease inner, IDisposable use) : ISchedulerLease
    {
        public TimeSpan QueueWait => inner.QueueWait;

        public async ValueTask DisposeAsync()
        {
            try
            {
                await inner.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                use.Dispose();
            }
        }
    }
}
