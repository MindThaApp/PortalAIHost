using System.Globalization;
using System.Security.Cryptography;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Negotiation;

public sealed class ModelNegotiationOptions
{
    /// <summary>How long POST /host/models/negotiate waits for a load before answering "loading" (never more than max_wait_sec).</summary>
    public TimeSpan InitialWait { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long a negotiation that is not ready is kept.</summary>
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>How often the reaper ends expired leases (spec 3.3: 15 s).</summary>
    public TimeSpan ReaperInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Most negotiations kept at once; the oldest finished ones go first.</summary>
    public int MaxNegotiations { get; init; } = 512;

    /// <summary>
    /// (app id, device id or null): false once the app is paused or its access was revoked, or the device lost its
    /// grant. Checked on every sweep; such callers' leases end at once (spec 3.3). Null: every caller stays active.
    /// </summary>
    public Func<string, string?, bool>? CallerActive { get; init; }
}

/// <summary>
/// Capability-based model negotiation (docs/specs/model-negotiation.md, phase 1 in docs/design/model-negotiation-core.md):
/// matches a request against installed and catalogue models, loads installed models automatically, answers
/// needs-download / needs-consent for models that are not installed and downloads only after the user's consent (or the
/// opt-in setting), holds leases and applies the fairness rules. Never deletes a file; never records prompts or paths.
/// </summary>
public sealed class ModelNegotiationService : IDisposable
{
    private readonly INegotiationHost _host;
    private readonly TimeProvider _time;
    private readonly ModelResidencyPool? _pool;
    private readonly ModelNegotiationOptions _o;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Neg> _negs = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private long _sequence;

    public ModelNegotiationService(INegotiationHost host, TimeProvider? time = null, ModelResidencyPool? pool = null,
        ModelNegotiationOptions? options = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _time = time ?? TimeProvider.System;
        _pool = pool;
        _o = options ?? new ModelNegotiationOptions();
        Leases = new ModelLeaseTable(_time, pool);
        Consent = new ConsentTokens(_time);
    }

    public ModelLeaseTable Leases { get; }

    public ConsentTokens Consent { get; }

    /// <summary>Raised after a negotiation changed state (for the PC owner's views).</summary>
    public event Action? Changed;

    // ---- negotiate -----------------------------------------------------------------------------------

    /// <summary>POST /host/models/negotiate. Returns the HTTP status (200, or 202 while loading, queued or downloading).</summary>
    public async Task<(int Status, ModelNegotiateResponse Response)> NegotiateAsync(NegotiationCaller caller,
        ModelNegotiateRequest request, string? headerPriority, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        var normalized = NormalizedNegotiation.From(request, headerPriority);
        var state = _host.State(caller);
        var now = _time.GetUtcNow();
        var neg = new Neg
        {
            Id = "neg_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)),
            Caller = caller,
            AppName = state.AppName,
            Request = normalized,
            Rank = NegotiationFairness.RankOf(normalized.Priority, caller.IsRemote),
            CreatedAt = now,
            Sequence = Interlocked.Increment(ref _sequence),
            ExpiresAt = now + _o.Lifetime,
        };

        if (caller.IsRemote && DeviceCapabilityFor(normalized.Kind) is { } capability &&
            !Api.RouteCapabilities.DeviceAllows(state.DeniedCapabilities, capability))
        {
            throw new ApiException(ErrorCodes.CapabilityNotAllowed, $"This device may not use {capability} on this PC.");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Add(neg);
            if (caller.IsRemote && !state.RemoteGranted)
            {
                Refuse(neg, NegotiationRefusalReasons.RemoteNotGranted);
            }
            else if (state.AppPaused)
            {
                Refuse(neg, NegotiationRefusalReasons.AppPaused);
            }
            else
            {
                await DecideAsync(neg, state, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }

        // The first answer may wait a short while for a load that is almost done.
        if (neg.State == NegotiationStates.Loading && neg.Load is { } load)
        {
            var wait = TimeSpan.FromSeconds(Math.Min(normalized.MaxWaitSec, _o.InitialWait.TotalSeconds));
            if (wait > TimeSpan.Zero)
            {
                try
                {
                    await load.WaitAsync(wait, _time, ct).ConfigureAwait(false);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    // Answered below from the load's state.
                }
            }

            await AdvanceGuardedAsync(neg, ct).ConfigureAwait(false);
        }

        Changed?.Invoke();
        return Answer(neg);
    }

    /// <summary>GET /host/models/negotiate/{id}: moves the negotiation on (load finished, queue cleared, download done).</summary>
    public async Task<(int Status, ModelNegotiateResponse Response)> GetAsync(NegotiationCaller caller, string id, CancellationToken ct)
    {
        var neg = Find(caller, id);
        await AdvanceGuardedAsync(neg, ct).ConfigureAwait(false);
        return Answer(neg);
    }

    /// <summary>
    /// POST /host/models/negotiate/{id}/download: the user's answer. Starts the existing downloader only for an app on
    /// this PC, the exact model the negotiation offered, a fresh unused consent token bound to (negotiation, model, app)
    /// and, for a click-through licence, the user's acceptance. Every refusal starts nothing.
    /// </summary>
    public async Task<(int Status, ModelNegotiateResponse Response)> ConsentAsync(NegotiationCaller caller, string id,
        NegotiationDownloadRequest body, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(body);
        var neg = Find(caller, id);
        if (caller.IsRemote)
        {
            // Ratified answer 1: paired devices use installed models only; downloads are the PC owner's decision.
            throw new ApiException(ErrorCodes.AccessDenied, "Models can only be downloaded on the PC itself.");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var offer = neg.State switch
            {
                NegotiationStates.NeedsDownload => neg.Download,
                NegotiationStates.NeedsConsent => neg.ConsentOffer,
                _ => null,
            };
            if (offer is null || neg.Candidate is not { } candidate)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "This negotiation is not waiting for a download answer.");
            }

            if (!string.Equals(body.ModelId, offer.ModelId, StringComparison.Ordinal))
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "model_id must be the model this negotiation offered.", "model_id");
            }

