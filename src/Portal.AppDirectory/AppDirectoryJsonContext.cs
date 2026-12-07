using System.Text.Json.Serialization;

namespace Portal.AppDirectory;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = true)]
[JsonSerializable(typeof(AppDirectoryDocument))]
[JsonSerializable(typeof(PortalAppEntry))]
[JsonSerializable(typeof(AppDiscoveryDismissalDocument))]
internal sealed partial class AppDirectoryJsonContext : JsonSerializerContext
{
}
