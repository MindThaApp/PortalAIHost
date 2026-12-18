using System.Text.Json.Serialization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Backends.SwarmUi;

/// <summary>Persisted SwarmUI settings (<c>swarmui.json</c>).</summary>
public sealed class SwarmUiStoreData
{
    public bool Enabled { get; set; }
    public string Url { get; set; } = SwarmUiGuard.DefaultUrl;

    /// <summary>Optional folder the user installed SwarmUI in; only used to tell "not installed" from "not running".</summary>
    public string? InstallFolder { get; set; }

    public SwarmUiStoreData Copy() => new() { Enabled = Enabled, Url = Url, InstallFolder = InstallFolder };
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SwarmUiStoreData))]
internal sealed partial class SwarmUiJsonContext : JsonSerializerContext
{
}

/// <summary>Atomic persistent store for the SwarmUI address, install folder and on/off switch.</summary>
public sealed class SwarmUiStore
{
    public const string FileName = "swarmui.json";
    public const int SchemaVersion = 1;

    private readonly SettingsStore<SwarmUiStoreData> _file;
    private readonly Lock _gate = new();
    private SwarmUiStoreData _data;

    public SwarmUiStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _file = new SettingsStore<SwarmUiStoreData>(
            Path.Combine(dataDirectory, FileName),
            SwarmUiJsonContext.Default.SwarmUiStoreData,
            SchemaVersion,
            static () => new SwarmUiStoreData());
        _data = Sanitize(_file.Load());
    }

    public string FilePath => _file.FilePath;

    public SwarmUiStoreData Snapshot()
    {
        lock (_gate)
        {
            return _data.Copy();
        }
    }

    public SwarmUiStoreData Update(Action<SwarmUiStoreData> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var next = _data.Copy();
            change(next);
            try
            {
                _file.Save(next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                throw new ApiException(ErrorCodes.InternalError, "SwarmUI settings could not be saved.");
            }

            _data = next;
            return _data.Copy();
        }
    }

    private static SwarmUiStoreData Sanitize(SwarmUiStoreData data) => new()
    {
        Enabled = data.Enabled,
        Url = SwarmUiGuard.Parse(data.Url, out _)?.Origin ?? SwarmUiGuard.DefaultUrl,
        InstallFolder = string.IsNullOrWhiteSpace(data.InstallFolder) || data.InstallFolder.Length > 260 ? null : data.InstallFolder.Trim(),
    };
}
