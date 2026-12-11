using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Negotiation;

/// <summary>Where a candidate model is now (spec 2.2, step 4).</summary>
public enum CandidateAvailability
{
    /// <summary>Loaded and ready in an engine slot.</summary>
    Resident = 0,

    /// <summary>Complete on disk.</summary>
    Installed = 1,

    /// <summary>In the signed model list, not installed.</summary>
    Catalogue = 2,
}

/// <summary>
/// One model the matcher may choose, read from the store, the signed list and the residency pool. Pure data: no paths,
/// no prompt text.
/// </summary>
public sealed record NegotiationCandidate
{
    public required string ModelId { get; init; }
    public required string DisplayName { get; init; }
    public required string Kind { get; init; }
    public required CandidateAvailability Availability { get; init; }

    /// <summary>Quality score of the signed list (0 when unknown).</summary>
    public double Quality { get; init; }

    /// <summary>Largest context in tokens (0 when unknown: then any min_context fails).</summary>
    public int ContextMax { get; init; }

    /// <summary>Capability flags (<see cref="NegotiationNeeds"/>).</summary>
    public IReadOnlyCollection<string> Capabilities { get; init; } = [];

    /// <summary>True when the model fits this PC's memory even with every idle model unloaded.</summary>
    public bool FitsHardware { get; init; } = true;

    /// <summary>Estimated tokens per second on this PC, or null.</summary>
    public double? TokensPerSecond { get; init; }

    /// <summary>Estimated seconds until ready from now (load time; 0 when resident).</summary>
    public double EstimatedReadySec { get; init; }

    /// <summary>True when loading it needs other models unloaded first.</summary>
    public bool NeedsEviction { get; init; }

    public long BytesTotal { get; init; }

    /// <summary>Memory the model needs once loaded (estimate; 0 when unknown).</summary>
    public long MemoryBytes { get; init; }

    /// <summary>The slot it is loaded in, for resident candidates.</summary>
    public string? Slot { get; init; }

    public string? LicenceSpdx { get; init; }
    public string? LicenceUrl { get; init; }
    public bool CommercialOk { get; init; }

    /// <summary>Commercial use allowed and an SPDX id given: may be offered by a Store build.</summary>
    public bool StoreAllowed { get; init; }

    public bool ClickThroughRequired { get; init; }

    /// <summary>For catalogue candidates: every file has a pinned source and a verified hash.</summary>
    public bool Downloadable { get; init; } = true;

    /// <summary>False when the runtime the model needs is not installed or is blocked.</summary>
    public bool EngineAvailable { get; init; } = true;

    public bool IsLocal => Availability is CandidateAvailability.Resident or CandidateAvailability.Installed;
}

/// <summary>A negotiation request after defaults and clamping.</summary>
public sealed record NormalizedNegotiation(
    string Task,
    string Kind,
    int MinContext,
    IReadOnlyList<string> Needs,
    string Quality,
    int MaxWaitSec,
    string Priority,
    string? PreferredModelId,
    int LeaseTtlSec)
{
    /// <summary>Applies the spec defaults (2.1): task chat, kind from task, quality balanced, wait 60 s, lease 300 s.</summary>
    public static NormalizedNegotiation From(ModelNegotiateRequest request, string? headerPriority)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = string.IsNullOrWhiteSpace(request.Task) ? "chat" : request.Task.Trim().ToLowerInvariant();
        var kind = string.IsNullOrWhiteSpace(request.Kind) ? NegotiationMatcher.KindForTask(task) : request.Kind.Trim().ToLowerInvariant();
        var needs = new List<string>();
        foreach (var n in request.Needs ?? [])
        {
            var flag = n?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(flag) && !needs.Contains(flag, StringComparer.Ordinal))
            {
                needs.Add(flag);
            }
        }

        if (task == "vision-qa" && !needs.Contains(NegotiationNeeds.Vision, StringComparer.Ordinal))
        {
            needs.Add(NegotiationNeeds.Vision);
        }

        needs.Sort(StringComparer.Ordinal);
        var quality = request.Quality?.Trim().ToLowerInvariant() is { } q && NegotiationQualities.IsValid(q) ? q : NegotiationQualities.Balanced;
        var priority = (request.Priority ?? headerPriority)?.Trim().ToLowerInvariant() == PriorityValues.Batch
            ? PriorityValues.Batch
            : PriorityValues.Interactive;
        return new NormalizedNegotiation(
            task,
            kind,
            Math.Max(0, request.MinContext ?? 0),
            needs,
            quality,
            Math.Clamp(request.MaxWaitSec ?? NegotiationDefaults.MaxWaitSec, 0, NegotiationDefaults.MaxWaitSecCeiling),
            priority,
            string.IsNullOrWhiteSpace(request.PreferredModelId) ? null : request.PreferredModelId.Trim(),
            Math.Clamp(request.LeaseTtlSec ?? NegotiationDefaults.LeaseTtlSec, NegotiationDefaults.MinLeaseTtlSec, NegotiationDefaults.MaxLeaseTtlSec));
    }
}