            if (!body.UserConsented)
            {
                throw new ApiException(ErrorCodes.ConsentRequired, "The user did not agree to the download.", "user_consented");
            }

            if (offer.ClickThroughRequired && !body.LicenceAccepted)
            {
                throw new ApiException(ErrorCodes.ConsentRequired, "The user must accept this model's licence first.", "licence_accepted");
            }

            switch (Consent.Redeem(body.ConsentToken, neg.Id, offer.ModelId, caller.AppId, caller.DeviceId))
            {
                case ConsentCheck.Ok:
                    break;
                case ConsentCheck.Expired:
                    throw new ApiException(ErrorCodes.ConsentRequired, "The consent has expired. Negotiate again.", "consent_token");
                case ConsentCheck.Used:
                    throw new ApiException(ErrorCodes.InvalidRequest, "This consent was already used.", "consent_token");
                default:
                    throw new ApiException(ErrorCodes.InvalidRequest, "consent_token does not belong to this negotiation.", "consent_token");
            }

            // Disk and licence are checked again at start time (spec 4.1 step 4).
            var state = _host.State(caller);
            var inventory = await _host.InventoryAsync(caller, neg.Request.Kind, ct).ConfigureAwait(false);
            var fresh = inventory.Candidates.FirstOrDefault(c => c.ModelId == candidate.ModelId && c.Availability == CandidateAvailability.Catalogue);
            if (fresh is null || !fresh.Downloadable || (state.IsStoreBuild && !fresh.StoreAllowed))
            {
                Refuse(neg, fresh is null || !fresh.Downloadable ? NegotiationRefusalReasons.NoMatchingModel : NegotiationRefusalReasons.LicenceDisallowedInStore);
            }
            else if (DiskShortfall(fresh, inventory, state.Settings) is { } low)
            {
                Refuse(neg, NegotiationRefusalReasons.LowDisk, low);
            }
            else
            {
                await StartDownloadAsync(neg, fresh, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
        return Answer(neg);
    }

    /// <summary>DELETE /host/models/negotiate/{id}: cancels the negotiation, pauses a download it started and ends its lease.</summary>
    public async Task<(int Status, ModelNegotiateResponse Response)> CancelAsync(NegotiationCaller caller, string id, CancellationToken ct)
    {
        var neg = Find(caller, id);
        await CancelCoreAsync(neg, ct).ConfigureAwait(false);
        return Answer(neg);
    }

    // ---- leases ----------------------------------------------------------------------------------------

    public ModelLeaseInfo Heartbeat(NegotiationCaller caller, string leaseId) =>
        Leases.Heartbeat(leaseId, caller.AppId, caller.DeviceId)
        ?? throw new ApiException(ErrorCodes.NotFound, "Unknown or expired lease.");

    public void Release(NegotiationCaller caller, string leaseId)
    {
        if (!Leases.Release(leaseId, caller.AppId, caller.DeviceId))
        {
            throw new ApiException(ErrorCodes.NotFound, "Unknown or expired lease.");
        }

        Changed?.Invoke();
    }

    public ModelLeaseList ListLeases(NegotiationCaller caller) => new() { Leases = Leases.ListFor(caller.AppId, caller.DeviceId) };

    // ---- the PC owner (admin pipe) -----------------------------------------------------------------------

    public NegotiationSnapshot Snapshot()
    {
        lock (_lock)
        {
            return new NegotiationSnapshot
            {
                Negotiations = [.. _negs.Values.OrderBy(n => n.Sequence).Select(n => new NegotiationSummary
                {
                    NegotiationId = n.Id,
                    State = n.State,
                    AppId = n.Caller.AppId,
                    AppName = n.AppName,
                    DeviceId = n.Caller.DeviceId,
                    ModelId = n.Candidate?.ModelId,
                    DisplayName = n.Candidate?.DisplayName,
                    Kind = n.Request.Kind,
                    Priority = n.Request.Priority,
                    CreatedAt = n.CreatedAt,
                    BytesTotal = n.State == NegotiationStates.Downloading ? n.Candidate?.BytesTotal : null,
                    BytesDone = n.State == NegotiationStates.Downloading ? n.BytesDone : null,
                })],
            };
        }
    }

    /// <summary>The PC owner cancels an app's negotiation (and the download it started). False when unknown.</summary>
    public async Task<bool> CancelByOwnerAsync(string id, CancellationToken ct)
    {
        Neg? neg;
        lock (_lock)
        {
            _negs.TryGetValue(id, out neg);
        }

        if (neg is null)
        {
            return false;
        }

        await CancelCoreAsync(neg, ct).ConfigureAwait(false);
        return true;
    }

    public bool ForceReleaseLease(string leaseId)
    {
        var ended = Leases.ForceRelease(leaseId);
        if (ended)
        {
            Changed?.Invoke();
        }

        return ended;
    }

    /// <summary>An app was paused or its access revoked: its leases end now and its waiting negotiations are cancelled.</summary>
    public int OnAppStopped(string appId)
    {
        var ended = Leases.ExpireForApp(appId);
        lock (_lock)
        {
            foreach (var n in _negs.Values.Where(n => n.Caller.AppId == appId && n.State is NegotiationStates.Queued or NegotiationStates.Loading))
            {
                n.State = NegotiationStates.Cancelled;
                Consent.Revoke(n.Id);
            }
        }

        Changed?.Invoke();
        return ended;
    }

    /// <summary>A paired device was removed or lost its grant: its leases end now.</summary>
    public int OnDeviceStopped(string deviceId) => Leases.ExpireForDevice(deviceId);

    /// <summary>The PC owner unloaded a slot: the leases on it end (the owner's action wins).</summary>
    public int OnSlotUnloadedByOwner(string slot) => Leases.ExpireForSlot(slot);

    /// <summary>Ends expired leases, forgets old negotiations and consent tokens. Called by the reaper every 15 s.</summary>
    public void Sweep()
    {
        if (_o.CallerActive is { } active)
        {
            Leases.ExpireInactive(active);
        }

        Leases.Sweep();
        Consent.Sweep();
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            foreach (var n in _negs.Values.Where(n => now >= n.ExpiresAt && n.State != NegotiationStates.Downloading).ToList())
            {
                _negs.Remove(n.Id);
                Consent.Revoke(n.Id);
            }
        }
    }

