using System.Text.Json.Serialization;

namespace Portal.AppDirectory;

/// <summary>Canonical constants for the Portal suite app directory.</summary>
public static class AppDirectoryConstants
{
    public const int SupportedSchemaVersion = 1;
    public const string AiHostId = "ai-host";
    public const string AiHostStoreProductId = "9MW5MTZ8LWP8";
    public const string DefaultRefreshEndpoint = "https://mindthaapp.github.io/portal-ai-host/suite-apps.json";
}

/// <summary>One Portal suite app entry in the directory catalog.</summary>
public sealed class PortalAppEntry
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    [JsonPropertyName("taglineKey")]
    public string TaglineKey { get; init; } = "";

    [JsonPropertyName("tagline")]
    public string Tagline { get; init; } = "";

    [JsonPropertyName("storeProductId")]
    public string StoreProductId { get; init; } = "";

    [JsonPropertyName("packageFamilyName")]
    public string PackageFamilyName { get; init; } = "";

    [JsonPropertyName("protocolUri")]
    public string? ProtocolUri { get; init; }

    [JsonPropertyName("appAlias")]
    public string? AppAlias { get; init; }

    [JsonPropertyName("iconGlyph")]
    public string IconGlyph { get; init; } = "\uE71D";

    [JsonPropertyName("live")]
    public bool Live { get; init; }

    [JsonPropertyName("categories")]
    public IReadOnlyList<string> Categories { get; init; } = [];

    [JsonPropertyName("triggers")]
    public IReadOnlyList<string> Triggers { get; init; } = [];

    [JsonPropertyName("sortOrder")]
    public int SortOrder { get; init; }
}

/// <summary>Root document schema for the embedded or remote suite-apps.json catalog.</summary>
public sealed class AppDirectoryDocument
{
    [JsonPropertyName("version")]
    public int Version { get; init; }

    [JsonPropertyName("apps")]
    public List<PortalAppEntry> Apps { get; init; } = [];
}

/// <summary>Persisted dismissal state file payload.</summary>
public sealed class AppDiscoveryDismissalDocument
{
    [JsonPropertyName("dismissedIds")]
    public List<string> DismissedIds { get; init; } = [];
}
