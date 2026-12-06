using System.Text.Json;
using System.Text.Json.Serialization;

// A pinned copy of the Music Portal wire records (MusicPortal.Core/Host/HostContract.cs, contract v1). The music tests parse
// every Host answer with these, so a renamed or retyped field fails here before it reaches the app. Update only together
// with the client contract.
namespace Portal.AiHost.Server.Tests.MusicContract;

public sealed record HostError(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);

public sealed record HostOutput
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("role")] public string Role { get; init; } = "mix";
    [JsonPropertyName("url")] public string? Url { get; init; }
    [JsonPropertyName("content_type")] public string ContentType { get; init; } = "audio/wav";
    [JsonPropertyName("duration_s")] public double DurationS { get; init; }
    [JsonPropertyName("bytes")] public long Bytes { get; init; }
    [JsonPropertyName("path")] public string? Path { get; init; }
}

public sealed record HostResult([property: JsonPropertyName("outputs")] IReadOnlyList<HostOutput> Outputs);

public sealed record HostJob
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("object")] public string Object { get; init; } = "generation.music";
    [JsonPropertyName("state")] public string State { get; init; } = "queued";
    [JsonPropertyName("queue_position")] public int? QueuePosition { get; init; }
    [JsonPropertyName("stage")] public string? Stage { get; init; }
    [JsonPropertyName("progress")] public double Progress { get; init; }
    [JsonPropertyName("model")] public string? Model { get; init; }
    [JsonPropertyName("created_at")] public DateTimeOffset CreatedAt { get; init; }
    [JsonPropertyName("plan")] public JsonElement? Plan { get; init; }
    [JsonPropertyName("error")] public HostError? Error { get; init; }
    [JsonPropertyName("result")] public HostResult? Result { get; init; }
}

public sealed record HostModelInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("kind")] public string? Kind { get; init; }
    [JsonPropertyName("licence_class")] public string? LicenceClass { get; init; }
    [JsonPropertyName("max_duration_s")] public double? MaxDurationS { get; init; }
    [JsonPropertyName("supports")] public Dictionary<string, bool>? Supports { get; init; }
}

public sealed record HostCapability
{
    [JsonPropertyName("available")] public bool Available { get; init; }
    [JsonPropertyName("detail")] public string? Detail { get; init; }
    [JsonPropertyName("models")] public HostModelInfo[]? Models { get; init; }
    [JsonPropertyName("max_duration_s")] public double? MaxDurationS { get; init; }
    [JsonPropertyName("formats")] public string[]? Formats { get; init; }
}

public static class ContractJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    public static T Parse<T>(JsonElement e) => e.Deserialize<T>(Options) ?? throw new InvalidOperationException("null");
}