    /// <summary>Runs <see cref="Sweep"/> every <see cref="ModelNegotiationOptions.ReaperInterval"/> until disposed.</summary>
    public Task RunReaperAsync() => Task.Run(async () =>
    {
        using var timer = new PeriodicTimer(_o.ReaperInterval, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                Sweep();
            }
        }
        catch (OperationCanceledException)
        {
        }
    });

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    // ---- decisions -------------------------------------------------------------------------------------

    private async Task DecideAsync(Neg neg, NegotiationHostState state, CancellationToken ct)
    {
        var inventory = await _host.InventoryAsync(neg.Caller, neg.Request.Kind, ct).ConfigureAwait(false);
        var outcome = NegotiationMatcher.Match(neg.Request, inventory.Candidates, new MatchPolicy
        {
            IsStoreBuild = state.IsStoreBuild,
            InstalledOnly = neg.Caller.IsRemote,
            AllowedModels = neg.Caller.IsRemote ? state.AllowedModels : null,
            CatalogueAvailable = inventory.CatalogueAvailable,
        });

        if (outcome.Selected is not { } chosen)
        {
            Refuse(neg, outcome.RefusalReason ?? NegotiationRefusalReasons.NoMatchingModel);
            return;
        }

        neg.Candidate = chosen;
        neg.Alternative = outcome.AlternativeInstalled;
        neg.MemoryImpact = Impact(chosen, inventory);
        neg.WouldUnload = chosen.Availability == CandidateAvailability.Resident ? [] : Preview(chosen, inventory, neg.Rank);

        if (chosen.IsLocal)
        {
            if (state.GamingPaused && chosen.Availability != CandidateAvailability.Resident)
            {
                Refuse(neg, NegotiationRefusalReasons.HostBusyGaming);
                return;
            }

            StartLoad(neg);
            await AdvanceAsync(neg, ct).ConfigureAwait(false);
            return;
        }

        // Not installed: the size and licence come from the signed list only.
        if (DiskShortfall(chosen, inventory, state.Settings) is { } low)
        {
            Refuse(neg, NegotiationRefusalReasons.LowDisk, low);
            return;
        }

        var offer = Offer(neg, chosen);
        if (chosen.ClickThroughRequired)
        {
            neg.ConsentOffer = offer; // never accepted automatically, whatever the setting says
            neg.State = NegotiationStates.NeedsConsent;
            return;
        }

        var settings = state.Settings;
        if (settings.AutoDownloadModels && !neg.Caller.IsRemote)
        {
            var cap = settings.MaxAutoDownloadBytes;
            if (cap is null || chosen.BytesTotal <= cap)
            {
                Consent.Revoke(neg.Id);
                await StartDownloadAsync(neg, chosen, ct).ConfigureAwait(false);
                return;
            }

            if (neg.Request.Priority == PriorityValues.Batch)
            {
                Refuse(neg, NegotiationRefusalReasons.ExceedsSizeCap); // nobody is there to answer a question
                return;
            }
        }

        neg.Download = offer;
        neg.State = NegotiationStates.NeedsDownload;
    }

