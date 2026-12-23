using System.Text.Json;
using System.Text.Json.Serialization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Download;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Notifications;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Scheduling;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.Engine.Flavours;
using Portal.AiHost.Engine.Upscale;
using Portal.AiHost.Platform.Windows.Pipes;
using Portal.AiHost.Server;

namespace PortalAIHost.Service;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(ModelNotesData))]
internal sealed partial class ServiceJsonContext : JsonSerializerContext;

public sealed class HostShellOptions
{
    public required HostPaths Paths { get; init; }

    /// <summary>Engines per kind; the composition root passes the real supervisors, tests pass fakes.</summary>
    public required IReadOnlyDictionary<string, IEngineSupervisor> Supervisors { get; init; }

    /// <summary>Reports which engine program files are present, for the health checks. Null: not checked.</summary>
    public Func<IReadOnlyList<EngineFileStatus>>? EngineFiles { get; init; }

    /// <summary>Optional rotating log writer for engine pre-checks and diagnostics.</summary>
    public Action<string, string>? EngineLog { get; init; }

    public required IHostKeyProtector KeyProtector { get; init; }

    /// <summary>Protects the client-mode device key and token (docs/client-mode-v1.md section 3). Null: client mode is not available.</summary>
    public Portal.AiHost.Core.Remote.Client.ISecretProtector? SecretProtector { get; init; }

    /// <summary>Protects the API keys of external backends ("Works with"). Null: backends work, but no key can be saved.</summary>
    public Portal.AiHost.Core.Remote.Client.ISecretProtector? BackendKeyProtector { get; init; }

    /// <summary>Settings of the external-backend hub (tests inject a resolver and short timeouts). Null: the defaults.</summary>
    public Portal.AiHost.Core.Backends.ExternalBackendHubOptions? ExternalBackendOptions { get; init; }

    /// <summary>How the link to the paired PC connects. Null: the LAN connector (tests pass a scripted one).</summary>
    public Portal.AiHost.Core.Remote.Client.IRemoteConnector? ClientConnector { get; init; }

    public ICallerIdentityResolver? CallerResolver { get; init; }

    public IHardwareProbe? Hardware { get; init; }

    /// <summary>Reads engine memory and processor time for status usage; null leaves usage out.</summary>
    public IProcessUsageProbe? UsageProbe { get; init; }

    /// <summary>Starts the dashboard metrics even under a test data root (tests only; normally off there).</summary>
    public bool DashboardInTestMode { get; init; }

    /// <summary>Screen and power checks for the ease-off rules; null uses only the hardware probe's battery state.</summary>
    public IEaseOffSensors? EaseOffSensors { get; init; }

    /// <summary>Keeps the PC awake while an overnight job runs (never while the queue waits). Null: no wake lock (tests).</summary>
    public ISleepBlocker? OvernightSleepBlocker { get; init; }

    /// <summary>Time since the last keyboard or mouse input, for the overnight queue. Null: the PC never counts as idle.</summary>
    public Portal.AiHost.Core.Overnight.IIdleTimeProvider? IdleTime { get; init; }

    public IModelStore? Store { get; init; }

    /// <summary>Opens the model store once this host holds the single-instance lock (used when Store is null).</summary>
    public Func<IModelStore?>? OpenStore { get; init; }

    /// <summary>Opens the store for the saved settings (models folder). Used before <see cref="OpenStore"/> when set.</summary>
    public Func<HostSettings, IModelStore?>? OpenStoreFor { get; init; }

    /// <summary>Like <see cref="OpenStoreFor"/>, and also says why the store could not be opened. Used first when set.</summary>
    public Func<HostSettings, StoreOpenResult>? OpenStoreReporting { get; init; }

    /// <summary>Opens earlier models folders (settings) for listing and remove only; never creates anything.</summary>
    public Func<HostSettings, IModelStore?, IReadOnlyList<IModelStore>>? OpenPreviousStores { get; init; }

    /// <summary>Creates the voice feature (library, speech jobs) under the data root; null leaves the voice routes out.</summary>
    public Func<string, Portal.AiHost.Core.Abstractions.HardwareProfile?, Portal.AiHost.Core.Voice.VoiceService?>? CreateVoice { get; init; }

    /// <summary>Verified catalogue entries, or null when no trusted model list could be loaded (fail closed).</summary>
    public IReadOnlyList<CatalogueEntry>? Catalogue { get; init; }

    /// <summary>Optional lazy loader for the catalogue, run on startup after the single-instance lock is held.</summary>
    public Func<IReadOnlyList<CatalogueEntry>?>? LoadCatalogue { get; init; }

    /// <summary>Creates the downloader for the opened store; null disables downloads.</summary>
    public Func<IModelStoreWriter, ModelDownloader?>? CreateDownloader { get; init; }

    /// <summary>The pinned engine downloads (flavours.json). Null leaves the Engine downloads list out.</summary>
    public IReadOnlyList<Portal.AiHost.Engine.Flavours.FlavourEntry>? EngineManifest { get; init; }

    /// <summary>Client for engine downloads; the pinned URLs are the only ones used. Needed with <see cref="EngineManifest"/>.</summary>
    public HttpClient? EngineHttp { get; init; }

    /// <summary>Download options for engines (tests shorten the retry waits).</summary>
    public Portal.AiHost.Engine.Flavours.FlavourDownloadOptions? EngineDownloadOptions { get; init; }

    /// <summary>Reads Smart App Control; defaults to the registry probe.</summary>
    public Func<Portal.AiHost.Engine.Hardware.SmartAppControlState>? SmartAppControl { get; init; }

    public string HostVersion { get; init; } = "1.0.0";

    public TimeSpan QuitGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Grace for in-flight requests when Windows ends the session; the whole stop must fit in a few seconds.</summary>
    public TimeSpan SessionEndGrace { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Overrides the port list (tests).</summary>
    public IReadOnlyList<int>? Ports { get; init; }

    /// <summary>Tests: how the LAN listener binds and which sources it serves (never the real network).</summary>
    public RemoteAccessTestOptions? RemoteTest { get; init; }

    /// <summary>The image and video engine (stable-diffusion.cpp); null leaves the job routes answering engine_missing.</summary>
    public IGenerationEngine? GenerationEngine { get; init; }

    /// <summary>ffmpeg tools (MP4 output, last picture, joins); null or not installed leaves those features off.</summary>
    public IMediaTools? MediaTools { get; init; }

    /// <summary>The upscale helper client (portal-upscale.exe); null leaves upscales answering engine_missing.</summary>
    public IUpscaleHelper? Upscaler { get; init; }

    /// <summary>Local face analysis (portal-vision.exe with the face models); null leaves the face route answering engine_missing.</summary>
    public IFaceAnalyser? FaceAnalyser { get; init; }

    /// <summary>Picture and text embedding (POST /host/vision/embed). Null: the route answers engine_missing.</summary>
    public IVisionEmbedder? VisionEmbedder { get; init; }

    /// <summary>Picture captions (POST /host/vision/caption). Null: the route answers model_not_installed.</summary>
    public Portal.AiHost.Core.Vision.ICaptionWorker? Captioner { get; init; }

    /// <summary>Text recognition (POST /host/vision/ocr). Null: the route answers model_not_installed.</summary>
    public Portal.AiHost.Core.Vision.IOcrWorker? Ocr { get; init; }

    /// <summary>
    /// The music and stems engine (docs/design/music-stems.md). Null: music reports no_engine in a personal build and
    /// no_model in a packaged one. A packaged Host ignores an add-on worker whatever is set here.
    /// </summary>
    public Portal.AiHost.Core.Music.IMusicWorker? MusicWorker { get; init; }

    /// <summary>True when the Host runs from its MSIX package (the Store build). Null: detected from the process.</summary>
    public bool? IsPackaged { get; init; }

    /// <summary>Overrides the folder searched for ONNX upscale models; null uses the model store's upscale subfolder.</summary>
    public string? UpscaleModelFolder { get; init; }

    /// <summary>Overrides whether the Best quality upscale add-on is installed; null checks engines\upscale-best.</summary>
    public Func<bool>? UpscaleBestInstalled { get; init; }

    /// <summary>Overrides the estimated output megapixels per second for (tier, gpu); null uses the default baseline.</summary>
    public Func<string, bool, double>? UpscaleRate { get; init; }

    /// <summary>Optional overrides for model discovery (used in tests).</summary>
    public Portal.AiHost.Core.Discovery.DiscoveryOptions? DiscoveryOptions { get; init; }

    /// <summary>Optional roots override for deep drive scans (used in tests).</summary>
    public IReadOnlyList<string>? DiscoveryScanRoots { get; init; }

    /// <summary>Optional probed llama-server CLI capabilities provider.</summary>
    public Func<LlamaEngineFeatureCapabilities?>? LlamaFeatures { get; init; }
}

/// <summary>Test hooks for the LAN listener.</summary>
public sealed class RemoteAccessTestOptions
{
    public System.Net.IPAddress? BindAddress { get; init; }
    public Func<System.Net.IPAddress?, bool>? AllowSource { get; init; }
    public int? Port { get; init; }
    public Func<List<string>>? Addresses { get; init; }
    public TimeSpan? RelayInitialDelay { get; init; }
    public TimeSpan? RelayMaxDelay { get; init; }
}

/// <summary>An opened store, or null with a plain-language reason.</summary>
public sealed record StoreOpenResult(IModelStore? Store, string? Problem);

/// <summary>
/// The running host: runtime, HTTP server, admin pipe and safe-mode marker. <see cref="StartAsync"/> returns null
/// when another host already owns this user's pipe (the caller then sends <c>show</c> and exits).
/// </summary>
public sealed partial class HostShell : IAsyncDisposable
{
    private readonly HostShellOptions _o;
    private readonly TaskCompletionSource _quit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ControlPipeServer _pipe = null!;
    private ClientRegistry? _registry;
    private FairScheduler? _scheduler;
    private Portal.AiHost.Core.Voice.VoiceService? _voice;
    private Portal.AiHost.Core.Backends.ExternalBackendHub? _externalBackends;
    private Portal.AiHost.Core.Routing.CloudRoutingService? _cloudRouting;
    private Portal.AiHost.Core.Remote.Peers.PeerHostHub? _peerHosts;
    public Portal.AiHost.Core.Backends.ComfyUi.ComfyUiBackend? ComfyUi { get; private set; }

    /// <summary>The cloud video backend (personal build; off until the user adds a key, or the test provider is switched on).</summary>
    public Portal.AiHost.Core.Cloud.CloudRenderService? CloudRender { get; private set; }

    private System.Net.Http.HttpClient? _cloudHttp;
    public Portal.AiHost.Core.Backends.A1111.A1111Backend? A1111 { get; private set; }
    private SettingsStore<HostSettings> _settings = null!;
    private SafeModeMarker? _marker;
    private readonly Lock _showGate = new();
    private EventHandler<string?>? _showRequested;
    private List<string?>? _pendingShows = [];
    private IModelStore? _store;
    private IReadOnlyList<CatalogueEntry>? _catalogue;
    private HardwareProfile? _startupHardware;
    private bool _ownsStore;
    private readonly Lock _inUseGate = new();
    private ModelNotes? _notes;
    private Task _inUseChain = Task.CompletedTask;
    private readonly Dictionary<string, string> _inUse = new(StringComparer.Ordinal); // kind -> model marked in use
    private readonly List<(IEngineSupervisor Supervisor, EventHandler<EngineStateChange> Handler)> _inUseHandlers = [];
    private int _quitting;
    private volatile bool _sessionEnding;
    private volatile string _loadModelTrayLabel = "Load model";
    private volatile string _unloadModelTrayLabel = "Unload model";

