using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Runtime;

/// <summary>The model that serves one kind (chat, embedding). Set by the composition root or the admin pipe.</summary>
public sealed record ActiveModel(
    string Kind,
    string ModelId,
    string DisplayName,
    IReadOnlyList<string> Files,
    CatalogueEntry? Entry = null,
    int ContextTokens = 4096,
    int ParallelSlots = 1,
    bool SupportsTools = false,
    bool SupportsReasoning = false,
    int EmbeddingDimensions = 0,
    PlacementOverride? Override = null,
    bool CheckFilesExist = false);

/// <summary>
/// A placement a paired device with Model control asked for. It can only lower what the PC allows: a PC setting of
/// "cpu" stays "cpu", and the memory and thread numbers are cut to the PC's own limits.
/// </summary>
public sealed record PlacementOverride(string Compute, long? GpuMemoryLimitBytes, long? MemoryLimitBytes, int? CpuThreads);

public sealed class AiHostRuntimeOptions
{
    public required IClientRegistry Registry { get; init; }

    public required IScheduler Scheduler { get; init; }

    /// <summary>Per-app pause and priority. Null means every app is active at normal priority.</summary>
    public IAppControls? AppControls { get; init; }

    /// <summary>One supervisor per model kind.</summary>
    public required IReadOnlyDictionary<string, IEngineSupervisor> Supervisors { get; init; }

    /// <summary>Optional: when set, loads are planned against free memory minus what other engines hold.</summary>
    public IHardwareProbe? Hardware { get; init; }

    public PlannerSettings Planner { get; init; } = new();

    /// <summary>
    /// The saved settings. When set, the performance limits (memory, graphics memory, threads, priority) come from
    /// them and <see cref="AiHostRuntime.ApplyPerformanceAsync"/> re-reads them.
    /// </summary>
    public Func<HostSettings>? Settings { get; init; }

    /// <summary>Catalogue entries, for the fit preview and the memory slider labels.</summary>
    public IReadOnlyList<CatalogueEntry>? Catalogue { get; init; }

    /// <summary>Host log line sink (never any prompt or reply text).</summary>
    public Action<string>? Log { get; init; }

    /// <summary>Structured rotating engine log sink (category, line).</summary>
    public Action<string, string>? EngineLog { get; init; }

    public string HostVersion { get; init; } = "1.0.0";

    public string InstanceId { get; init; } = Guid.NewGuid().ToString("N");

    public ApiPipelineOptions Pipeline { get; init; } = new();

    /// <summary>How often a waiting stream gets a ": portal" comment (api-v1 says at least every 5 s).</summary>
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromSeconds(ApiLimits.ProgressCommentIntervalSeconds);

    public int MaxBatchInputs { get; init; } = 64;

    public int MaxInputTokens { get; init; } = 512;

    public int MaxOutputTokens { get; init; } = 8192;

    public bool SafeMode { get; init; }

    /// <summary>Per kind: keep loaded, and the idle unload timeout in seconds now in force (status reports it).</summary>
    public Func<string, (bool KeepLoaded, int IdleUnloadSeconds)>? IdlePolicy { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Reads engine process memory and processor time for status usage. Null: no usage in status.</summary>
    public IProcessUsageProbe? UsageProbe { get; init; }

    /// <summary>Whether another program uses the graphics card, for <c>gpu_pressure</c> of GET /host/performance. Null: reported as not monitored.</summary>
    public GpuPressureTracker? GpuPressure { get; init; }

    /// <summary>Local dashboard metrics hooks (counts and timings only). Null: no metrics are collected.</summary>
    public Dashboard.DashboardCollector? Dashboard { get; init; }

    /// <summary>Screen and power checks for the ease-off rules. Null: only the battery state of <see cref="Hardware"/> is used.</summary>
    public IEaseOffSensors? EaseOffSensors { get; init; }

    /// <summary>Facts for GET /host/health that only the hosting process knows (engine files, free disk, damaged marks).</summary>
    public HealthSources? Health { get; init; }

    /// <summary>Voice library and speech jobs (api-v1 section 6, Voice). Null: this host has no voice feature and the routes do not exist.</summary>
    public Portal.AiHost.Core.Voice.VoiceService? Voice { get; init; }

    /// <summary>
    /// "Works with": models of other local apps (docs/design/external-backends.md). Null: the host serves only its own
    /// models and every request is answered exactly as before.
    /// </summary>
    public Portal.AiHost.Core.Backends.ExternalBackendHub? ExternalBackends { get; init; }

    /// <summary>Cloud routing policy, cap and state. Null: no routing layer and every request is answered exactly as before.</summary>
    public Portal.AiHost.Core.Routing.CloudRoutingService? CloudRouting { get; init; }

    /// <summary>Paired Portal AI Host peer backends on the LAN (all job types). Null when peer backends are not enabled.</summary>
    public Portal.AiHost.Core.Remote.Peers.PeerHostHub? PeerHosts { get; init; }

    /// <summary>Probed capabilities of the bundled/active llama-server binary (used to gate exposed features).</summary>
    public Func<LlamaEngineFeatureCapabilities?>? LlamaEngineCapabilitiesProvider { get; init; }

    /// <summary>Directory containing installed models for llama-server router mode (--models-dir).</summary>
    public Func<string?>? ModelsDirectoryProvider { get; init; }
    public Func<string?>? PromptCacheDataDirectoryProvider { get; init; }

    /// <summary>Resolves the draft GGUF model path for speculative decoding (--model-draft) given the primary model and settings.</summary>
    public Func<ActiveModel, HostSettings?, CancellationToken, Task<string?>>? DraftModelResolver { get; init; }
}

/// <summary>
/// Composition entry for the host: owns the API pipeline, the engines and the load decisions. Transports
/// (Kestrel, later LAN and relay) feed requests into <see cref="Pipeline"/>.
/// </summary>
public sealed partial class AiHostRuntime : IAsyncDisposable
{
    private readonly AiHostRuntimeOptions _o;
    private readonly ConcurrentDictionary<string, ActiveModel> _active = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, KindState> _kinds = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _resumeGate = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _keepLoaded = new(StringComparer.Ordinal);
    private readonly UsageSampler? _sampler;
    private long _revision = 1;
    private int _inFlight;
    private volatile bool _stopping;

    /// <summary>Titles-only host job/engine event feed and interactive GPU pause state.</summary>
    public Services.UnattendedBatchScheduler BatchScheduler { get; } = new();

    /// <summary>Optional external gaming/fullscreen pause signal combined with GPU pressure.</summary>
    public Func<bool>? GamingPaused { get; set; }

    /// <summary>Recomputes <see cref="Services.UnattendedBatchScheduler.IsPausedForInteractiveGpu"/> from GPU pressure and gaming pause.</summary>
    public void RefreshInteractiveGpuState() =>
        BatchScheduler.UpdateInteractiveGpuState(_o.GpuPressure?.Current.State == GpuPressureStates.Busy || GamingPaused?.Invoke() == true);

    /// <summary>
    /// The host's batch gate (the same one the scheduler asks). Status reports <c>queue.paused_for_gpu</c> from it when
    /// set; otherwise from <see cref="Services.UnattendedBatchScheduler.IsPausedForInteractiveGpu"/>.
    /// </summary>
    public Func<Scheduling.BatchScheduleDecision>? BatchGate { get; set; }

