using System.Reflection;
using System.Text.Json;

namespace Portal.AppDirectory;

/// <summary>
/// Immutable validated Portal suite app catalog loaded from embedded JSON (with optional remote schema-validated updates).
/// Filters <c>live == false</c> entries out of all user-facing queries and supports self-exclusion.
/// </summary>
public sealed class AppDirectoryCatalog
{
    private const string EmbeddedResourceName = "Portal.AppDirectory.suite-apps.json";

    private AppDirectoryCatalog(int version, IReadOnlyList<PortalAppEntry> entries)
    {
        Version = version;
        AllEntries = entries;
    }

    public int Version { get; }

    /// <summary>All validated entries including <c>live: false</c> and self. Never bind directly to UI.</summary>
    public IReadOnlyList<PortalAppEntry> AllEntries { get; }

    /// <summary>Loads the compiled-in embedded <c>suite-apps.json</c> catalog.</summary>
    public static AppDirectoryCatalog LoadEmbedded()
    {
        var assembly = typeof(AppDirectoryCatalog).Assembly;
        using var stream = assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{EmbeddedResourceName}' was not found.");
        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        if (!TryParse(json, out var catalog, out var error) || catalog is null)
        {
            throw new InvalidOperationException($"Embedded app directory catalog is invalid: {error}");
        }

        return catalog;
    }

    /// <summary>Parses and strictly validates a catalog JSON payload.</summary>
    public static bool TryParse(string? json, out AppDirectoryCatalog? catalog, out string? error)
    {
        catalog = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Catalog JSON is empty.";
            return false;
        }

        AppDirectoryDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize(json, AppDirectoryJsonContext.Default.AppDirectoryDocument);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            error = "Invalid JSON syntax.";
            return false;
        }

        if (doc is null || doc.Version != AppDirectoryConstants.SupportedSchemaVersion)
        {
            error = "Unsupported catalog schema version.";
            return false;
        }

        if (doc.Apps is null || doc.Apps.Count == 0)
        {
            error = "Catalog contains no apps.";
            return false;
        }

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<PortalAppEntry>(doc.Apps.Count);
        foreach (var entry in doc.Apps)
        {
            if (entry is null
                || string.IsNullOrWhiteSpace(entry.Id)
                || string.IsNullOrWhiteSpace(entry.Name)
                || string.IsNullOrWhiteSpace(entry.TaglineKey))
            {
                error = "Catalog entry is missing id, name, or taglineKey.";
                return false;
            }

            if (!seenIds.Add(entry.Id.Trim()))
            {
                error = $"Duplicate app id '{entry.Id}'.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(entry.ProtocolUri) && !AppDirectoryStoreUri.IsSafeAppProtocol(entry.ProtocolUri))
            {
                error = $"Unsafe protocol URI on '{entry.Id}'.";
                return false;
            }

            if (entry.AppAlias is { Length: > 0 } alias && !AppExecutionAliasProbe.IsValidAliasFileName(alias))
            {
                error = $"Invalid app alias on '{entry.Id}'.";
                return false;
            }

            if (entry.Live)
            {
                if (!AppDirectoryStoreUri.IsValidStoreProductId(entry.StoreProductId))
                {
                    error = $"Live app '{entry.Id}' has invalid Store ProductId.";
                    return false;
                }

                if (string.IsNullOrWhiteSpace(entry.PackageFamilyName)
                    && string.IsNullOrWhiteSpace(entry.ProtocolUri)
                    && string.IsNullOrWhiteSpace(entry.AppAlias))
                {
                    error = $"Live app '{entry.Id}' must declare packageFamilyName, protocolUri, or appAlias.";
                    return false;
                }
            }

            normalized.Add(entry);
        }

        catalog = new AppDirectoryCatalog(doc.Version, normalized);
        return true;
    }

    /// <summary>
    /// Returns only <c>live == true</c> apps, excluding the host app itself (<paramref name="excludeAppId"/> /
    /// <paramref name="excludeStoreProductId"/>). Zero <c>live == false</c> apps are ever returned.
    /// </summary>
    public IReadOnlyList<PortalAppEntry> GetVisibleApps(
        string? excludeAppId = AppDirectoryConstants.AiHostId,
        string? excludeStoreProductId = AppDirectoryConstants.AiHostStoreProductId)
    {
        return AllEntries
            .Where(e => e.Live
                && !IsSelf(e, excludeAppId, excludeStoreProductId))
            .OrderBy(e => e.SortOrder)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Returns contextual suggestions matching <paramref name="trigger"/>, strictly respecting <c>live == true</c>,
    /// self-exclusion, persisted dismissals, and optional installed exclusions.
    /// </summary>
    public IReadOnlyList<PortalAppEntry> GetContextualSuggestions(
        string? trigger,
        IReadOnlySet<string> dismissedIds,
        IReadOnlySet<string>? installedIds = null,
        string? excludeAppId = AppDirectoryConstants.AiHostId,
        string? excludeStoreProductId = AppDirectoryConstants.AiHostStoreProductId,
        int maxCount = 2)
    {
        ArgumentNullException.ThrowIfNull(dismissedIds);
        if (string.IsNullOrWhiteSpace(trigger) || maxCount <= 0)
        {
            return [];
        }

        var normalizedTrigger = trigger.Trim();
        return GetVisibleApps(excludeAppId, excludeStoreProductId)
            .Where(e => !dismissedIds.Contains(e.Id)
                && (installedIds is null || !installedIds.Contains(e.Id))
                && MatchesTrigger(e, normalizedTrigger))
            .Take(maxCount)
            .ToList();
    }

    private static bool IsSelf(PortalAppEntry entry, string? excludeAppId, string? excludeStoreProductId)
    {
        if (!string.IsNullOrWhiteSpace(excludeAppId)
            && string.Equals(entry.Id, excludeAppId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(excludeStoreProductId)
            && string.Equals(entry.StoreProductId, excludeStoreProductId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool MatchesTrigger(PortalAppEntry entry, string trigger)
    {
        foreach (var t in entry.Triggers)
        {
            if (string.Equals(t, trigger, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var c in entry.Categories)
        {
            if (string.Equals(c, trigger, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