    private readonly NotificationCenter _notifyCenter;
    private readonly NotificationEvents _notify;
    private readonly CancellationTokenSource _notifyStop = new();
    private Portal.AiHost.Core.Remote.IBusyDetector? _gpuBusy;

    /// <summary>"Another program uses the graphics card" (information for GET /host/performance); null under a test data root.</summary>
    private Portal.AiHost.Core.Runtime.GpuPressureTracker? _gpuPressure;

    /// <summary>The "pause video jobs while gaming" decision (null under a test data root: nothing is ever held).</summary>
    private Portal.AiHost.Core.Generation.GamingPause? _mediaPause;

    private long? _gpuTotalVram;
    private bool _gpuTotalRead;

    /// <summary>Dedicated memory of the one graphics card, read once (on the sampler's thread); null with none or several.</summary>
    private long? GpuTotalVram()
    {
        if (!_gpuTotalRead)
        {
            _gpuTotalRead = true;
            if (_startupHardware is { } cached)
            {
                _gpuTotalVram = Portal.AiHost.Core.Runtime.GpuPressureTracker.SingleGpuTotal(cached);
            }
            else if (_o.Hardware is { } probe)
            {
                try
                {
                    _gpuTotalVram = Portal.AiHost.Core.Runtime.GpuPressureTracker.SingleGpuTotal(probe.ProbeAsync(CancellationToken.None).GetAwaiter().GetResult());
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    _gpuTotalVram = null;
                }
            }
        }

        return _gpuTotalVram;
    }

    internal async Task ReprobeHardwareAsync(CancellationToken ct)
    {
        if (_o.Hardware is IReprobableHardwareProbe reprobable)
        {
            try
            {
                _startupHardware = await reprobable.ReprobeAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _startupHardware = null;
            }
        }
        else if (_o.Hardware is { } probe)
        {
            try
            {
                _startupHardware = await probe.ProbeAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _startupHardware = null;
            }
        }

        _gpuTotalRead = false;
        _dashboardUnifiedRead = false;
        await Runtime.ApplyPerformanceAsync(ct).ConfigureAwait(false);
        if (Engines is { } engines)
        {
            await engines.RefreshHardwareAsync(ct, force: true).ConfigureAwait(false);
        }
    }

    private HostShell(HostShellOptions options)
    {
        _o = options;
        _notifyCenter = new NotificationCenter(
            new DelegateNotifier(r => ToastSink?.Invoke(r) ?? false),
            () => _settings?.Current ?? new HostSettings(),
            () => _o.EaseOffSensors?.IsFullscreen() == true,
            windowOpen: () => _pipe is { ConnectionCount: > 0 });
        _notify = new NotificationEvents(_notifyCenter);
    }

    /// <summary>
    /// Shows a Windows notification (the tray icon). Null in test mode and when there is no icon, so nothing is shown;
    /// the approval window then opens as before.
    /// </summary>
    public Func<ToastRequest, bool>? ToastSink { get; set; }

    public AiHostRuntime Runtime { get; private set; } = null!;

    /// <summary>The HomeLab tab: the saved list and the checks. Null until the host has started.</summary>
    public Portal.AiHost.Core.HomeLab.HomeLabCenter? HomeLab { get; private set; }

    public AiHostServer Server { get; private set; } = null!;

    /// <summary>"Other devices": paired devices, the pairing code and the LAN listener.</summary>
    public RemoteAccess Remote { get; private set; } = null!;

    /// <summary>Capability negotiation and model leases (docs/design/model-negotiation-core.md).</summary>
    public Portal.AiHost.Core.Negotiation.ModelNegotiationService? Negotiation { get; private set; }

    /// <summary>Per-app pause and priority (the client registry).</summary>
    internal Portal.AiHost.Core.Abstractions.IAppControls? AppControls => _registry;

