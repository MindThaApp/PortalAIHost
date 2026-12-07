using System.Text.Json.Serialization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Backends.A1111;

/// <summary>Persisted Automatic1111 / Forge settings (<c>a1111.json</c>).</summary>
public sealed class A1111StoreData
{
    public bool Enabled { get; set; }
    public string Url { get; set; } = A1111Guard.DefaultUrl;

    public A1111StoreData Copy() => new()
    {
        Enabled = Enabled,
        Url = Url,
    };
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(A1111StoreData))]
internal sealed partial class A1111JsonContext : JsonSerializerContext
{
}

/// <summary>Atomic persistent store for Automatic1111 / Forge URL and enable toggle.</summary>
public sealed class A1111Store
{
    public const string FileName = "a1111.json";
    public const int SchemaVersion = 1;

    private readonly SettingsStore<A1111StoreData> _file;
    private readonly Lock _gate = new();
    private A1111StoreData _data;

    public A1111Store(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _file = new SettingsStore<A1111StoreData>(
            Path.Combine(dataDirectory, FileName),
            A1111JsonContext.Default.A1111StoreData,
            SchemaVersion,
            static () => new A1111StoreData());
        _data = Sanitize(_file.Load());
    }

    public string FilePath => _file.FilePath;

    public A1111StoreData Snapshot()
    {
        lock (_gate)
        {
            return _data.Copy();
        }
    }

    public A1111StoreData Update(Action<A1111StoreData> change)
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
                throw new ApiException(ErrorCodes.InternalError, "Automatic1111 / Forge settings could not be saved.");
            }

            _data = next;
            return _data.Copy();
        }
    }

    private static A1111StoreData Sanitize(A1111StoreData data)
    {
        var parsedUrl = A1111Guard.Parse(data.Url, out _)?.Origin ?? A1111Guard.DefaultUrl;
        return new A1111StoreData
        {
            Enabled = data.Enabled,
            Url = parsedUrl,
        };
    }
}
