using System.Text.Json;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.Core.Store;

namespace PortalAIHost.Service;

/// <summary>
/// Atomically re-points <c>active-models.json</c> entries (chat, embedding, etc.) when startup
/// reconciliation merges or renames model entry IDs, or heals pre-existing orphaned IDs against
/// healthy models in <c>store.json</c>.
/// </summary>
internal static partial class ActiveModelsReconciler
{
    [GeneratedRegex(@"-(?:\d{5})-of-(?:\d{5})$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingSplitTagRegex();

    [GeneratedRegex(@"-[0-9a-f]{8}(?:-\d{1,2})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingHashSuffixRegex();

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonAlnumRegex();

    public static string ResolveRedirect(string id, IReadOnlyDictionary<string, string> idRedirects)
    {
        var current = id;
        var seen = new HashSet<string>(StringComparer.Ordinal) { current };
        while (idRedirects.TryGetValue(current, out var next) && !string.IsNullOrWhiteSpace(next) && seen.Add(next))
        {
            current = next;
        }

        return current;
    }

    public static bool TryReconcileFile(
        string activeModelsPath,
        IReadOnlyDictionary<string, string> idRedirects,
        out Dictionary<string, string> updatedMap) =>
        TryReconcileFile(activeModelsPath, idRedirects, knownStoreIds: null, healthyModels: null, out updatedMap);

    public static bool TryReconcileFile(
        string activeModelsPath,
        IReadOnlyDictionary<string, string> idRedirects,
        IReadOnlySet<string>? knownStoreIds,
        IReadOnlyList<StoredModel>? healthyModels,
        out Dictionary<string, string> updatedMap)
    {
        if (!TryComputeReconciledMap(activeModelsPath, idRedirects, knownStoreIds, healthyModels, out updatedMap))
        {
            return false;
        }

        AtomicFile.WriteAllBytes(
            activeModelsPath,
            JsonSerializer.SerializeToUtf8Bytes(updatedMap, ServiceJsonContext.Default.DictionaryStringString));
        return true;
    }

    public static bool TryComputeReconciledMap(
        string activeModelsPath,
        IReadOnlyDictionary<string, string> idRedirects,
        IReadOnlySet<string>? knownStoreIds,
        IReadOnlyList<StoredModel>? healthyModels,
        out Dictionary<string, string> updatedMap)
    {
        updatedMap = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(activeModelsPath)
            || (idRedirects.Count == 0 && (healthyModels is null || healthyModels.Count == 0))
            || !File.Exists(activeModelsPath))
        {
            return false;
        }

        Dictionary<string, string>? map;
        try
        {
            map = JsonSerializer.Deserialize(File.ReadAllBytes(activeModelsPath), ServiceJsonContext.Default.DictionaryStringString);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (map is null || map.Count == 0)
        {
            return false;
        }

        var changed = false;
        foreach (var (kind, id) in map)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var resolved = ResolveRedirect(id, idRedirects);
            if (knownStoreIds is not null
                && !knownStoreIds.Contains(resolved)
                && healthyModels is not null
                && TryMatchOrphan(kind, resolved, healthyModels) is { } matched)
            {
                resolved = matched.Id;
            }

            updatedMap[kind] = resolved;
            if (!string.Equals(resolved, id, StringComparison.Ordinal))
            {
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Attempts to match an orphaned <c>active-models.json</c> ID (not present in <c>store.json</c>) to a single
    /// unambiguous healthy <see cref="StoredModel"/> of the same <paramref name="kind"/> by normalized model/family
    /// slug and split prefix, preferring a unique <see cref="DiscoverySources.Watched"/> match on ties.
    /// </summary>
    internal static StoredModel? TryMatchOrphan(string kind, string orphanId, IReadOnlyList<StoredModel> healthyModels)
    {
        if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(orphanId) || healthyModels.Count == 0)
        {
            return null;
        }

        var orphanSlug = ExtractModelSlug(orphanId);
        var orphanAlnum = NormalizeAlnum(orphanSlug);
        if (orphanAlnum.Length < 4)
        {
            return null;
        }

        var exactMatches = new List<StoredModel>();
        var prefixMatches = new List<StoredModel>();
        foreach (var candidate in healthyModels)
        {
            if (!string.Equals(candidate.Kind, kind, StringComparison.Ordinal)
                || !candidate.IsComplete
                || candidate.UnsupportedReason is not null)
            {
                continue;
            }

            var candidateSlugs = CollectCandidateSlugs(candidate);
            if (candidateSlugs.Count == 0)
            {
                continue;
            }

            var isExact = false;
            var isPrefix = false;
            foreach (var cSlug in candidateSlugs)
            {
                var cAlnum = NormalizeAlnum(cSlug);
                if (cAlnum.Length < 4)
                {
                    continue;
                }

                if (string.Equals(cSlug, orphanSlug, StringComparison.Ordinal)
                    || string.Equals(cAlnum, orphanAlnum, StringComparison.Ordinal))
                {
                    isExact = true;
                    break;
                }

                if (orphanSlug.StartsWith(cSlug + "-", StringComparison.Ordinal)
                    || cSlug.StartsWith(orphanSlug + "-", StringComparison.Ordinal))
                {
                    isPrefix = true;
                }
            }

            if (isExact)
            {
                exactMatches.Add(candidate);
            }
            else if (isPrefix)
            {
                prefixMatches.Add(candidate);
            }
        }

        return PickUniqueOrWatched(exactMatches) ?? PickUniqueOrWatched(prefixMatches);
    }

    private static StoredModel? PickUniqueOrWatched(List<StoredModel> matches)
    {
        if (matches.Count == 0)
        {
            return null;
        }

        if (matches.Count == 1)
        {
            return matches[0];
        }

        var watched = matches
            .Where(m => string.Equals(m.SourceApp, DiscoverySources.Watched, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return watched.Count == 1 ? watched[0] : null;
    }

    private static List<string> CollectCandidateSlugs(StoredModel model)
    {
        var slugs = new List<string>();
        void Add(string slug)
        {
            if (!string.IsNullOrEmpty(slug) && !slugs.Contains(slug, StringComparer.Ordinal))
            {
                slugs.Add(slug);
            }
        }

        Add(ExtractModelSlug(model.Id));
        Add(NormalizeSlug(model.DisplayName));
        foreach (var file in model.Files)
        {
            var stem = SplitGguf.TryParse(file.Name, out var part)
                ? part.Prefix
                : Path.GetFileNameWithoutExtension(file.Name);
            Add(NormalizeSlug(stem));
        }

        return slugs;
    }

    internal static string ExtractModelSlug(string idOrName)
    {
        var s = idOrName.Trim().ToLowerInvariant();
        if (s.StartsWith("external-", StringComparison.Ordinal))
        {
            s = s["external-".Length..];
        }

        s = TrailingHashSuffixRegex().Replace(s, "");
        s = TrailingSplitTagRegex().Replace(s, "");
        return NormalizeSlug(s);
    }

    private static string NormalizeSlug(string text) =>
        NonAlnumRegex().Replace(text.Trim().ToLowerInvariant(), "-").Trim('-');

    private static string NormalizeAlnum(string slug) =>
        NonAlnumRegex().Replace(slug, "");
}
