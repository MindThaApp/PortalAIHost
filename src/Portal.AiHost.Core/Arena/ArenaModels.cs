using System.Text.Json.Serialization;

namespace Portal.AiHost.Core.Arena;

/// <summary>Modality compared in an Arena round.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArenaModality>))]
public enum ArenaModality
{
    Chat,
    Image,
}

/// <summary>Where a candidate Arena model executes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArenaBackendSource>))]
public enum ArenaBackendSource
{
    Local,
    External,
    Remote,
}

/// <summary>Task category for per-task Arena ratings and suggestions.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArenaCategory>))]
public enum ArenaCategory
{
    General,
    Coding,
    Writing,
    Summarising,
    Translation,
    Image,
}

/// <summary>User vote outcome for a completed Arena round.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArenaOutcome>))]
public enum ArenaOutcome
{
    LeftBetter,
    RightBetter,
    Tie,
    BothBad,
}

/// <summary>How two Arena candidates execute.</summary>
public enum ArenaExecutionMode
{
    Parallel,
    Sequential,
}

/// <summary>A selectable model candidate for Arena comparison.</summary>
public sealed record ArenaTarget(
    string ModelId,
    string DisplayName,
    ArenaBackendSource Source);

/// <summary>Per-side telemetry stored in a vote record (metadata only; never prompt or reply text).</summary>
public sealed record ArenaSideMetrics(
    [property: JsonPropertyName("model_id")] string ModelId,
    [property: JsonPropertyName("source")] ArenaBackendSource Source,
    [property: JsonPropertyName("ttft_ms")] double TtftMs,
    [property: JsonPropertyName("tok_s")] double TokensPerSecond,
    [property: JsonPropertyName("total_ms")] double TotalMs,
    [property: JsonPropertyName("vram_bytes")] long VramBytes,
    [property: JsonPropertyName("ram_bytes")] long RamBytes);

/// <summary>
/// A single append-only Arena vote record stored in <c>arena/votes.jsonl</c>.
/// Contains strictly metadata and telemetry — never prompt text, replies, or image bytes.
/// </summary>
public sealed record ArenaVoteRecord(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("vote_id")] string VoteId,
    [property: JsonPropertyName("utc")] DateTimeOffset Utc,
    [property: JsonPropertyName("modality")] ArenaModality Modality,
    [property: JsonPropertyName("category")] ArenaCategory Category,
    [property: JsonPropertyName("blind")] bool Blind,
    [property: JsonPropertyName("left")] ArenaSideMetrics Left,
    [property: JsonPropertyName("right")] ArenaSideMetrics Right,
    [property: JsonPropertyName("outcome")] ArenaOutcome Outcome,
    [property: JsonPropertyName("reasons")] IReadOnlyList<string> Reasons);

/// <summary>Computed Elo and win-rate summary for a model.</summary>
public sealed record ArenaModelRating(
    [property: JsonPropertyName("model_id")] string ModelId,
    [property: JsonPropertyName("elo")] double Elo,
    [property: JsonPropertyName("wins")] int Wins,
    [property: JsonPropertyName("losses")] int Losses,
    [property: JsonPropertyName("ties")] int Ties,
    [property: JsonPropertyName("both_bad")] int BothBad)
{
    [JsonIgnore]
    public int ValidComparisons => Wins + Losses + Ties;

    [JsonIgnore]
    public int TotalComparisons => Wins + Losses + Ties + BothBad;

    [JsonIgnore]
    public double PreferenceRate => ValidComparisons == 0 ? 0.0 : (Wins + (0.5 * Ties)) / ValidComparisons;

    [JsonIgnore]
    public double BothBadRate => TotalComparisons == 0 ? 0.0 : (double)BothBad / TotalComparisons;

    [JsonIgnore]
    public int RoundedElo => (int)Math.Round(Elo, MidpointRounding.AwayFromZero);

    [JsonIgnore]
    public int RoundedPreferencePercent => (int)Math.Round(PreferenceRate * 100.0, MidpointRounding.AwayFromZero);
}

/// <summary>Cached rating snapshot persisted to <c>arena/ratings.json</c>.</summary>
public sealed record ArenaRatingsSnapshot(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("overall_by_modality")] Dictionary<string, List<ArenaModelRating>> OverallByModality,
    [property: JsonPropertyName("by_category")] Dictionary<string, List<ArenaModelRating>> ByCategory);

/// <summary>Persisted Arena UI preferences in <c>arena/preferences.json</c>.</summary>
public sealed record ArenaPreferences(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("blind_mode")] bool BlindMode,
    [property: JsonPropertyName("match_seed")] bool MatchSeed,
    [property: JsonPropertyName("hide_speed_until_reveal")] bool HideSpeedUntilReveal,
    [property: JsonPropertyName("dismissed_suggestions")] List<string> DismissedSuggestions)
{
    public static ArenaPreferences Default() =>
        new(SchemaVersion: 1, BlindMode: false, MatchSeed: true, HideSpeedUntilReveal: false, DismissedSuggestions: []);

    public static string DismissalKey(ArenaCategory category, string modelId) =>
        $"{category}|{modelId}";

    public bool IsDismissed(ArenaCategory category, string modelId) =>
        DismissedSuggestions.Contains(DismissalKey(category, modelId), StringComparer.OrdinalIgnoreCase);
}

/// <summary>A non-intrusive suggestion to promote a preferred model to default.</summary>
public sealed record ArenaDefaultSuggestion(
    ArenaCategory Category,
    ArenaModality Modality,
    string ModelId,
    string DisplayName,
    int PreferencePercent,
    int ValidComparisons);

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(ArenaVoteRecord))]
[JsonSerializable(typeof(List<ArenaVoteRecord>))]
[JsonSerializable(typeof(ArenaRatingsSnapshot))]
[JsonSerializable(typeof(ArenaPreferences))]
internal sealed partial class ArenaJsonContext : JsonSerializerContext;