    /// <summary>True while batch-priority work is held because the graphics card is busy or a game runs.</summary>
    public bool BatchPausedForGpu()
    {
        if (BatchGate is not { } gate)
        {
            return BatchScheduler.IsPausedForInteractiveGpu;
        }

        try
        {
            return gate() is { ShouldPause: true, ForGpu: true };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// Held batch work of <paramref name="kind"/> may run again: starts loading that kind's active model in the
    /// background, like <c>POST /host/warmup</c>. Never throws and never waits. Skipped while the host stops, when the
    /// kind has no model, when it is already loaded or loading, and after a failed load (that waits for the user).
    /// </summary>
    public void WarmUpForBatch(string kind)
    {
        if (_stopping || !_kinds.TryGetValue(kind, out var ks) || !_o.Supervisors.TryGetValue(kind, out var sup)
            || GetActive(kind) is not { } model || IsLoaded(sup, model))
        {
            return;
        }

        lock (ks)
        {
            if (ks.AutoLoadPaused || ks.Load is { IsCompleted: false })
            {
                return;
            }
        }

        try
        {
            _ = EnsureLoadedAsync(kind, _lifetime.Token).ContinueWith(static t => _ = t.Exception,
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
        catch (Exception ex) when (ex is ApiException or ObjectDisposedException or InvalidOperationException)
        {
            // Maintenance, no model or quitting: the job itself reports it when it runs.
        }
    }

    private AiHostRuntime(AiHostRuntimeOptions options)
    {
        _o = options;
        _pool = new ModelResidencyPool(options.Time);
        SafeMode = options.SafeMode;
        Pipeline = new ApiPipeline(options.Registry, options.Pipeline, options.Time);
        Pipeline.HostStopping = _lifetime.Token;
        Activity = new ActivityTracker(options.Time);
        if (options.UsageProbe is { } probe)
        {
            _sampler = new UsageSampler(() => options.Supervisors.Values.OfType<IEngineProcess>()
                .Select(s => s.ProcessId).Where(p => p.HasValue).Select(p => p!.Value).ToList(), probe, options.Time);
        }
        if (options.GpuPressure is { } pressure)
        {
            // The engines' own graphics use is subtracted before deciding whether another program is the cause.
            pressure.EngineOwn = pid => options.Supervisors.Values.OfType<IEngineProcess>().Any(s => s.ProcessId == pid);
            pressure.StateChanged += _ => RefreshInteractiveGpuState();
            RefreshInteractiveGpuState();
        }

        foreach (var (kind, sup) in options.Supervisors)
        {
            var ks = new KindState();
            _kinds[kind] = ks;
            sup.StateChanged += (_, change) =>
            {
                if (change.State == EngineState.Ready)
                {
                    ks.AutoLoadPaused = false;
                    ks.ResumeRetryUsed = false;
                    ks.LastFailureCode = null;
                    ks.LastFailureReason = null;
                    ks.LastFailureDetails = null;
                }
                else if (change.State == EngineState.Failed)
                {
                    ks.AutoLoadPaused = true;
                    if (!string.IsNullOrWhiteSpace(change.Message))
                    {
                        ks.LastFailureReason = change.Message;
                    }

                    if (!string.IsNullOrWhiteSpace(sup.LastErrorDetails))
                    {
                        ks.LastFailureDetails = sup.LastErrorDetails;
                    }
                }

                if (change.State is EngineState.Ready or EngineState.Failed or EngineState.Stopped)
                {
                    Interlocked.Increment(ref _revision);
                }

                EngineStateChanged?.Invoke(this, change);
                BatchScheduler.RecordJobEvent($"{kind}-{Interlocked.Read(ref _revision)}", $"{kind} engine", change.State.ToString());
            };
        }

        StartEaseOffTimer();
        InitExternalBackends();
        InitPeerHosts();
        MapEndpoints();
        Pipeline.MapEventsFeed(BatchScheduler);
    }

    public ApiPipeline Pipeline { get; }

    /// <summary>Per-app counts for today (memory only).</summary>
    public ActivityTracker Activity { get; }

    /// <summary>
    /// Stops the engine of a kind now. Only the engine process ends: model files are never touched. A later
    /// request loads it again.
    /// </summary>
    public async Task UnloadAsync(string kind, CancellationToken ct)
    {
        var (_, sup) = Require(kind, duringMaintenance: true);
        var ks = _kinds[kind];
        Task? pending;
        lock (ks)
        {
            pending = ks.Load is { IsCompleted: false } l ? l : null;
        }

        if (pending is not null)
        {
            try
            {
                await pending.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A failed load leaves nothing to wait for.
            }
        }

        ks.AutoLoadPaused = false;
        ks.ResumeRetryUsed = false;
        ks.LastFailureCode = null;
        ks.LastFailureReason = null;
        ks.LastFailureDetails = null;
        ks.BytesRead = 0;
        ks.BytesTotal = 0;
        ks.TeardownStalled = false;
        await sup.StopAsync(ct).ConfigureAwait(false);
        if (sup.TeardownStalled)
        {
            ks.TeardownStalled = true;
            ks.LastFailureCode = ErrorCodes.EngineError;
            ks.LastFailureReason = EngineMessages.StalledTeardown;
            ks.LastFailureDetails = sup.LastErrorDetails ?? EngineMessages.StalledTeardown;
        }

        Interlocked.Increment(ref _revision);
    }

    /// <summary>
    /// Cancels an in-progress model load for <paramref name="kind"/>, tears down the loading engine process tree,
    /// and waits for exit (bounded by <see cref="EngineSupervisorOptions.TeardownTimeout"/> / stalled-thread detection).
    /// </summary>
    public async Task CancelLoadAsync(string kind, CancellationToken ct)
    {
        var sup = Supervisor(kind);
        if (!_kinds.TryGetValue(kind, out var ks))
        {
            return;
        }

        Task? pending;
        CancellationTokenSource? loadCts;
        lock (ks)
        {
            pending = ks.Load is { IsCompleted: false } l ? l : null;
            loadCts = ks.LoadCts;
            ks.AutoLoadPaused = true;
        }

        if (loadCts is not null)
        {
            try
            {
                loadCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (pending is not null)
        {
            try
            {
                await pending.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }

        if (sup is not null)
        {
            if (sup.State is EngineState.Starting or EngineState.Loading or EngineState.Stopping)
            {
                await sup.StopAsync(ct).ConfigureAwait(false);
            }

            if (sup.TeardownStalled)
            {
                ks.TeardownStalled = true;
                ks.LastFailureCode = ErrorCodes.EngineError;
                ks.LastFailureReason = EngineMessages.StalledTeardown;
                ks.LastFailureDetails = sup.LastErrorDetails ?? EngineMessages.StalledTeardown;
            }
        }

        Interlocked.Increment(ref _revision);
    }

    public string InstanceId => _o.InstanceId;

    public string HostVersion => _o.HostVersion;

    public bool SafeMode { get; }

    public bool Stopping => _stopping;

    public long CapabilitiesRevision => Interlocked.Read(ref _revision);

    public IClientRegistry Registry => _o.Registry;

    public IAppControls? AppControls => _o.AppControls;

    public int InFlightRequests => Volatile.Read(ref _inFlight);

    public event EventHandler<EngineStateChange>? EngineStateChanged;

    public static Task<AiHostRuntime> StartAsync(AiHostRuntimeOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new AiHostRuntime(options));
    }

    /// <summary>The state of the engine of a kind (null for an unknown kind).</summary>
    public EngineState? EngineStateOf(string kind) => Supervisor(kind)?.State;

    public ActiveModel? GetActive(string kind) => _active.TryGetValue(kind, out var m) ? m : null;

    /// <summary>Sets (or clears) the model for a kind. A loaded engine with another model is stopped.</summary>
    public async Task SetActiveAsync(string kind, ActiveModel? model, CancellationToken ct)
    {
        var old = GetActive(kind);
        if (model is null)
        {
            _active.TryRemove(kind, out _);
        }
        else
        {
            _active[kind] = model with { Kind = kind };
        }

        if (_kinds.TryGetValue(kind, out var ks) && (old is null || old.ModelId != model?.ModelId))
        {
            ks.AutoLoadPaused = false;
            ks.ResumeRetryUsed = false;
            ks.LastFailureCode = null;
            ks.LastFailureReason = null;
            ks.LastFailureDetails = null;
        }

        Interlocked.Increment(ref _revision);
        if (old is not null && old.ModelId != model?.ModelId && _o.Supervisors.TryGetValue(kind, out var sup) &&
            sup.State is not EngineState.Stopped)
        {
            await sup.StopAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Loads every kind marked keep-loaded, unless the host is in safe mode.</summary>
    public async Task AutoLoadAsync(IEnumerable<string> keepLoadedKinds, CancellationToken ct)
    {
        keepLoadedKinds = keepLoadedKinds.ToList();
        foreach (var kind in keepLoadedKinds)
        {
            _keepLoaded[kind] = 0;
        }

        if (SafeMode)
        {
            return;
        }

        foreach (var kind in keepLoadedKinds)
        {
            if (GetActive(kind) is null)
            {
                continue;
            }

            if (_kinds.TryGetValue(kind, out var ks) && ks.AutoLoadPaused)
            {
                continue;
            }

            try
            {
                await EnsureLoadedAsync(kind, ct, userInitiated: false).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ApiException or EngineException or EngineCrashedException)
            {
                // Auto-load pauses after failure until the user retries or changes model/settings.
            }
        }
    }

    /// <summary>After sleep or resume: restart engines that are no longer healthy.</summary>
    public async Task CheckEnginesAfterResumeAsync(CancellationToken ct)
    {
        // Windows sends more than one resume message per wake; one check at a time, overlapping ones are skipped.
        if (!await _resumeGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            foreach (var (kind, sup) in _o.Supervisors)
            {
                if (GetActive(kind) is null)
                {
                    continue;
                }

                if (_kinds.TryGetValue(kind, out var ks) && ks.AutoLoadPaused)
                {
                    var nonTransient = ks.LastFailureCode is ErrorCodes.InsufficientMemory or ErrorCodes.ModelNotInstalled
                        || (ks.LastFailureReason?.Contains("doesn't support", StringComparison.OrdinalIgnoreCase) ?? false);
                    if (nonTransient || ks.ResumeRetryUsed)
                    {
                        continue;
                    }

                    ks.ResumeRetryUsed = true;
                }

                var reload = false;
                if (sup.State is EngineState.Failed)
                {
                    await sup.StopAsync(ct).ConfigureAwait(false);
                    reload = _keepLoaded.ContainsKey(kind);
                }
                else if (sup.State is EngineState.Ready)
                {
                    try
                    {
                        using var probe = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        probe.CancelAfter(TimeSpan.FromSeconds(10));
                        await sup.CountTokensAsync(new TokenizeRequest { Text = "ping" }, probe.Token).ConfigureAwait(false);
                        continue;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        await sup.StopAsync(ct).ConfigureAwait(false);
                    }

                    reload = true;
                }

                if (reload && !ModelSlots.IsSecond(kind))
                {
                    try
                    {
                        await EnsureLoadedAsync(kind, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is ApiException or EngineException or EngineCrashedException)
                    {
                        // The next request retries.
                    }
                }
            }
        }
        finally
        {
            _resumeGate.Release();
        }
    }

    /// <summary>Quit: refuse new work, give running requests a grace period, then stop every engine.</summary>
    public async Task StopAsync(TimeSpan grace, CancellationToken ct = default)
    {
        _stopping = true;
        var until = _o.Time.GetUtcNow() + grace;
        while (InFlightRequests > 0 && _o.Time.GetUtcNow() < until && !ct.IsCancellationRequested)
        {
            await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        foreach (var sup in _o.Supervisors.Values)
        {
            try
            {
                await sup.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is EngineException or InvalidOperationException or IOException)
            {
                // Stopping is best effort; the Job Object ends the child with the host.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_lifetime.IsCancellationRequested)
        {
            await StopAsync(TimeSpan.Zero).ConfigureAwait(false);
        }

        _easeOffTimer?.Dispose();
        foreach (var sup in _o.Supervisors.Values)
        {
            await sup.DisposeAsync().ConfigureAwait(false);
        }

        _lifetime.Dispose();
    }

    // ---- status --------------------------------------------------------------------------------

    public HostStatus BuildStatus(ClientPrincipal? principal, HardwareProfile? hardware = null)
    {
        var snap = _o.Scheduler.Snapshot();
        var models = new Dictionary<string, ModelStatus>(StringComparer.Ordinal);
        var anyActive = false;
        var anyLoading = false;
        var anyReady = false;
        var anyFailed = false;
        foreach (var (kind, sup) in _o.Supervisors)
        {
            var active = GetActive(kind);
            if (active is null && ModelSlots.IsSecond(kind))
            {
                continue; // the second slot shows up in status only while a device's model is in it
            }

            var ks = _kinds[kind];
            var idle = _o.IdlePolicy?.Invoke(kind) ?? (false, 600);
            anyActive |= active is not null;
            var state = active is null ? ModelStates.NotInstalled : sup.State switch
            {
                EngineState.Ready => ModelStates.Loaded,
                EngineState.Starting or EngineState.Loading => ModelStates.Loading,
                EngineState.Failed => ModelStates.Failed,
                EngineState.Stopped when ks.LastFailureReason is not null => ModelStates.Failed,
                _ => ModelStates.Unloaded,
            };
            anyLoading |= state == ModelStates.Loading;
            anyReady |= state == ModelStates.Loaded;
            anyFailed |= state == ModelStates.Failed;
            models[kind] = new ModelStatus
            {
                Id = active?.ModelId,
                DisplayName = active?.DisplayName,
                State = state,
                LoadedSince = state == ModelStates.Loaded ? ks.LoadedSince : null,
                LoadProgress = state == ModelStates.Loaded ? 1.0 : state == ModelStates.Loading ? ks.Progress : 0.0,
                LoadBytesRead = state == ModelStates.Loading && ks.BytesTotal > 0 ? ks.BytesRead : null,
                LoadBytesTotal = state == ModelStates.Loading && ks.BytesTotal > 0 ? ks.BytesTotal : null,
                TeardownStalled = ks.TeardownStalled || sup.TeardownStalled,
                KeepLoaded = idle.KeepLoaded,
                IdleUnloadSeconds = idle.KeepLoaded ? 0 : idle.IdleUnloadSeconds,
                Error = state == ModelStates.Failed ? ks.LastFailureReason : null,
                ErrorDetails = state == ModelStates.Failed ? (ks.LastFailureDetails ?? sup.LastErrorDetails) : null,
            };
        }

        var hostState = !anyActive ? HostStates.NoModel
            : snap.Running > 0 ? HostStates.Busy
            : anyLoading ? HostStates.Loading
            : anyReady ? HostStates.Ready
            : anyFailed ? HostStates.Error
            : HostStates.Idle;
        var serves = CurrentServesFrom();
        var yours = principal is not null && snap.WaitingByApp.TryGetValue(principal.AppId, out var n) ? n : 0;
        return new HostStatus
        {
            HostVersion = _o.HostVersion,
            InstanceId = _o.InstanceId,
            State = hostState,
            Client = principal is null ? null : ClientFor(principal, null),
            Models = models,
            Usage = _sampler?.Get(Activity.LastTokensPerSecond),
            Memory = BuildMemoryBudget(hardware ?? _hardwareProfile),
            LoadedModels = BuildLoadedModels() is { Count: > 0 } loaded ? loaded : null,
            Generation = GenerationInfo?.Invoke(),
            ServesFrom = serves.Value, Route = serves.Route, PairedPcName = serves.PairedPcName,
            WorksWith = _o.ExternalBackends?.GetWorksWith(),
            Queue = new QueueStatus
            {
                Running = snap.Running,
                Waiting = snap.Waiting,
                WaitingInteractive = snap.WaitingInteractive,
                WaitingBatch = snap.WaitingBatch,
                YoursWaiting = yours,
                PausedForGpu = BatchPausedForGpu(),
            },
            Hardware = hardware is null ? new HardwareInfo { CpuCores = Environment.ProcessorCount } : new HardwareInfo
            {
                Os = hardware.Os,
                Arch = hardware.Arch,
                CpuCores = hardware.CpuCores,
                RamBytes = hardware.RamBytes,
                Gpus = hardware.Gpus.Select(g => new GpuInfo
                {
                    Name = g.Name,
                    Vendor = g.Vendor,
                    VramBytes = g.DedicatedVramBytes > 0 ? g.DedicatedVramBytes : g.EffectiveVramBytes,
                    Backend = "vulkan",
                    DedicatedVramBytes = g.DedicatedVramBytes,
                    DedicatedVramFreeBytes = g.DedicatedBudgetBytes,
                    SharedVramBytes = g.EffectiveSharedMemoryBytes,
                    SharedVramFreeBytes = g.EffectiveSharedBudgetBytes,
                    IsUnifiedMemory = g.IsUnifiedMemory,
                }).ToList(),
            },
        };
    }

    /// <summary>
    /// Set by the "Other devices" part: whether a paired device has Model control right now (read on every call, so a
    /// revoke shows at once).
    /// </summary>
    public Func<string, bool>? DeviceModelControl { get; set; }

    /// <summary>
    /// Set while this host can be a client of a paired PC: where chats are served from right now. Null (or no answer)
    /// means this PC's own model, the normal host mode.
    /// </summary>
    public Func<ServesFromInfo>? ServesFromProvider { get; set; }

    /// <summary>Where chats are served from now. Only the PC label and the route leave the host, and only for <c>paired_pc</c>.</summary>
    public ServesFromInfo CurrentServesFrom()
    {
        var info = ServesFromProvider?.Invoke() ?? ServesFromInfo.ThisPc;
        return info.Value == ServesFromValues.PairedPc ? info : new ServesFromInfo(info.Value);
    }

    /// <summary>This host's optional behaviours (<c>host_features</c>); in client mode the PC's list is replaced by this one.</summary>
    public static IReadOnlyList<string> HostFeatureList { get; } = [HostFeatureNames.LocalOnlyHeader];

    public HostCapabilities BuildCapabilities(string? deviceId = null)
    {
        var serves = CurrentServesFrom();
        var chat = GetActive(ModelKinds.Chat);
        var emb = GetActive(ModelKinds.Embedding);
        var chatSup = Supervisor(ModelKinds.Chat);
        var placement = chatSup?.Current?.Placement;
        var generation = WithMusic(GenerationInfo?.Invoke(), deviceId);
        var vision = VisionInfoSafe(deviceId);
        var llama = _o.Settings?.Invoke()?.Llama ?? new LlamaFeatureSettings();
        var engineCaps = _o.LlamaEngineCapabilitiesProvider?.Invoke();
        var visionEnabled = llama.VisionProjector && (engineCaps?.VisionMmproj ?? true);
        var toolsGrammarEnabled = llama.ToolCallingAndGrammar && (engineCaps?.ToolCallingAndGrammar ?? true);
        var embeddingsEnabled = llama.EmbeddingsAndRerank && (engineCaps?.Embeddings ?? true);
        var rerankEnabled = llama.EmbeddingsAndRerank && (engineCaps?.Rerank ?? true);
        var routerActive = llama.RouterMode && (engineCaps?.RouterMode ?? false);
        var speculativeActive = llama.SpeculativeDecoding && (engineCaps?.SpeculativeDecoding ?? false);
        var hostFeatures = new List<string>(HostFeatureList);
        if (visionEnabled) hostFeatures.Add(HostFeatureNames.VisionProjector);
        if (toolsGrammarEnabled) hostFeatures.Add(HostFeatureNames.ToolCallingGrammar);
        if (rerankEnabled) hostFeatures.Add(HostFeatureNames.Rerank);
        if (routerActive) hostFeatures.Add(HostFeatureNames.RouterMode);
        if (speculativeActive) hostFeatures.Add(HostFeatureNames.SpeculativeDecoding);
        return new HostCapabilities
        {
            ServesFrom = serves.Value, Route = serves.Route, PairedPcName = serves.PairedPcName,
            HostFeatures = hostFeatures,
            Generation = generation,
            Video = VideoInfo?.Invoke(),
            Vision = vision,
            Hardware = BuildHardwareCapabilities(deviceId is not null),
            CapabilitiesRevision = CapabilitiesRevision,
            ModelControl = deviceId is null ? null : DeviceModelControl?.Invoke(deviceId) ?? false,
            Chat = chat is null || chatSup is null
                ? new ChatCapabilities { Available = false, Reason = UnavailableReasons.NoModel }
                : new ChatCapabilities
                {
                    Available = true,
                    Model = new ChatModelInfo
                    {
                        Id = chat.ModelId,
                        DisplayName = chat.DisplayName,
                        Family = chat.Entry?.Family,
                        ParamsTotalB = chat.Entry?.ParamsTotalB,
                        ParamsActiveB = chat.Entry?.ParamsActiveB,
                        Quant = chat.Entry?.Quant,
                        SizeBytes = chat.Entry?.TotalBytes,
                    },
                    ContextTokens = (placement?.ContextTokens ?? chat.ContextTokens) /
                        Math.Max(1, placement?.ParallelSlots ?? chat.ParallelSlots),
                    ContextTokensMax = chat.Entry?.ContextMax is > 0 ? chat.Entry.ContextMax : chat.ContextTokens,
                    MaxOutputTokens = _o.MaxOutputTokens,
                    ParallelSlots = placement?.ParallelSlots ?? chat.ParallelSlots,
                    Features = new ChatFeatures
                    {
                        Streaming = true,
                        SystemPrompt = true,
                        JsonObject = llama.ToolCallingAndGrammar,
                        JsonSchema = toolsGrammarEnabled,
                        Tools = chat.SupportsTools && toolsGrammarEnabled,
                        Reasoning = chat.SupportsReasoning,
                        Vision = visionEnabled && VisionOf(chat).Mmproj is not null,
                        Grammar = toolsGrammarEnabled,
                        RouterMode = routerActive,
                        SpeculativeDecoding = speculativeActive,
                    },
                    Placement = placement is null ? null : new PlacementInfo
                    {
                        Backend = placement.Backend,
                        GpuOffload = placement.GpuLayers <= 0 ? "none"
                            : placement.GpuLayers >= placement.TotalLayers ? "full" : "partial",
                        GpuLayers = placement.GpuLayers,
                        TotalLayers = placement.TotalLayers,
                        MoeExpertLayersOnCpu = placement.CpuMoeLayers,
                    },
                },
            Embeddings = !embeddingsEnabled
                ? new EmbeddingCapabilities { Available = false, Reason = UnavailableReasons.Disabled }
                : emb is null || Supervisor(ModelKinds.Embedding) is null
                    ? new EmbeddingCapabilities { Available = false, Reason = UnavailableReasons.NoModel }
                    : new EmbeddingCapabilities
                    {
                        Available = true,
                        Model = new EmbeddingModelInfo { Id = emb.ModelId, DisplayName = emb.DisplayName },
                        Dimensions = emb.EmbeddingDimensions,
                        MaxInputTokens = _o.MaxInputTokens,
                        MaxBatchInputs = _o.MaxBatchInputs,
                        Normalized = true,
                        Rerank = rerankEnabled,
                    },
            Limits = new CapabilityLimits
            {
                MaxRequestBytes = _o.Pipeline.MaxRequestBytes,
                MaxChatRequestBytes = _o.Pipeline.MaxChatRequestBytes,
                MaxImageBytes = ApiLimits.MaxImageBytes,
                MaxImagesPerRequest = ApiLimits.MaxImagesPerRequest,
                MaxUploadBytes = UploadMaxBytes > 0 ? UploadMaxBytes : null,
            },
            Endpoints =
            [
                EndpointNames.ChatCompletions,
                .. embeddingsEnabled ? [EndpointNames.Embeddings] : Array.Empty<string>(),
                .. rerankEnabled ? [EndpointNames.Rerank] : Array.Empty<string>(),
                EndpointNames.Models,
                EndpointNames.Tokenize, EndpointNames.Warmup, EndpointNames.Performance,
                EndpointNames.EaseOff, EndpointNames.Health, EndpointNames.LoadedModels,
                .. Pipeline.HasRoute("POST", Routes.ModelsNegotiate) ? [EndpointNames.ModelsNegotiate, EndpointNames.ModelLeases] : Array.Empty<string>(),
                .. generation is { Image: true } ? [EndpointNames.ImageJobs] : Array.Empty<string>(),
                .. generation is { Video: true } ? [EndpointNames.VideoJobs] : Array.Empty<string>(),
                .. Pipeline.HasRoute("GET", Routes.VideoFit) ? [EndpointNames.VideoFit] : Array.Empty<string>(),
                .. generation is { VideoJoins: true } ? [EndpointNames.VideoJoins] : Array.Empty<string>(),
                .. generation is { MediaEncoders: true } ? [EndpointNames.MediaEncoders] : Array.Empty<string>(),
                .. generation is { Upscale.Image: true } ? [EndpointNames.ImageUpscales] : Array.Empty<string>(),
                .. generation is { Upscale.Video: true } ? [EndpointNames.VideoUpscales] : Array.Empty<string>(),
                EndpointNames.EventsFeed,
                .. Pipeline.HasRoute("GET", Routes.Inbox) ? [EndpointNames.Inbox] : Array.Empty<string>(),
                .. UploadMaxBytes > 0 ? [EndpointNames.Uploads] : Array.Empty<string>(),
                .. FacesAvailable?.Invoke() == true ? [EndpointNames.FacesAnalyse] : Array.Empty<string>(),
                .. EmbedAvailable?.Invoke() == true ? [EndpointNames.VisionEmbed] : Array.Empty<string>(),
                .. vision is { Caption.Available: true } ? [EndpointNames.VisionCaption] : Array.Empty<string>(),
                .. vision is { Ocr.Available: true } ? [EndpointNames.VisionOcr] : Array.Empty<string>(),
                .. _o.Voice is null ? Array.Empty<string>() : new[] { EndpointNames.Voices, EndpointNames.Speech },
                .. MusicEndpoints(generation),
            ],
            Voice = _o.Voice?.Capabilities(),
        };
    }

    // ---- loading -------------------------------------------------------------------------------

    private IEngineSupervisor? Supervisor(string kind) => _o.Supervisors.TryGetValue(kind, out var s) ? s : null;

    /// <summary>True when this host has an engine for the second concurrent slot of a kind.</summary>
    public bool HasSecondSlot(string kind) => _o.Supervisors.ContainsKey(ModelSlots.Second(kind));

    /// <summary>
    /// The slot a request is served from: the second slot when the request names the model that sits there (and not the
    /// one in the first slot), else the first. A name that matches nothing goes to the first slot, as before.
    /// </summary>
    public string SlotFor(string kind, string? requestedModel)
    {
        if (string.IsNullOrEmpty(requestedModel) || _stopping)
        {
            return kind;
        }

        var second = ModelSlots.Second(kind);
        // A slot-2 engine that has stopped (idle, the PC's own load, a crash) is gone for routing at once, before the
        // device's claim on it is cleaned up; its model is then no longer reachable by name.
        return GetActive(second) is { } m2 && m2.ModelId == requestedModel && GetActive(kind)?.ModelId != requestedModel &&
            (Supervisor(second)?.State is EngineState.Starting or EngineState.Loading or EngineState.Ready)
            ? second
            : kind;
    }

    /// <summary>
    /// Set by the "Other devices" part: true while a device (not the PC) holds this slot key. The PC's own load may take
    /// back memory from a device's second slot only when the first slot is the PC's.
    /// </summary>
    public Func<string, bool>? HasDeviceClaim { get; set; }

    private readonly ConcurrentDictionary<string, DateTimeOffset> _autoLoadAt = new(StringComparer.Ordinal);
    private static readonly TimeSpan AutoLoadGap = TimeSpan.FromSeconds(60);

    /// <summary>Slot, model and engine for a request. A second slot that was cleared meanwhile falls back to the first.</summary>
    private (string Slot, ActiveModel Model, IEngineSupervisor Sup) ResolveSlot(string kind, string? requestedModel)
    {
        var slot = SlotFor(kind, requestedModel);
        if (slot != kind)
        {
            try
            {
                var (m, s) = Require(slot);
                return (slot, m, s);
            }
            catch (ApiException ex) when (ex.Code == ErrorCodes.NoModel)
            {
                slot = kind;
            }
        }

        var (model, sup) = Require(slot);
        return (slot, model, sup);
    }

    private static ApiException SlotChanged() =>
        new(ErrorCodes.EngineRestarting, "The model you asked for was changed on the PC. Try again.", retryAfterMs: 1000);

    /// <summary>
    /// After queueing and loading: the model that was routed must still be the one in the slot and running. A request
    /// that named a model is never served by a different one.
    /// </summary>
    private void EnsureStillRouted(string slot, ActiveModel model, string? requestedModel)
    {
        var now = GetActive(slot);
        var sup = Supervisor(slot);
        var changed = now is null || now.ModelId != model.ModelId || sup is null || sup.Current?.ModelId != model.ModelId;
        if (changed && (ModelSlots.IsSecond(slot) || requestedModel == model.ModelId))
        {
            throw SlotChanged();
        }
    }

    private bool AnyLoading(string kind) =>
        Supervisor(kind)?.State is EngineState.Starting or EngineState.Loading ||
        Supervisor(ModelSlots.Second(kind))?.State is EngineState.Starting or EngineState.Loading;

    /// <summary>
    /// Set by the "Other devices" part: loads the installed model a granted device named when it is not loaded in any slot
    /// (device id, model id, kind). A refusal never reaches the request: it is then served as it would have been.
    /// </summary>
    public Func<string, string, string, CancellationToken, Task>? DeviceAutoLoad { get; set; }

    private async Task AutoLoadNamedModelAsync(ApiContext ctx, string kind, string? requestedModel)
    {
        if (string.IsNullOrEmpty(requestedModel) || DeviceAutoLoad is not { } load ||
            ctx.Request.Caller?.Remote?.Id is not { } deviceId || _stopping ||
            GetActive(kind)?.ModelId == requestedModel || GetActive(ModelSlots.Second(kind))?.ModelId == requestedModel)
        {
            return;
        }

        // Never swap a slot while one is loading, and at most one automatic load per device a minute: the device then
        // keeps being served by what is loaded, instead of two apps pulling slot 2 back and forth.
        var now = _o.Time.GetUtcNow();
        if (AnyLoading(kind) || (_autoLoadAt.TryGetValue(deviceId, out var last) && now - last < AutoLoadGap))
        {
            return;
        }

        _autoLoadAt[deviceId] = now;
        try
        {
            await load(deviceId, requestedModel, kind, ctx.Aborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ApiException or EngineException or EngineCrashedException)
        {
            // Refused (no grant, conflict, memory): the request is served as it would have been.
        }
    }

    private volatile string? _maintenance;

    /// <summary>
    /// While set (for example "Your models are being moved"), requests that need a model fail with that message
    /// instead of loading an engine from files that are being copied. Cleared when the work ends.
    /// </summary>
    public string? MaintenanceMessage
    {
        get => _maintenance;
        set => _maintenance = value;
    }

    private (ActiveModel Model, IEngineSupervisor Sup) Require(string kind, bool duringMaintenance = false)
    {
        if (_stopping)
        {
            throw new ApiException(ErrorCodes.HostStopping, "Portal AI Host is quitting.");
        }

        if (_maintenance is { } busy && !duringMaintenance)
        {
            throw new ApiException(ErrorCodes.EngineRestarting, busy, retryAfterMs: 5000);
        }

        var model = GetActive(kind);
        var sup = Supervisor(kind);
        if (model is null || sup is null)
        {
            throw new ApiException(ErrorCodes.NoModel, "No model of the needed kind is installed.")
            {
                Details = new() { ["kind"] = JsonSerializer.SerializeToElement(kind, AiHostJsonContext.Default.String) },
            };
        }

        return (model, sup);
    }

    private static bool IsLoaded(IEngineSupervisor sup, ActiveModel model) =>
        sup.State == EngineState.Ready && sup.Current?.ModelId == model.ModelId;

    /// <summary>
    /// Memory held by engines of other kinds, so a second model is planned against what is really left
    /// (WP3 planner, <see cref="CommittedMemory"/>).
    /// </summary>
    public CommittedMemory CommittedExcept(string kind, string? ignoreKind = null) =>
        CommittedExceptAll(kind, ignoreKind is null ? [] : [ignoreKind]);

    /// <summary>
    /// Like <see cref="CommittedExcept(string, string?)"/>, with every slot in <paramref name="ignore"/> counted as free:
    /// the dry run of an eviction (docs/specs/host-multi-model.md 4.1).
    /// </summary>
    private CommittedMemory CommittedExceptAll(string kind, IReadOnlyCollection<string> ignore)
    {
        long ram = 0;
        var vram = new List<long>();
        foreach (var (k, ks) in _kinds)
        {
            if (k == kind || ignore.Contains(k, StringComparer.Ordinal))
            {
                continue;
            }

            // A load in progress holds its planned memory from the moment the placement was decided.
            var plan = ks.Reserved ?? (Supervisor(k)?.State is EngineState.Stopped or null ? null : ks.LastPlan);
            if (plan is null)
            {
                continue;
            }

            ram += plan.CpuBytes;
            if (vram.Count == 0)
            {
                vram.Add(0);
            }

            vram[0] += plan.GpuBytes;
        }

        ram += _leases.ReservedBytes; // memory the apps' own models hold (POST /host/ease-off reserved_bytes)
        var (genRam, genVram) = GenerationReserved(); // a running image or video job (AiHostRuntime.Generation.cs)
        ram += genRam;
        if (genVram > 0)
        {
            if (vram.Count == 0)
            {
                vram.Add(0);
            }

            vram[0] += genVram;
        }

        return ram == 0 && vram.Count == 0 ? CommittedMemory.None : new CommittedMemory(ram, vram);
    }

    /// <summary>Decides the placement for a load: planned when the hardware and catalogue entry are known.</summary>
    public Task<(Placement Placement, PlanResult? Plan)> DecidePlacementAsync(ActiveModel model, CancellationToken ct) =>
        DecidePlacementAsync(model, null, ct);

    private Task<(Placement Placement, PlanResult? Plan)> DecidePlacementAsync(ActiveModel model, string? ignoreKind, CancellationToken ct) =>
        DecidePlacementIgnoringAsync(model, ignoreKind is null ? [] : [ignoreKind], ct);

    private async Task<(Placement Placement, PlanResult? Plan)> DecidePlacementIgnoringAsync(ActiveModel model,
        IReadOnlyCollection<string> ignore, CancellationToken ct)
    {
        if (_o.Hardware is null)
        {
            return (new Placement { ContextTokens = model.ContextTokens, ParallelSlots = model.ParallelSlots }, null);
        }

        var entry = model.Entry ?? BuildInferredEntry(model);
        var planner = PlannerFor(model);
        if (entry is null)
        {
            var fallbackPlacement = new Placement
            {
                Backend = string.Equals(planner.Backend, "cpu", StringComparison.OrdinalIgnoreCase) ? "cpu" : "auto",
                ContextTokens = model.ContextTokens,
                ParallelSlots = model.ParallelSlots,
            };
            _o.EngineLog?.Invoke("pre-check",
                $"model={model.ModelId} entry=none backend={fallbackPlacement.Backend} files={model.Files.Count}");
            return (fallbackPlacement, null);
        }

        var hw = _hardwareProfile = await _o.Hardware.ProbeAsync(ct).ConfigureAwait(false);
        var mem = _o.Hardware.GetMemory();
        var committed = CommittedExceptAll(model.Kind, ignore);
        var plan = PlacementPlanner.Plan(entry, hw, mem, planner, committed);
        var (bestGpu, bestGpuVram) = (PerformanceModel.BestGpuProfile(hw), PerformanceModel.BestGpu(hw).Vram);
        var dedGpu = bestGpu?.DedicatedVramBytes ?? 0;
        var sharedGpu = bestGpu?.EffectiveSharedMemoryBytes ?? 0;
        _o.EngineLog?.Invoke("pre-check",
            $"model={model.ModelId} files={model.Files.Count} sizeGb={Gb(entry.TotalBytes)} " +
            $"ramGb={Gb(hw.RamBytes)} freeRamGb={Gb(mem.AvailableRamBytes)} gpuVramGb={Gb(bestGpuVram)} " +
            $"dedVramGb={Gb(dedGpu)} sharedVramGb={Gb(sharedGpu)} " +
            $"requestedBackend={planner.Backend} fits={plan.Fits} " +
            (plan.Placement is { } pl
                ? $"chosen={pl.Backend} ngl={pl.GpuLayers}/{pl.TotalLayers} loadMode={pl.LoadMode ?? (pl.NoMmap ? "none" : "auto")} noMmap={pl.NoMmap} usesShared={plan.UsesSharedMemory} ctx={pl.ContextTokens} slots={pl.ParallelSlots} gpuNeedGb={Gb(plan.GpuBytes)} cpuNeedGb={Gb(plan.CpuBytes)}"
                : $"refused={plan.Reason}"));
        if (!plan.Fits || plan.Placement is null)
        {
            throw InsufficientMemory(model, plan);
        }

        // Pre-load guard: refuse any resolved plan (model + ctx + parallel + ngl) that leaves < desktop reserve free.
        var reserveValidation = PlacementPlanner.ValidateDesktopReserve(entry, plan.Placement, hw, mem, planner, committed);
        if (!reserveValidation.Safe)
        {
            var refused = plan with
            {
                Fits = false,
                Placement = null,
                Reason = reserveValidation.Reason ?? "Would leave less than the Windows display/DWM reserve free.",
                DesktopReserveExceeded = true,
                DesktopReserveBytes = reserveValidation.RequiredReserveBytes,
            };
            throw InsufficientMemory(model, refused);
        }

        return (plan.Placement, plan);
    }

    public Task EnsureLoadedAsync(string kind, CancellationToken ct) =>
        EnsureLoadedAsync(kind, ct, userInitiated: false);

    public Task EnsureLoadedAsync(string kind, CancellationToken ct, bool userInitiated)
    {
        var (model, sup) = Require(kind);
        if (IsLoaded(sup, model))
        {
            return Task.CompletedTask;
        }

        var ks = _kinds[kind];
        Task load;
        lock (ks)
        {
            if (userInitiated)
            {
                ks.AutoLoadPaused = false;
                ks.ResumeRetryUsed = false;
                ks.LastFailureCode = null;
                ks.LastFailureReason = null;
                ks.LastFailureDetails = null;
                ks.TeardownStalled = false;
            }

            if (ks.Load is null || ks.Load.IsCompleted || ks.LoadModelId != model.ModelId)
            {
                ks.AutoLoadPaused = false;
                ks.LastFailureCode = null;
                ks.LastFailureReason = null;
                ks.LastFailureDetails = null;
                ks.TeardownStalled = false;
                ks.BytesRead = 0;
                ks.BytesTotal = 0;
                ks.LoadModelId = model.ModelId;
                ks.Load = LoadCoreAsync(kind, model, sup, ks);
            }

            load = ks.Load;
        }

        return load.WaitAsync(ct);
    }

    private async Task LoadCoreAsync(string kind, ActiveModel model, IEngineSupervisor sup, KindState ks)
    {
        await Task.Yield();
        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        lock (ks)
        {
            ks.LoadCts = loadCts;
        }

        var loadToken = loadCts.Token;
        if (model.CheckFilesExist && (model.Files.Count == 0 || model.Files.Any(f => string.IsNullOrWhiteSpace(f) || !File.Exists(f))))
        {
            lock (ks)
            {
                if (ReferenceEquals(ks.LoadCts, loadCts))
                {
                    ks.LoadCts = null;
                }
            }

            throw new ApiException(ErrorCodes.NoModel, "This model file is missing from disk. Relink or remove it in Models.")
            {
                Details = new() { ["kind"] = JsonSerializer.SerializeToElement(kind, AiHostJsonContext.Default.String) },
            };
        }

        (Placement Placement, PlanResult? Plan) decided = default;

        try
        {
            ValidateSplitFilesOnDisk(model);
            var splitCheck = SplitGguf.VerifyShardsComplete(VisionOf(model).Weights);
            if (!splitCheck.IsComplete)
            {
                throw new ApiException(ErrorCodes.ModelNotInstalled, splitCheck.ErrorMessage!);
            }

            // One placement decision at a time across slots, and the planned memory is reserved before the gate opens, so a PC
            // load and a device load that start together cannot both plan against the same free memory.
            await _placeGate.WaitAsync(loadToken).ConfigureAwait(false);
            try
            {
                try
                {
                    decided = await DecidePlacementAsync(model, loadToken).ConfigureAwait(false);
                }
                catch (ApiException ex) when (ex.Code == ErrorCodes.InsufficientMemory && !ModelSlots.IsSecond(kind) &&
                    HasDeviceClaim is { } claimed && !claimed(kind) && claimed(ModelSlots.Second(kind)) &&
                    Supervisor(ModelSlots.Second(kind)) is { State: not EngineState.Stopped } secondSup)
                {
                    // The PC's own model does not fit next to a device's second model. Only when it would fit without it does
                    // the PC's limit win: the device's engine stops (memory only, files untouched) and the load is planned again.
                    var alone = await DecidePlacementAsync(model, ModelSlots.Second(kind), loadToken).ConfigureAwait(false);
                    await secondSup.StopAsync(loadToken).ConfigureAwait(false); // engine stop: slot 2 only
                    decided = alone;
                }
                catch (ApiException ex) when (ex.Code == ErrorCodes.InsufficientMemory)
                {
                    // Residency pool: stop the least recently used idle engines this host loaded, only when the dry run says
                    // the model then fits. Otherwise nothing is stopped and the original refusal stands.
                    if (await EvictLruForAsync(kind, model, loadToken).ConfigureAwait(false) is not { } afterEviction)
                    {
                        throw;
                    }

                    decided = afterEviction;
                }

                if (decided.Plan is { } admitted)
                {
                    await MakeRoomForMarginAsync(kind, model, admitted, loadToken).ConfigureAwait(false);
                }

                ks.Reserved = decided.Plan;
            }
            finally
            {
                _placeGate.Release();
            }

            var (placement, plan) = decided;
            var vision = VisionOf(model);
            var plannerBackend = PlannerFor(model).Backend;
            var modelBytes = EffectiveModelBytes(model);
            var ramBudgetBytes = _limits?.MemoryLimitBytes ?? _hardwareProfile?.RamBytes ?? 0;
            var allowCpuFallback = !string.Equals(plannerBackend, "vulkan", StringComparison.OrdinalIgnoreCase)
                && (ramBudgetBytes <= 0 || modelBytes <= 0 || modelBytes <= ramBudgetBytes);

            void OnState(object? s, EngineStateChange c)
            {
                if (c.State == EngineState.Loading)
                {
                    ks.Progress = c.Progress;
                    ks.BytesRead = c.BytesRead;
                    if (c.BytesTotal > 0)
                    {
                        ks.BytesTotal = c.BytesTotal;
                    }
                }
                else if (c.TeardownStalled)
                {
                    ks.TeardownStalled = true;
                }
            }

            sup.StateChanged += OnState;
            try
            {
                ks.Progress = 0;
                ks.BytesRead = 0;
                ks.BytesTotal = modelBytes;
                var settings = _o.Settings?.Invoke();
                var llama = settings?.Llama ?? new LlamaFeatureSettings();
                var engineCaps = _o.LlamaEngineCapabilitiesProvider?.Invoke();
                var isChatSlot = ModelSlots.KindOf(kind) == ModelKinds.Chat;
                var routerActive = isChatSlot && llama.RouterMode && (engineCaps?.RouterMode ?? false);
                var modelsDir = routerActive ? _o.ModelsDirectoryProvider?.Invoke() : null;
                var draftFile = isChatSlot && llama.SpeculativeDecoding && (engineCaps?.SpeculativeDecoding ?? true) && _o.DraftModelResolver is { } resolveDraft
                    ? await resolveDraft(model, settings, loadToken).ConfigureAwait(false)
                    : null;
                var launch = new EngineLaunchSpec
                {
                    Kind = kind,
                    ModelId = model.ModelId,
                    DisplayName = model.DisplayName,
                    ModelFiles = vision.Weights,
                    MmprojFile = llama.VisionProjector ? vision.Mmproj : null,
                    EnableVisionMmproj = llama.VisionProjector,
                    EnableToolCalling = llama.ToolCallingAndGrammar,
                    EnableEmbeddings = llama.EmbeddingsAndRerank,
                    EnableRerank = llama.EmbeddingsAndRerank,
                    RouterMode = routerActive && !string.IsNullOrWhiteSpace(modelsDir),
                    ModelsDirectory = modelsDir,
                    PromptCacheDataDirectory = _o.PromptCacheDataDirectoryProvider?.Invoke(),
                    RouterMaxModels = Math.Clamp(llama.RouterMaxModels, 1, 8),
                    DraftModelFile = draftFile,
                    Placement = placement,
                    SupportsTools = model.SupportsTools,
                    SupportsReasoning = model.SupportsReasoning,
                    Threads = ThreadsFor(model),
                    MemoryLimitBytes = ResolveJobMemoryLimitBytes(_limits, _hardwareProfile, placement, plan, modelBytes),
                    PreferredBackend = plannerBackend,
                    AllowCpuFallback = allowCpuFallback,
                };
                try
                {
                    await StartWithCapFallbackAsync(sup, launch, kind, loadToken).ConfigureAwait(false);
                }
                catch (EngineException ex) when (ex.ErrorCode == ErrorCodes.InsufficientMemory && !loadToken.IsCancellationRequested)
                {
                    // Out of memory although the planner said it fits: learn a margin for this model, stop the least recently
                    // used idle engine and try once more. With nothing to stop the original error stands.
                    if (!await EvictOneAfterOomAsync(kind, model, plan, loadToken).ConfigureAwait(false))
                    {
                        throw;
                    }

                    await StartWithCapFallbackAsync(sup, launch, kind, loadToken).ConfigureAwait(false);
                }

                ks.LastPlan = plan;
                ks.Reserved = null;
                ks.LoadedSince = _o.Time.GetUtcNow();
                _pool.Touch(kind, ks.LoadedSince);
                ks.AutoLoadPaused = false;
                ks.ResumeRetryUsed = false;
                ks.LastFailureCode = null;
                ks.LastFailureReason = null;
                ks.LastFailureDetails = null;
                ks.TeardownStalled = false;
                if (ModelSlots.KindOf(kind) == ModelKinds.Chat)
                {
                    _o.Scheduler.SetSlots(kind, Math.Max(1, placement.ParallelSlots));
                }

                Interlocked.Increment(ref _revision);
            }
            finally
            {
                ks.Reserved = null; // a failed load gives its reservation back
                sup.StateChanged -= OnState;
            }
        }
        catch (OperationCanceledException) when (loadToken.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            ks.AutoLoadPaused = true;
            ks.BytesRead = 0;
            ks.BytesTotal = 0;
            if (sup.TeardownStalled)
            {
                ks.TeardownStalled = true;
                ks.LastFailureCode = ErrorCodes.EngineError;
                ks.LastFailureReason = EngineMessages.StalledTeardown;
                ks.LastFailureDetails = sup.LastErrorDetails ?? EngineMessages.StalledTeardown;
                Interlocked.Increment(ref _revision);
                EngineStateChanged?.Invoke(this, new EngineStateChange(kind, EngineState.Failed, 0, EngineMessages.StalledTeardown, TeardownStalled: true));
            }
            else
            {
                ks.LastFailureCode = null;
                ks.LastFailureReason = null;
                ks.LastFailureDetails = null;
                Interlocked.Increment(ref _revision);
                EngineStateChanged?.Invoke(this, new EngineStateChange(kind, EngineState.Stopped, 0, null));
            }

            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ks.AutoLoadPaused = true;
            ks.TeardownStalled = sup.TeardownStalled;
            ks.LastFailureCode = ex switch
            {
                EngineException ee => ee.ErrorCode,
                ApiException ae => ae.Code,
                _ => ErrorCodes.EngineError,
            };
            ks.LastFailureReason = ex.Message;
            ks.LastFailureDetails = (ex as EngineException)?.Details
                ?? sup.LastErrorDetails
                ?? BuildFailureDetails(model, ex.Message, decided.Plan, _hardwareProfile);
            _o.EngineLog?.Invoke("error", $"kind={kind} model={model.ModelId} failed={ex.Message}");
            Interlocked.Increment(ref _revision);
            EngineStateChanged?.Invoke(this, new EngineStateChange(kind, EngineState.Failed, 0, ex.Message, TeardownStalled: sup.TeardownStalled));
            throw;
        }
        finally
        {
            lock (ks)
            {
                if (ReferenceEquals(ks.LoadCts, loadCts))
                {
                    ks.LoadCts = null;
                }
            }
        }
    }

    private static long EffectiveModelBytes(ActiveModel model)
    {
        if (model.Entry is { TotalBytes: > 0 } e)
        {
            return e.TotalBytes;
        }

        long sum = 0;
        foreach (var path in model.Files)
        {
            try
            {
                if (File.Exists(path))
                {
                    sum += new FileInfo(path).Length;
                }
            }
            catch (IOException)
            {
            }
        }

        return sum;
    }

    private static CatalogueEntry? BuildInferredEntry(ActiveModel model)
    {
        var files = new List<CatalogueFile>();
        foreach (var path in model.Files)
        {
            try
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                var len = new FileInfo(path).Length;
                var role = Path.GetFileName(path).Contains("mmproj", StringComparison.OrdinalIgnoreCase)
                    ? FileRoles.Mmproj
                    : null;
                files.Add(new CatalogueFile
                {
                    Name = Path.GetFileName(path),
                    Role = role,
                    Size = len,
                });
            }
            catch (IOException)
            {
            }
        }

        if (files.Count == 0)
        {
            return null;
        }

        var weightBytes = files.Where(f => f.Role != FileRoles.Mmproj).Sum(f => f.Size);
        if (weightBytes <= 0)
        {
            return null;
        }

        return new CatalogueEntry
        {
            Id = model.ModelId,
            Kind = ModelSlots.KindOf(model.Kind),
            DisplayName = model.DisplayName,
            ContextDefault = model.ContextTokens > 0 ? model.ContextTokens : 4096,
            ContextMax = Math.Max(32768, model.ContextTokens),
            Files = files,
            Memory = new ModelMemory
            {
                WeightsBytes = weightBytes,
                NLayers = 99,
            },
        };
    }

    private static void ValidateSplitFilesOnDisk(ActiveModel model)
    {
        if (model.Files.Count == 0)
        {
            return;
        }

        var anyExists = model.Files.Any(f => !string.IsNullOrWhiteSpace(f) && File.Exists(f));
        if (!anyExists)
        {
            return;
        }

        foreach (var path in model.Files)
        {
            if (File.Exists(path))
            {
                continue;
            }

            var name = Path.GetFileName(path);
            throw new ApiException(ErrorCodes.ModelNotInstalled, $"Missing model file: {name}");
        }

        var weights = model.Files
            .Where(f => !Path.GetFileName(f).Contains("mmproj", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (weights.Count > 0)
        {
            var match = System.Text.RegularExpressions.Regex.Match(
                Path.GetFileName(weights[0]),
                @"-(\d{5})-of-(\d{5})\.gguf$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if (match.Success && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expectedParts)
                && expectedParts > 1 && weights.Count < expectedParts)
            {
                var dir = Path.GetDirectoryName(weights[0]) ?? "";
                var prefix = Path.GetFileName(weights[0])[..match.Index];
                for (var i = 1; i <= expectedParts; i++)
                {
                    var partName = $"{prefix}-{i:D5}-of-{expectedParts:D5}.gguf";
                    var partPath = Path.Combine(dir, partName);
                    if (!File.Exists(partPath))
                    {
                        throw new ApiException(ErrorCodes.ModelNotInstalled, $"Split model file is missing (part {i} of {expectedParts}): {partName}");
                    }
                }
            }
        }
    }

    private static string BuildFailureDetails(ActiveModel model, string message, PlanResult? plan, HardwareProfile? hw)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Error: {message}");
        sb.AppendLine($"Model: {model.DisplayName} ({model.ModelId})");
        if (model.Entry is { } entry)
        {
            sb.AppendLine($"Model size: {Gb(entry.TotalBytes)} GB ({model.Files.Count} file(s))");
        }
        else if (model.Files.Count > 0)
        {
            sb.AppendLine($"Files: {model.Files.Count}");
        }

        if (hw is not null)
        {
            var (_, gpuVram) = PerformanceModel.BestGpu(hw);
            sb.AppendLine($"Hardware: RAM {Gb(hw.RamBytes)} GB, GPU {Gb(gpuVram)} GB");
        }

        if (plan is not null)
        {
            sb.AppendLine($"Planner: fits={plan.Fits}, gpu={Gb(plan.GpuBytes)} GB, cpu={Gb(plan.CpuBytes)} GB, reason={plan.Reason}");
        }

        return sb.ToString().TrimEnd();
    }

    private readonly SemaphoreSlim _placeGate = new(1, 1);

    /// <summary>App id the window's "Try it" runs under in the fair queue.</summary>
    public const string TryItAppId = "host.tryit";

    /// <summary>"Try it" from the window (admin pipe): one non-streaming chat through the same queue and engine.</summary>
    public async Task<ChatCompletionResponse> TryItChatAsync(ChatCompletionRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequestValidator.ValidateChat(request);
        var (active, sup) = Require(ModelKinds.Chat);
        request = ForTryIt(request, active.SupportsReasoning);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        linked.CancelAfter(TimeSpan.FromMilliseconds(ApiLimits.DefaultInteractiveDeadlineMs));
        Interlocked.Increment(ref _inFlight);
        try
        {
            await using var lease = await AcquireTrackedAsync(new SchedulingRequest
            {
                AppId = TryItAppId,
                Kind = ModelKinds.Chat,
                Deadline = _o.Time.GetUtcNow().AddMilliseconds(ApiLimits.DefaultInteractiveDeadlineMs),
            }, null, linked.Token).ConfigureAwait(false);
            await EnsureLoadedAsync(ModelKinds.Chat, linked.Token).ConfigureAwait(false);
            return await sup.ChatAsync(request, linked.Token).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    /// <summary>
    /// Streaming "Try it" from the window (admin pipe): same queue, same engine, the host as its own caller. Each piece goes to
    /// <paramref name="onPiece"/> as it arrives. Counts as the app "host.tryit" in the activity counters. Stopping (cancelling
    /// <paramref name="ct"/>) frees the queue slot and returns a summary with <see cref="TryItDone.Cancelled"/> set.
    /// </summary>
    public async Task<TryItDone> TryItStreamAsync(ChatCompletionRequest request, string runId,
        Action<string?, string?> onPiece, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(onPiece);
        RequestValidator.ValidateChat(request);
        var (active, sup) = Require(ModelKinds.Chat);
        request = ForTryIt(request, active.SupportsReasoning, stream: true, MaxTryItReplyTokens(active, request));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        linked.CancelAfter(TimeSpan.FromMilliseconds(ApiLimits.DefaultInteractiveDeadlineMs));
        var done = new TryItDone { RunId = runId };
        var clock = _o.Time;
        var begun = clock.GetTimestamp();
        using var activity = Activity.Begin(TryItAppId);
        Interlocked.Increment(ref _inFlight);
        try
        {
            await using var lease = await AcquireTrackedAsync(new SchedulingRequest
            {
                AppId = TryItAppId,
                Kind = ModelKinds.Chat,
                Deadline = _o.Time.GetUtcNow().AddMilliseconds(ApiLimits.DefaultInteractiveDeadlineMs),
            }, null, linked.Token).ConfigureAwait(false);
            await EnsureLoadedAsync(ModelKinds.Chat, linked.Token).ConfigureAwait(false);
            var started = clock.GetTimestamp();
            done.WaitMs = (long)clock.GetElapsedTime(begun, started).TotalMilliseconds;
            activity.StartGeneration();
            long usageTokens = 0, pieces = 0, firstAt = 0;
            try
            {
                await foreach (var chunk in sup.StreamChatAsync(request, linked.Token).ConfigureAwait(false))
                {
                    if (chunk.Usage is { CompletionTokens: > 0 } u)
                    {
                        usageTokens = u.CompletionTokens;
                    }

                    foreach (var choice in chunk.Choices)
                    {
                        var text = choice.Delta.Content;
                        var thinking = choice.Delta.ReasoningContent;
                        if (!string.IsNullOrEmpty(text) || !string.IsNullOrEmpty(thinking))
                        {
                            if (pieces++ == 0)
                            {
                                firstAt = clock.GetTimestamp();
                                done.FirstTokenMs = (long)clock.GetElapsedTime(started, firstAt).TotalMilliseconds;
                            }

                            onPiece(string.IsNullOrEmpty(text) ? null : text, string.IsNullOrEmpty(thinking) ? null : thinking);
                        }

                        done.FinishReason = choice.FinishReason ?? done.FinishReason;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested && !_lifetime.IsCancellationRequested)
            {
                done.Cancelled = true;
            }
            finally
            {
                var end = clock.GetTimestamp();
                done.TotalMs = (long)clock.GetElapsedTime(started, end).TotalMilliseconds;
                done.Tokens = usageTokens > 0 ? usageTokens : pieces;
                if (firstAt != 0 && done.Tokens > 1)
                {
                    var seconds = clock.GetElapsedTime(firstAt, end).TotalSeconds;
                    if (seconds >= 0.05)
                    {
                        done.TokensPerSecond = Math.Round((done.Tokens - 1) / seconds, 1);
                    }
                }

                activity.AddTokens(done.Tokens);
            }

            return done;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            // Stopped while still waiting in the queue or loading: the slot is released by leaving the scheduler call.
            done.Cancelled = true;
            return done;
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    /// <summary>The reply length "Try it" may use: its own cap, never more than the room left in one slot's context.</summary>
    private int MaxTryItReplyTokens(ActiveModel model, ChatCompletionRequest request)
    {
        var placement = Supervisor(ModelKinds.Chat)?.Current?.Placement;
        var slots = Math.Max(1, placement?.ParallelSlots ?? model.ParallelSlots);
        var perSlot = Math.Max(1, (placement?.ContextTokens ?? model.ContextTokens) / slots);
        var room = Math.Max(MinOutputTokens, perSlot - EstimatePromptTokens(request));
        return Math.Min(TryItMaxTokens, room);
    }

    /// <summary>Longest reply "Try it" asks for, so a model that rambles or thinks aloud cannot run for minutes.</summary>
    public const int TryItMaxTokens = 768;

    private static readonly JsonElement DisableThinking = JsonDocument.Parse("{\"enable_thinking\":false}").RootElement.Clone();

    private static ChatCompletionRequest ForTryIt(ChatCompletionRequest request, bool supportsReasoning,
        bool stream = false, int cap = TryItMaxTokens) => new()
    {
        Model = request.Model,
        Messages = request.Messages,
        Stream = stream,
        MaxTokens = Math.Min(request.MaxTokens ?? request.MaxCompletionTokens ?? cap, cap),
        Temperature = request.Temperature,
        TopP = request.TopP,
        Seed = request.Seed,
        // A quick check: a thinking model answers straight away instead of reasoning first.
        ChatTemplateKwargs = request.ChatTemplateKwargs ?? (supportsReasoning
            ? DisableThinking
            : null),
    };

    // ---- endpoints -----------------------------------------------------------------------------

    private void MapEndpoints()
    {
        var p = Pipeline;
        p.Map("GET", Routes.Ping, ctx => ctx.WriteJsonAsync(200, new PingResponse
        {
            HostVersion = _o.HostVersion, InstanceId = _o.InstanceId,
        }, AiHostJsonContext.Default.PingResponse), requiresAuth: false);
        p.Map("GET", Routes.Status, ctx => Tracked(ctx, StatusAsync));
        p.Map("GET", Routes.Backends, ctx => Tracked(ctx, BackendsAsync));
        p.Map("GET", Routes.Capabilities, ctx => Tracked(ctx, c => Backend.HandleAsync(InferenceRoute.Capabilities, c)));
        p.Map("GET", Routes.Models, ctx => Tracked(ctx, c => Backend.HandleAsync(InferenceRoute.Models, c)));
        p.Map("GET", Routes.Performance, ctx => Tracked(ctx, c => Backend.HandleAsync(InferenceRoute.Performance, c)));
        p.Map("GET", Routes.LoadedModels, ctx => Tracked(ctx, LoadedModelsAsync));
        p.Map("GET", Routes.Health, ctx => Tracked(ctx, c => Backend.HandleAsync(InferenceRoute.Health, c)));
        p.Map("POST", Routes.EaseOff, ctx => Tracked(ctx, c => Backend.HandleAsync(InferenceRoute.EaseOffSet, c)));
        p.Map("DELETE", Routes.EaseOff, ctx => Tracked(ctx, c => Backend.HandleAsync(InferenceRoute.EaseOffClear, c)));
        p.Map("POST", Routes.Warmup, ctx => Tracked(ctx, c => Backend.HandleAsync(InferenceRoute.Warmup, c)));
        p.Map("POST", Routes.Tokenize, ctx => Tracked(ctx, c => Backend.HandleAsync(InferenceRoute.Tokenize, c)));
        p.Map("POST", Routes.ChatCompletions, ctx => Tracked(ctx, c => RouteModelAsync(InferenceRoute.ChatCompletions, c)));
        p.Map("POST", Routes.Embeddings, ctx => Tracked(ctx, c => RouteModelAsync(InferenceRoute.Embeddings, c)));
        p.Map("POST", Routes.Rerank, ctx => Tracked(ctx, c => RouteModelAsync(InferenceRoute.Rerank, c)));
        _o.Voice?.MapRoutes(p);
        MapPeerFallbackRoutes();
    }

    private async Task Tracked(ApiContext ctx, Func<ApiContext, Task> handler)
    {
        Interlocked.Increment(ref _inFlight);
        try
        {
            ctx.ResponseHeaders[HeaderNames.CapabilitiesRevision] =
                CapabilitiesRevision.ToString(CultureInfo.InvariantCulture);
            await handler(ctx).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    /// <summary>Set while this host is in client mode: the paired PC's name, the route and the last round trip.</summary>
    public Func<StatusRemote?>? ClientStatus { get; set; }

    private Task BackendsAsync(ApiContext ctx)
    {
        // Like /v1/models: an app the user has not allowed to use other apps' models sees none of them.
        var view = _o.ExternalBackends is { } hub && ExternalAllowed(ctx.Principal, ctx.Request.Caller?.Remote) ? hub.GetPublicView() : new BackendsView();
        return ctx.WriteJsonAsync(200, view, AiHostJsonContext.Default.BackendsView);
    }

    private async Task StatusAsync(ApiContext ctx)
    {
        var status = BuildStatus(ctx.Principal);
        if (ClientStatus?.Invoke() is { } remote)
        {
            status.Mode = HostModes.Client;
            status.Remote = remote;
        }

        if (ctx.Principal is { } principal && status.Client is { } client)
        {
            var clients = await _o.Registry.ListAsync(ctx.Aborted).ConfigureAwait(false);
            if (clients.FirstOrDefault(c => c.TokenId == principal.TokenId) is { } registered)
            {
                status = CopyWithClient(status, ClientFor(principal, registered.CreatedAt));
            }
        }

        await ctx.WriteJsonAsync(200, status, AiHostJsonContext.Default.HostStatus).ConfigureAwait(false);
    }

    private StatusClient ClientFor(ClientPrincipal principal, DateTimeOffset? approvedAt)
    {
        var control = _o.AppControls?.Get(principal.AppId) ?? AppControl.Default;
        return new StatusClient
        {
            AppId = principal.AppId, TokenId = principal.TokenId, ApprovedAt = approvedAt ?? default,
            Paused = control.Paused, Priority = control.Priority.ToWire(),
        };
    }

    private static HostStatus CopyWithClient(HostStatus s, StatusClient client) => new()
    {
        ApiVersion = s.ApiVersion, HostVersion = s.HostVersion, InstanceId = s.InstanceId, State = s.State,
        Client = client, Models = s.Models, Queue = s.Queue, Hardware = s.Hardware,
        UpgradeAvailable = s.UpgradeAvailable, Sharing = s.Sharing, Usage = s.Usage, Mode = s.Mode, Remote = s.Remote, Memory = s.Memory,
        Generation = s.Generation, ServesFrom = s.ServesFrom, Route = s.Route, PairedPcName = s.PairedPcName,
        WorksWith = s.WorksWith,
    };

    private async Task ListModelsAsync(ApiContext ctx)
    {
        var list = new ModelList();
        foreach (var (kind, sup) in _o.Supervisors)
        {
            if (GetActive(kind) is { } m)
            {
                var fit = FitOf(new FitModel(ModelSlots.KindOf(kind), m.Entry?.TotalBytes ?? 0, m.Entry));
                list.Data.Add(new ModelEntry
                {
                    FitsThisPc = fit.Level, FitsThisPcReason = fit.Reason,
                    Id = m.ModelId,
                    Kind = ModelSlots.KindOf(kind),
                    Active = true,
                    Loaded = IsLoaded(sup, m),
                    ContextTokens = kind == ModelKinds.Chat ? BuildCapabilities().Chat.ContextTokens
                        : ModelSlots.IsSecond(kind) && ModelSlots.KindOf(kind) == ModelKinds.Chat ? m.ContextTokens : null,
                });
            }
        }

        // Models of other local apps, after the host's own and only for apps the user allowed.
        if (_o.ExternalBackends is { } hub && ExternalAllowed(ctx.Principal, ctx.Request.Caller?.Remote))
        {
            await hub.EnsureFreshAsync(ctx.Aborted).ConfigureAwait(false);
            foreach (var e in hub.ModelEntries())
            {
                // Another app serves it; this PC's memory plan does not apply.
                e.FitsThisPc = FitLevels.Unknown;
                e.FitsThisPcReason = FitReasons.ExternalApp;
                list.Data.Add(e);
            }
        }

        if (_o.PeerHosts is { } peers && ctx.Principal is not { IsRemote: true } && !UsesRemoteBackend)
        {
            foreach (var e in peers.ModelEntries())
            {
                list.Data.Add(e);
            }
        }

        await ctx.WriteJsonAsync(200, list, AiHostJsonContext.Default.ModelList).ConfigureAwait(false);
    }

    private async Task WarmupAsync(ApiContext ctx)
    {
        var body = ctx.ReadJson(AiHostJsonContext.Default.WarmupRequest);
        if (body.Kind is not (ModelKinds.Chat or ModelKinds.Embedding))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "kind must be chat or embedding.", "kind");
        }

        var (model, sup) = Require(body.Kind);
        if (IsLoaded(sup, model))
        {
            await ctx.WriteJsonAsync(200, new WarmupResponse { State = ModelStates.Loaded },
                AiHostJsonContext.Default.WarmupResponse).ConfigureAwait(false);
            return;
        }

        _ = EnsureLoadedAsync(body.Kind, _lifetime.Token).ContinueWith(static t => _ = t.Exception,
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        await ctx.WriteJsonAsync(202, new WarmupResponse { State = ModelStates.Loading, LoadProgress = _kinds[body.Kind].Progress },
            AiHostJsonContext.Default.WarmupResponse).ConfigureAwait(false);
    }

    private async Task TokenizeAsync(ApiContext ctx)
    {
        var body = ctx.ReadJson(AiHostJsonContext.Default.TokenizeRequest);
        if (body.Messages is null && body.Text is null)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Send either messages or text.", "text");
        }

        var (slot, model, sup) = ResolveSlot(ModelKinds.Chat, body.Model);
        using var deadline = DeadlineToken(ctx);
        await LoadForRequestAsync(ctx, slot, deadline.Token, null).ConfigureAwait(false);
        var tokens = await sup.CountTokensAsync(body, deadline.Token).ConfigureAwait(false);
        ctx.ResponseHeaders[HeaderNames.Model] = model.ModelId;
        await ctx.WriteJsonAsync(200, new TokenizeResponse
        {
            Tokens = tokens, ContextTokens = BuildCapabilities().Chat.ContextTokens ?? model.ContextTokens,
        }, AiHostJsonContext.Default.TokenizeResponse).ConfigureAwait(false);
    }

    private async Task EmbeddingsAsync(ApiContext ctx)
    {
        var llama = _o.Settings?.Invoke()?.Llama ?? new LlamaFeatureSettings();
        if (!llama.EmbeddingsAndRerank)
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "Embeddings and rerank are turned off in Settings.");
        }

        var body = ctx.ReadJson(AiHostJsonContext.Default.EmbeddingsRequest);
        RequestValidator.ValidateEmbeddings(body, _o.MaxBatchInputs);
        await AutoLoadNamedModelAsync(ctx, ModelKinds.Embedding, body.Model).ConfigureAwait(false);
        var (model, sup) = Require(ModelKinds.Embedding);
        ctx.ResponseHeaders[HeaderNames.Model] = model.ModelId;
        using var deadline = DeadlineToken(ctx);
        using var activity = BeginActivity(ctx);
        var dash = new Dashboard.DashboardCall(_o.Dashboard?.Store, ModelKinds.Embedding, model.ModelId);
        try
        {
            await using var lease = await AcquireAsync(ctx, ModelKinds.Embedding, deadline.Token, null).ConfigureAwait(false);
            ctx.SetQueueWait(lease.QueueWait);
            await LoadForRequestAsync(ctx, ModelKinds.Embedding, deadline.Token, null).ConfigureAwait(false);
            activity?.StartGeneration();
            dash.Start();
            var result = await Generate(ctx, deadline, () => sup.EmbedAsync(body, deadline.Token)).ConfigureAwait(false);
            dash.Succeed(result.Usage?.PromptTokens ?? 0);
            dash.Record(); // before the answer goes out, so a caller who sees the answer also sees the numbers
            await ctx.WriteJsonAsync(200, result, AiHostJsonContext.Default.EmbeddingsResponse).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            dash.Fail(ex);
            throw;
        }
        finally
        {
            dash.Record();
        }
    }

    private async Task RerankAsync(ApiContext ctx)
    {
        var llama = _o.Settings?.Invoke()?.Llama ?? new LlamaFeatureSettings();
        if (!llama.EmbeddingsAndRerank)
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "Embeddings and rerank are turned off in Settings.");
        }

        var engineCaps = _o.LlamaEngineCapabilitiesProvider?.Invoke();
        if (engineCaps is { Rerank: false })
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "The installed engine binary does not support document reranking.");
        }

        var body = ctx.ReadJson(AiHostJsonContext.Default.RerankRequest);
        RequestValidator.ValidateRerank(body, _o.MaxBatchInputs);
        await AutoLoadNamedModelAsync(ctx, ModelKinds.Embedding, body.Model).ConfigureAwait(false);
        var (model, sup) = Require(ModelKinds.Embedding);
        ctx.ResponseHeaders[HeaderNames.Model] = model.ModelId;
        using var deadline = DeadlineToken(ctx);
        using var activity = BeginActivity(ctx);
        var dash = new Dashboard.DashboardCall(_o.Dashboard?.Store, Dashboard.DashboardCall.RerankKind, model.ModelId);
        try
        {
            await using var lease = await AcquireAsync(ctx, ModelKinds.Embedding, deadline.Token, null).ConfigureAwait(false);
            ctx.SetQueueWait(lease.QueueWait);
            await LoadForRequestAsync(ctx, ModelKinds.Embedding, deadline.Token, null).ConfigureAwait(false);
            activity?.StartGeneration();
            dash.Start();
            var result = await Generate(ctx, deadline, () => sup.RerankAsync(body, deadline.Token)).ConfigureAwait(false);
            dash.Succeed(result.Usage?.PromptTokens ?? 0);
            dash.Record(); // before the answer goes out, so a caller who sees the answer also sees the numbers
            await ctx.WriteJsonAsync(200, result, AiHostJsonContext.Default.RerankResponse).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            dash.Fail(ex);
            throw;
        }
        finally
        {
            dash.Record();
        }
    }

    /// <summary>
    /// Splits an active model's files into the weights and the picture projector (catalogue role "mmproj", matched by
    /// file name). Mmproj is null for a text model, for a model with no catalogue entry, or when the projector file is missing.
    /// </summary>
    internal (IReadOnlyList<string> Weights, string? Mmproj) VisionOf(ActiveModel model)
    {
        var entry = model.Entry ?? _o.Catalogue?.FirstOrDefault(e => e.Id == model.ModelId);
        return VisionFiles.Split(model.Files, entry);
    }

    private void RejectPicturesForTextModel(ChatCompletionRequest body, ActiveModel model, LlamaFeatureSettings llama)
    {
        if (!body.Messages.Any(m => m.Content?.ImageCount > 0))
        {
            return;
        }

        if (!llama.VisionProjector)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter,
                "Vision projector support is turned off in Settings.", "messages");
        }

        if (VisionOf(model).Mmproj is null)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter,
                $"{model.DisplayName} cannot read pictures. Load a vision model, or send text only.", "messages");
        }
    }

    private static void RejectDisabledToolOrStructuredOutput(ChatCompletionRequest body, LlamaFeatureSettings llama)
    {
        if (llama.ToolCallingAndGrammar)
        {
            return;
        }

        if (body.Tools is { Count: > 0 })
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter,
                "Tool calling is turned off in Settings.", "tools");
        }

        if (body.ResponseFormat is { Type: var rfType } && !string.Equals(rfType, "text", StringComparison.Ordinal))
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter,
                "JSON schema and structured output are turned off in Settings.", "response_format");
        }

        if (!string.IsNullOrWhiteSpace(body.Grammar))
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter,
                "Grammar-constrained output is turned off in Settings.", "grammar");
        }
    }

    private async Task ChatAsync(ApiContext ctx)
    {
        var body = ctx.ReadJson(AiHostJsonContext.Default.ChatCompletionRequest);
        RequestValidator.ValidateChat(body);
        var llama = _o.Settings?.Invoke()?.Llama ?? new LlamaFeatureSettings();
        RejectDisabledToolOrStructuredOutput(body, llama);
        await AutoLoadNamedModelAsync(ctx, ModelKinds.Chat, body.Model).ConfigureAwait(false);
        var (slot, model, sup) = ResolveSlot(ModelKinds.Chat, body.Model);
        RejectPicturesForTextModel(body, model, llama);
        ApplyContextLimit(ctx, body, model);
        ctx.ResponseHeaders[HeaderNames.Model] = model.ModelId;
        using var deadline = DeadlineToken(ctx);
        using var activity = BeginActivity(ctx);
        using var dash = _o.Dashboard?.BeginRequest(ModelKinds.Chat, model.ModelId, body.Stream == true);

        try
        {
            if (ctx.Options.FailIfLoading && !IsLoaded(sup, model))
            {
                _ = EnsureLoadedAsync(slot, _lifetime.Token).ContinueWith(static t => _ = t.Exception,
                    CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                throw new ApiException(ErrorCodes.ModelLoading, "The model is loading. Try again shortly.", retryAfterMs: 3000)
                {
                    Details = new()
                    {
                        ["progress"] = JsonSerializer.SerializeToElement(_kinds[slot].Progress,
                            AiHostJsonContext.Default.Double),
                    },
                };
            }

            if (body.Stream != true)
            {
                await using var lease = await AcquireAsync(ctx, slot, deadline.Token, null).ConfigureAwait(false);
                ctx.SetQueueWait(lease.QueueWait);
                await LoadForRequestAsync(ctx, slot, deadline.Token, null).ConfigureAwait(false);
                EnsureStillRouted(slot, model, body.Model);
                activity?.StartGeneration();
                dash?.StartGeneration();
                var result = await Generate(ctx, deadline, () => sup.ChatAsync(body, deadline.Token)).ConfigureAwait(false);
                activity?.AddTokens(result.Usage?.CompletionTokens ?? 0);
                dash?.SetTokens(result.Usage?.PromptTokens ?? 0, result.Usage?.CompletionTokens ?? 0);
                await ctx.WriteJsonAsync(200, result, AiHostJsonContext.Default.ChatCompletionResponse).ConfigureAwait(false);
                return;
            }

            // Streaming: headers go out as soon as the request is accepted; later failures are in-stream errors.
            await ctx.StartStreamAsync().ConfigureAwait(false);
            await using var pump = new ProgressPump(ctx, _o.ProgressInterval);
            await using (var lease = await AcquireAsync(ctx, slot, deadline.Token, pump).ConfigureAwait(false))
            {
                await LoadForRequestAsync(ctx, slot, deadline.Token, pump).ConfigureAwait(false);
                EnsureStillRouted(slot, model, body.Model);
                await pump.StopAsync(new PortalProgressEvent { Event = ProgressEvents.Started }).ConfigureAwait(false);
                activity?.StartGeneration();
                dash?.StartGeneration();
                long usageTokens = 0, usagePrompt = 0, streamed = 0;
                try
                {
                    await foreach (var chunk in sup.StreamChatAsync(body, deadline.Token).ConfigureAwait(false))
                    {
                        await ctx.WriteSseDataAsync(chunk, AiHostJsonContext.Default.ChatCompletionChunk).ConfigureAwait(false);
                        if (chunk.Usage is { CompletionTokens: > 0 } u)
                        {
                            usageTokens = u.CompletionTokens;
                            usagePrompt = u.PromptTokens;
                        }
                        else if (chunk.Choices.Any(c => !string.IsNullOrEmpty(c.Delta.Content) || !string.IsNullOrEmpty(c.Delta.ReasoningContent)))
                        {
                            if (streamed == 0)
                            {
                                dash?.FirstToken();
                            }

                            streamed++;
                        }
                    }
                }
                catch (OperationCanceledException) when (deadline.IsDeadline)
                {
                    throw Deadline(DeadlinePhases.Generating);
                }
                finally
                {
                    activity?.AddTokens(usageTokens > 0 ? usageTokens : streamed);
                    dash?.SetTokens(usagePrompt, usageTokens > 0 ? usageTokens : streamed);
                }
            }

            await ctx.WriteSseDoneAsync().ConfigureAwait(false);
            await ctx.CompleteAsync().ConfigureAwait(false);
        }
        catch (ApiException ex)
        {
            dash?.Fail(ex.Code);
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            dash?.Fail(ErrorCodes.EngineError);
            throw;
        }
    }

    private ActivityTracker.RequestScope? BeginActivity(ApiContext ctx) =>
        ctx.Principal is { } p ? Activity.Begin(p.AppId) : null;

    private async Task<T> Generate<T>(ApiContext ctx, DeadlineScope deadline, Func<Task<T>> call)
    {
        var jobId = ctx.RequestId;
        var title = string.IsNullOrWhiteSpace(ctx.Principal?.AppId) ? "AI job" : $"{ctx.Principal.AppId} job";
        BatchScheduler.RecordJobEvent(jobId, title, "running");
        try
        {
            var result = await call().ConfigureAwait(false);
            BatchScheduler.RecordJobEvent(jobId, title, "done");
            return result;
        }
        catch (OperationCanceledException) when (deadline.IsDeadline)
        {
            BatchScheduler.RecordJobEvent(jobId, title, "cancelled");
            throw Deadline(DeadlinePhases.Generating);
        }
        catch (OperationCanceledException)
        {
            BatchScheduler.RecordJobEvent(jobId, title, "cancelled");
            throw;
        }
        catch
        {
            BatchScheduler.RecordJobEvent(jobId, title, "failed");
            throw;
        }
    }

    private async Task<ISchedulerLease> AcquireAsync(ApiContext ctx, string kind, CancellationToken ct, ProgressPump? pump)
    {
        try
        {
            var progress = new SyncProgress<QueueEvent>(e =>
            {
                if (e.Kind == QueueEventKind.Queued)
                {
                    BatchScheduler.RecordJobEvent(ctx.RequestId, $"{kind} job", "queued");
                    pump?.Report(new PortalProgressEvent { Event = ProgressEvents.Queued, Position = e.Position });
                }
            });
            return await AcquireTrackedAsync(ctx.CreateSchedulingRequest(kind), progress, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ctx.Aborted.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            throw Deadline(DeadlinePhases.Queued);
        }
    }

    private async Task LoadForRequestAsync(ApiContext ctx, string kind, CancellationToken ct, ProgressPump? pump)
    {
        ActiveModel model;
        IEngineSupervisor sup;
        try
        {
            (model, sup) = Require(kind);
        }
        catch (ApiException ex) when (ex.Code == ErrorCodes.NoModel && ModelSlots.IsSecond(kind))
        {
            throw SlotChanged(); // the device's model left slot 2 while this request waited
        }

        if (IsLoaded(sup, model))
        {
            return;
        }

        // A request never starts a device's second engine again: once it has stopped, that model is gone.
        if (ModelSlots.IsSecond(kind) && DirectorYielded)
        {
            throw new ApiException(ErrorCodes.EngineRestarting, "The second model is paused while a clip renders.", retryAfterMs: 5000);
        }

        if (ModelSlots.IsSecond(kind) && sup.State is EngineState.Stopped or EngineState.Failed)
        {
            throw SlotChanged();
        }

        var ks = _kinds[kind];
        pump?.Report(new PortalProgressEvent { Event = ProgressEvents.Loading, Progress = ks.Progress });
        void OnState(object? s, EngineStateChange c)
        {
            if (c.State == EngineState.Loading)
            {
                pump?.Report(new PortalProgressEvent { Event = ProgressEvents.Loading, Progress = c.Progress });
            }
        }

        sup.StateChanged += OnState;
        try
        {
            await EnsureLoadedAsync(kind, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ctx.Aborted.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            throw Deadline(DeadlinePhases.Loading);
        }
        finally
        {
            sup.StateChanged -= OnState;
        }
    }

    private DeadlineScope DeadlineToken(ApiContext ctx)
    {
        var remaining = ctx.Options.Deadline - _o.Time.GetUtcNow();
        return new DeadlineScope(ctx.Aborted, _lifetime.Token, remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining, _o.Time);
    }

    private static ApiException Deadline(string phase) =>
        new(ErrorCodes.DeadlineExceeded, "The request deadline passed.")
        {
            Details = new() { ["phase"] = JsonSerializer.SerializeToElement(phase, AiHostJsonContext.Default.String) },
        };

    private sealed class KindState
    {
        public Task? Load;
        public CancellationTokenSource? LoadCts;
        public string? LoadModelId;
        public volatile PlanResult? LastPlan;
        public volatile PlanResult? Reserved;
        public double Progress;
        public long BytesRead;
        public long BytesTotal;
        public volatile bool TeardownStalled;
        public DateTimeOffset? LoadedSince;
        public volatile bool AutoLoadPaused;
        public volatile bool ResumeRetryUsed;
        public string? LastFailureCode;
        public string? LastFailureReason;
        public string? LastFailureDetails;
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class DeadlineScope : IDisposable
    {
        private readonly CancellationTokenSource _timer;
        private readonly CancellationTokenSource _linked;

        public DeadlineScope(CancellationToken aborted, CancellationToken lifetime, TimeSpan remaining, TimeProvider time)
        {
            _timer = new CancellationTokenSource(remaining, time);
            _linked = CancellationTokenSource.CreateLinkedTokenSource(aborted, lifetime, _timer.Token);
        }

        public CancellationToken Token => _linked.Token;

        public bool IsDeadline => _timer.IsCancellationRequested;

        public void Dispose()
        {
            _linked.Dispose();
            _timer.Dispose();
        }
    }
}
