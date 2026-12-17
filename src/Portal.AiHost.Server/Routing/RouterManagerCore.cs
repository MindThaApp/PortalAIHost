using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Portal.AiHost.Server.Routing;

public enum RouterModelRole
{
    Default,
    Resident,
    OnDemand,
}

public sealed record RouteRequestFeatures(
    string RequestedModel,
    bool HasTools,
    bool HasImages,
    int PromptChars,
    string LastUserPrompt);

public sealed record RouteDecision(string SelectedModel, string Reason);

/// <summary>
/// Pure-core "auto" route classifier (spec v2):
/// - Explicit non-"auto" model passes through unchanged.
/// - Images -> vision model; tools or long prompts -> big model.
/// - Regex guard -> big model; otherwise optional small classifier with 5 s timeout failing safe to the big model.
/// </summary>
public static partial class RouteClassifier
{
    public const int DefaultLongPromptChars = 8_000;
    public static readonly TimeSpan DefaultClassifierTimeout = TimeSpan.FromSeconds(5);

    public static RouteDecision Classify(
        RouteRequestFeatures request,
        string defaultModel,
        string bigModel,
        string? visionModel = null,
        int longPromptChars = DefaultLongPromptChars)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!string.Equals(request.RequestedModel, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return new(request.RequestedModel, "explicit");
        }

        if (request.HasImages)
        {
            return new(string.IsNullOrWhiteSpace(visionModel) ? bigModel : visionModel, "images");
        }

        if (request.HasTools)
        {
            return new(bigModel, "tools");
        }

        if (request.PromptChars >= longPromptChars)
        {
            return new(bigModel, "long-prompt");
        }

        if (!string.IsNullOrWhiteSpace(request.LastUserPrompt) && ComplexPromptPattern().IsMatch(request.LastUserPrompt))
        {
            return new(bigModel, "regex-guard");
        }

        return new(defaultModel, "default");
    }

    /// <summary>
    /// Runs deterministic rules first; when those pick <paramref name="defaultModel"/>, invokes the optional small classifier
    /// with a 5 s timeout, failing safe to <paramref name="bigModel"/> on timeout or error.
    /// </summary>
    public static async Task<RouteDecision> ClassifyWithFallbackAsync(
        RouteRequestFeatures request,
        string defaultModel,
        string bigModel,
        string? visionModel,
        Func<string, CancellationToken, Task<bool>>? smallClassifierNeedsBigAsync,
        TimeSpan? classifierTimeout = null,
        int longPromptChars = DefaultLongPromptChars,
        CancellationToken cancellationToken = default)
    {
        var initial = Classify(request, defaultModel, bigModel, visionModel, longPromptChars);
        if (initial.Reason != "default" || smallClassifierNeedsBigAsync is null)
        {
            return initial;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(classifierTimeout ?? DefaultClassifierTimeout);
        try
        {
            var needsBig = await smallClassifierNeedsBigAsync(request.LastUserPrompt, cts.Token).ConfigureAwait(false);
            return needsBig ? new(bigModel, "classifier-big") : new(defaultModel, "classifier-default");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(bigModel, "classifier-timeout-failsafe");
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new(bigModel, "classifier-error-failsafe");
        }
    }

    [GeneratedRegex(@"\b(refactor|architecture|prove|step[- ]by[- ]step|debug|stack ?trace|sql|regex|algorithm)\b|```", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComplexPromptPattern();
}

public sealed record ModelFootprint(long WeightsBytes, long KvCacheBytes)
{
    public long TotalBytes => WeightsBytes + KvCacheBytes;
}

public sealed record LoadedModelInfo(string ModelId, RouterModelRole Role, ModelFootprint Footprint);

public sealed record ActiveLease(string ModelId, string HolderId, DateTimeOffset AcquiredUtc, DateTimeOffset LastUsedUtc, bool SwappedDefault = false);

public enum LoadPlanKind
{
    AlreadyLoaded,
    LoadAlongside,
    SwapDefault,
    RejectConflict409,
}

public sealed record LoadPlanDecision(
    LoadPlanKind Kind,
    IReadOnlyList<string> ModelsToUnloadFirst,
    long RequiredBytes,
    long FreeBytes,
    long HeadroomBytes,
    string? RejectReason)
{
    public bool Allowed => Kind is LoadPlanKind.AlreadyLoaded or LoadPlanKind.LoadAlongside or LoadPlanKind.SwapDefault;
}

public enum MemoryGuardLevel
{
    Ok,
    Warn16Gb,
    UnloadNonCore8Gb,
}

/// <summary>Single exclusive lock serialising all model loads and unloads across all backends.</summary>
public sealed class RouterLoadLock : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IDisposable> AcquireAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Releaser(_gate);
    }

    public void Dispose() => _gate.Dispose();

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) gate.Release();
        }
    }
}

/// <summary>
/// Spec v2 memory &amp; lease policy:
/// - Footprint = weights + KV cache.
/// - Decision order: AlreadyLoaded -> LoadAlongside -> SwapDefault -> RejectConflict409 (with exact byte numbers).
/// - Never "unload all" blindly; unload explicit model IDs only.
/// - Runtime memory guard: warn at 16 GB free, unload non-core at 8 GB free.
/// </summary>
public static class LeaseAndMemoryPolicy
{
    public const long DefaultUmaHeadroomBytes = 16L * 1024 * 1024 * 1024;
    public const long RuntimeWarnThresholdBytes = 16L * 1024 * 1024 * 1024;
    public const long RuntimeUnloadNonCoreThresholdBytes = 8L * 1024 * 1024 * 1024;
    public const int DefaultMaxRequestChars = 64_000;

