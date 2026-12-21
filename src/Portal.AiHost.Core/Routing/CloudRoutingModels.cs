using System.Text.Json.Serialization;

namespace Portal.AiHost.Core.Routing;

/// <summary>Where a request may run (owner decision 18/12: local first is the default).</summary>
public enum RoutingPolicy
{
    /// <summary>Local model first; cloud only when no local model fits or local fails.</summary>
    LocalFirst = 0,
    /// <summary>Cloud first; local when no cloud account can take the call.</summary>
    CloudFirst = 1,
    /// <summary>Nothing leaves the network.</summary>
    LocalOnly = 2,
}

/// <summary>Spend level against the monthly cap.</summary>
public enum SpendLevel
{
    Ok,
    /// <summary>At or above 80% of the cap.</summary>
    Warning,
    /// <summary>At or above 100% of the cap: cloud calls pause until the cap is raised.</summary>
    Paused,
}

/// <summary>Provider ids match the AI Portal backend ids; keys never pass through this namespace.</summary>
public static class CloudProviderIds
{
    public const string Anthropic = "anthropic";
    public const string OpenAI = "openai";
    public const string Gemini = "gemini";
    public static IReadOnlyList<string> Known { get; } = [Anthropic, OpenAI, Gemini];
}

/// <summary>Answers whether a provider has a key. The implementation reads CloudKeyStore; the value is never exposed.</summary>
public interface ICloudKeyAvailability
{
    bool HasKey(string providerId);
}

/// <summary>Used while the host has no cloud key store: no provider has a key.</summary>
public sealed class NoCloudKeys : ICloudKeyAvailability
{
    public static NoCloudKeys Instance { get; } = new();
    public bool HasKey(string providerId) => false;
}

/// <summary>Pure spend-versus-cap state model.</summary>
public static class SpendCapMath
{
    public const decimal DefaultMonthlyCap = 10m;
    public const decimal WarnFraction = 0.8m;

    public static SpendLevel Level(decimal spent, decimal cap)
    {
        if (cap <= 0m || spent >= cap) return SpendLevel.Paused;
        return spent >= cap * WarnFraction ? SpendLevel.Warning : SpendLevel.Ok;
    }

    /// <summary>True when a call of this estimated cost would still keep the month under the cap.</summary>
    public static bool Fits(decimal spent, decimal estimate, decimal cap) => cap > 0m && spent + estimate <= cap;
}

internal sealed class RoutingStateFile
{
    [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; } = 1;
    [JsonPropertyName("policy")] public string Policy { get; set; } = "local_first";
    [JsonPropertyName("monthly_cap")] public decimal MonthlyCap { get; set; } = SpendCapMath.DefaultMonthlyCap;
    /// <summary>month ("yyyy-MM") -> provider id -> amount.</summary>
    [JsonPropertyName("spend")] public Dictionary<string, Dictionary<string, decimal>> Spend { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Fields this version does not know: kept and written back unchanged.</summary>
    [JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(RoutingStateFile))]
internal sealed partial class RoutingJsonContext : JsonSerializerContext
{
}
