using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Scheduling;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Platform.Linux;
using Portal.AiHost.Server;

namespace PortalAIHost.LinuxService;

/// <summary>
/// The headless Linux host: the same shared runtime, loopback API server and remote access (pairing, LAN listener, relay)
/// as the Windows host, composed without a window, tray or pipe. Its own files stay under the data, config and state folders.
/// </summary>
public sealed class LinuxHost : IAsyncDisposable
{
    public const string ActiveModelsFile = "active-models.json";

    private readonly LinuxHostOptions _o;
    private readonly SingleInstanceLock? _lock;
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IReadOnlyDictionary<string, IEngineSupervisor> _supervisors = null!;
    private bool _ownsSupervisors;
    private SettingsStore<HostSettings> _settings = null!;
    private ClientRegistry _registry = null!;
    private FairScheduler _scheduler = null!;
    private readonly object _activeLock = new();

    private LinuxHost(LinuxHostOptions options, SingleInstanceLock? hostLock)
    {
        _o = options;
        _lock = hostLock;
    }

    public AiHostRuntime Runtime { get; private set; } = null!;

    public AiHostServer Server { get; private set; } = null!;

    public RemoteAccess Remote { get; private set; } = null!;

    public ModelStore Store { get; private set; } = null!;

    public ClientRegistry Registry => _registry;

    public StatusServer Status { get; private set; } = null!;

    public SettingsStore<HostSettings> Settings => _settings;

    public LinuxHostOptions Options => _o;

    public string AdminTokenPath => Path.Combine(_o.Paths.SecretsFolder, StatusServer.AdminTokenFileName);

    /// <summary>Completes when a shutdown was asked for.</summary>
    public Task Completion => _done.Task;

    public void RequestStop() => _done.TrySetResult();

    /// <summary>Null when another host already holds this state folder.</summary>
    public static async Task<LinuxHost?> StartAsync(LinuxHostOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var hostLock = SingleInstanceLock.TryAcquire(options.Paths.LockFile);
        if (hostLock is null)
        {
            return null;
        }

        var host = new LinuxHost(options, hostLock);
        try
        {
            await host.StartCoreAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return host;
    }

    internal ActiveModel ToActive(StoredModel m) => new(m.Kind, m.Id, m.DisplayName,
        SplitGguf.OrderFiles(m.Files, f => f.Path).Select(f => f.Path).ToList(),
        _o.Catalogue?.FirstOrDefault(e => e.Id == m.Id), CheckFilesExist: m.Origin == ModelOrigin.External);

    private async Task StartCoreAsync(CancellationToken ct)
    {
        var root = _o.Paths.DataRoot;
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(_o.Paths.ConfigRoot);
        var log = _o.Log ?? (_ => { });
        AtomicFile.CopyKept += OnCopyKept;
        _settings = HostSettingsFile.Create(root);
        var settings = _settings.Load();
        Store = ModelStore.OpenOrCreate(Path.Combine(root, "models"));

        var engineRoot = _o.EngineRoot ?? Path.Combine(AppContext.BaseDirectory, "engine");
        if (_o.Supervisors is { } given)
        {
            _supervisors = given;
        }
        else
        {
            _supervisors = LinuxEngines.CreateSupervisors(engineRoot, Environment.GetEnvironmentVariable, IdleFor, log);
            _ownsSupervisors = true;
        }

        _registry = new ClientRegistry(new ClientRegistryOptions { DataDirectory = root }, _o.KeyProtector);
        _scheduler = new FairScheduler(new FairSchedulerOptions { AppControls = _registry });
        Runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = _registry,
            Scheduler = _scheduler,
            AppControls = _registry,
            Supervisors = _supervisors,
            Hardware = _o.Hardware,
            Planner = new() { MaxMemoryPercent = settings.MaxMemoryPercent, Backend = settings.Backend },
            Settings = () => _settings.Current,
            Catalogue = _o.Catalogue,
            Log = line => log("Portal AI Host: " + line),
            HostVersion = _o.HostVersion,
            IdlePolicy = kind => IdlePolicyFor(kind),
            UsageProbe = _o.UsageProbe,
            EaseOffSensors = _o.EaseOffSensors,
            ModelsDirectoryProvider = () => Store.Location.Path,
            Health = new HealthSources
            {
                EngineFiles = () => LinuxEngines.Files(engineRoot),
                StoreFreeBytes = () => Store.Location.FreeBytes,
            },
        }, ct).ConfigureAwait(false);

        await Runtime.ApplyPerformanceAsync(ct).ConfigureAwait(false);
        await LoadActiveModelsAsync(ct).ConfigureAwait(false);

        Server = await AiHostServer.StartAsync(Runtime, new AiHostServerOptions
        {
            TestMode = _o.TestMode,
            Ports = _o.ApiPorts,
            DiscoveryPath = DiscoveryFileWriter.PathFor(root),
            CallerResolver = _o.CallerResolver,
        }, ct).ConfigureAwait(false);