    private void StartLoad(Neg neg)
    {
        var candidate = neg.Candidate!;
        neg.State = NegotiationStates.Loading;
        neg.LoadError = null;
        neg.Load = Task.Run(() => _host.LoadAsync(neg.Caller, candidate.ModelId, neg.Rank, _stop.Token));
    }

    private async Task AdvanceGuardedAsync(Neg neg, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await AdvanceAsync(neg, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Moves one negotiation on. The gate is held.</summary>
    private async Task AdvanceAsync(Neg neg, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        switch (neg.State)
        {
            case NegotiationStates.Loading when neg.Load is { IsCompleted: true } load:
                if (load.Status == TaskStatus.RanToCompletion)
                {
                    BecomeReady(neg, load.Result);
                }
                else if (load.Exception?.InnerException is ApiException { Code: ErrorCodes.ModelConflict or ErrorCodes.InsufficientMemory or ErrorCodes.ModelLoading })
                {
                    if (neg.Request.MaxWaitSec == 0)
                    {
                        var inventory = await _host.InventoryAsync(neg.Caller, neg.Request.Kind, ct).ConfigureAwait(false);
                        RefuseConflict(neg, inventory);
                    }
                    else
                    {
                        neg.State = NegotiationStates.Queued;
                        neg.QueueDeadline ??= neg.CreatedAt.AddSeconds(neg.Request.MaxWaitSec);
                    }
                }
                else
                {
                    neg.State = NegotiationStates.Failed;
                    neg.Refusal = RefusalFor(NegotiationRefusalReasons.LoadFailed);
                }

                break;

            case NegotiationStates.Queued:
                if (now >= neg.QueueDeadline)
                {
                    var inventory = await _host.InventoryAsync(neg.Caller, neg.Request.Kind, ct).ConfigureAwait(false);
                    RefuseConflict(neg, inventory);
                }
                else if (!YieldsToInteractive(neg))
                {
                    StartLoad(neg);
                }

                break;

            case NegotiationStates.Downloading when neg.Candidate is { } candidate:
                var status = await _host.DownloadStatusAsync(candidate.ModelId, ct).ConfigureAwait(false);
                if (status is { Installed: true })
                {
                    neg.Candidate = candidate with { Availability = CandidateAvailability.Installed };
                    StartLoad(neg);
                }
                else if (status is null || status.Failed)
                {
                    neg.State = NegotiationStates.Failed;
                    neg.Refusal = RefusalFor(NegotiationRefusalReasons.DownloadFailed);
                }
                else if (status.Stopped)
                {
                    neg.State = NegotiationStates.Cancelled;
                }
                else
                {
                    neg.BytesDone = status.BytesDone;
                }

                break;
        }
    }

    /// <summary>A batch negotiation waits while an interactive one for the same kind waits too (spec 3.1).</summary>
    private bool YieldsToInteractive(Neg neg)
    {
        if (neg.Rank < NegotiationFairness.BatchRank)
        {
            return false;
        }

        lock (_lock)
        {
            return _negs.Values.Any(n => n != neg && n.State == NegotiationStates.Queued && n.Request.Kind == neg.Request.Kind &&
                n.Rank < neg.Rank);
        }
    }

    private void BecomeReady(Neg neg, string slot)
    {
        neg.State = NegotiationStates.Ready;
        neg.Slot = slot;
        neg.Lease ??= Leases.Acquire(neg.Caller.AppId, neg.AppName, neg.Caller.DeviceId, neg.Candidate!.ModelId, slot,
            neg.Request.Priority, neg.Request.LeaseTtlSec);
        neg.ExpiresAt = neg.Lease.ExpiresAt > neg.ExpiresAt ? neg.Lease.ExpiresAt : neg.ExpiresAt;
    }

    private async Task StartDownloadAsync(Neg neg, NegotiationCandidate candidate, CancellationToken ct)
    {
        var before = await _host.DownloadStatusAsync(candidate.ModelId, ct).ConfigureAwait(false);
        try
        {
            await _host.StartDownloadAsync(candidate.ModelId, ct).ConfigureAwait(false);
        }
        catch (ApiException)
        {
            neg.State = NegotiationStates.Failed;
            neg.Refusal = RefusalFor(NegotiationRefusalReasons.DownloadFailed);
            return;
        }

        neg.StartedDownload = before is not { Active: true }; // an owner's own running download is never paused by an app
        neg.State = NegotiationStates.Downloading;
        neg.BytesDone = before?.BytesDone ?? 0;
        neg.Download = null;
        neg.ConsentOffer = null;
        neg.ExpiresAt = _time.GetUtcNow() + _o.Lifetime;
    }

    private async Task CancelCoreAsync(Neg neg, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (neg.State == NegotiationStates.Downloading && neg.StartedDownload && neg.Candidate is { } c)
            {
                await _host.PauseDownloadAsync(c.ModelId, ct).ConfigureAwait(false); // partial files kept; nothing deleted
            }

            if (neg.Lease is { } lease)
            {
                Leases.ForceRelease(lease.LeaseId);
            }

            neg.State = NegotiationStates.Cancelled;
            Consent.Revoke(neg.Id);
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
    }

    private void RefuseConflict(Neg neg, NegotiationInventory inventory)
    {
        var target = neg.Candidate?.Slot;
        var others = inventory.Residents.Where(r => r.Slot != target).ToList();
        var pinned = others.Where(r => r.Pinned && r.ModelId is not null).Select(r => r.ModelId!).ToList();
        var busy = others.Any(r => r.ActiveRequests > 0 || r.ActiveLeases > 0 || r.CooldownProtected);
        if (pinned.Count > 0 && !busy)
        {
            Refuse(neg, NegotiationRefusalReasons.PinnedConflict);
            neg.Refusal!.PinnedModels = pinned;
        }
        else
        {
            Refuse(neg, NegotiationRefusalReasons.ActiveLeaseConflict);
        }
    }

    // ---- answers ---------------------------------------------------------------------------------------

    private (int, ModelNegotiateResponse) Answer(Neg neg)
    {
        var lease = neg.Lease is { } l ? Leases.ListFor(neg.Caller.AppId, neg.Caller.DeviceId).FirstOrDefault(x => x.LeaseId == l.LeaseId) : null;
        var response = new ModelNegotiateResponse
        {
            NegotiationId = neg.Id,
            State = neg.State,
            Model = neg.Candidate is { } c ? ToModel(c) : null,
            EtaSec = neg.State switch
            {
                NegotiationStates.Loading => (int)Math.Ceiling(Math.Max(0, neg.Candidate?.EstimatedReadySec ?? 0)),
                NegotiationStates.Queued => (int)Math.Max(0, Math.Ceiling(((neg.QueueDeadline ?? _time.GetUtcNow()) - _time.GetUtcNow()).TotalSeconds)),
                _ => 0,
            },
            QueuePosition = neg.State == NegotiationStates.Queued ? QueuePosition(neg) : null,
            BytesDone = neg.State == NegotiationStates.Downloading ? neg.BytesDone : null,
            MemoryImpact = neg.MemoryImpact,
            WouldUnload = neg.State == NegotiationStates.Ready ? [] : neg.WouldUnload,
            Download = neg.State == NegotiationStates.NeedsDownload ? neg.Download : null,
            Consent = neg.State == NegotiationStates.NeedsConsent ? neg.ConsentOffer : null,
            AlternativeInstalled = neg.Alternative is { } a && neg.State is NegotiationStates.NeedsDownload or NegotiationStates.NeedsConsent
                or NegotiationStates.Refused
                ? new NegotiationAlternative { ModelId = a.ModelId, DisplayName = a.DisplayName, ContextTokens = a.ContextMax }
                : null,
            Lease = neg.State == NegotiationStates.Ready ? lease : null,
            Refusal = neg.Refusal,
            ExpiresAt = neg.ExpiresAt,
        };
        var status = neg.State is NegotiationStates.Loading or NegotiationStates.Queued or NegotiationStates.Downloading ? 202 : 200;
        return (status, response);
    }

    private int QueuePosition(Neg neg)
    {
        lock (_lock)
        {
            return 1 + _negs.Values.Count(n => n != neg && n.State == NegotiationStates.Queued && n.Request.Kind == neg.Request.Kind &&
                (n.Rank < neg.Rank || (n.Rank == neg.Rank && n.Sequence < neg.Sequence)));
        }
    }

    private static NegotiatedModel ToModel(NegotiationCandidate c) => new()
    {
        ModelId = c.ModelId,
        DisplayName = c.DisplayName,
        Kind = c.Kind,
        ContextTokens = c.ContextMax,
        Capabilities = [.. c.Capabilities.OrderBy(x => x, StringComparer.Ordinal)],
        EstimatedTps = c.TokensPerSecond is { } tps ? Math.Round(tps, 1) : null,
    };

    private NegotiationDownloadOffer Offer(Neg neg, NegotiationCandidate c)
    {
        var (token, expires) = Consent.Issue(neg.Id, c.ModelId, neg.Caller.AppId, neg.Caller.DeviceId);
        var size = SizeDisplay(c.BytesTotal);
        var licence = string.IsNullOrWhiteSpace(c.LicenceSpdx) ? null : c.LicenceSpdx;
        return new NegotiationDownloadOffer
        {
            ModelId = c.ModelId,
            DisplayName = c.DisplayName,
            BytesTotal = c.BytesTotal,
            SizeDisplay = size,
            LicenceSpdx = licence,
            LicenceUrl = string.IsNullOrWhiteSpace(c.LicenceUrl) ? null : c.LicenceUrl,
            CommercialOk = c.CommercialOk,
            ClickThroughRequired = c.ClickThroughRequired,
            SuggestedPrompt = c.ClickThroughRequired
                ? $"This needs {c.DisplayName} ({size}). Its licence{(licence is null ? "" : $" ({licence})")} must be accepted first. Read it and download?"
                : $"This needs {c.DisplayName} ({size}{(licence is null ? "" : ", " + licence)}). Download it?",
            ConsentToken = token,
            ConsentExpiresAt = expires,
        };
    }

    /// <summary>"19.0 GB" (binary gigabytes, one decimal, invariant culture).</summary>
    public static string SizeDisplay(long bytes) =>
        (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB";

    /// <summary>
    /// The disk rule of spec 4.3: size, the downloader's headroom (2 % + 2 GB) and the kept-free reserve must all fit.
    /// Null when the download fits (or the free space is unknown).
    /// </summary>
    public static NegotiationRefusal? DiskShortfall(NegotiationCandidate c, NegotiationInventory inventory, HostSettings settings)
    {
        if (inventory.FreeDiskBytes is not { } free)
        {
            return null;
        }

        var reserve = settings.MinFreeDiskBytes <= 0
            ? NegotiationDefaults.MinFreeDiskBytes
            : Math.Max(NegotiationDefaults.MinFreeDiskFloorBytes, settings.MinFreeDiskBytes);
        var remaining = Math.Max(0, c.BytesTotal);
        var needed = remaining + (long)(remaining * 0.02) + (2L << 30) + reserve;
        if (free >= needed)
        {
            return null;
        }

        return new NegotiationRefusal { FreeBytes = free, NeededBytes = needed, MinFreeBytes = reserve };
    }

    private static NegotiationMemoryImpact Impact(NegotiationCandidate c, NegotiationInventory inv)
    {
        var mem = Math.Max(0, c.MemoryBytes);
        if (c.Availability == CandidateAvailability.Resident)
        {
            var resident = inv.Residents.FirstOrDefault(r => r.Slot == c.Slot);
            return new NegotiationMemoryImpact
            {
                VramBytes = resident?.VramBytes ?? 0,
                RamBytes = resident?.RamBytes ?? 0,
                GpuBudgetPercentAfter = Percent(inv.VramPlannedBytes, inv.GpuBudgetBytes),
            };
        }

        var vram = inv.GpuBudgetBytes is { } budget ? Math.Min(mem, budget) : 0;
        return new NegotiationMemoryImpact
        {
            VramBytes = vram,
            RamBytes = mem - vram,
            GpuBudgetPercentAfter = Percent(inv.VramPlannedBytes + vram, inv.GpuBudgetBytes),
        };
    }

    private static int? Percent(long planned, long? budget) =>
        budget is > 0 ? (int)Math.Round(planned * 100.0 / budget.Value, MidpointRounding.AwayFromZero) : null;

    /// <summary>
    /// The engines the load may unload, least recently used first (an estimate: the runtime decides with its planner and
    /// never stops anything before a dry run says the model then fits).
    /// </summary>
    private List<NegotiationUnloadPreview> Preview(NegotiationCandidate c, NegotiationInventory inv, int rank)
    {
        var impact = Impact(c, inv);
        var deficitVram = inv.GpuBudgetBytes is { } budget ? inv.VramPlannedBytes + impact.VramBytes - budget : 0;
        var deficitRam = inv.RamLimitBytes is { } limit ? inv.RamPlannedBytes + impact.RamBytes - limit : 0;
        var now = _time.GetUtcNow();
        var residents = inv.Residents.Select(r => _pool?.HolderOf(r.Slot) is { } h
            ? r with { CooldownProtected = r.CooldownProtected || NegotiationFairness.IsCooldownProtected(h.Rank, h.Since, rank, now) }
            : r).ToList();
        var victims = LruEviction.SelectForDeficit(residents, targetSlot: "", deficitVram, deficitRam, unified: false) ?? [];
        var names = inv.Candidates.GroupBy(x => x.ModelId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().DisplayName, StringComparer.Ordinal);
        return [.. victims.Select(v => new NegotiationUnloadPreview
        {
            Slot = v.Slot,
            ModelId = v.ModelId,
            DisplayName = v.ModelId is { } id && names.TryGetValue(id, out var n) ? n : null,
            VramBytes = v.VramBytes,
            RamBytes = v.RamBytes,
        })];
    }

    private static string? DeviceCapabilityFor(string kind) => kind switch
    {
        ModelKinds.Chat => DeviceCapabilities.Chat,
        ModelKinds.Embedding => DeviceCapabilities.Embeddings,
        ModelKinds.Image => DeviceCapabilities.Images,
        ModelKinds.Video => DeviceCapabilities.Video,
        ModelKinds.Voice or ModelKinds.Transcription => DeviceCapabilities.Voice,
        _ => null,
    };

    private void Refuse(Neg neg, string reason, NegotiationRefusal? details = null)
    {
        neg.State = NegotiationStates.Refused;
        var refusal = RefusalFor(reason);
        if (details is not null)
        {
            refusal.FreeBytes = details.FreeBytes;
            refusal.NeededBytes = details.NeededBytes;
            refusal.MinFreeBytes = details.MinFreeBytes;
        }

        neg.Refusal = refusal;
        neg.Download = null;
        neg.ConsentOffer = null;
        Consent.Revoke(neg.Id);
    }

    /// <summary>Plain-language refusal text and next steps. Never names a path, a prompt or another app.</summary>
    public static NegotiationRefusal RefusalFor(string reason) => reason switch
    {
        NegotiationRefusalReasons.AppPaused => R(reason, "This app is paused in Portal AI Host."),
        NegotiationRefusalReasons.RemoteNotGranted => R(reason,
            "This device may not choose models on this PC. Ask the owner of the PC to turn on Model control."),
        NegotiationRefusalReasons.NeedsDownloadOnHost => R(reason,
            "The model this needs is not installed on the PC. Ask the owner of the PC to download it in Portal AI Host.",
            NegotiationSuggestedActions.AskOwnerToDownload),
        NegotiationRefusalReasons.NoMatchingModel => R(reason, "No model on this PC or in the model list meets these needs."),
        NegotiationRefusalReasons.LicenceDisallowedInStore => R(reason,
            "The models that meet these needs cannot be offered in this edition of Portal AI Host because of their licence."),
        NegotiationRefusalReasons.InsufficientMemory => R(reason, "The models that meet these needs are too large for this PC's memory."),
        NegotiationRefusalReasons.EngineMissing => R(reason, "The engine these models need is not installed."),
        NegotiationRefusalReasons.OfflineCatalogueUnavailable => R(reason,
            "No installed model meets these needs and the model list is unavailable."),
        NegotiationRefusalReasons.HostBusyGaming => R(reason, "The PC is busy with a game right now.", NegotiationSuggestedActions.RetryLater),
        NegotiationRefusalReasons.LowDisk => R(reason,
            "There is not enough free disk space for this download. Portal AI Host never removes models by itself.",
            NegotiationSuggestedActions.OpenModelsToRemove),
        NegotiationRefusalReasons.ActiveLeaseConflict => R(reason,
            "Other work is using the memory this model needs. Try again shortly.", NegotiationSuggestedActions.RetryLater),
        NegotiationRefusalReasons.PinnedConflict => R(reason,
            "Models kept loaded in Portal AI Host hold the memory this model needs.", NegotiationSuggestedActions.UnloadModels),
        NegotiationRefusalReasons.ExceedsSizeCap => R(reason, "This model is larger than the automatic download limit."),
        NegotiationRefusalReasons.DownloadFailed => R(reason, "The download stopped.", NegotiationSuggestedActions.RetryLater),
        _ => R(NegotiationRefusalReasons.LoadFailed, "The model could not be loaded.", NegotiationSuggestedActions.RetryLater),
    };

    private static NegotiationRefusal R(string reason, string message, params string[] actions) =>
        new() { Reason = reason, Message = message, SuggestedActions = [.. actions] };

    // ---- bookkeeping -------------------------------------------------------------------------------------

    private void Add(Neg neg)
    {
        lock (_lock)
        {
            if (_negs.Count >= _o.MaxNegotiations)
            {
                foreach (var old in _negs.Values.Where(n => n.State is not (NegotiationStates.Downloading or NegotiationStates.Loading))
                    .OrderBy(n => n.Sequence).Take(_negs.Count - _o.MaxNegotiations + 1).ToList())
                {
                    _negs.Remove(old.Id);
                    Consent.Revoke(old.Id);
                }
            }

            _negs[neg.Id] = neg;
        }
    }

    /// <summary>The caller's own negotiation. Another app's (or device's) id reads as unknown.</summary>
    private Neg Find(NegotiationCaller caller, string id)
    {
        lock (_lock)
        {
            if (_negs.TryGetValue(id, out var neg) && neg.Caller == caller)
            {
                return neg;
            }
        }

        throw new ApiException(ErrorCodes.NotFound, "Unknown or expired negotiation.");
    }

    private sealed class Neg
    {
        public required string Id { get; init; }
        public required NegotiationCaller Caller { get; init; }
        public string? AppName { get; init; }
        public required NormalizedNegotiation Request { get; init; }
        public int Rank { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public long Sequence { get; init; }
        public DateTimeOffset ExpiresAt { get; set; }
        public string State { get; set; } = NegotiationStates.Refused;
        public NegotiationCandidate? Candidate { get; set; }
        public NegotiationCandidate? Alternative { get; set; }
        public NegotiationMemoryImpact? MemoryImpact { get; set; }
        public List<NegotiationUnloadPreview> WouldUnload { get; set; } = [];
        public NegotiationDownloadOffer? Download { get; set; }
        public NegotiationDownloadOffer? ConsentOffer { get; set; }
        public NegotiationRefusal? Refusal { get; set; }
        public ModelLeaseInfo? Lease { get; set; }
        public Task<string>? Load { get; set; }
        public Exception? LoadError { get; set; }
        public string? Slot { get; set; }
        public DateTimeOffset? QueueDeadline { get; set; }
        public bool StartedDownload { get; set; }
        public long BytesDone { get; set; }
    }
}