    public static bool IsRequestWithinCap(int promptChars, int maxRequestChars = DefaultMaxRequestChars) =>
        promptChars >= 0 && promptChars <= maxRequestChars;

    public static bool IsLeaseExpired(ActiveLease lease, DateTimeOffset nowUtc, TimeSpan idleTimeout, TimeSpan maxDuration) =>
        (nowUtc - lease.LastUsedUtc) >= idleTimeout || (nowUtc - lease.AcquiredUtc) >= maxDuration;

    public static MemoryGuardLevel EvaluateRuntimeMemory(long freeMemoryBytes) =>
        freeMemoryBytes <= RuntimeUnloadNonCoreThresholdBytes
            ? MemoryGuardLevel.UnloadNonCore8Gb
            : freeMemoryBytes <= RuntimeWarnThresholdBytes
                ? MemoryGuardLevel.Warn16Gb
                : MemoryGuardLevel.Ok;

    public static LoadPlanDecision PlanLoad(
        string targetModelId,
        ModelFootprint targetFootprint,
        long freeMemoryBytes,
        long headroomBytes,
        IReadOnlyList<LoadedModelInfo> loaded,
        ActiveLease? activeLease,
        DateTimeOffset nowUtc,
        TimeSpan idleTimeout,
        TimeSpan maxDuration)
    {
        ArgumentNullException.ThrowIfNull(targetFootprint);
        ArgumentNullException.ThrowIfNull(loaded);

        var required = targetFootprint.TotalBytes + headroomBytes;

        if (loaded.Any(m => string.Equals(m.ModelId, targetModelId, StringComparison.OrdinalIgnoreCase)))
        {
            return new(LoadPlanKind.AlreadyLoaded, [], required, freeMemoryBytes, headroomBytes, null);
        }

        if (activeLease is not null
            && !string.Equals(activeLease.ModelId, targetModelId, StringComparison.OrdinalIgnoreCase)
            && !IsLeaseExpired(activeLease, nowUtc, idleTimeout, maxDuration))
        {
            return new(LoadPlanKind.RejectConflict409, [], required, freeMemoryBytes, headroomBytes,
                $"409 Conflict: active on-demand lease held for {activeLease.ModelId} (required={required}, free={freeMemoryBytes}, headroom={headroomBytes}).");
        }

        // 1. Load alongside (with optional targeted eviction of non-default models first).
        if (freeMemoryBytes >= required)
        {
            return new(LoadPlanKind.LoadAlongside, [], required, freeMemoryBytes, headroomBytes, null);
        }

        var toUnload = new List<string>();
        var projectedFree = freeMemoryBytes;
        foreach (var candidate in loaded
            .Where(m => m.Role != RouterModelRole.Default)
            .OrderByDescending(m => m.Footprint.TotalBytes))
        {
            toUnload.Add(candidate.ModelId);
            projectedFree += candidate.Footprint.TotalBytes;
            if (projectedFree >= required)
            {
                return new(LoadPlanKind.LoadAlongside, toUnload, required, freeMemoryBytes, headroomBytes, null);
            }
        }

        // 2. Swap the default model (explicit ID unload, pause default-model keeper only during swap).
        foreach (var def in loaded.Where(m => m.Role == RouterModelRole.Default))
        {
            toUnload.Add(def.ModelId);
            projectedFree += def.Footprint.TotalBytes;
            if (projectedFree >= required)
            {
                return new(LoadPlanKind.SwapDefault, toUnload, required, freeMemoryBytes, headroomBytes, null);
            }
        }

        // 3. Reject with 409 Conflict and exact byte numbers.
        return new(LoadPlanKind.RejectConflict409, [], required, freeMemoryBytes, headroomBytes,
            $"409 Conflict: insufficient memory even after swap (required={required}, free={freeMemoryBytes}, projectedFree={projectedFree}, headroom={headroomBytes}).");
    }
}

public sealed record RulesInjectionResult(string? SystemMessage, string VersionHash, bool WarningExceeded, bool Truncated);

/// <summary>
/// Spec v2 rules injector: measured on injected text (warn at 1,200 chars, hard cap at 2,000 chars);
/// skips /v1/embeddings and classifier calls; missing file = pass-through.
/// </summary>
public static class RulesInjector
{
    public const int WarnChars = 1_200;
    public const int HardCapChars = 2_000;

    public static bool ShouldInject(string endpointPath, bool isClassifierCall = false)
    {
        if (isClassifierCall) return false;
        if (endpointPath.Contains("/embeddings", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    public static RulesInjectionResult Prepare(string? rawRules, int warnChars = WarnChars, int hardCapChars = HardCapChars)
    {
        if (string.IsNullOrWhiteSpace(rawRules))
        {
            return new(null, "none", false, false);
        }

        var trimmed = rawRules.Trim();
        var truncated = trimmed.Length > hardCapChars;
        var text = truncated ? trimmed[..hardCapChars].TrimEnd() : trimmed;
        var warned = text.Length > warnChars;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12].ToLowerInvariant();
        return new(text, hash, warned, truncated);
    }
}