        var test = _o.RemoteTest;
        Remote = new RemoteAccess(Runtime, new RemoteAccessOptions
        {
            DataDirectory = root,
            KeyProtector = _o.KeyProtector,
            RevokeDevice = id => _registry.RevokeDevice(id),
            ModelHost = new LinuxModelHost(this),
            BindAddress = test?.BindAddress ?? (_o.TestMode ? System.Net.IPAddress.Loopback : null),
            AllowSource = test?.AllowSource,
            PortOverride = test?.Port ?? (_o.TestMode ? 0 : null),
            Addresses = test?.Addresses,
            UseDefaultRelay = !_o.TestMode,
            // No firewall or network profile reader on Linux: the status says "unknown", as an unreadable Windows value does.
        });
        await Remote.ApplyAsync(settings.Remote, ct).ConfigureAwait(false);

        var keepLoaded = settings.Kinds.Where(k => k.Value.KeepLoaded).Select(k => k.Key).ToList();
        _ = Runtime.AutoLoadAsync(keepLoaded, CancellationToken.None);

        Status = await StatusServer.StartAsync(this, ct).ConfigureAwait(false);
    }

    private TimeSpan? IdleFor(string kind)
    {
        var (keep, seconds) = IdlePolicyFor(kind);
        return keep ? null : TimeSpan.FromSeconds(seconds);
    }

    private (bool KeepLoaded, int IdleUnloadSeconds) IdlePolicyFor(string kind)
    {
        var s = _settings?.Current;
        var k = s is not null && s.Kinds.TryGetValue(ModelSlots.KindOf(kind), out var v) ? v : null;
        if (k?.KeepLoaded == true && !ModelSlots.IsSecond(kind))
        {
            return (true, 0);
        }

        var seconds = k?.IdleUnloadSeconds is > 0 and var n ? n : 600;
        var battery = _o.Hardware?.IsOnBattery == true;
        return (false, battery ? Math.Min(seconds, 300) : seconds);
    }

    private string ActiveModelsPath => Path.Combine(_o.Paths.DataRoot, ActiveModelsFile);

    private async Task LoadActiveModelsAsync(CancellationToken ct)
    {
        if (!File.Exists(ActiveModelsPath))
        {
            return;
        }

        Dictionary<string, string>? map;
        try
        {
            map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(ActiveModelsPath));
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return;
        }

        foreach (var (kind, id) in map ?? [])
        {
            if (await Store.GetAsync(id, ct).ConfigureAwait(false) is { IsComplete: true } stored && stored.Kind == kind
                && stored.UnsupportedReason is null && stored.Files.All(f => File.Exists(f.Path)))
            {
                await Runtime.SetActiveAsync(kind, ToActive(stored), ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Makes an installed model the PC's active model of its kind and remembers it for the next start.</summary>
    public async Task ActivateAsync(string modelId, CancellationToken ct)
    {
        var stored = await Store.GetAsync(modelId, ct).ConfigureAwait(false);
        if (stored is not { IsComplete: true })
        {
            throw new InvalidOperationException("That model is not installed.");
        }

        if (stored.UnsupportedReason is not null || stored.Files.Any(f => !File.Exists(f.Path)))
        {
            throw new InvalidOperationException("That model cannot be used: " + (stored.UnsupportedReason ?? "a file is missing."));
        }

        var split = SplitGguf.VerifyShardsComplete(stored.Files.Select(f => f.Path).ToList());
        if (!split.IsComplete)
        {
            throw new InvalidOperationException(split.ErrorMessage);
        }

        await Remote.ModelControl.OwnerChangedAsync(stored.Kind, ct, stored.Id).ConfigureAwait(false);
        await Runtime.SetActiveAsync(stored.Kind, ToActive(stored), ct).ConfigureAwait(false);
        lock (_activeLock)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kind in new[] { ModelKinds.Chat, ModelKinds.Embedding })
            {
                var (held, pcModelId) = Remote.ModelControl.PcChoice(kind, Runtime.GetActive(kind)?.ModelId);
                var id = held ? pcModelId : Runtime.GetActive(kind)?.ModelId;
                if (id is not null)
                {
                    map[kind] = id;
                }
            }

            AtomicFile.WriteAllBytes(ActiveModelsPath, JsonSerializer.SerializeToUtf8Bytes(map));
        }
    }

    /// <summary>A failed save left its new version under a temp name: the log says where it is.</summary>
    private void OnCopyKept(string message) => _o.Log?.Invoke(message);

    public async ValueTask DisposeAsync()
    {
        _done.TrySetResult();
        if (Status is not null)
        {
            await Status.DisposeAsync().ConfigureAwait(false);
        }

        if (Remote is not null)
        {
            await Remote.DisposeAsync().ConfigureAwait(false);
        }

        if (Server is not null)
        {
            await Server.DisposeAsync().ConfigureAwait(false);
        }

        if (Runtime is not null)
        {
            await Runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_ownsSupervisors && _supervisors is not null)
        {
            foreach (var s in _supervisors.Values)
            {
                try
                {
                    await s.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                }
            }
        }

        _registry?.Dispose();
        Store?.Dispose();
        AtomicFile.CopyKept -= OnCopyKept; // Last: saves made while stopping are logged too.
        _lock?.Dispose();
    }
}