/// <summary>Who asks and under which rules (spec 2.2 step 1 and 2).</summary>
public sealed record MatchPolicy
{
    /// <summary>Store build: catalogue models without commercial use or a licence id are never offered.</summary>
    public bool IsStoreBuild { get; init; }

    /// <summary>
    /// A paired device asks: only installed models (ratified answer 1). A model that would need a download is refused
    /// with needs_download_on_host, never downloaded.
    /// </summary>
    public bool InstalledOnly { get; init; }

    /// <summary>The device's allowed-models list (null or empty: all).</summary>
    public IReadOnlyCollection<string>? AllowedModels { get; init; }

    /// <summary>False when the signed model list could not be loaded.</summary>
    public bool CatalogueAvailable { get; init; } = true;
}

/// <summary>What the matcher decided.</summary>
public sealed record MatchOutcome
{
    /// <summary>The chosen model, or null with <see cref="RefusalReason"/> set.</summary>
    public NegotiationCandidate? Selected { get; init; }

    /// <summary>When <see cref="Selected"/> needs a download: the best installed model that meets every hard requirement.</summary>
    public NegotiationCandidate? AlternativeInstalled { get; init; }

    /// <summary><see cref="NegotiationRefusalReasons"/> when nothing could be chosen.</summary>
    public string? RefusalReason { get; init; }

    /// <summary>Every candidate that met the hard requirements, best first (for tests and diagnostics).</summary>
    public IReadOnlyList<NegotiationCandidate> Ranked { get; init; } = [];
}

/// <summary>
/// Capability matching and ranking (docs/specs/model-negotiation.md 2.2). Pure and deterministic: the same candidates and
/// request always give the same answer; ties end on the model id in ordinal order.
/// </summary>
public static class NegotiationMatcher
{
    /// <summary>
    /// Ratified answer 2: under quality "balanced", an installed model within 15 % of the best downloadable model's quality
    /// is chosen instead of asking for a download.
    /// </summary>
    public const double BalancedInstalledTolerance = 0.15;

    private const double ResidentBonus = 0.10;
    private const double InstalledBonus = 0.05;
    private const double EvictionPenalty = 0.05;

    /// <summary>The model kind a task needs (spec 2.1). Unknown tasks are chat.</summary>
    public static string KindForTask(string? task) => task?.Trim().ToLowerInvariant() switch
    {
        "embedding" or "embeddings" or "search" => ModelKinds.Embedding,
        "transcription" => ModelKinds.Transcription,
        "speech" or "tts" => ModelKinds.Voice,
        "image-generation" => ModelKinds.Image,
        "video-generation" => ModelKinds.Video,
        _ => ModelKinds.Chat,
    };

    public static MatchOutcome Match(NormalizedNegotiation request, IEnumerable<NegotiationCandidate> candidates, MatchPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(policy);

        // A model listed twice (installed and in the list) counts once, at its best availability.
        var ofKind = candidates
            .Where(c => string.Equals(c.Kind, request.Kind, StringComparison.Ordinal))
            .GroupBy(c => c.ModelId, StringComparer.Ordinal)
            .Select(g => g.OrderBy(c => c.Availability).First())
            .ToList();

        if (policy.AllowedModels is { Count: > 0 } allowed)
        {
            ofKind = ofKind.Where(c => allowed.Contains(c.ModelId, StringComparer.Ordinal)).ToList();
            if (ofKind.Count == 0)
            {
                return Refuse(NegotiationRefusalReasons.RemoteNotGranted);
            }
        }

        var capable = ofKind.Where(c => MeetsCapabilities(c, request)).ToList();
        if (capable.Count == 0)
        {
            return Refuse(!policy.CatalogueAvailable && !ofKind.Any(c => c.IsLocal)
                ? NegotiationRefusalReasons.OfflineCatalogueUnavailable
                : NegotiationRefusalReasons.NoMatchingModel);
        }

        var withEngine = capable.Where(c => c.EngineAvailable).ToList();
        if (withEngine.Count == 0)
        {
            return Refuse(NegotiationRefusalReasons.EngineMissing);
        }

        // Licence rules apply to what the host offers to download; files already on this PC are the user's own.
        var licensed = withEngine.Where(c => c.IsLocal || !policy.IsStoreBuild || c.StoreAllowed).ToList();
        if (licensed.Count == 0)
        {
            return Refuse(NegotiationRefusalReasons.LicenceDisallowedInStore);
        }

        var fitting = licensed.Where(c => c.FitsHardware && (c.IsLocal || c.Downloadable)).ToList();
        if (fitting.Count == 0)
        {
            return Refuse(licensed.Any(c => !c.FitsHardware)
                ? NegotiationRefusalReasons.InsufficientMemory
                : NegotiationRefusalReasons.NoMatchingModel);
        }

        var local = fitting.Where(c => c.IsLocal).ToList();
        var remote = policy.InstalledOnly ? [] : fitting.Where(c => !c.IsLocal).ToList();
        if (local.Count == 0 && remote.Count == 0)
        {
            // Only a download would do, and this caller may not start one (ratified answer 1).
            return Refuse(NegotiationRefusalReasons.NeedsDownloadOnHost);
        }

        var rankedLocal = Rank(local, request, fitting);
        var rankedRemote = Rank(remote, request, fitting);
        var all = Rank(local.Concat(remote).ToList(), request, fitting);
        var bestLocal = rankedLocal.FirstOrDefault();
        var bestRemote = rankedRemote.FirstOrDefault();

        NegotiationCandidate chosen;
        if (bestLocal is null)
        {
            chosen = bestRemote!; // only a download would do: the answer asks for consent, it never downloads by itself
        }
        else if (bestRemote is null || request.MaxWaitSec == 0)
        {
            chosen = bestLocal; // max_wait_sec 0 probes what is on this PC now and never offers a download
        }
        else
        {
            chosen = request.Quality switch
            {
                NegotiationQualities.Best => all[0],
                NegotiationQualities.Fast => bestLocal,
                // The best-ranked installed model that is within 15 % of the best download; else the download.
                _ => rankedLocal.FirstOrDefault(l => MeetsBalancedFloor(l, rankedRemote)) ?? bestRemote,
            };
        }

        return new MatchOutcome
        {
            Selected = chosen,
            AlternativeInstalled = chosen.IsLocal ? null : bestLocal,
            Ranked = all,
        };
    }

