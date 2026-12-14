using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Backends;

/// <summary>A reversible stand-in for DPAPI: the stored bytes never equal the key's bytes.</summary>
internal sealed class XorKeyProtector : ISecretProtector
{
    public byte[] Protect(byte[] plaintext) => plaintext.Select(b => (byte)(b ^ 0x5A)).ToArray();

    public byte[] Unprotect(byte[] protectedData) => protectedData.Select(b => (byte)(b ^ 0x5A)).ToArray();
}

/// <summary>Resolves names from a table that a test can change between calls; IP literals resolve to themselves.</summary>
internal sealed class MapResolver : IHostResolver
{
    public ConcurrentDictionary<string, IPAddress[]> Map { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            return Task.FromResult(new[] { ip });
        }

        return Map.TryGetValue(host, out var found)
            ? Task.FromResult(found)
            : Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound));
    }
}

/// <summary>Every connection attempt the guarded client made, by address and port.</summary>
internal sealed class ConnectLog
{
    public ConcurrentQueue<(IPAddress Address, int Port)> Attempts { get; } = new();

    /// <summary>When true, attempts are recorded and then refused before any socket connects (nothing real is contacted).</summary>
    public bool RefuseAll { get; init; }

    public void Record(IPAddress address, int port)
    {
        Attempts.Enqueue((address, port));
        if (RefuseAll)
        {
            throw new SocketException((int)SocketError.ConnectionRefused);
        }
    }
}

/// <summary>A hub over a store in a test-only folder.</summary>
internal sealed class HubFixture : IDisposable
{
    private readonly TempDir _dir = new();

    public HubFixture(bool keys = true, bool refuseConnects = false, Func<BackendProfile, IReadOnlyList<int>>? probePorts = null,
        bool defaultProbePorts = false, TimeSpan? listTimeout = null, int? maxListBytes = null)
    {
        Connects = new ConnectLog { RefuseAll = refuseConnects };
        Resolver = new MapResolver();
        Logs = new ConcurrentQueue<string>();
        Store = new BackendStore(_dir.Path, keys ? new XorKeyProtector() : null);
        var options = new ExternalBackendHubOptions
        {
            Resolver = Resolver, OnConnect = Connects.Record, Log = Logs.Enqueue,
            ProbePortsFor = defaultProbePorts ? null : probePorts ?? (_ => []),
            ListTimeout = listTimeout ?? TimeSpan.FromSeconds(3),
            // Generous so a loaded CI/dev machine never turns a slow loopback answer into a false "not found".
            ProbeTimeout = TimeSpan.FromSeconds(10), ConnectTimeout = TimeSpan.FromSeconds(10), DetailTimeout = TimeSpan.FromSeconds(10),
            MaxListBytes = maxListBytes ?? 4 * 1024 * 1024,
        };
        Hub = new ExternalBackendHub(Store, options);
    }

    public string DataPath => _dir.Path;

    public MapResolver Resolver { get; }

    public ConnectLog Connects { get; }

    public ConcurrentQueue<string> Logs { get; }

    public BackendStore Store { get; }

    public ExternalBackendHub Hub { get; }

    public async Task<BackendSummary> AddAsync(string profileId, string address, string? name = null, string? key = null)
    {
        var listing = await Hub.AddAsync(new BackendAddCommand { ProfileId = profileId, Address = address, Name = name, Key = key },
            CancellationToken.None);
        return listing.Backends[^1];
    }

    public Task SwitchOnAsync() => Hub.SetEnabledAsync(new BackendEnableCommand { Id = null, Enabled = true }, CancellationToken.None);

    public void Dispose()
    {
        Hub.Dispose();
        _dir.Dispose();
    }
}
