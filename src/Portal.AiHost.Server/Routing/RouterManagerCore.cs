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
/// Pure-core "auto" route classifier:
/// - Explicit non-"auto" model passes through unchanged.
/// - Images -> vision model; tools or long prompts -> big model.
/// - Regex guard for code/reasoning/architecture prompts -> big model; otherwise fast default model.
/// </summary>
public static partial class RouteClassifier
{
    public const int DefaultLongPromptChars = 8_000;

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

    [GeneratedRegex(@"\b(refactor|architecture|prove|step[- ]by[- ]step|debug|stack ?trace|sql|regex|algorithm)\b|```", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComplexPromptPattern();
}

public sealed record LoadedModelInfo(string ModelId, RouterModelRole Role, long MemoryBytes);

public sealed record ActiveLease(string ModelId, string HolderId, DateTimeOffset AcquiredUtc, DateTimeOffset LastUsedUtc);

public sealed record LoadPlanDecision(
    bool Allowed,
    IReadOnlyList<string> ModelsToUnloadFirst,
    string? RejectReason);

/// <summary>
/// Enforces memory headroom (default 16 GB on unified memory), targeted eviction of extra non-default models
/// (never "unload all" blindly), exclusive on-demand lease timeouts, and request-size caps.
/// </summary>
public static class LeaseAndMemoryPolicy
{
    public const long DefaultUmaHeadroomBytes = 16L * 1024 * 1024 * 1024;
    public const int DefaultMaxRequestChars = 64_000;

    public static bool IsRequestWithinCap(int promptChars, int maxRequestChars = DefaultMaxRequestChars) =>
        promptChars >= 0 && promptChars <= maxRequestChars;

    public static bool IsLeaseExpired(ActiveLease lease, DateTimeOffset nowUtc, TimeSpan idleTimeout, TimeSpan maxDuration) =>
        (nowUtc - lease.LastUsedUtc) >= idleTimeout || (nowUtc - lease.AcquiredUtc) >= maxDuration;

    public static LoadPlanDecision PlanLoad(
        string targetModelId,
        long targetModelBytes,
        long freeMemoryBytes,
        long headroomBytes,
        IReadOnlyList<LoadedModelInfo> loaded,
        ActiveLease? activeLease,
        DateTimeOffset nowUtc,
        TimeSpan idleTimeout,
        TimeSpan maxDuration)
    {
        ArgumentNullException.ThrowIfNull(loaded);

        if (loaded.Any(m => string.Equals(m.ModelId, targetModelId, StringComparison.OrdinalIgnoreCase)))
        {
            return new(true, [], null);
        }

        if (activeLease is not null
            && !string.Equals(activeLease.ModelId, targetModelId, StringComparison.OrdinalIgnoreCase)
            && !IsLeaseExpired(activeLease, nowUtc, idleTimeout, maxDuration))
        {
            return new(false, [], $"Another on-demand lease is active ({activeLease.ModelId}).");
        }

        var needed = targetModelBytes + headroomBytes;
        if (freeMemoryBytes >= needed)
        {
            return new(true, [], null);
        }

        // Targeted eviction: unload non-default models first (largest first) until headroom is met. Never blindly unload all.
        var toUnload = new List<string>();
        var projectedFree = freeMemoryBytes;
        foreach (var candidate in loaded
            .Where(m => m.Role != RouterModelRole.Default)
            .OrderByDescending(m => m.MemoryBytes))
        {
            toUnload.Add(candidate.ModelId);
            projectedFree += candidate.MemoryBytes;
            if (projectedFree >= needed)
            {
                return new(true, toUnload, null);
            }
        }

        return new(false, [], "Insufficient free memory while preserving headroom.");
    }
}

public sealed record RulesInjectionResult(string? SystemMessage, string VersionHash, bool Truncated);

/// <summary>Prepares the short user rules file for injection as the first system message with a deterministic version hash.</summary>
public static class RulesInjector
{
    public const int DefaultMaxChars = 2_000;

    public static RulesInjectionResult Prepare(string? rawRules, int maxChars = DefaultMaxChars)
    {
        if (string.IsNullOrWhiteSpace(rawRules))
        {
            return new(null, "none", false);
        }

        var trimmed = rawRules.Trim();
        var truncated = trimmed.Length > maxChars;
        var text = truncated ? trimmed[..maxChars].TrimEnd() : trimmed;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12].ToLowerInvariant();
        return new(text, hash, truncated);
    }
}
