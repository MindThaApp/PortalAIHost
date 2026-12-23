using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Backends;

/// <summary>One saved model setting: hidden from apps, or capabilities the user ticked by hand.</summary>
public sealed class StoredBackendModel
{
    /// <summary>The model's exact id in its app.</summary>
    public string Id { get; set; } = "";
    public bool Hidden { get; set; }
    public bool Tools { get; set; }
    public bool JsonSchema { get; set; }
    public bool Vision { get; set; }
    public bool Reasoning { get; set; }
    public bool Embeddings { get; set; }

    public StoredBackendModel Copy() => (StoredBackendModel)MemberwiseClone();

    public bool IsDefault => !Hidden && !Tools && !JsonSchema && !Vision && !Reasoning && !Embeddings;
}

/// <summary>One backend the user added. The API key is kept only in DPAPI-protected form (base64).</summary>
public sealed class StoredBackend
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ProfileId { get; set; } = "";

    /// <summary><c>http://host:port</c>, checked by <see cref="LoopbackGuard.Parse"/> when saved and again when loaded.</summary>
    public string Address { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>The API key protected with DPAPI for the current user (base64); null when none is saved.</summary>
    public string? KeyProtected { get; set; }
    public List<StoredBackendModel> Models { get; set; } = new();
    public DateTimeOffset AddedAt { get; set; }

    public StoredBackend Copy()
    {
        var copy = (StoredBackend)MemberwiseClone();
        copy.Models = (Models ?? []).Where(m => m is not null).Select(m => m.Copy()).ToList(); // a damaged file may hold a null
        return copy;
    }
}

/// <summary>The content of <c>backends.json</c>.</summary>
public sealed class BackendStoreData
{
    /// <summary>The "Use apps I already have" switch, off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>When true, jobs targeting an offline remote backend fall back to this PC's local engine instead of failing fast.</summary>
    public bool FallbackToLocal { get; set; }

    public List<StoredBackend> Backends { get; set; } = new();

    public BackendStoreData Copy() => new() { Enabled = Enabled, FallbackToLocal = FallbackToLocal, Backends = Backends.Select(b => b.Copy()).ToList() };
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BackendStoreData))]
internal sealed partial class BackendJsonContext : JsonSerializerContext
{
}

/// <summary>
/// The saved backends, in <c>backends.json</c> in the host's data folder (the same atomic temp-and-replace writes as
/// settings.json; the file is never truncated in place). Keys are protected with <see cref="ISecretProtector"/>
/// (DPAPI, current user) and only ever leave this class as the header value of a backend call: never in a listing, a
/// log line or an exception message.
/// </summary>
public sealed class BackendStore
{
    public const string FileName = "backends.json";
    public const int SchemaVersion = 1;
    public const int MaxBackends = 16;
    public const int MaxKeyLength = 512;
    public const int MaxModelSettings = 500;

    private readonly SettingsStore<BackendStoreData> _file;
    private readonly ISecretProtector? _protector;
    private readonly Lock _gate = new();
    private BackendStoreData _data;

    public BackendStore(string dataDirectory, ISecretProtector? protector)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _file = new SettingsStore<BackendStoreData>(Path.Combine(dataDirectory, FileName),
            BackendJsonContext.Default.BackendStoreData, SchemaVersion, static () => new BackendStoreData());
        _protector = protector;
        _data = Sanitize(_file.Load());
    }

    public string FilePath => _file.FilePath;

    /// <summary>False when no key protector is available (keys cannot be saved then).</summary>
    public bool CanStoreKeys => _protector is not null;

    /// <summary>A copy of the saved state; changing it changes nothing.</summary>
    public BackendStoreData Snapshot()
    {
        lock (_gate)
        {
            return _data.Copy();
        }
    }

    /// <summary>Applies <paramref name="change"/> to a copy, saves it atomically, and only then makes it current.</summary>
    public BackendStoreData Update(Action<BackendStoreData> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var next = _data.Copy();
            change(next);
            if (next.Backends.Count > MaxBackends)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, $"At most {MaxBackends} apps can be added.");
            }

            try
            {
                _file.Save(next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                throw new ApiException(ErrorCodes.InternalError, "The list of apps could not be saved.");
            }

            _data = next;
            return _data.Copy();
        }
    }

    /// <summary>Protects a key for storage. Throws when no protector is available.</summary>
    public string ProtectKey(string key)
    {
        if (_protector is null)
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "API keys cannot be saved on this PC.");
        }

        if (key.Length > MaxKeyLength || !BackendText.IsDisplaySafe(key) || key.Any(char.IsWhiteSpace))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The API key is not valid.");
        }

        var plain = Encoding.UTF8.GetBytes(key);
        try
        {
            return Convert.ToBase64String(_protector.Protect(plain));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>The saved key of a backend for one call, or null when none (or it cannot be opened any more).</summary>
    public string? KeyFor(string backendId)
    {
        string? blob;
        lock (_gate)
        {
            blob = _data.Backends.FirstOrDefault(b => b.Id == backendId)?.KeyProtected;
        }

        return OpenKey(blob);
    }

    /// <summary>Opens a key protected by <see cref="ProtectKey"/> (the cloud provider key uses the same DPAPI protector), or null when it cannot be opened.</summary>
    public string? OpenKey(string? blob)
    {
        if (blob is null || _protector is null)
        {
            return null;
        }

        byte[]? plain = null;
        try
        {
            plain = _protector.Unprotect(Convert.FromBase64String(blob));
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Another user's or a damaged blob: treated as no key. The user can enter it again.
            return null;
        }
        finally
        {
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
    }

    /// <summary>Drops entries that do not pass today's rules (a hand-edited file cannot add a remote address).</summary>
    private static BackendStoreData Sanitize(BackendStoreData data)
    {
        var clean = new BackendStoreData { Enabled = data.Enabled, FallbackToLocal = data.FallbackToLocal };
        foreach (var b in data.Backends ?? [])
        {
            if (b is null || !BackendIds.IsValid(b.Id) || clean.Backends.Any(x => x.Id == b.Id) ||
                BuiltInProfiles.Find(b.ProfileId) is null || LoopbackGuard.Parse(b.Address, out _) is not { } address)
            {
                continue;
            }

            var copy = b.Copy();
            copy.Address = address.Origin;
            copy.Name = BackendText.Clean(copy.Name, BackendProfileValidator.MaxNameLength);
            if (copy.Name.Length == 0)
            {
                copy.Name = BuiltInProfiles.Find(b.ProfileId)!.Name;
            }

            copy.Models = (copy.Models ?? []).Where(m => m is not null && ExternalModelIds.IsUsableRawId(m.Id))
                .DistinctBy(m => m.Id, StringComparer.Ordinal).Take(MaxModelSettings).ToList();
            clean.Backends.Add(copy);
            if (clean.Backends.Count >= MaxBackends)
            {
                break;
            }
        }

        return clean;
    }
}