    /// <summary>The display name an app registered with, or null.</summary>
    internal string? AppNameOf(string appId)
    {
        try
        {
            return _registry?.ListAsync(CancellationToken.None).GetAwaiter().GetResult()
                .FirstOrDefault(c => c.AppId == appId && !c.Revoked)?.AppName;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    /// False once an app is paused or has no live token for this device, or a device lost Model control: such callers'
    /// model leases end at once (docs/specs/model-negotiation.md 3.3).
    /// </summary>
    private bool NegotiationCallerActive(string appId, string? deviceId)
    {
        if (_registry is not { } registry || registry.Get(appId).Paused)
        {
            return false;
        }

        if (deviceId is not null && Remote?.Devices.Find(deviceId) is not { ModelControl: true })
        {
            return false;
        }

        var device = deviceId ?? Portal.AiHost.Core.Abstractions.ClientPrincipal.LocalDevice;
        try
        {
            return registry.ListAsync(CancellationToken.None).GetAwaiter().GetResult()
                .Any(c => c.AppId == appId && c.DeviceId == device && !c.Revoked);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return true; // an unreadable registry never ends leases; their own expiry still does
        }
    }

    /// <summary>Server or client mode (use the paired PC's AI).</summary>
    public ClientModeController ClientMode { get; private set; } = null!;

    /// <summary>Image and video jobs (POST /host/image/jobs, /host/video/jobs).</summary>
    public GenerationService Generation { get; private set; } = null!;

    /// <summary>The overnight queue (admin pipe only), or null before it is created.</summary>
    public Portal.AiHost.Core.Overnight.OvernightQueueService? OvernightQueue { get; private set; }

    /// <summary>Runs the overnight queue, or null before it is created.</summary>
    public Portal.AiHost.Core.Overnight.OvernightQueueRunner? Overnight { get; private set; }

    /// <summary>Files the generation sweep published at this start (finished leftovers of a crash).</summary>
    private IReadOnlyList<string> _sweptPublished = [];

    private UploadService? _uploads;
    private Portal.AiHost.Core.Music.MusicService? _music;

    /// <summary>The music and stems service, or null before it is created.</summary>
    internal Portal.AiHost.Core.Music.MusicService? Music => _music;

    /// <summary>True from the start of a quit (pipe, tray or session end).</summary>
    public bool IsQuitting => Volatile.Read(ref _quitting) != 0;

    public SafeModeMarker Marker => _marker!;

    public ControlPipeServer Pipe => _pipe;

    public SettingsStore<HostSettings> Settings => _settings;

    public IModelStore? Store => _store;

    internal HostPaths PathsForTests => _o.Paths;

    /// <summary>Catalogue, downloads and remove for the models page.</summary>
    internal ModelCenter Models { get; private set; } = null!;

    /// <summary>The Engine downloads list; null when no engine list is configured.</summary>
    internal EngineCenter? Engines { get; private set; }

    /// <summary>Idle unload after this long for a kind, or null to keep it loaded: settings, and 5 minutes on battery.</summary>
    public TimeSpan? IdleUnloadFor(string kind)
    {
        var (keep, seconds) = IdlePolicyFor(kind);
        if (keep)
        {
            return null;
        }

        // An app's model lease holds the model; the idle countdown starts again when the last lease ends.
        var idle = TimeSpan.FromSeconds(seconds);
        return Runtime is { } runtime && runtime.Residency.HeldByLease(kind, idle) ? null : idle;
    }

    internal (bool KeepLoaded, int IdleUnloadSeconds) IdlePolicyFor(string kind)
    {
        var s = _settings?.Current;
        var secondSlot = ModelSlots.IsSecond(kind); // a device's second model follows the kind's idle time, but is never kept loaded
        var k = s is not null && s.Kinds.TryGetValue(ModelSlots.KindOf(kind), out var v) ? v : null;
        if (k?.KeepLoaded == true && !secondSlot)
        {
            return (true, 0);
        }

        var seconds = k?.IdleUnloadSeconds is > 0 and var n ? n : 600;
        bool battery;
        try
        {
            battery = _o.Hardware?.IsOnBattery == true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            battery = false;
        }

        return (false, battery ? Math.Min(seconds, 300) : seconds);
    }

    /// <summary>
    /// The window asked to be shown (pipe <c>show</c>, tray Open, or an approval request). Requests made before
    /// the first handler is added are kept and delivered to it, so an early <c>show</c> is never lost.
    /// </summary>
    public event EventHandler<string?>? ShowRequested
    {
        add
        {
            List<string?>? replay;
            lock (_showGate)
            {
                _showRequested += value;
                replay = _pendingShows;
                _pendingShows = null;
            }

            foreach (var page in replay ?? [])
            {
                value?.Invoke(this, page);
            }
        }
        remove
        {
            lock (_showGate)
            {
                _showRequested -= value;
            }
        }
    }

    /// <summary>Completes after a clean quit.</summary>
    public Task Completion => _done.Task;

    public static async Task<HostShell?> StartAsync(HostShellOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var shell = new HostShell(options);
        var handler = new ControlHandler(shell);
        // Hold the name now (single instance) but answer only once everything is up: a window that connects
        // during startup waits, and its show or quit is handled after startup instead of hitting a half-built host.
        // Production enforces strict MSIX package / sibling exe verification; isolated test-root hosts still verify SameUser.
        Func<int, bool>? pipePolicy = options.Paths.TestMode
            ? CreateTestModePipePolicy()
            : null;
        var pipe = ControlPipeServer.TryStart(options.Paths.PipeName, handler.HandleAsync, acceptNow: false, allowClientPid: pipePolicy);
        if (pipe is null)
        {
            return null;
        }

        shell._pipe = pipe;
        try
        {
            await shell.StartCoreAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await shell.AbortStartAsync().ConfigureAwait(false);
            throw;
        }

        pipe.Begin();
        return shell;
    }

    private static Func<int, bool> CreateTestModePipePolicy()
    {
        var resolver = new Portal.AiHost.Platform.Windows.Identity.WindowsCallerIdentityResolver();
        return pid => pid > 0 && resolver.Describe(pid).SameUser;
    }

    private async Task StartCoreAsync(CancellationToken ct)
    {
        var root = _o.Paths.DataRoot;
        var hwTask = _o.Hardware is { } probe ? Task.Run(() => probe.ProbeAsync(ct), ct) : null;
        var catalogueTask = _o.Catalogue is not null
            ? Task.FromResult<IReadOnlyList<CatalogueEntry>?>(_o.Catalogue)
            : _o.LoadCatalogue is { } loadCat
                ? Task.Run(loadCat, ct)
                : Task.FromResult<IReadOnlyList<CatalogueEntry>?>(null);

        _marker = SafeModeMarker.Begin(root);
        _settings = HostSettingsFile.Create(root);
        var settings = _settings.Load();
        if (_o.Store is null && _o.OpenStoreReporting is { } open)
        {
            var opened = open(settings);
            _store = opened.Store;
            _ownsStore = true;
            StoreProblem = opened.Problem;
        }
        else
        {
            _store = _o.Store ?? _o.OpenStoreFor?.Invoke(settings) ?? _o.OpenStore?.Invoke();
            _ownsStore = _o.Store is null;
        }

        var previous = _o.OpenPreviousStores?.Invoke(settings, _store) ?? [];
        await ReleaseStaleInUseAsync(ct).ConfigureAwait(false);
        foreach (var sup in _o.Supervisors.Values)
        {
            EventHandler<EngineStateChange> handler = (_, change) => QueueInUse(sup, change);
            sup.StateChanged += handler;
            _inUseHandlers.Add((sup, handler));
        }

        _registry = new ClientRegistry(new ClientRegistryOptions { DataDirectory = root }, _o.KeyProtector);
        _scheduler = new FairScheduler(new FairSchedulerOptions
        {
            AppControls = _registry,
            BatchGate = EvaluateBatchSchedule,
            // Held batch work may run again: warm its model up in the background, once per resume.
            BatchResumed = kind => Runtime?.WarmUpForBatch(kind),
        });
        _settings.Changed += OnSettingsChanged;
        Portal.AiHost.Core.Backends.BuiltInProfiles.UseCustom(Portal.AiHost.Core.Backends.CustomBackendProfiles.Load(root,
            line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line)));
        // No cloud connection exists in this host yet: the policy and cap are saved and shown, and requests stay local.
        var routingSpend = new Portal.AiHost.Core.Routing.CloudSpendStore(root);
        _cloudRouting = new Portal.AiHost.Core.Routing.CloudRoutingService(
            routingSpend,
            Portal.AiHost.Core.Routing.NoCloudKeys.Instance,
            () => Portal.AiHost.Core.Dashboard.CloudPriceEstimates.Load(root));
        _externalBackends = new Portal.AiHost.Core.Backends.ExternalBackendHub(
            new Portal.AiHost.Core.Backends.BackendStore(root, _o.BackendKeyProtector),
            _o.ExternalBackendOptions ?? new Portal.AiHost.Core.Backends.ExternalBackendHubOptions
            {
                Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
            });
        _peerHosts = new Portal.AiHost.Core.Remote.Peers.PeerHostHub(
            new Portal.AiHost.Core.Remote.Peers.PeerHostStore(root, _o.SecretProtector, allowLoopback: _o.Paths.TestMode),
            new Portal.AiHost.Core.Remote.Peers.PeerHostHubOptions
            {
                Connector = _o.ClientConnector,
                AllowLoopback = _o.Paths.TestMode,
                FallbackToLocal = () => _externalBackends.FallbackToLocal,
                Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
            });
        ComfyUi = new Portal.AiHost.Core.Backends.ComfyUi.ComfyUiBackend(
            new Portal.AiHost.Core.Backends.ComfyUi.ComfyUiStore(root),
            new Portal.AiHost.Core.Backends.ComfyUi.ComfyUiBackendOptions
            {
                Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
            });
        _cloudHttp = new System.Net.Http.HttpClient(new System.Net.Http.SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        CloudRender = new Portal.AiHost.Core.Cloud.CloudRenderService(
            new Portal.AiHost.Core.Cloud.CloudRenderStore(root),
            new Portal.AiHost.Core.Cloud.CloudSpendStore(root),
            new Portal.AiHost.Core.Backends.BackendStore(root, _o.BackendKeyProtector),
            _cloudHttp,
            () => (_o.MediaTools as Portal.AiHost.Engine.FfmpegRunner)?.ExePath,
            new Portal.AiHost.Core.Cloud.CloudRenderOptions { Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line), Budget = routingSpend });
        routingSpend.IdleGate = CloudRender.RunWhileIdle;
        A1111 = new Portal.AiHost.Core.Backends.A1111.A1111Backend(
            new Portal.AiHost.Core.Backends.A1111.A1111Store(root),
            new Portal.AiHost.Core.Backends.A1111.A1111BackendOptions
            {
                Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
            });
        if (hwTask is not null)
        {
            try
            {
                _startupHardware = await hwTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _startupHardware = null; // The mid tier is used when the probe fails.
            }
        }

        settings = MapOlderMemoryShare(settings, _startupHardware);
        _catalogue = await catalogueTask.ConfigureAwait(false);

        Models = new ModelCenter(_store, _catalogue,
            _store is IModelStoreWriter writer ? _o.CreateDownloader?.Invoke(writer) : null,
            _o.Hardware, () => _settings.Current, kind => Runtime?.GetActive(kind)?.ModelId, PushDownloadAsync,
            isLoaded: IsLoaded, previousStores: previous)
        {
            ImageVideoEnginePresent = _o.GenerationEngine is { } generation ? () => generation.Check().Present : null,
            DismissedPathsFile = Path.Combine(root, "dismissed-models.json"),
            StartupDiscoveryOptions = _o.DiscoveryOptions,
            PushDiscovery = PushDiscoveryAsync,
            Hooks = new ModelCenterHooks
            {
                Notes = _notes = new ModelNotes(Path.Combine(root, "model-notes.json")),
                ClearActive = ClearActiveAsync,
                Activate = ActivateAsync,
                StopEngines = StopEnginesAsync,
                RefreshActive = RefreshActiveAsync,
                ReconcileActive = ReconcileActiveModelsAsync,
                ApplyMovedFolder = ApplyMovedFolder,
                PushStore = PushStoreAsync,
                SetMaintenance = msg => { if (Runtime is { } r) r.MaintenanceMessage = msg; },
                RememberFolder = RememberFolder,
                ForgetFolder = ForgetFolder,
            },
        };

        _voice = _o.CreateVoice?.Invoke(root, _startupHardware);
        StartDashboard(root);
        if (_voice is not null && _dashboard is not null)
        {
            _voice.Dashboard = _dashboard.Store;
        }

        Runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Dashboard = _dashboard?.Collector,
            Registry = _registry,
            Scheduler = _scheduler,
            AppControls = _registry,
            Supervisors = _o.Supervisors,
            Hardware = _o.Hardware,
            Planner = new() { MaxMemoryPercent = settings.MaxMemoryPercent, Backend = settings.Backend },
            Settings = () => _settings.Current,
            Catalogue = _catalogue,
            Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
            EngineLog = _o.EngineLog,
            HostVersion = _o.HostVersion,
            SafeMode = _marker.SafeMode,
            IdlePolicy = IdlePolicyFor,
            UsageProbe = _o.UsageProbe,
            GpuPressure = _gpuPressure = _o.Paths.TestMode ? null : new Portal.AiHost.Core.Runtime.GpuPressureTracker(),
            EaseOffSensors = _o.EaseOffSensors,
            Voice = _voice,
            ExternalBackends = _externalBackends,
            CloudRouting = _cloudRouting,
            PeerHosts = _peerHosts,
            LlamaEngineCapabilitiesProvider = _o.LlamaFeatures,
            ModelsDirectoryProvider = () => _store?.Location.Path,
            PromptCacheDataDirectoryProvider = () => _o.Paths.DataRoot,
            DraftModelResolver = ResolveDraftModelFileAsync,
            Health = new HealthSources
            {
                EngineFiles = _o.EngineFiles,
                StoreFreeBytes = () => _store?.Location.FreeBytes,
                DamagedReason = id => _notes?.DamagedReason(id),
                LanNetwork = () =>
                {
                    var s = _settings.Current.Remote;
                    if (!s.Enabled)
                    {
                        return (false, s.Port, NetworkProfileNames.Unknown, NetworkAdapterKinds.Unknown, FirewallRuleStatuses.Unknown);
                    }

                    var snap = Remote?.Snapshot();
                    if (snap is not null)
                    {
                        return (snap.Enabled, snap.Port, snap.NetworkProfile, snap.NetworkAdapterKind, snap.FirewallStatus);
                    }

                    var p = Portal.AiHost.Platform.Windows.Security.WindowsLanNetworkProbe.Inspect(s.Port);
                    return (true, s.Port, p.Profile, p.AdapterKind, p.FirewallStatus);
                },
            },
        }, ct).ConfigureAwait(false);
        Runtime.BatchGate = EvaluateBatchSchedule;

        // A game or a busy graphics card ending lets held batch work go at once (the 15 second loop is the backstop).
        Runtime.BatchScheduler.Changed += () => _scheduler?.NotifyScheduleChanged();

        if (_o.EngineManifest is { } manifest && _o.EngineHttp is { } engineHttp)
        {
            var engineStore = new Portal.AiHost.Engine.Flavours.FlavourStore(
                Portal.AiHost.Engine.Flavours.FlavourStore.DefaultRoot(root));
            Engines = new EngineCenter(manifest, engineStore,
                new Portal.AiHost.Engine.Flavours.FlavourDownloader(engineHttp, engineStore, options: _o.EngineDownloadOptions),
                _o.SmartAppControl ?? (() => Portal.AiHost.Engine.Hardware.SmartAppControl.Read()), PushEngineDownloadAsync, _o.Hardware);
            var engines = Engines;
            Runtime.HardwareInfo = engines.Capabilities;
        }

        Generation = CreateGeneration(root);
        Generation.CloudConfirmationNeeded += r => _ = PushCloudConfirmAsync(r);
        StartOvernight(root);

        Runtime.EngineStateChanged += (_, change) => { PushEngineStateAsync(change).Observe("pipe.engine_state"); _notify.OnEngineState(change); };
        _registry.RequestPending += (_, info) => PushApprovalAsync(info).Observe("pipe.approval");

        Remote = new RemoteAccess(Runtime, new RemoteAccessOptions
        {
            DataDirectory = root,
            KeyProtector = _o.KeyProtector,
            RevokeDevice = id => _registry.RevokeDevice(id),
            ModelHost = new ShellModelHost(this),
            // Under a test data root the listener never leaves this PC (a listener on the network raises a firewall prompt).
            BindAddress = _o.RemoteTest?.BindAddress ?? (_o.Paths.TestMode || _o.RemoteTest is not null ? System.Net.IPAddress.Loopback : null),
            AllowSource = _o.RemoteTest?.AllowSource,
            PortOverride = _o.RemoteTest?.Port ?? (_o.Paths.TestMode ? 0 : null),
            Addresses = _o.RemoteTest?.Addresses,
            UseDefaultRelay = !_o.Paths.TestMode,
            RelayInitialDelay = _o.RemoteTest?.RelayInitialDelay,
            RelayMaxDelay = _o.RemoteTest?.RelayMaxDelay,
            BusyDetector = _o.Paths.TestMode ? null : (_gpuBusy = new Portal.AiHost.Core.Remote.CompositeBusyDetector(new Portal.AiHost.Platform.Windows.Usage.FullScreenGameDetector(), new Portal.AiHost.Platform.Windows.Usage.GpuLoadDetector(log: line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
                pressure: _gpuPressure, totalVram: GpuTotalVram))),
            NetworkPostureProbe = port =>
            {
                var p = Portal.AiHost.Platform.Windows.Security.WindowsLanNetworkProbe.Inspect(port);
                return (p.Profile, p.AdapterKind, p.FirewallStatus);
            },
        });
        Remote.Changed += () => PushRemoteChangedAsync().Observe("pipe.remote_changed");
        Generation.DeviceMayUse = (device, model) => Remote.Devices.Find(device) is not { } d || d.AllowedModels.Count == 0 ||
            d.AllowedModels.Contains(model, StringComparer.Ordinal);
        Remote.Alert += a => PushDeviceAlertAsync(a).Observe("pipe.device_alert");