    /// <summary>Hard requirements: context and every listed capability.</summary>
    public static bool MeetsCapabilities(NegotiationCandidate c, NormalizedNegotiation request)
    {
        if (request.MinContext > 0 && c.ContextMax < request.MinContext)
        {
            return false;
        }

        foreach (var need in request.Needs)
        {
            if (need == NegotiationNeeds.Streaming && c.Kind == ModelKinds.Chat)
            {
                continue; // every chat model streams
            }

            if (need == NegotiationNeeds.Embeddings && c.Kind == ModelKinds.Embedding)
            {
                continue;
            }

            if (!c.Capabilities.Contains(need, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The installed model is within 15 % of the best downloadable model's quality (ratified answer 2).</summary>
    public static bool MeetsBalancedFloor(NegotiationCandidate bestLocal, IReadOnlyList<NegotiationCandidate> rankedRemote)
    {
        if (rankedRemote.Count == 0)
        {
            return true;
        }

        var bestRemoteQuality = rankedRemote.Max(c => c.Quality);
        return bestLocal.Quality >= bestRemoteQuality * (1 - BalancedInstalledTolerance);
    }

    /// <summary>Orders candidates by the tier's formula (spec 2.2 step 4). Ties end on the model id.</summary>
    public static IReadOnlyList<NegotiationCandidate> Rank(
        IReadOnlyList<NegotiationCandidate> candidates, NormalizedNegotiation request, IReadOnlyList<NegotiationCandidate>? scale = null)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        scale ??= candidates;
        var maxQuality = Math.Max(1e-9, scale.Max(c => c.Quality));
        var maxTps = Math.Max(1e-9, scale.Max(c => c.TokensPerSecond ?? 0));
        int Preferred(NegotiationCandidate c) =>
            request.PreferredModelId is { } p && string.Equals(c.ModelId, p, StringComparison.Ordinal) ? 0 : 1;

        IOrderedEnumerable<NegotiationCandidate> ordered = request.Quality switch
        {
            NegotiationQualities.Best => candidates
                .OrderByDescending(c => c.Quality)
                .ThenBy(Preferred)
                .ThenBy(c => c.Availability)
                .ThenByDescending(c => c.TokensPerSecond ?? 0),
            NegotiationQualities.Fast => candidates
                .OrderBy(c => c.Availability == CandidateAvailability.Resident ? 0 : 1)
                .ThenBy(Preferred)
                .ThenBy(c => c.EstimatedReadySec)
                .ThenByDescending(c => c.TokensPerSecond ?? 0)
                .ThenByDescending(c => c.Quality),
            _ => candidates
                .OrderByDescending(c => Math.Round(BalancedScore(c, maxQuality, maxTps), 6))
                .ThenBy(Preferred),
        };

        return ordered.ThenBy(c => c.ModelId, StringComparer.Ordinal).ToList();
    }

    /// <summary>Quality * 0.65 + speed * 0.35 (both scaled to 0..1) + residency bonus - eviction penalty.</summary>
    public static double BalancedScore(NegotiationCandidate c, double maxQuality, double maxTps)
    {
        var quality = c.Quality / maxQuality;
        var speed = (c.TokensPerSecond ?? 0) / maxTps;
        var bonus = c.Availability switch
        {
            CandidateAvailability.Resident => ResidentBonus,
            CandidateAvailability.Installed => InstalledBonus,
            _ => 0,
        };
        return quality * 0.65 + speed * 0.35 + bonus - (c.NeedsEviction ? EvictionPenalty : 0);
    }

    private static MatchOutcome Refuse(string reason) => new() { RefusalReason = reason };
}
