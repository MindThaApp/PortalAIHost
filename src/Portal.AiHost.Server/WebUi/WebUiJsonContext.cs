using System.Text.Json.Serialization;

namespace Portal.AiHost.Server.WebUi;

public sealed record WebGuestSessionResponse(
    bool Allowed,
    WebSessionMode SessionMode,
    string StatusLine);

public sealed record WebSignOutResponse(
    WebSessionMode SessionMode,
    string StatusLine);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(WebPairingState))]
[JsonSerializable(typeof(WebJobsPageState))]
[JsonSerializable(typeof(WebDownloadsPageState))]
[JsonSerializable(typeof(WebHealthPageState))]
[JsonSerializable(typeof(WebGuestSessionResponse))]
[JsonSerializable(typeof(WebSignOutResponse))]
internal sealed partial class WebUiJsonContext : JsonSerializerContext
{
}