        // Capability negotiation (docs/specs/model-negotiation.md): routes, leases and the 15 second reaper.
        var storeBuild = _o.IsPackaged ?? HostPaths.IsPackaged;
        Negotiation = new Portal.AiHost.Core.Negotiation.ModelNegotiationService(new ShellNegotiationHost(this, () => storeBuild),
            TimeProvider.System, Runtime.Residency, new Portal.AiHost.Core.Negotiation.ModelNegotiationOptions { CallerActive = NegotiationCallerActive });
        Portal.AiHost.Core.Negotiation.NegotiationRoutes.Map(Runtime.Pipeline, Negotiation);
        Negotiation.RunReaperAsync().Observe("negotiation.reaper");
        var negotiation = Negotiation;
        _registry.Changed += (_, _) => negotiation.Sweep(); // a paused app's leases end at once
        Remote.Changed += negotiation.Sweep; // so do those of a device that lost Model control

        async Task StartServerAsync() => Server = await AiHostServer.StartAsync(Runtime, new AiHostServerOptions
        {
            TestMode = _o.Paths.TestMode,
            Ports = _o.Ports,
            DiscoveryPath = _o.Paths.DiscoveryPath,
            CallerResolver = _o.CallerResolver,
        }, ct).ConfigureAwait(false);

        async Task ApplyRemoteStartupAsync()
        {
            // Client mode never listens: the suspension is in place before the first Apply, so nothing opens even briefly.
            if (settings.Mode == HostModes.Client)
            {
                await Remote.SuspendAsync(true, ct).ConfigureAwait(false);
            }

            await Remote.ApplyAsync(settings.Remote, ct).ConfigureAwait(false);
        }

        await Task.WhenAll(
            StartServerAsync(),
            Runtime.ApplyPerformanceAsync(ct),
            LoadActiveModelsAsync(ct),
            ApplyRemoteStartupAsync()).ConfigureAwait(false);

        ClientMode = new ClientModeController(Runtime, Remote, new ClientModeOptions
        {
            CreateLink = () => _o.SecretProtector is null
                ? null
                : new Portal.AiHost.Core.Remote.Client.RemoteHostLink(new Portal.AiHost.Core.Remote.Client.ClientStateStore(root, _o.SecretProtector),
                    _o.ClientConnector ?? new Portal.AiHost.Core.Remote.Client.LanConnector(Portal.AiHost.Core.Remote.Client.LanConnector.LinkConnectTimeout),
                    relayFactory: (url, fingerprint) => new Portal.AiHost.Core.Remote.Client.RelayConnector(url, fingerprint,
                        admission: new Portal.AiHost.Core.Remote.Client.ClientStateStore(root, _o.SecretProtector).LoadRelayAdmission())),
            PersistMode = SaveMode,
            InitialFallback = settings.ClientFallback,
            InitialRelayMode = settings.RelayMode,
            InitialPromptShown = settings.FallbackPromptShown,
            PersistPrefs = SaveClientPrefs,
            State = _o.SecretProtector is null ? null : new Portal.AiHost.Core.Remote.Client.ClientStateStore(root, _o.SecretProtector),
            PairingConnector = _o.ClientConnector,
            AppModels = _o.SecretProtector is null ? null : new Portal.AiHost.Core.Remote.Client.AppModelStore(new Portal.AiHost.Core.Remote.Client.ClientStateStore(root, _o.SecretProtector).Directory),
        });
        Runtime.ClientStatus = () => ClientMode.StatusRemote();
        ClientMode.Changed += () => PushRemoteChangedAsync().Observe("pipe.client_changed");
        await ClientMode.RestoreAsync(settings.Mode, ct).ConfigureAwait(false);

        // A move that did not finish removing its old copies (crash, locked file) is finished, or named, at every start.
        Task.Run(async () =>
        {
            try
            {
                await Models.ReconcilePreviousMoveAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Retried at the next start; the folder stays listed under earlier folders.
            }
        }).Observe("model.reconcile_move");

        var keepLoaded = settings.Kinds.Where(k => k.Value.KeepLoaded).Select(k => k.Key).ToList();
        Runtime.AutoLoadAsync(keepLoaded, CancellationToken.None).Observe("host.auto_load");
        if (!_o.Paths.TestMode || _o.DiscoveryOptions is not null)
        {
            Models.StartStartupDiscoveryAsync(_o.DiscoveryOptions).Observe("model.startup_discovery");
        }
        var homeLabProbes = new Portal.AiHost.Core.HomeLab.HomeLabProbes();
        var homeLabMonitor = new Portal.AiHost.Core.HomeLab.HomeLabMonitor(
            homeLabProbes,
            isPaused: () => _mediaPause?.IsPaused == true || _o.EaseOffSensors?.IsFullscreen() == true);
        homeLabMonitor.WentDown += service => _notify.OnHomeLabDown(service.Name);
        HomeLab = new Portal.AiHost.Core.HomeLab.HomeLabCenter(
            new Portal.AiHost.Core.HomeLab.HomeLabStore(_o.Paths.DataRoot), homeLabMonitor, homeLabProbes);
        if (!_o.Paths.TestMode)
        {
            HomeLab.Start(); // A test run never probes anything.
        }

        Task.Run(() => NotificationLoopAsync(_notifyStop.Token)).Observe("host.notifications");
        if (_mediaPause is { } mediaPause)
        {
            Task.Run(() => MediaPauseLoopAsync(mediaPause, _notifyStop.Token)).Observe("host.media_pause");
        }
    }

    /// <summary>
    /// First read after an update: an older memory share (percent of RAM) becomes the byte limit, saved through the
    /// settings store like any other change. Nothing is saved for a new install or when the file cannot be written.
    /// </summary>
    private HostSettings MapOlderMemoryShare(HostSettings settings, HardwareProfile? hw)
    {
        if (settings.MemoryLimitBytes is not null || hw is null
            || _settings.LoadState is not (SettingsLoadState.Loaded or SettingsLoadState.Migrated))
        {
            return settings;
        }

        try
        {
            var limits = PerformanceModel.Resolve(settings, hw);
            settings.MemoryLimitBytes = limits.MemoryLimitBytes;
            if (settings.MaxMemoryPercent != 80 && settings.Preset == PerformancePresets.Balanced)
            {
                settings.Preset = PerformancePresets.Custom; // the user chose their own share
            }

            _settings.Save(settings);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Not saved: the older share still applies through the same resolver.
        }

        return _settings.Current;
    }

    public ControlStatus BuildControlStatus() => new()
    {
        Status = WithMusic(Runtime.BuildStatus(null, Models?.ProfileIfReady())),
        SafeMode = Runtime.SafeMode,
        UncleanExits = _marker?.UncleanExits ?? 0,
        BaseUrl = Server?.BaseUrl,
        UpgradeModelId = Models?.UpgradeModelId,
        OnBattery = SafeBattery(),
        StoreProblem = StoreProblem,
        SettingsReadFailed = _settings.FailClosedTriggered
            || _settings.LoadState is SettingsLoadState.Corrupt or SettingsLoadState.NewerSchema or SettingsLoadState.Unavailable,
    };

    // The window (not apps) also learns whether music and stems can run, for the Music card.
    private HostStatus WithMusic(HostStatus status)
    {
        status.Generation = Runtime.WithMusicForWindow(status.Generation);
        return status;
    }

    /// <summary>Why the models folder could not be opened, or null.</summary>
    public string? StoreProblem { get; private set; }

