using System.Net;
using System.Text.Json.Serialization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Remote.Peers;

/// <summary>One paired Portal AI Host configured as a peer backend (public metadata only; keys live in per-peer <see cref="ClientStateStore"/>).</summary>
public sealed class StoredPeerHost
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public int Port { get; set; } = RemoteApi.DefaultPort;
    public string Fingerprint { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTimeOffset AddedAt { get; set; }

    public StoredPeerHost Copy() => (StoredPeerHost)MemberwiseClone();
}

/// <summary>The content of <c>peers.json</c>.</summary>
public sealed class PeerHostStoreData
{
    public bool FallbackToLocal { get; set; }
    public List<StoredPeerHost> Peers { get; set; } = new();

    public PeerHostStoreData Copy() => new()
    {
        FallbackToLocal = FallbackToLocal,
        Peers = Peers.Select(p => p.Copy()).ToList(),
    };
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PeerHostStoreData))]
internal sealed partial class PeerHostJsonContext : JsonSerializerContext
{
}

/// <summary>
/// Persists paired Portal AI Host peer backends in <c>peers.json</c> and isolates each peer's P-256 signing key and
/// access token inside <c>peers\&lt;id&gt;\client\</c> via <see cref="ClientStateStore"/>. Hand-edited entries without a
/// valid pairing on disk are dropped on load and never trusted.
/// </summary>
public sealed class PeerHostStore
{
    public const string FileName = "peers.json";
    public const string PeersDirectory = "peers";
    public const int SchemaVersion = 1;
    public const int MaxPeers = 16;

    private readonly string _peersRoot;
    private readonly SettingsStore<PeerHostStoreData> _file;
    private readonly ISecretProtector? _protector;
    private readonly Lock _gate = new();
    private PeerHostStoreData _data;

    public PeerHostStore(string dataDirectory, ISecretProtector? protector, bool allowLoopback = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        var fullRoot = Path.GetFullPath(dataDirectory);
        _peersRoot = Path.Combine(fullRoot, PeersDirectory);
        _file = new SettingsStore<PeerHostStoreData>(Path.Combine(fullRoot, FileName),
            PeerHostJsonContext.Default.PeerHostStoreData, SchemaVersion, static () => new PeerHostStoreData());
        _protector = protector;
        _data = Sanitize(_file.Load(), allowLoopback);
    }

    public string FilePath => _file.FilePath;

    public bool CanStoreSecrets => _protector is not null;

    public PeerHostStoreData Snapshot()
    {
        lock (_gate)
        {
            return _data.Copy();
        }
    }

    public PeerHostStoreData Update(Action<PeerHostStoreData> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var next = _data.Copy();
            change(next);
            if (next.Peers.Count > MaxPeers)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, $"At most {MaxPeers} peer hosts can be paired.");
            }

            try
            {
                _file.Save(next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                throw new ApiException(ErrorCodes.InternalError, "The paired peer host list could not be saved.");
            }

            _data = next;
            return _data.Copy();
        }
    }

    /// <summary>Opens the <see cref="ClientStateStore"/> for a specific peer id.</summary>
    public ClientStateStore? ClientStoreFor(string peerId)
    {
        if (_protector is null || !BackendIds.IsValid(peerId))
        {
            return null;
        }

        return new ClientStateStore(Path.Combine(_peersRoot, peerId), _protector);
    }

    /// <summary>
    /// Verifies that the peer has a complete, cryptographically valid pairing on disk (pinned 32-byte SHA-256
    /// fingerprint, matching device id, valid private LAN/loopback address, and openable P-256 device key).
    /// </summary>
    public bool ValidatePairedFiles(string peerId, bool allowLoopback, out ClientRemote? remote)
    {
        remote = null;
        if (ClientStoreFor(peerId) is not { IsPaired: true } store)
        {
            return false;
        }

        var loaded = store.LoadRemote();
        if (loaded is null ||
            string.IsNullOrWhiteSpace(loaded.DeviceId) ||
            loaded.Port is < 1 or > 65535 ||
            !IsAllowedPeerAddress(loaded.Address, allowLoopback) ||
            !RemoteCodec.TryDecode(loaded.Fingerprint, 32, out var fp) || fp.Length != 32)
        {
            return false;
        }

        using var key = store.LoadDeviceKey();
        if (key is null)
        {
            return false;
        }

        remote = loaded;
        return true;
    }

    /// <summary>Deletes only the known pairing files of a removed peer and any empty peer folder.</summary>
    public void DeletePeerFiles(string peerId)
    {
        if (!BackendIds.IsValid(peerId))
        {
            return;
        }

        ClientStoreFor(peerId)?.Forget();
        var peerDir = Path.Combine(_peersRoot, peerId);
        TryDeleteEmptyDir(Path.Combine(peerDir, ClientStateStore.DirectoryName));
        TryDeleteEmptyDir(peerDir);
    }

    public static bool IsAllowedPeerAddress(string? address, bool allowLoopback)
    {
        if (string.IsNullOrWhiteSpace(address) || !IPAddress.TryParse(address.Trim(), out var ip))
        {
            return false;
        }

        return RemoteNetwork.IsPrivateAddress(ip) || (allowLoopback && IPAddress.IsLoopback(ip));
    }

    private PeerHostStoreData Sanitize(PeerHostStoreData data, bool allowLoopback)
    {
        var clean = new PeerHostStoreData { FallbackToLocal = data.FallbackToLocal };
        foreach (var p in data.Peers ?? [])
        {
            if (p is null ||
                !BackendIds.IsValid(p.Id) ||
                clean.Peers.Any(x => x.Id == p.Id) ||
                p.Port is < 1 or > 65535 ||
                string.IsNullOrWhiteSpace(p.DeviceId) ||
                !RemoteCodec.TryDecode(p.Fingerprint, 32, out var fp) || fp.Length != 32 ||
                !IsAllowedPeerAddress(p.Address, allowLoopback))
            {
                continue;
            }

            ClientRemote? remote = null;
            if (_protector is not null && !ValidatePairedFiles(p.Id, allowLoopback, out remote))
            {
                continue;
            }
            else if (_protector is not null && remote is not null &&
                (!string.Equals(remote.DeviceId, p.DeviceId, StringComparison.Ordinal) ||
                 !string.Equals(remote.Fingerprint, p.Fingerprint, StringComparison.Ordinal)))
            {
                continue;
            }

            var copy = p.Copy();
            copy.Name = BackendText.Clean(copy.Name, BackendProfileValidator.MaxNameLength);
            if (copy.Name.Length == 0)
            {
                copy.Name = copy.Address;
            }

            clean.Peers.Add(copy);
            if (clean.Peers.Count >= MaxPeers)
            {
                break;
            }
        }

        return clean;
    }

    private static void TryDeleteEmptyDir(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path, recursive: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