    private bool SafeBattery()
    {
        try
        {
            return _o.Hardware?.IsOnBattery == true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// The tray icon was clicked. When a window is connected it is told to show the pop-up and true is returned;
    /// otherwise false, and the caller starts the window with the pop-up switch.
    /// </summary>
    public bool RequestTrayPopup(int x, int y)
    {
        if (_pipe is not { ConnectionCount: > 0 })
        {
            return false;
        }

        _pipe.BroadcastAsync(ControlTypes.EventTrayPopup,
            JsonSerializer.SerializeToElement(new TrayPopupEvent { X = x, Y = y }, AiHostJsonContext.Default.TrayPopupEvent))
            .Observe("pipe.tray_popup");
        return true;
    }

    /// <summary>Localized tray menu labels received from the window.</summary>
    public event EventHandler<TrayLabelsCommand>? TrayLabelsUpdated;

    public string LoadModelTrayLabel => _loadModelTrayLabel;

    public string UnloadModelTrayLabel => _unloadModelTrayLabel;

    internal void UpdateTrayLabels(TrayLabelsCommand labels)
    {
        if (!string.IsNullOrWhiteSpace(labels.LoadModel)) _loadModelTrayLabel = labels.LoadModel;
        if (!string.IsNullOrWhiteSpace(labels.UnloadModel)) _unloadModelTrayLabel = labels.UnloadModel;
        TrayLabelsUpdated?.Invoke(this, labels);
    }

    public void RequestShow(string? page)
    {
        if (_pipe is { UiConnectionCount: > 0 })
        {
            _pipe.BroadcastAsync(ControlTypes.EventShowWindow,
                JsonSerializer.SerializeToElement(new ShowRequest { Page = page }, AiHostJsonContext.Default.ShowRequest))
                .Observe("pipe.show_window");
            return;
        }

        EventHandler<string?>? handler;
        lock (_showGate)
        {
            if (_pendingShows is { } pending)
            {
                pending.Add(page);
                return;
            }

            handler = _showRequested;
        }

        handler?.Invoke(this, page);
    }

    /// <summary>Starts a clean quit (tray Exit, tray Stop host, or pipe <c>quit</c>); safe to call more than once.</summary>
    public void RequestQuit(bool closeApp = false) => QuitAsync(closeApp).Observe("host.quit");

    public Task QuitAsync() => QuitAsync(closeApp: false);

    public async Task QuitAsync(bool closeApp)
    {
        if (Interlocked.Exchange(ref _quitting, 1) != 0)
        {
            await _done.Task.ConfigureAwait(false);
            return;
        }

        if (_pipe is { ConnectionCount: > 0 })
        {
            await GuardAsync(() => _pipe.BroadcastAndFlushAsync(
                ControlTypes.EventHostStopping,
                JsonSerializer.SerializeToElement(new HostStoppingEvent { CloseApp = closeApp }, AiHostJsonContext.Default.HostStoppingEvent),
                TimeSpan.FromMilliseconds(500))).ConfigureAwait(false);
        }

        _quit.TrySetResult();
        Guard(() => _notifyStop.Cancel());
        Guard(() => Negotiation?.Dispose());
        try
        {
            await StopPartsAsync(_sessionEnding ? _o.SessionEndGrace : _o.QuitGrace).ConfigureAwait(false);
            Guard(() => _marker?.EndClean());
        }
        finally
        {
            _done.TrySetResult();
        }
    }

    /// <summary>
    /// Every step on its own guard, so one failure never skips the discovery delete or the clean-exit marker.
    /// Works on a half-started host too (null parts are skipped).
    /// </summary>
    /// <summary>Saves the mode (atomically, through the settings store).</summary>
    private void SaveMode(string mode)
    {
        var current = _settings.Current;
        if (current.Mode == mode)
        {
            return;
        }

        current.Mode = mode;
        _settings.Save(current);
    }

    /// <summary>Saves the client-mode choices (fallback, relay mode, prompt flag) atomically, through the settings store.</summary>
    private void SaveClientPrefs(string? fallback, string relayMode, bool promptShown)
    {
        var current = _settings.Current;
        if (current.ClientFallback == fallback && current.RelayMode == relayMode && current.FallbackPromptShown == promptShown)
        {
            return;
        }

        current.ClientFallback = fallback;
        current.RelayMode = relayMode;
        current.FallbackPromptShown = promptShown;
        _settings.Save(current);
    }

    private async Task StopPartsAsync(TimeSpan grace)
    {
        await GuardAsync(async () =>
        {
            if (HomeLab is { } homeLab)
            {
                await homeLab.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);

        // Downloads stop first and keep their partial files, so the next start can resume them.
        await GuardAsync(async () =>
        {
            if (Models is { } m)
            {
                await m.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        // The overnight queue stops before the jobs it submitted: a running item goes back to the queue (wake lock released).
        await GuardAsync(async () =>
        {
            if (Overnight is { } overnight)
            {
                await overnight.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        // Running image and video jobs end first (their engine processes are killed and their partial files removed).
        await GuardAsync(async () =>
        {
            if (Generation is { } generation)
            {
                await generation.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await GuardAsync(async () =>
        {
            if (_music is { } music)
            {
                await music.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await GuardAsync(() =>
        {
            _uploads?.Dispose();
            (_o.FaceAnalyser as IDisposable)?.Dispose();
            (_o.VisionEmbedder as IDisposable)?.Dispose();
            (_o.Captioner as IDisposable)?.Dispose();
            (_o.Ocr as IDisposable)?.Dispose();
            return Task.CompletedTask;
        }).ConfigureAwait(false);
        await GuardAsync(() => Runtime?.StopAsync(grace) ?? Task.CompletedTask).ConfigureAwait(false);
        await GuardAsync(async () =>
        {
            if (ClientMode is { } clientMode)
            {
                await clientMode.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await GuardAsync(async () =>
        {
            if (Remote is { } remote)
            {
                await remote.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await GuardAsync(() => Server?.StopAsync() ?? Task.CompletedTask).ConfigureAwait(false);
        await GuardAsync(async () =>
        {
            if (Runtime is { } r)
            {
                await r.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await GuardAsync(async () =>
        {
            if (_voice is { } v)
            {
                await v.DisposeAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        await GuardAsync(DrainInUseAsync).ConfigureAwait(false);
        Guard(() => _registry?.Dispose());
        Guard(() => _scheduler?.Dispose());
        Guard(() => _externalBackends?.Dispose());
        Guard(() => _peerHosts?.Dispose());
        Guard(() => ComfyUi?.Dispose());
        Guard(() => _cloudHttp?.Dispose());
        Guard(() => A1111?.Dispose());
        Guard(StopDashboard); // last: the final loaded time and unloads of the engines above are written too

        // The store lock goes first and the control pipe last: a new host can only start once the pipe is free, so
        // it never meets a store that the old host still holds.
        if (_ownsStore)
        {
            Guard(() => (_store as IDisposable)?.Dispose());
        }

        await GuardAsync(async () => await _pipe.DisposeAsync().ConfigureAwait(false)).ConfigureAwait(false);
    }

    // ---- in-use marks ---------------------------------------------------------------------------

    /// <summary>True while any engine that is not stopped still runs with this model (its file may be open).</summary>
    private bool IsLoaded(string modelId) =>
        _o.Supervisors.Values.Any(s => s.State is not EngineState.Stopped && s.Current?.ModelId == modelId);

    /// <summary>
    /// Keeps the store's in-use marks in step with the engines, so the store itself refuses to remove a model an
    /// engine has open. Updates run one after another in event order.
    /// </summary>
    private void QueueInUse(IEngineSupervisor sup, EngineStateChange change)
    {
        if (_store is null)
        {
            return;
        }

        var modelId = change.State is EngineState.Stopped ? null : sup.Current?.ModelId;
        lock (_inUseGate)
        {
            _inUseChain = _inUseChain.ContinueWith(_ => SyncInUseAsync(sup.Kind, modelId), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    private async Task SyncInUseAsync(string kind, string? modelId)
    {
        var store = _store!;
        _inUse.TryGetValue(kind, out var marked);
        if (marked == modelId)
        {
            return;
        }

        if (marked is not null)
        {
            _inUse.Remove(kind);
            await TrySetInUseAsync(store, marked, false).ConfigureAwait(false);
        }

        if (modelId is not null && await TrySetInUseAsync(store, modelId, true).ConfigureAwait(false))
        {
            _inUse[kind] = modelId;
            _notes?.MarkUsed(modelId, DateTimeOffset.UtcNow);
        }
    }

    private static async Task<bool> TrySetInUseAsync(IModelStore store, string modelId, bool inUse)
    {
        try
        {
            await store.SetInUseAsync(modelId, inUse, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false; // not a stored model (for example a test spec) or the inventory could not be written
        }
    }

    /// <summary>Marks left by a host that did not exit cleanly: no engine runs yet, so none of them is in use.</summary>
    private async Task ReleaseStaleInUseAsync(CancellationToken ct)
    {
        if (_store is null)
        {
            return;
        }

        try
        {
            foreach (var m in await _store.ListAsync(ct).ConfigureAwait(false))
            {
                if (m.Files.Any(f => f.State == StoredFileState.InUse))
                {
                    await TrySetInUseAsync(_store, m.Id, false).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task DrainInUseAsync()
    {
        foreach (var (sup, handler) in _inUseHandlers)
        {
            sup.StateChanged -= handler;
        }

        Task chain;
        lock (_inUseGate)
        {
            chain = _inUseChain;
        }

        await chain.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
    }

    /// <summary>
    /// Startup failed: release everything that started. The safe-mode marker stays, so a host that keeps failing
    /// to start ends up in safe mode.
    /// </summary>
    private async Task AbortStartAsync()
    {
        Interlocked.Exchange(ref _quitting, 1);
        try
        {
            await StopPartsAsync(TimeSpan.Zero).ConfigureAwait(false);
        }
        finally
        {
            _done.TrySetResult();
        }
    }

    /// <summary>
    /// Windows is ending the session or closing the app for an update. Called on the tray thread, which must not
    /// return before the stop is done: the clean-exit marker and the discovery delete come first (they are what
    /// the next start checks), then the normal quit with a short grace, bounded by the budget.
    /// True when everything stopped in time.
    /// </summary>
    public bool StopForSessionEnd(TimeSpan budget)
    {
        _sessionEnding = true;
        Guard(() =>
        {
            if (_o.Paths.DiscoveryPath is { } path && Runtime is { } r)
            {
                DiscoveryFileWriter.DeleteIfOwn(path, r.InstanceId);
            }
        });
        Guard(() => _marker?.EndClean());
        var quit = QuitAsync();
        try
        {
            return quit.Wait(budget);
        }
        catch (AggregateException)
        {
            return true;
        }
    }

    private static void Guard(Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }

    private static async Task GuardAsync(Func<Task> step)
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }

    public Task OnResumeAsync() => Runtime.CheckEnginesAfterResumeAsync(CancellationToken.None);

    // ---- tray menu: the chat model row --------------------------------------------------------

    /// <summary>What the tray menu offers for the chat model: "load", "unload" or null (nothing to offer, or it is busy loading).</summary>
    internal static string? TrayModelAction(HostStatus? status)
    {
        if (status is null || !status.Models.TryGetValue(ModelKinds.Chat, out var chat))
        {
            return null;
        }

        return chat.State switch
        {
            ModelStates.Loaded => "unload",
            ModelStates.Unloaded or ModelStates.Failed => "load",
            _ => null,
        };
    }

    /// <summary>The action the tray menu offers right now (see <see cref="TrayModelAction"/>).</summary>
    public string? TrayModelActionNow()
    {
        try
        {
            return TrayModelAction(BuildControlStatus().Status);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The tray menu's Load / Unload: the same calls as the window's buttons. Unload stops the engine process only; no model file is touched.</summary>
    public async Task TrayLoadOrUnloadAsync(string action)
    {
        try
        {
            if (action == "load")
            {
                await Runtime.EnsureLoadedAsync(ModelKinds.Chat, CancellationToken.None).ConfigureAwait(false);
                Runtime.Residency.MarkOwnerChoice(ModelKinds.Chat);
            }
            else if (action == "unload")
            {
                await Remote.ModelControl.OwnerChangedAsync(ModelKinds.Chat, CancellationToken.None).ConfigureAwait(false); // the owner's action wins
                await Runtime.UnloadAsync(ModelKinds.Chat, CancellationToken.None).ConfigureAwait(false);
            }

            await PushStatusAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failed load shows in the window's status like any other; the menu has nowhere to say it.
        }
    }

    // ---- active models ------------------------------------------------------------------------

    private string ActiveModelsPath => Path.Combine(_o.Paths.DataRoot, "active-models.json");

    private static bool IsHealthyStoredModel(StoredModel stored) =>
        stored.IsComplete
        && stored.UnsupportedReason is null
        && (stored.Origin != ModelOrigin.External || stored.Files.All(f => File.Exists(f.Path)));

    private async Task LoadActiveModelsAsync(CancellationToken ct)
    {
        if (_store is null || !File.Exists(ActiveModelsPath))
        {
            return;
        }

        var allStored = await _store.ListAsync(ct).ConfigureAwait(false);
        var knownIds = allStored.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var healthy = allStored.Where(IsHealthyStoredModel).ToList();
        lock (_activeWriteLock)
        {
            ActiveModelsReconciler.TryReconcileFile(
                ActiveModelsPath,
                new Dictionary<string, string>(StringComparer.Ordinal),
                knownIds,
                healthy,
                out _);
        }

        Dictionary<string, string>? map;
        try
        {
            map = JsonSerializer.Deserialize(File.ReadAllBytes(ActiveModelsPath), ServiceJsonContext.Default.DictionaryStringString);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return;
        }

        foreach (var (kind, id) in map ?? [])
        {
            if (await _store.GetAsync(id, ct).ConfigureAwait(false) is { IsComplete: true } stored
                && stored.Kind == kind
                && stored.UnsupportedReason is null
                && (stored.Origin != ModelOrigin.External || stored.Files.All(f => File.Exists(f.Path))))
            {
                await Runtime.SetActiveAsync(kind, ToActive(stored), ct).ConfigureAwait(false);
            }
        }
    }

    internal async Task ActivateAsync(string modelId, CancellationToken ct)
    {
        using var activation = Models.EnterActivation(); // refuses while a move, check or clean runs; a clean waits for this
        var stored = _store is null ? null : await _store.GetAsync(modelId, ct).ConfigureAwait(false);
        if (stored is not { IsComplete: true })
        {
            throw new ControlPipeException(ErrorCodes.NotFound, "That model is not installed.");
        }

        if (stored.UnsupportedReason is not null)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "This model format is not supported.");
        }

        if (stored.Origin == ModelOrigin.External && stored.Files.Any(f => !File.Exists(f.Path)))
        {
            var splitCheck = SplitGguf.VerifyShardsComplete(stored.Files.Select(f => f.Path).ToList());
            throw new ControlPipeException(
                ErrorCodes.NotFound,
                !splitCheck.IsComplete ? splitCheck.ErrorMessage! : "This model file is missing from disk.");
        }

        var splitVerification = SplitGguf.VerifyShardsComplete(stored.Files.Select(f => f.Path).ToList());
        if (!splitVerification.IsComplete)
        {
            throw new ControlPipeException(ErrorCodes.NotFound, splitVerification.ErrorMessage!);
        }

        // The owner's choice wins over a device's: the device's claim on this kind ends first.
        if (Remote is { } remote)
        {
            await remote.ModelControl.OwnerChangedAsync(stored.Kind, ct, stored.Id).ConfigureAwait(false);
        }

        await Runtime.SetActiveAsync(stored.Kind, ToActive(stored), ct).ConfigureAwait(false);
        Runtime.Residency.MarkOwnerChoice(stored.Kind); // the owner's pick is protected from app swaps for the cooldown
        await PersistActiveAsync().ConfigureAwait(false);
    }

    private readonly object _activeWriteLock = new();

    private void WriteActiveModels()
    {
        lock (_activeWriteLock)
        {
            WriteActiveModelsLocked();
        }
    }

    private void WriteActiveModelsLocked()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kind in new[] { ModelKinds.Chat, ModelKinds.Embedding })
        {
            // While a device's model is active the PC's own choice is what is saved, never the device's.
            var (held, pcModelId) = Remote?.ModelControl.PcChoice(kind, Runtime.GetActive(kind)?.ModelId) ?? (false, null);
            if (held)
            {
                if (pcModelId is not null)
                {
                    map[kind] = pcModelId;
                }
            }
            else if (Runtime.GetActive(kind) is { } m)
            {
                map[kind] = m.ModelId;
            }
        }

        AtomicFile.WriteAllBytes(ActiveModelsPath, JsonSerializer.SerializeToUtf8Bytes(map, ServiceJsonContext.Default.DictionaryStringString));
    }

    private async Task PersistActiveAsync()
    {
        // The PC's own choice is saved only while that model is still installed.
        if (Remote is { } remote && _store is not null)
        {
            foreach (var kind in new[] { ModelKinds.Chat, ModelKinds.Embedding })
            {
                var (held, pcId) = remote.ModelControl.PcChoice(kind, Runtime.GetActive(kind)?.ModelId);
                if (held && pcId is not null && await _store.GetAsync(pcId, CancellationToken.None).ConfigureAwait(false) is not { IsComplete: true })
                {
                    remote.ModelControl.ForgetPcChoice(kind);
                }
            }
        }

        WriteActiveModels();
        await PushStatusAsync().ConfigureAwait(false);
    }

    /// <summary>Stops the engine of a kind and leaves it with no model. Files are never touched.</summary>
    private async Task ClearActiveAsync(string kind, CancellationToken ct)
    {
        if (Remote is { } remote)
        {
            await remote.ModelControl.OwnerChangedAsync(kind, ct).ConfigureAwait(false); // the owner's action wins
        }

        await Runtime.SetActiveAsync(kind, null, ct).ConfigureAwait(false);
        await PersistActiveAsync().ConfigureAwait(false);
    }

    /// <summary>Stops every engine and waits for the in-use marks in the store to clear.</summary>
    private async Task StopEnginesAsync(CancellationToken ct)
    {
        foreach (var sup in _o.Supervisors.Values)
        {
            if (sup.State is not EngineState.Stopped)
            {
                await Runtime.UnloadAsync(sup.Kind, ct).ConfigureAwait(false);
            }
        }

        Task chain;
        lock (_inUseGate)
        {
            chain = _inUseChain;
        }

        await chain.WaitAsync(ct).ConfigureAwait(false);
        await PushStatusAsync().ConfigureAwait(false);
    }

    /// <summary>After a move the active models live in the new store: point them there (engines are stopped).</summary>
    private Task RefreshActiveAsync(CancellationToken ct) =>
        ReconcileActiveModelsAsync(new Dictionary<string, string>(StringComparer.Ordinal), ct);

    /// <summary>
    /// Re-points active models in memory and in <c>active-models.json</c> after startup reconciliation or split
    /// grouping merges or renames entry IDs (chat, embedding, etc.).
    /// </summary>
    internal async Task ReconcileActiveModelsAsync(IReadOnlyDictionary<string, string> idRedirects, CancellationToken ct)
    {
        if (_store is null)
        {
            return;
        }

        // 1. Compute re-pointed active-models.json map, update Runtime in memory first, then persist atomically
        // so observers polling active-models.json never see updated IDs before Runtime.GetActive reflects them.
        var allStored = await _store.ListAsync(ct).ConfigureAwait(false);
        var knownIds = allStored.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var healthy = allStored.Where(IsHealthyStoredModel).ToList();
        Dictionary<string, string>? updatedMap = null;
        lock (_activeWriteLock)
        {
            if (ActiveModelsReconciler.TryComputeReconciledMap(ActiveModelsPath, idRedirects, knownIds, healthy, out var map))
            {
                updatedMap = map;
            }
        }

        if (updatedMap is not null)
        {
            foreach (var (kind, targetId) in updatedMap)
            {
                if (await _store.GetAsync(targetId, ct).ConfigureAwait(false) is { IsComplete: true } stored
                    && stored.Kind == kind
                    && stored.UnsupportedReason is null
                    && (stored.Origin != ModelOrigin.External || stored.Files.All(f => File.Exists(f.Path))))
                {
                    if (Remote is { } remote)
                    {
                        await remote.ModelControl.OwnerChangedAsync(kind, ct, stored.Id).ConfigureAwait(false);
                    }

                    await Runtime.SetActiveAsync(kind, ToActive(stored), ct).ConfigureAwait(false);
                }
            }

            lock (_activeWriteLock)
            {
                ActiveModelsReconciler.TryReconcileFile(ActiveModelsPath, idRedirects, knownIds, healthy, out _);
            }
        }

        // 2. Also refresh any currently active runtime model against the store (redirecting if needed).
        var runtimeChanged = false;
        foreach (var kind in new[] { ModelKinds.Chat, ModelKinds.Embedding })
        {
            if (Runtime.GetActive(kind) is not { } m)
            {
                continue;
            }

            var targetId = ActiveModelsReconciler.ResolveRedirect(m.ModelId, idRedirects);
            if (!string.Equals(targetId, m.ModelId, StringComparison.Ordinal))
            {
                runtimeChanged = true;
            }

            if (Remote is { } remote)
            {
                await remote.ModelControl.OwnerChangedAsync(kind, ct, targetId).ConfigureAwait(false); // the owner's action wins
            }

            if (await _store.GetAsync(targetId, ct).ConfigureAwait(false) is { IsComplete: true } stored
                && stored.Kind == kind
                && stored.UnsupportedReason is null)
            {
                await Runtime.SetActiveAsync(kind, ToActive(stored), ct).ConfigureAwait(false);
            }
        }

        if (runtimeChanged)
        {
            WriteActiveModels();
        }

        await PushStatusAsync().ConfigureAwait(false);
    }

    /// <summary>After a move: the new folder is the models folder from now on, and the old store is not listed as an earlier one.</summary>
    private void ApplyMovedFolder(string parent, string? oldRoot)
    {
        var next = _settings.Current;
        next.ModelsFolder = parent;
        // The old folder stays listed until its copies are gone (ForgetFolder); the new current folder is never "earlier".
        var previous = (next.PreviousStoreFolders ?? []).Where(p =>
            !string.Equals(p, _store?.Location.Path, StringComparison.OrdinalIgnoreCase)).ToList();
        if (oldRoot is not null && !previous.Contains(oldRoot, StringComparer.OrdinalIgnoreCase))
        {
            previous.Insert(0, oldRoot);
        }

        next.PreviousStoreFolders = previous.Count == 0 ? null : previous;
        _settings.Save(next);
    }

    private readonly object _foldersLock = new();

    /// <summary>Puts a folder into the earlier-folders list in settings (host-owned) before it receives anything.</summary>
    private void RememberFolder(string folder)
    {
        lock (_foldersLock)
        {
            var next = _settings.Current;
            var list = new List<string>(next.PreviousStoreFolders ?? []);
            if (list.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            list.Insert(0, folder);
            next.PreviousStoreFolders = list;
            _settings.Save(next);
        }
    }

    private void ForgetFolder(string folder)
    {
        lock (_foldersLock)
        {
            var next = _settings.Current;
            var list = (next.PreviousStoreFolders ?? []).Where(p => !string.Equals(p, folder, StringComparison.OrdinalIgnoreCase)).ToList();
            if (list.Count == (next.PreviousStoreFolders?.Count ?? 0))
            {
                return;
            }

            next.PreviousStoreFolders = list.Count == 0 ? null : list;
            _settings.Save(next);
        }
    }

    private async Task PushStoreAsync(StoreProgressEvent e)
    {
        try
        {
            await _pipe.BroadcastAsync(ControlTypes.EventStoreProgress,
                JsonSerializer.SerializeToElement(e, AiHostJsonContext.Default.StoreProgressEvent)).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task PushDiscoveryAsync(DiscoveryProgressEvent e)
    {
        try
        {
            await _pipe.BroadcastAsync(ControlTypes.EventDiscoveryProgress,
                JsonSerializer.SerializeToElement(e, AiHostJsonContext.Default.DiscoveryProgressEvent)).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    internal Task StartDiscoveryScanAsync(bool deepDriveScan, string? folder) =>
        Models.StartUserDiscoveryAsync(deepDriveScan, folder, _o.DiscoveryOptions, _o.DiscoveryScanRoots);

    internal async Task<List<string>> AddWatchedFolderAsync(string folder, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "Pick a full folder path.");
        }

        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        if (!Directory.Exists(full))
        {
            throw new ControlPipeException(ErrorCodes.NotFound, "That folder was not found.");
        }

        if (_store is not null)
        {
            var storeRoot = Path.GetFullPath(_store.Location.Path).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(full, storeRoot, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(storeRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "That folder is inside the host's own models folder.");
            }
        }

        List<string> updated;
        lock (_foldersLock)
        {
            var next = _settings.Current;
            var list = new List<string>(next.WatchedModelFolders ?? []);
            if (!list.Any(p => string.Equals(p.TrimEnd(Path.DirectorySeparatorChar), full, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(full);
            }

            next.WatchedModelFolders = list;
            _settings.Save(next);
            updated = [.. list];
        }

        if (_store is IModelStoreDiscovery discovery)
        {
            using var scanCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            scanCts.CancelAfter(_o.DiscoveryOptions?.DeepScanTimeout ?? TimeSpan.FromSeconds(30));
            var result = await Portal.AiHost.Core.Discovery.ModelDiscoveryScanner
                .ScanFolderAsync(full, DiscoverySources.Watched, _store?.Location.Path, ct: scanCts.Token)
                .ConfigureAwait(false);
            if (result.Models.Count > 0)
            {
                await discovery.RegisterDiscoveredAsync(result.Models, ct).ConfigureAwait(false);
            }
        }

        return updated;
    }

    internal List<string> RemoveWatchedFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return [.. _settings.Current.WatchedModelFolders ?? []];
        }

        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        lock (_foldersLock)
        {
            var next = _settings.Current;
            var list = (next.WatchedModelFolders ?? [])
                .Where(p => !string.Equals(p.TrimEnd(Path.DirectorySeparatorChar), full, StringComparison.OrdinalIgnoreCase))
                .ToList();
            next.WatchedModelFolders = list.Count == 0 ? null : list;
            _settings.Save(next);
            return list;
        }
    }

    private ActiveModel ToActive(StoredModel m) =>
        new(
            m.Kind,
            m.Id,
            m.DisplayName,
            SplitGguf.OrderFiles(m.Files, f => f.Path).Select(f => f.Path).ToList(),
            CatalogueEntry(m.Id),
            CheckFilesExist: m.Origin == ModelOrigin.External);

    internal ActiveModel ToActiveModel(StoredModel m) => ToActive(m);

    internal CatalogueEntry? CatalogueEntry(string id) => _catalogue?.FirstOrDefault(e => e.Id == id);

    /// <summary>
    /// The overnight queue (&lt;data&gt;\overnight-queue.json) and its runner, fed by the host's own readings: full screen,
    /// the batch scheduler's GPU pause (GPU pressure or a game), other apps' ease-off requests and the battery. Crash recovery
    /// runs in the background, after the generation service has restored its jobs, and then the runner starts.
    /// </summary>
    private void StartOvernight(string root)
    {
        try
        {
            var log = (Action<string>)(line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line));
            var queue = new Portal.AiHost.Core.Overnight.OvernightQueueService(new Portal.AiHost.Core.Overnight.OvernightQueueOptions
            {
                Path = Path.Combine(root, Portal.AiHost.Core.Overnight.OvernightQueueOptions.FileName),
                Log = log,
            });
            var sensors = new Portal.AiHost.Core.Overnight.DelegateOvernightSensors(
                fullscreen: () => _o.EaseOffSensors?.IsFullscreen() == true,
                gpuBusy: () => Runtime.BatchScheduler.IsPausedForInteractiveGpu || _o.EaseOffSensors?.IsGpuBusy() == true,
                appBusy: () => Runtime.EaseOffLeaseActive,
                onBattery: () => _o.EaseOffSensors?.IsOnBattery() ?? (_o.Hardware?.IsOnBattery == true));
            var evaluator = new Portal.AiHost.Core.Overnight.OvernightScheduleEvaluator(TimeProvider.System, sensors,
                _o.IdleTime ?? new Portal.AiHost.Core.Overnight.NeverIdleTimeProvider());
            var runner = new Portal.AiHost.Core.Overnight.OvernightQueueRunner(queue, evaluator,
                new Portal.AiHost.Core.Overnight.GenerationOvernightExecutor(Generation), _o.OvernightSleepBlocker ?? new NoSleepBlocker(),
                Runtime.BatchScheduler, TimeProvider.System, new Portal.AiHost.Core.Overnight.OvernightRunnerOptions
                {
                    PollInterval = AiHostRuntime.EaseOffPollInterval,
                    Log = log,
                });
            queue.Changed += runner.Wake;
            Runtime.BatchScheduler.Changed += runner.Wake;
            OvernightQueue = queue;
            Overnight = runner;
            var published = _sweptPublished;
            Task.Run(async () =>
            {
                await runner.RecoverAsync(published).ConfigureAwait(false);
                runner.Start();
            }).Observe("overnight.start");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No data folder access: the overnight messages answer feature_disabled.
        }
    }

    /// <summary>No wake lock (tests and hosts without a power request).</summary>
    private sealed class NoSleepBlocker : ISleepBlocker
    {
        public IDisposable Acquire(string reason) => new Released();

        private sealed class Released : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    /// <summary>
    /// The generation service with its host-owned output folder (&lt;data&gt;\generated). Without an engine it still maps
    /// the routes, which then answer engine_missing.
    /// </summary>
    private GenerationService CreateGeneration(string root)
    {
        var output = new GenerationOutputFolder(Path.Combine(root, "generated"));
        try
        {
            // Leftovers of jobs a crash interrupted, before any new job can start (a sweep never meets a live job).
            var swept = output.SweepStaleWork();
            _sweptPublished = swept.Published;
            if (swept.Folders > 0)
            {
                System.Diagnostics.Trace.WriteLine($"Portal AI Host: generation sweep: {swept.Published.Count} published, " +
                    $"{swept.Recovered.Count} kept in recovered, {swept.DeletedPartials} partial removed.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        UploadService? uploads = null;
        try
        {
            uploads = new UploadService(new UploadServiceOptions
            {
                Folder = Path.Combine(root, "uploads"),
                Media = _o.MediaTools,
                Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
            });
            Runtime.UploadMaxBytes = uploads.MaxUploadBytes;
            uploads.MapRoutes(Runtime.Pipeline);
            _uploads = uploads;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            uploads = null; // No uploads folder: the routes stay unmapped and capabilities do not list them.
        }

        // Face analysis takes picture uploads only; local apps only.
        var vision = new Portal.AiHost.Core.Vision.VisionService(new Portal.AiHost.Core.Vision.VisionServiceOptions
        {
            Faces = _o.FaceAnalyser,
            Embedder = _o.VisionEmbedder,
            Captioner = _o.Captioner,
            Ocr = _o.Ocr,
            Uploads = uploads,
        });
        vision.MapRoutes(Runtime.Pipeline);
        Runtime.FacesAvailable = () => vision.FacesAvailable;
        Runtime.EmbedAvailable = () => vision.EmbedAvailable;
        Runtime.VisionInfo = vision.Capabilities;
        CreateMusic(root, uploads);

        var upscaleModelFolder = _o.UpscaleModelFolder
            ?? (_store is { } store ? Path.Combine(store.Location.Path, "upscale") : Path.Combine(root, "models", "upscale"));
        var bestInstall = new BestTierInstall(Path.Combine(FlavourStore.DefaultRoot(root), "upscale-best"));
        Func<bool> upscaleBestInstalled = _o.UpscaleBestInstalled
            ?? (() => bestInstall.Check(out _).Status == UpscaleEngineStatus.Ready);

        if (!_o.Paths.TestMode)
        {
            var game = new Portal.AiHost.Platform.Windows.Usage.FullScreenGameDetector();
            _mediaPause = new Portal.AiHost.Core.Generation.GamingPause(
                () => _settings?.Current.PauseMediaJobsWhileGaming == true, game.IsBusy);
            Runtime.GamingPaused = () => _mediaPause.IsPaused;
            _mediaPause.Changed += () =>
            {
                Runtime.RefreshInteractiveGpuState();
                _scheduler?.NotifyScheduleChanged(); // held batch work follows the game pause at once
            };
            Runtime.RefreshInteractiveGpuState();
        }

        var upscaleRates = new UpscaleRateStore(root);
        var service = new GenerationService(new GenerationServiceOptions
        {
            MediaPause = _mediaPause,
            Dashboard = _dashboard?.Store,
            Uploads = uploads,
            Runtime = Runtime,
            Scheduler = _scheduler!,
            Engine = _o.GenerationEngine ?? new MissingGenerationEngine(),
            Models = new ShellGenerationModels(this, id => _notes?.DamagedReason(id)),
            Catalogue = () => _o.Catalogue ?? [],
            Output = output,
            Media = _o.MediaTools,
            Upscaler = _o.Upscaler,
            LoraFolders = LoraFolderScanner.DefaultCandidateFolders(_store?.Location.Path),
            IsStoreBuild = _o.IsPackaged ?? HostPaths.IsPackaged,
            UpscaleModelFolder = upscaleModelFolder,
            UpscaleBestInstalled = upscaleBestInstalled,
            UpscaleRates = upscaleRates,
            UpscaleRate = _o.UpscaleRate ?? ((tier, gpu) => upscaleRates.GetRate(tier, gpu, DefaultUpscaleRate)),
            SpeechAudio = (appId, jobId) => _voice?.Jobs.ReadResult(appId, jobId),
            VideoUpscaler = _o.MediaTools is Portal.AiHost.Engine.FfmpegRunner ffmpeg
                ? new VideoUpscaleRunner(ffmpeg, Path.Combine(AppContext.BaseDirectory, "engine", "upscale", "portal-upscale.exe"), () => _store,
                    line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line))
                : null,
            UpscaleJobsFolder = Path.Combine(root, "jobs", "upscale"),
            JobStore = new GenerationJobStore(Path.Combine(root, "jobs", GenerationJobStore.FileName))
            {
                Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
            },
            ComfyUi = ComfyUi,
            Cloud = CloudRender,
            A1111 = A1111,
            FallbackToLocal = () => _externalBackends?.FallbackToLocal == true,
            Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
        });
        service.MapRoutes(Runtime.Pipeline);
        return service;
    }

    /// <summary>
    /// Music creation and stems (apps on this PC only): results in &lt;data&gt;\generated\{music,stems}, work folders in
    /// &lt;data&gt;\work. Leftover work folders of the Host's own jobs are swept first. Without a worker the routes still map
    /// and answer engine_missing (personal) or model_not_installed (packaged).
    /// </summary>
    private void CreateMusic(string root, UploadService? uploads)
    {
        var output = new Portal.AiHost.Core.Music.MusicOutputFolder(root);
        try
        {
            if (output.SweepWork() is var swept and > 0)
            {
                System.Diagnostics.Trace.WriteLine($"Portal AI Host: music sweep: {swept} work folder(s) removed.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var music = new Portal.AiHost.Core.Music.MusicService(new Portal.AiHost.Core.Music.MusicServiceOptions
        {
            Scheduler = _scheduler!,
            Output = output,
            Worker = _o.MusicWorker,
            IsPackaged = _o.IsPackaged ?? HostPaths.IsPackaged,
            Uploads = uploads,
            Media = _o.MediaTools,
            Rates = new Portal.AiHost.Core.Music.MusicRateStore(root),
            FormatSource = AudioFormats,
            IsAppPaused = appId => _registry?.Get(appId).Paused == true,
            FreeMemoryBytes = FreeMemoryForMusic,
            AvailabilityChanged = Runtime.BumpRevision,
            Stopping = () => Runtime.IsStopping,
            Log = line => System.Diagnostics.Trace.WriteLine("Portal AI Host: " + line),
        });
        music.MapRoutes(Runtime.Pipeline);
        Runtime.MusicInfo = music.Availability;
        _music = music;
    }

    /// <summary>The larger of the free RAM and the free VRAM of the first GPU, or null when the memory cannot be read.</summary>
    private long? FreeMemoryForMusic()
    {
        try
        {
            if (_o.Hardware?.GetMemory() is not { } mem)
            {
                return null;
            }

            return Math.Max(mem.AvailableRamBytes, mem.FreeVramBytesPerGpu.Length > 0 ? mem.FreeVramBytesPerGpu[0] : 0);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    private Task<IReadOnlyList<string>>? _audioFormats;

    /// <summary>wav, plus flac and mp3 once ffmpeg has said it has those encoders (probed in the background once; never blocks a read).</summary>
    private IReadOnlyList<string> AudioFormats()
    {
        string[] wav = [Portal.AiHost.Contracts.MusicFormats.Wav];
        if (_o.MediaTools is not { Available: true } media)
        {
            return wav;
        }

        var task = _audioFormats ??= Task.Run(() => media.ListAudioFormatsAsync(CancellationToken.None));
        return task.IsCompletedSuccessfully ? [.. wav, .. task.Result] : wav;
    }

    internal static double DefaultUpscaleRate(string tier, bool gpu) => (tier, gpu) switch
    {
        ("fast", true) => 8,
        ("balanced", true) => 2,
        ("best", true) => 0.5,
        ("fast", false) => 1,
        ("balanced", false) => 0.25,
        _ => 0.05,
    };

    private sealed class MissingGenerationEngine : IGenerationEngine
    {
        public GenerationEngineCheck Check() => new(false, false, "The image and video engine is not installed.");

        public bool SupportsFamily(string family, string kind) => false;

        public Task RunAsync(GenerationLaunch launch, IProgress<GenerationProgress>? progress, CancellationToken ct) =>
            throw new EngineException(ErrorCodes.EngineMissing, "The image and video engine is not installed.");
    }

    // ---- pushes -------------------------------------------------------------------------------

    private async Task PushEngineStateAsync(EngineStateChange change)
    {
        try
        {
            await _pipe.BroadcastAsync(ControlTypes.EventEngineState, JsonSerializer.SerializeToElement(new EngineStateEvent
            {
                Kind = change.Kind,
                State = change.State.ToString().ToLowerInvariant(),
                Progress = change.Progress,
                Message = change.Message,
                BytesRead = change.BytesTotal > 0 ? change.BytesRead : null,
                BytesTotal = change.BytesTotal > 0 ? change.BytesTotal : null,
                TeardownStalled = change.TeardownStalled,
            }, AiHostJsonContext.Default.EngineStateEvent)).ConfigureAwait(false);
            await PushStatusAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task PushDownloadAsync(DownloadProgressEvent e)
    {
        _notify.OnDownload(e, Models?.Find(e.CatalogueId)?.DisplayName);
        try
        {
            await _pipe.BroadcastAsync(ControlTypes.EventDownloadProgress,
                JsonSerializer.SerializeToElement(e, AiHostJsonContext.Default.DownloadProgressEvent)).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private Task PushEngineDownloadAsync(EngineDownloadEvent e) =>
        _pipe.BroadcastAsync(ControlTypes.EventEngineDownload,
            JsonSerializer.SerializeToElement(e, AiHostJsonContext.Default.EngineDownloadEvent));

    internal Task PushStatusAsync() =>
        _pipe.BroadcastAsync(ControlTypes.EventStatusChanged,
            JsonSerializer.SerializeToElement(BuildControlStatus(), AiHostJsonContext.Default.ControlStatus));

    /// <summary>
    /// Every 15 seconds: shows approval notifications that waited for a full-screen program to end, and every 10
    /// minutes (the first after one minute) reads the health checks so a change to fail can be announced. Only
    /// reads; a failed check is ignored.
    /// </summary>
    private async Task NotificationLoopAsync(CancellationToken ct)
    {
        var tick = 0;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                _notifyCenter.Pump();
                _scheduler?.NotifyScheduleChanged();
                tick++;
                if (tick % 40 != 4 || !NotificationCenter.IsEnabled(_settings.Current, NotificationKinds.Problems))
                {
                    continue;
                }

                try
                {
                    _notify.OnHealth(await Runtime.BuildHealthAsync(apiListening: Server is not null, ct).ConfigureAwait(false));
                }
                catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                {
                    // The next round tries again.
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PushDeviceAlertAsync(DeviceAlert alert)
    {
        var (title, body) = alert.Kind == "paired"
            ? ("New device paired", $"{alert.DeviceName} can now use this PC's AI.")
            : ("Device connected from away", $"{alert.DeviceName} connected through the relay.");
        _notifyCenter.Raise(new ToastRequest(NotificationKinds.Devices, title, body, "settings"));
        try
        {
            await _pipe.BroadcastAsync(ControlTypes.EventDeviceAlert,
                JsonSerializer.SerializeToElement(alert, AiHostJsonContext.Default.DeviceAlert)).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private int _remoteBurst;

    private async Task PushRemoteChangedAsync()
    {
        // Bursts (a call starting, finishing, stats) become one push per 250 ms.
        if (Interlocked.Exchange(ref _remoteBurst, 1) == 1)
        {
            return;
        }

        await Task.Delay(250).ConfigureAwait(false);
        Volatile.Write(ref _remoteBurst, 0);
        try
        {
            await _pipe.BroadcastAsync(ControlTypes.EventRemoteChanged, null).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task PushCloudConfirmAsync(CloudConfirmRequest request)
    {
        try
        {
            await _pipe.BroadcastAsync(ControlTypes.EventCloudConfirmPending,
                JsonSerializer.SerializeToElement(request, AiHostJsonContext.Default.CloudConfirmRequest)).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task PushApprovalAsync(AccessRequestInfo info)
    {
        try
        {
            await _pipe.BroadcastAsync(ControlTypes.EventApprovalPending,
                JsonSerializer.SerializeToElement(ControlHandler.ToPending(info), AiHostJsonContext.Default.PendingApproval))
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }

        // A notification replaces the window pop-up (a click opens the approvals page). When it cannot be shown,
        // is turned off, or the window is already open, the window opens as before.
        var pending = ControlHandler.ToPending(info);
        var outcome = _notify.OnApproval(pending.DeviceName is null ? pending.AppName : $"{pending.AppName} on {pending.DeviceName}");
        if (outcome is not (NotifyOutcome.Shown or NotifyOutcome.Deferred))
        {
            RequestShow("approvals");
        }
    }

    internal LlamaEngineFeatureCapabilities? GetLlamaFeatureCapabilities() => _o.LlamaFeatures?.Invoke();

    private async Task<string?> ResolveDraftModelFileAsync(ActiveModel primary, HostSettings? settings, CancellationToken ct)
    {
        if (_store is null)
        {
            return null;
        }

        var records = await _store.ListAsync(ct).ConfigureAwait(false);
        return ResolveDraftModelFileFromInstalled(records, _o.Catalogue, id => _notes?.DamagedReason(id), primary, settings,
            msg =>
            {
                System.Diagnostics.Trace.WriteLine("Portal AI Host: " + msg);
                _o.EngineLog?.Invoke("speculative", msg);
            });
    }

    internal static string? ResolveDraftModelFileFromInstalled(
        IReadOnlyList<StoredModel> records,
        IReadOnlyList<CatalogueEntry>? catalogue,
        Func<string, string?>? damagedReason,
        ActiveModel primary,
        HostSettings? settings,
        Action<string>? log = null)
    {
        var installed = records
            .Where(m => m.Kind == ModelKinds.Chat
                && m.IsComplete
                && m.UnsupportedReason is null
                && !string.Equals(m.Id, primary.ModelId, StringComparison.Ordinal)
                && m.Files.Count > 0
                && damagedReason?.Invoke(m.Id) is null)
            .ToList();
        if (installed.Count == 0)
        {
            return null;
        }

        StoredModel? chosen = null;
        var requestedId = settings?.Llama?.DraftModelId;
        if (!string.IsNullOrWhiteSpace(requestedId))
        {
            chosen = installed.FirstOrDefault(m => string.Equals(m.Id, requestedId, StringComparison.Ordinal));
            if (chosen is null)
            {
                log?.Invoke($"Speculative draft model '{requestedId}' is not available (uninstalled, damaged, or matches primary model '{primary.ModelId}'); skipping speculative decoding.");
                return null;
            }
        }
        else
        {
            chosen = installed
                .Select(m => (Model: m, Bytes: m.Files.Sum(f => f.SizeBytes > 0 ? f.SizeBytes : (File.Exists(f.Path) ? new FileInfo(f.Path).Length : 0L))))
                .Where(x => x.Bytes > 0)
                .OrderBy(x => x.Bytes)
                .Select(x => x.Model)
                .FirstOrDefault();
        }

        if (chosen is null)
        {
            return null;
        }

        var entry = catalogue?.FirstOrDefault(e => string.Equals(e.Id, chosen.Id, StringComparison.Ordinal));
        var filePaths = chosen.Files.Select(f => f.Path).ToList();
        var weights = VisionFiles.Split(filePaths, entry).Weights;
        if (weights.Count == 0)
        {
            return null;
        }

        var primaryDraft = SplitGguf.SelectPrimaryModelFile(weights);
        return File.Exists(primaryDraft) ? primaryDraft : null;
    }

    private void OnSettingsChanged(object? sender, HostSettings settings)
    {
        _scheduler?.NotifyScheduleChanged();
        _mediaPause?.Poll(); // Turning the setting off lets held video jobs go at once.
    }

    /// <summary>Once a second: asks the full-screen detector (only while the setting is on) and moves the video pause on.</summary>
    private static async Task MediaPauseLoopAsync(Portal.AiHost.Core.Generation.GamingPause pause, CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                pause.Poll();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private BatchScheduleDecision EvaluateBatchSchedule()
    {
        var current = _settings.Current;
        var startHour = Math.Clamp(current.BatchOvernightStartHour, 0, 23);
        var endHour = Math.Clamp(current.BatchOvernightEndHour, 0, 23);
        var policy = new BatchScheduleSettings(
            PauseOnBattery: current.BatchPauseOnBattery,
            PauseDuringHighGpuLoad: current.BatchPauseWhenGpuBusy,
            OvernightOnly: current.BatchOvernightOnly,
            OvernightStart: new TimeOnly(startHour, 0),
            OvernightEnd: new TimeOnly(endHour, 0));

        bool onBattery = false;
        try
        {
            onBattery = _o.EaseOffSensors?.IsOnBattery() ?? (_o.Hardware?.IsOnBattery == true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }

        bool gpuBusy = false;
        try
        {
            gpuBusy = _gpuBusy?.IsBusy() == true
                || _o.EaseOffSensors?.IsGpuBusy() == true
                || _o.EaseOffSensors?.IsFullscreen() == true
                || _gpuPressure?.Current.State == GpuPressureStates.Busy;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }

        var nowLocal = TimeOnly.FromDateTime(DateTime.Now);
        var decision = BatchSchedulePolicy.Evaluate(policy, new BatchRuntimeSignals(onBattery, gpuBusy ? 100 : 0, nowLocal));

        // "Pause video jobs while gaming" covers all unattended batch work too: chat, embeddings and rerank sent
        // with batch priority wait while the game runs. Interactive requests are never held.
        if (!decision.ShouldPause && _mediaPause?.IsPaused == true)
        {
            return new BatchScheduleDecision(ShouldPause: true, Reason: "Paused while a game is running", ForGpu: true);
        }

        return decision;
    }

    public async ValueTask DisposeAsync()
    {
        if (_settings is not null)
        {
            _settings.Changed -= OnSettingsChanged;
        }

        await QuitAsync().ConfigureAwait(false);
    }
}
