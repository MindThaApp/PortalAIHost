using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Engine;

/// <summary>Timing and policy knobs for <see cref="EngineSupervisor"/>. Defaults follow architecture section 1.</summary>
public sealed class EngineSupervisorOptions
{
    /// <summary>Chooses the executable for a spec. The bool is true when CPU is forced (Vulkan marked bad).</summary>
    public required Func<EngineLaunchSpec, bool, EngineBinary> ResolveBinary { get; init; }

    /// <summary>Optional per-flavour bad marks; a Vulkan failure is recorded here with <see cref="EngineTag"/> and <see cref="DriverVersion"/>.</summary>
    public Hardware.FlavourMarks? Marks { get; init; }

    public string? EngineTag { get; init; }

    public Func<string?>? DriverVersion { get; init; }

    /// <summary>NVIDIA driver version, the key of a CUDA bad mark. Null when the CUDA flavour is not used.</summary>
    public Func<string?>? CudaDriverVersion { get; init; }

    /// <summary>Optional Smart App Control policy probe used to classify blocked launches and exits.</summary>
    public ISmartAppControlProbe? SmartAppControl { get; init; }

    public TimeSpan HealthPollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Load timeout; null means 60 s plus 10 s per GB of model files.</summary>
    public TimeSpan? LoadTimeout { get; init; }

    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan HeartbeatTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public int HeartbeatMisses { get; init; } = 3;

    public IReadOnlyList<TimeSpan> RestartBackoff { get; init; } =
        new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30) };

    /// <summary>This many crashes inside <see cref="CrashWindow"/> mean Failed.</summary>
    public int MaxCrashes { get; init; } = 3;

    public TimeSpan CrashWindow { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Unload the model after this long without requests; null disables.</summary>
    public TimeSpan? IdleUnloadAfter { get; init; }

    /// <summary>
    /// Read on every idle check instead of <see cref="IdleUnloadAfter"/> when set, so settings and battery changes
    /// apply without a restart. Returning null means keep loaded.
    /// </summary>
    public Func<TimeSpan?>? IdleUnloadPolicy { get; init; }

    public TimeSpan KillWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Clock used for load timeouts and stalled-teardown detection (injectable in tests).</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>Maximum time to wait for a terminated engine process to exit before flagging driver teardown as stalled.</summary>
    public TimeSpan TeardownTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Grace period after kill before a process stuck with &lt;= 1 thread is flagged as stalled in driver teardown.</summary>
    public TimeSpan TeardownStalledThreadGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Polling interval while waiting for engine teardown exit.</summary>
    public TimeSpan TeardownPollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Optional reader for process bytes read during load (defaults to Win32 GetProcessIoCounters).</summary>
    public Func<Process, long?>? ReadProcessIoBytes { get; init; }

    /// <summary>Optional process teardown inspector returning (HasExited, ThreadCount) for tests.</summary>
    public Func<Process, (bool HasExited, int ThreadCount)>? InspectProcess { get; init; }

    /// <summary>Host log line sink (plain status lines only: never prompts, paths or keys).</summary>
    public Action<string>? Log { get; init; }

    /// <summary>Optional rotating file log for engine pre-checks, commands, and stdout/stderr.</summary>
    public EngineLogWriter? EngineLog { get; init; }
}

/// <summary>
/// Supervises one engine child process (architecture section 1): random loopback port and
/// per-launch key, Job Object, health and readiness wait, heartbeat, crash restart with backoff,
/// Vulkan-to-CPU fallback, idle unload, and an HTTP proxy for chat, embeddings and tokenize.
/// </summary>
public sealed class EngineSupervisor : IEngineSupervisor, IEngineProcess
{
    public const string StalledTeardownMessage = EngineMessages.StalledTeardown;

    private static readonly string[] AllowedForwardPaths = { "/v1/chat/completions", "/v1/embeddings", "/v1/rerank", "/tokenize", "/apply-template", "/v1/speech" };

    private readonly IEngineAdapter _adapter;
    private readonly EngineSupervisorOptions _o;
    private readonly string _kind;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly List<DateTime> _crashes = new();
    private JobObject? _job;
    private int? _cpuCeiling;
    private System.Diagnostics.ProcessPriorityClass? _priority;
    private EngineState _state = EngineState.Stopped;
    private EngineLaunchSpec? _current;
    private EngineLaunchSpec? _requested;
    private Run? _run;
    private CancellationTokenSource? _restartCts;
    private bool _restarting;
    private bool _forceCpu;
    private string? _lastErrorDetails;
    private bool _teardownStalled;
    private int? _stalledTeardownPid;
    private long _loadBytesRead;
    private long _loadBytesTotal;
    private int _active;
    private long _lastActivityTicks = Stopwatch.GetTimestamp();
    private int _disposed;

    public EngineSupervisor(string kind, IEngineAdapter adapter, EngineSupervisorOptions options)
    {
        _kind = kind;
        _adapter = adapter;
        _o = options;
        if (_o.IdleUnloadPolicy is { } policy)
        {
            Task.Run(() => IdleLoopAsync(policy, TimeSpan.FromSeconds(2))).Observe("engine.idle_loop");
        }
        else if (_o.IdleUnloadAfter is { } idle)
        {
            Task.Run(() => IdleLoopAsync(() => idle, TimeSpan.FromMilliseconds(Math.Clamp(idle.TotalMilliseconds / 4, 20, 5000)))).Observe("engine.idle_loop");
        }
    }

    public string Kind => _kind;

    public EngineState State
    {
        get { lock (_sync) { return _state; } }
    }

    public EngineLaunchSpec? Current
    {
        get { lock (_sync) { return _current; } }
    }

    public event EventHandler<EngineStateChange>? StateChanged;

    /// <summary>Raised when a crash on Vulkan made the supervisor restart on the CPU build.</summary>
    public event EventHandler<string>? BackendFallback;

    /// <summary>Raised after an idle unload, with how long the engine process took to exit (metrics only).</summary>
    public event EventHandler<EngineIdleUnloadEvent>? IdleUnloaded;

    /// <summary>Raised on every unexpected engine exit; <see cref="EngineCrashEvent.WillRetry"/> says whether a restart follows (metrics only).</summary>
    public event EventHandler<EngineCrashEvent>? CrashRecorded;

    /// <summary>True once Vulkan crashed and the supervisor is pinned to the CPU build.</summary>
    public bool VulkanMarkedBad
    {
        get { lock (_sync) { return _forceCpu; } }
    }

    /// <summary>Filtered, capped tail of the engine's console output (never written to disk).</summary>
    public IReadOnlyList<string> RecentOutput
    {
        get { lock (_sync) { return _run?.Ring.Snapshot() ?? Array.Empty<string>(); } }
    }

    /// <summary>Sanitized diagnostic details for the last failure (for Copy details).</summary>
    public string? LastErrorDetails
    {
        get { lock (_sync) { return _lastErrorDetails; } }
    }

    public bool TeardownStalled
    {
        get { lock (_sync) { return _teardownStalled; } }
    }

    public int? StalledTeardownPid
    {
        get { lock (_sync) { return _stalledTeardownPid; } }
    }

    public long LoadBytesRead
    {
        get { lock (_sync) { return _loadBytesRead; } }
    }

    public long LoadBytesTotal
    {
        get { lock (_sync) { return _loadBytesTotal; } }
    }

    public int ActiveRequests => Volatile.Read(ref _active);

    /// <summary>Process id of the running engine, or null.</summary>
    public int? ProcessId
    {
        get { lock (_sync) { return _run?.Proc.Id; } }
    }

    public System.Diagnostics.ProcessPriorityClass? RequestedPriority
    {
        get { lock (_sync) { return _priority; } }
    }

    public bool SetPriority(System.Diagnostics.ProcessPriorityClass priority)
    {
        Process? proc;
        lock (_sync)
        {
            _priority = priority;
            proc = _run?.Proc;
        }

        return proc is not null && TryApplyPriority(proc, priority);
    }

    public int? RequestedCpuCeiling
    {
        get { lock (_sync) { return _cpuCeiling; } }
    }

    public bool SetCpuCeiling(int percent)
    {
        JobObject? job;
        lock (_sync)
        {
            _cpuCeiling = percent;
            job = _run is null ? null : _job;
        }

        return job is not null && TryApplyCpuCeiling(job, percent);
    }

    private static bool TryApplyCpuCeiling(JobObject job, int percent)
    {
        try
        {
            return job.SetCpuRate(PerformanceModel.CpuRateFor(percent));
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private static bool TryApplyPriority(Process proc, System.Diagnostics.ProcessPriorityClass priority)
    {
        try
        {
            proc.PriorityClass = priority;
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    // ---- lifecycle ----------------------------------------------------------------

    public async Task StartAsync(EngineLaunchSpec spec, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CancelRestart();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await StopCoreAsync(null).ConfigureAwait(false);
            lock (_sync)
            {
                _requested = spec;
                _crashes.Clear();
                _restarting = false;
                _lastErrorDetails = null;
                _teardownStalled = false;
                _stalledTeardownPid = null;
                _loadBytesRead = 0;
                _loadBytesTotal = ComputeModelBytes(spec);
            }

            await LaunchWithFallbackAsync(spec, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        CancelRestart();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await StopCoreAsync(null).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _disposeCts.Cancel();
        CancelRestart();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync(null).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        _job?.Dispose();
    }

    private void CancelRestart()
    {
        CancellationTokenSource? cts;
        lock (_sync)
        {
            cts = _restartCts;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task LaunchWithFallbackAsync(EngineLaunchSpec spec, CancellationToken ct)
    {
        try
        {
            var verification = SplitGguf.VerifyShardsComplete(spec.ModelFiles);
            if (!verification.IsComplete)
            {
                throw new EngineException(ErrorCodes.ModelNotInstalled, verification.ErrorMessage!);
            }

            Run run;
            var allowCpuFallback = CanFallbackToCpu(spec);
            var useCpu = VulkanMarkedBad && allowCpuFallback;
            try
            {
                try
                {
                    run = await LaunchWithLoadModeFallbackAsync(spec, useCpu, ct).ConfigureAwait(false);
                }
                catch (EngineException ex) when (IsCudaAttempt(spec) && ex.ErrorCode != ErrorCodes.InsufficientMemory)
                {
                    // The CUDA build died while loading: mark it bad and retry on the next build (Vulkan, then CPU).
                    MarkCudaBad("CUDA engine failed to load; using the Vulkan engine.");
                    run = await LaunchWithLoadModeFallbackAsync(spec, useCpu, ct).ConfigureAwait(false);
                }
            }
            catch (EngineException ex) when (!VulkanMarkedBad && IsVulkanAttempt(spec) && allowCpuFallback
                && ex.ErrorCode is not (ErrorCodes.InsufficientMemory or ErrorCodes.ModelNotInstalled)
                && !ex.Message.Contains("doesn't support", StringComparison.OrdinalIgnoreCase))
            {
                // The Vulkan build died while loading (or was blocked by Windows): mark it bad and retry once on the CPU build.
                var reason = ex.ErrorCode == ErrorCodes.EngineBlockedByWindows
                    ? ex.Message
                    : "Vulkan engine failed to load; using the CPU engine.";
                MarkVulkanBad(reason);
                run = await LaunchCoreAsync(spec, true, ct).ConfigureAwait(false);
            }

            _ = run;
        }
        catch (OperationCanceledException)
        {
            await StopCoreAsync(null).ConfigureAwait(false);
            throw;
        }
        catch (EngineException e)
        {
            _o.EngineLog?.WriteLine("error", e.Message);
            lock (_sync)
            {
                _lastErrorDetails = e.Details ?? e.Message;
            }

            await CleanupFailedAsync().ConfigureAwait(false);
            SetState(EngineState.Failed, 0, e.Message);
            throw;
        }
    }

    private static bool CanFallbackToCpu(EngineLaunchSpec spec) =>
        spec.AllowCpuFallback
        && !string.Equals(spec.PreferredBackend, RuntimeProbe.Vulkan, StringComparison.OrdinalIgnoreCase);

    private bool IsVulkanAttempt(EngineLaunchSpec spec) =>
        _o.ResolveBinary(spec, false).Flavour == RuntimeProbe.Vulkan;

    private bool IsCudaAttempt(EngineLaunchSpec spec) =>
        _o.Marks is not null && !VulkanMarkedBad && _o.ResolveBinary(spec, false).Flavour == RuntimeProbe.Cuda;

    private void MarkCudaBad(string message)
    {
        _o.Marks?.Mark(RuntimeProbe.Cuda, _o.EngineTag, _o.CudaDriverVersion?.Invoke(), message);
        BackendFallback?.Invoke(this, message);
    }

    private void MarkVulkanBad(string message)
    {
        lock (_sync)
        {
            _forceCpu = true;
        }

        _o.Marks?.Mark(RuntimeProbe.Vulkan, _o.EngineTag, _o.DriverVersion?.Invoke(), message);
        BackendFallback?.Invoke(this, message);
    }

    private static EngineLaunchSpec ToCpu(EngineLaunchSpec spec) => spec with
    {
        Placement = spec.Placement with
        {
            Backend = RuntimeProbe.Cpu,
            GpuLayers = 0,
            CpuMoeLayers = null,
            Devices = Array.Empty<PlacementDevice>(),
        },
    };

    private async Task<Run> LaunchWithLoadModeFallbackAsync(EngineLaunchSpec spec, bool forceCpu, CancellationToken ct)
    {
        var usedDio = new StrongBox<bool>(false);
        try
        {
            return await LaunchCoreAsync(spec, forceCpu, ct, usedDioOut: usedDio).ConfigureAwait(false);
        }
        catch (EngineException ex) when (!ct.IsCancellationRequested && ShouldFallbackFromDio(spec, usedDio.Value, ex))
        {
            // DirectIO (--load-mode dio) can fail on volumes/filesystems without unbuffered I/O support;
            // fall back cleanly to --load-mode none.
            _o.EngineLog?.WriteLine("fallback", $"Load with --load-mode dio failed ({ex.Message}); retrying with --load-mode none.");
            var fallbackSpec = spec with { Placement = spec.Placement with { LoadMode = "none" } };
            return await LaunchCoreAsync(fallbackSpec, forceCpu, ct).ConfigureAwait(false);
        }
    }

    private static bool ShouldFallbackFromDio(EngineLaunchSpec spec, bool usedDio, EngineException ex) =>
        usedDio
        && !spec.Placement.NoMmap
        && (string.IsNullOrWhiteSpace(spec.Placement.LoadMode)
            || string.Equals(spec.Placement.LoadMode, "dio", StringComparison.OrdinalIgnoreCase))
        && ex.ErrorCode == ErrorCodes.EngineError
        && !ex.Message.Contains("doesn't support", StringComparison.OrdinalIgnoreCase)
        && !ex.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
        && !ex.Message.Contains("executable not found", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsLoadMode(IReadOnlyList<string> args, string mode)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if ((args[i] == "--load-mode" || args[i] == "-lm")
                && string.Equals(args[i + 1], mode, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<Run> LaunchCoreAsync(
        EngineLaunchSpec requested,
        bool forceCpu,
        CancellationToken ct,
        bool keepIdleClock = false,
        StrongBox<bool>? usedDioOut = null)
    {
        var binary = _o.ResolveBinary(requested, forceCpu);
        var spec = binary.Flavour == RuntimeProbe.Cpu ? ToCpu(requested) : requested;
        if (!File.Exists(binary.ExePath))
        {
            throw new EngineException(ErrorCodes.EngineError, "Engine executable not found.");
        }

        var capabilities = await _adapter.ResolveCapabilitiesAsync(binary.ExePath, ct).ConfigureAwait(false);
        var endpoint = new EngineEndpoint(GetFreeLoopbackPort(), Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
        var args = _adapter.BuildArgs(spec, endpoint, capabilities);
        if (usedDioOut is not null)
        {
            usedDioOut.Value = ContainsLoadMode(args, "dio");
        }

        LlamaServerArgs.AssertLoopbackOnly(args);

        var psi = new ProcessStartInfo(binary.ExePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(binary.ExePath)!,
        };
        CudaPath.Apply(psi, binary.PathPrepend);
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        if (_adapter.BuildEnvironment(spec, endpoint) is { } env)
        {
            foreach (var (key, value) in env)
            {
                psi.Environment[key] = value;
            }
        }

        SetState(EngineState.Starting, 0, null, spec);
        _o.EngineLog?.WriteCommand("launch", binary.ExePath, args);
        var ring = new OutputRing();
        var totalModelBytes = ComputeModelBytes(spec);
        var stdoutDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        Run? runRef = null;
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) { stdoutDone.TrySetResult(); return; }
            ring.Add(e.Data);
            _o.EngineLog?.WriteLine("stdout", e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) { stderrDone.TrySetResult(); return; }
            ring.Add(e.Data);
            _o.EngineLog?.WriteLine("stderr", e.Data);
            if (runRef is { } activeRun && LlamaLoadProgressParser.TryParseProgress(e.Data, totalModelBytes, out var frac, out var parsedBytes))
            {
                activeRun.UpdateStderrProgress(frac, parsedBytes);
            }
        };
        try
        {
            if (!proc.Start())
            {
                throw new EngineException(ErrorCodes.EngineError, "Engine did not start.");
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            proc.Dispose();
            var sacState = _o.SmartAppControl?.GetState() ?? SmartAppControlState.Unknown;
            if (SmartAppControlPolicy.IsBlockedByWindows(e, null, sacState))
            {
                var hasFallback = binary.Flavour != RuntimeProbe.Cpu;
                _o.Marks?.Mark(binary.Flavour, _o.EngineTag, _o.DriverVersion?.Invoke(), SmartAppControlPolicy.ShortBlockedReason);
                throw new EngineException(ErrorCodes.EngineBlockedByWindows,
                    SmartAppControlPolicy.BlockedByWindowsGuidance($"The {binary.Flavour} engine", hasFallback), e);
            }

            throw new EngineException(ErrorCodes.EngineError, "Engine did not start: " + e.Message, e);
        }

        // Windows keeps every engine in a kill-on-close job. Elsewhere the service manager (systemd control group) ends
        // the engine with the host; there is no job object, so the memory and CPU caps are not applied.
        if (OperatingSystem.IsWindows())
        {
            try
            {
                _job ??= new JobObject();
                _job.SetMemoryLimit(ResolveEffectiveJobMemoryLimit(spec, binary.Flavour, totalModelBytes));
                int? wantedCeiling;
                lock (_sync)
                {
                    wantedCeiling = _cpuCeiling;
                }

                _job.SetCpuRate(wantedCeiling is { } c ? PerformanceModel.CpuRateFor(c) : null);
                _job.Assign(proc);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException)
            {
                KillQuietly(proc);
                proc.Dispose();
                throw new EngineException(ErrorCodes.EngineError, "Could not put the engine in a job object: " + e.Message, e);
            }
        }

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = endpoint.BaseAddress,
            Timeout = Timeout.InfiniteTimeSpan,
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey);
        var run = new Run(proc, http, ring, binary, spec, requested, args, stdoutDone.Task, stderrDone.Task, totalModelBytes);
        runRef = run;
        var wantedPriority = RequestedPriority;
        if (wantedPriority is { } wanted)
        {
            TryApplyPriority(proc, wanted);
        }

        lock (_sync)
        {
            _run = run;
            _current = spec;
            _loadBytesRead = 0;
            _loadBytesTotal = totalModelBytes;
        }

        SetState(EngineState.Loading, 0, null, spec, bytesRead: 0, bytesTotal: totalModelBytes);
        try
        {
            await WaitReadyAsync(run, ComputeLoadTimeout(spec), ct).ConfigureAwait(false);
        }
        catch
        {
            await TearDownRunAsync(run).ConfigureAwait(false);
            throw;
        }

        // A crash restart is not use: keep the idle clock where the last request left it, so an engine that
        // crashes (or is killed) while idle still unloads on time instead of starting a fresh idle period.
        if (!keepIdleClock)
        {
            lock (_sync)
            {
                _lastActivityTicks = Stopwatch.GetTimestamp();
            }
        }

        SetState(EngineState.Ready, 1, null, spec, bytesRead: totalModelBytes, bytesTotal: totalModelBytes);
        Task.Run(() => WatchAsync(run)).Observe("engine.watch");
        Task.Run(() => HeartbeatAsync(run)).Observe("engine.heartbeat");
        return run;
    }

    private static long ComputeModelBytes(EngineLaunchSpec spec)
    {
        long bytes = 0;
        foreach (var f in spec.ModelFiles)
        {
            try
            {
                if (File.Exists(f))
                {
                    bytes += new FileInfo(f).Length;
                }
            }
            catch (IOException)
            {
            }
        }

        return bytes;
    }

    /// <summary>
    /// Computes the effective Windows Job Object commit limit for an engine launch.
    /// Ensures full-GPU Vulkan offload is never clamped below the model's weight allocation when a raw
    /// OS-RAM-only cap was supplied (e.g. UMA systems where Vulkan <c>DEVICE_LOCAL</c> allocations charge process commit).
    /// </summary>
    internal static long? ResolveEffectiveJobMemoryLimit(EngineLaunchSpec spec, string flavour, long totalModelBytes)
    {
        if (spec.MemoryLimitBytes is not { } limit || limit <= 0)
        {
            return null;
        }

        var fullGpuVulkan = string.Equals(flavour, RuntimeProbe.Vulkan, StringComparison.OrdinalIgnoreCase)
            && spec.Placement.GpuLayers > 0
            && (spec.Placement.TotalLayers <= 0 || spec.Placement.GpuLayers >= spec.Placement.TotalLayers)
            && spec.Placement.CpuMoeLayers is null or <= 0;
        if (!fullGpuVulkan || totalModelBytes <= 0)
        {
            return limit;
        }

        var minCommitForFullGpu = PerformanceModel.CapFor(totalModelBytes);
        if (limit >= minCommitForFullGpu)
        {
            return limit;
        }

        return limit > long.MaxValue - minCommitForFullGpu
            ? long.MaxValue
            : limit + minCommitForFullGpu;
    }

    internal static bool DidJobMemoryCapRejectAllocation(
        long? activeCapBytes,
        long? peakJobMemoryBytes,
        IReadOnlyList<string> stderrLines)
    {
        if (activeCapBytes is not > 0 || peakJobMemoryBytes is not >= 0)
        {
            return false;
        }

        var failedAllocBytes = LlamaLoadErrorParser.TryExtractFailedAllocationBytes(stderrLines) ?? 0L;
        if (failedAllocBytes > 0 && peakJobMemoryBytes.Value + failedAllocBytes >= activeCapBytes.Value)
        {
            return true;
        }

        var headroomWindow = Math.Max(4L << 30, activeCapBytes.Value / 10);
        return activeCapBytes.Value - peakJobMemoryBytes.Value <= headroomWindow;
    }

    private TimeSpan ComputeLoadTimeout(EngineLaunchSpec spec)
    {
        if (_o.LoadTimeout is { } t)
        {
            return t;
        }

        var bytes = ComputeModelBytes(spec);
        return TimeSpan.FromSeconds(60 + 10.0 * bytes / (1024.0 * 1024 * 1024));
    }

    private async Task WaitReadyAsync(Run run, TimeSpan timeout, CancellationToken ct)
    {
        var startTicks = _o.TimeProvider.GetTimestamp();
        var readIo = _o.ReadProcessIoBytes ?? ProcessIoCounters.TryReadBytes;
        long lastReportedBytes = 0;
        double lastReportedProgress = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (run.Proc.HasExited)
            {
                await run.DrainOutputAsync().ConfigureAwait(false);
                var exitCode = run.Proc.ExitCode;
                var snapshot = run.Ring.Snapshot();
                var sacState = _o.SmartAppControl?.GetState() ?? SmartAppControlState.Unknown;
                if (SmartAppControlPolicy.IsBlockedByWindows(null, exitCode, sacState))
                {
                    var hasFallback = run.Binary.Flavour != RuntimeProbe.Cpu;
                    var blockedMsg = SmartAppControlPolicy.BlockedByWindowsGuidance($"The {run.Binary.Flavour} engine", hasFallback);
                    _o.EngineLog?.WriteLine("exit", $"{run.Binary.Flavour} exited during load (code {exitCode}): {blockedMsg}");
                    var blockedDetails = LlamaLoadErrorParser.BuildDetails(
                        run.Spec.ModelId, run.Binary.Flavour, run.Binary.ExePath, run.Args,
                        snapshot, exitCode, blockedMsg, _o.EngineLog?.CurrentLogPath);
                    _o.Marks?.Mark(run.Binary.Flavour, _o.EngineTag, _o.DriverVersion?.Invoke(), SmartAppControlPolicy.ShortBlockedReason);
                    throw new EngineException(ErrorCodes.EngineBlockedByWindows, blockedMsg, details: blockedDetails);
                }

                var classified = LlamaLoadErrorParser.Classify(snapshot, exitCode);
                var memoryCapHit = classified.ErrorCode == ErrorCodes.InsufficientMemory
                    && DidJobMemoryCapRejectAllocation(_job?.MemoryLimitBytes, _job?.TryGetPeakMemoryUsed(), snapshot);
                _o.EngineLog?.WriteLine("exit", $"{run.Binary.Flavour} exited during load (code {exitCode}): {classified.UserMessage}");
                var details = LlamaLoadErrorParser.BuildDetails(
                    run.Spec.ModelId, run.Binary.Flavour, run.Binary.ExePath, run.Args,
                    snapshot, exitCode, classified.UserMessage, _o.EngineLog?.CurrentLogPath);
                throw new EngineException(classified.ErrorCode, classified.UserMessage, details: details, memoryCapHit: memoryCapHit);
            }

            var ioBytes = readIo(run.Proc);
            var (stderrFrac, stderrBytes) = run.GetStderrProgress();
            var bestBytes = Math.Max(ioBytes ?? 0, stderrBytes);
            if (run.TotalBytes > 0)
            {
                bestBytes = Math.Clamp(bestBytes, 0, run.TotalBytes);
            }

            var progress = run.TotalBytes > 0
                ? Math.Clamp((double)bestBytes / run.TotalBytes, 0, 0.99)
                : Math.Clamp(stderrFrac, 0, 0.99);
            if ((run.TotalBytes > 0 && (bestBytes > lastReportedBytes || progress > lastReportedProgress + 0.005))
                || (run.TotalBytes == 0 && stderrFrac > lastReportedProgress + 0.005))
            {
                lastReportedBytes = bestBytes;
                lastReportedProgress = progress;
                SetState(EngineState.Loading, progress, null, run.Spec, bestBytes, run.TotalBytes);
            }

            if (_o.TimeProvider.GetElapsedTime(startTicks) > timeout)
            {
                var secs = Math.Max(1, (int)Math.Round(timeout.TotalSeconds));
                var timeoutMsg = $"Model load timed out after {secs}s before the engine became ready.";
                var details = LlamaLoadErrorParser.BuildDetails(
                    run.Spec.ModelId, run.Binary.Flavour, run.Binary.ExePath, run.Args,
                    run.Ring.Snapshot(), -1, timeoutMsg, _o.EngineLog?.CurrentLogPath);
                throw new EngineException(ErrorCodes.EngineError, timeoutMsg, details: details);
            }

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(2));
                using var resp = await run.Http.GetAsync(_adapter.HealthPath, cts.Token).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
            }

            await Task.Delay(_o.HealthPollInterval, _o.TimeProvider, ct).ConfigureAwait(false);
        }
    }

    private static string ClassifyExit(Run run) =>
        LlamaLoadErrorParser.Classify(run.Ring.Snapshot(), run.Proc.HasExited ? run.Proc.ExitCode : -1).ErrorCode;

    private static int GetFreeLoopbackPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try
        {
            return ((IPEndPoint)l.LocalEndpoint).Port;
        }
        finally
        {
            l.Stop();
        }
    }

    private static void KillQuietly(Process p)
    {
        try
        {
            if (!p.HasExited)
            {
                p.Kill(true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static (bool HasExited, int ThreadCount) DefaultInspectProcess(Process p)
    {
        try
        {
            if (p.HasExited)
            {
                return (true, 0);
            }

            return (false, p.Threads.Count);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return (true, 0);
        }
    }

    private static int? SafePid(Process p)
    {
        try { return p.Id; }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { return null; }
    }

    private async Task<TimeSpan?> TearDownRunAsync(Run run, Stopwatch? unloadWatch = null)
    {
        run.StopRequested = true;
        try
        {
            run.Dead.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        KillQuietly(run.Proc);
        var inspect = _o.InspectProcess ?? DefaultInspectProcess;
        var startTicks = _o.TimeProvider.GetTimestamp();
        var stalled = false;
        var stalledThreads = 0;
        var (exited, threadCount) = inspect(run.Proc);
        while (!exited)
        {
            var elapsed = _o.TimeProvider.GetElapsedTime(startTicks);
            if (elapsed >= _o.TeardownTimeout
                || (elapsed >= _o.TeardownStalledThreadGrace && threadCount <= 1))
            {
                stalled = true;
                stalledThreads = threadCount;
                break;
            }

            var remaining = _o.TeardownTimeout - elapsed;
            var step = _o.TeardownPollInterval < remaining ? _o.TeardownPollInterval : remaining;
            if (step <= TimeSpan.Zero)
            {
                stalled = true;
                stalledThreads = threadCount;
                break;
            }

            await Task.Delay(step, _o.TimeProvider).ConfigureAwait(false);
            (exited, threadCount) = inspect(run.Proc);
        }

        if (stalled)
        {
            var pid = SafePid(run.Proc);
            var elapsed = _o.TimeProvider.GetElapsedTime(startTicks);
            var msg = $"PID {pid?.ToString() ?? "?"} stalled in driver teardown after {elapsed.TotalSeconds:0.1}s (threads={stalledThreads}): {StalledTeardownMessage}";
            _o.EngineLog?.WriteLine("teardown", msg);
            _o.Log?.Invoke(msg);
            lock (_sync)
            {
                _teardownStalled = true;
                _stalledTeardownPid = pid;
                _lastErrorDetails = msg;
            }
        }
        else
        {
            lock (_sync)
            {
                _teardownStalled = false;
                _stalledTeardownPid = null;
            }
        }

        TimeSpan? exitElapsed = unloadWatch?.Elapsed;
        run.Http.Dispose();
        run.Proc.Dispose();
        lock (_sync)
        {
            if (ReferenceEquals(_run, run))
            {
                _run = null;
                _current = null;
            }
        }

        return exitElapsed;
    }

    private async Task<TimeSpan?> StopCoreAsync(string? reason, bool alreadyStopping = false, Stopwatch? unloadWatch = null)
    {
        Run? run;
        lock (_sync)
        {
            run = _run;
        }

        if (run == null)
        {
            if (TeardownStalled)
            {
                SetState(EngineState.Failed, 0, StalledTeardownMessage, teardownStalled: true);
            }
            else if (State != EngineState.Stopped)
            {
                lock (_sync)
                {
                    _current = null;
                }

                SetState(EngineState.Stopped, 0, reason);
            }

            return null;
        }

        if (!alreadyStopping)
        {
            SetState(EngineState.Stopping, 0, reason);
        }

        var exitElapsed = await TearDownRunAsync(run, unloadWatch).ConfigureAwait(false);
        if (TeardownStalled)
        {
            SetState(EngineState.Failed, 0, StalledTeardownMessage, teardownStalled: true);
        }
        else
        {
            SetState(EngineState.Stopped, 0, reason);
        }

        return exitElapsed;
    }

    private async Task CleanupFailedAsync()
    {
        Run? run;
        lock (_sync)
        {
            run = _run;
        }

        if (run != null)
        {
            await TearDownRunAsync(run).ConfigureAwait(false);
        }

        lock (_sync)
        {
            _current = null;
        }
    }

    private void SetState(
        EngineState state,
        double progress,
        string? message,
        EngineLaunchSpec? spec = null,
        long bytesRead = 0,
        long bytesTotal = 0,
        bool teardownStalled = false)
    {
        lock (_sync)
        {
            _state = state;
            if (spec != null)
            {
                _current = spec;
            }

            if (state == EngineState.Loading)
            {
                _loadBytesRead = bytesRead;
                if (bytesTotal > 0)
                {
                    _loadBytesTotal = bytesTotal;
                }
            }
            else if (state is EngineState.Stopped or EngineState.Failed)
            {
                _loadBytesRead = 0;
            }
        }

        StateChanged?.Invoke(this, new EngineStateChange(_kind, state, progress, message, bytesRead, bytesTotal, teardownStalled));
    }

    // ---- monitoring ---------------------------------------------------------------

    private async Task WatchAsync(Run run)
    {
        try
        {
            await run.Proc.WaitForExitAsync().ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        try
        {
            run.Dead.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (run.StopRequested || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        await HandleCrashAsync(run).ConfigureAwait(false);
    }

    private async Task HeartbeatAsync(Run run)
    {
        var misses = 0;
        try
        {
            while (!run.Dead.IsCancellationRequested)
            {
                await Task.Delay(_o.HeartbeatInterval, run.Dead.Token).ConfigureAwait(false);
                bool ok;
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(run.Dead.Token);
                    cts.CancelAfter(_o.HeartbeatTimeout);
                    using var resp = await run.Http.GetAsync(_adapter.HealthPath, cts.Token).ConfigureAwait(false);
                    ok = resp.StatusCode == HttpStatusCode.OK;
                }
                catch (HttpRequestException)
                {
                    ok = false;
                }
                catch (OperationCanceledException) when (!run.Dead.IsCancellationRequested)
                {
                    ok = false;
                }

                misses = ok ? 0 : misses + 1;
                if (misses >= _o.HeartbeatMisses)
                {
                    KillQuietly(run.Proc); // the watcher sees the exit and restarts
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task HandleCrashAsync(Run crashed)
    {
        var cts = new CancellationTokenSource();
        lock (_sync)
        {
            _restartCts = cts;
        }

        var token = cts.Token;
        try
        {
            await _gate.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            lock (_sync)
            {
                if (!ReferenceEquals(_run, crashed))
                {
                    return;
                }

                _restarting = true;
            }

            var spec = _requested!;
            var allowCpuFallback = CanFallbackToCpu(spec);
            var exitCode = crashed.Proc.HasExited ? crashed.Proc.ExitCode : -1;
            await crashed.DrainOutputAsync().ConfigureAwait(false);
            var snapshot = crashed.Ring.Snapshot();
            var classified = LlamaLoadErrorParser.Classify(snapshot, exitCode);
            _o.EngineLog?.WriteLine("exit", $"{crashed.Binary.Flavour} crashed (code {exitCode}): {classified.UserMessage}");

            if (crashed.Binary.Flavour == RuntimeProbe.Cuda)
            {
                MarkCudaBad("CUDA engine crashed; restarting on the Vulkan engine.");
            }

            var wasVulkan = crashed.Binary.Flavour == RuntimeProbe.Vulkan;
            if (wasVulkan)
            {
                if (!allowCpuFallback || classified.ErrorCode == ErrorCodes.InsufficientMemory)
                {
                    var details = LlamaLoadErrorParser.BuildDetails(
                        spec.ModelId, crashed.Binary.Flavour, crashed.Binary.ExePath, crashed.Args,
                        snapshot, exitCode, classified.UserMessage, _o.EngineLog?.CurrentLogPath);
                    lock (_sync)
                    {
                        _lastErrorDetails = details;
                    }

                    await CleanupFailedAsync().ConfigureAwait(false);
                    SetState(EngineState.Failed, 0, classified.UserMessage);
                    return;
                }

                MarkVulkanBad("Vulkan engine crashed; restarting on the CPU engine.");
            }

            while (true)
            {
                int count;
                lock (_sync)
                {
                    var now = DateTime.UtcNow;
                    _crashes.Add(now);
                    _crashes.RemoveAll(t => now - t > _o.CrashWindow);
                    count = _crashes.Count;
                }

                CrashRecorded?.Invoke(this, new EngineCrashEvent(_kind, spec.ModelId, count < _o.MaxCrashes));
                if (count >= _o.MaxCrashes)
                {
                    await CleanupFailedAsync().ConfigureAwait(false);
                    SetState(EngineState.Failed, 0, $"Engine crashed {count} times; giving up.");
                    return;
                }

                SetState(EngineState.Loading, 0, "Restarting after a crash.");
                var backoff = _o.RestartBackoff[Math.Min(count - 1, _o.RestartBackoff.Count - 1)];
                try
                {
                    await Task.Delay(backoff, token).ConfigureAwait(false);
                    await TearDownRunAsync(crashed).ConfigureAwait(false);
                    await LaunchCoreAsync(spec, VulkanMarkedBad && allowCpuFallback, token, keepIdleClock: true).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException)
                {
                    return; // Stop or Start took over
                }
                catch (EngineException)
                {
                }
            }
        }
        finally
        {
            lock (_sync)
            {
                _restarting = false;
            }

            _gate.Release();
        }
    }

    private static TimeSpan? ReadPolicy(Func<TimeSpan?> policy)
    {
        try
        {
            return policy();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null; // a broken policy never unloads
        }
    }

    private async Task IdleLoopAsync(Func<TimeSpan?> policy, TimeSpan period)
    {
        try
        {
            while (!_disposeCts.IsCancellationRequested)
            {
                await Task.Delay(period, _disposeCts.Token).ConfigureAwait(false);
                if (ReadPolicy(policy) is not { } idle)
                {
                    continue; // keep loaded
                }

                bool due;
                lock (_sync)
                {
                    due = _state == EngineState.Ready
                        && Volatile.Read(ref _active) == 0
                        && Stopwatch.GetElapsedTime(_lastActivityTicks) >= idle;
                }

                if (!due)
                {
                    continue;
                }

                await _gate.WaitAsync(_disposeCts.Token).ConfigureAwait(false);
                try
                {
                    // Re-read the policy (it may have changed while waiting), then confirm "no requests" and leave
                    // Ready in one step: a request can only start while Ready, so none slips in before the stop.
                    const string reason = "Unloaded after being idle.";
                    due = false;
                    if (ReadPolicy(policy) is { } idleNow)
                    {
                        lock (_sync)
                        {
                            due = _state == EngineState.Ready
                                && Volatile.Read(ref _active) == 0
                                && Stopwatch.GetElapsedTime(_lastActivityTicks) >= idleNow;
                            if (due)
                            {
                                _state = EngineState.Stopping;
                            }
                        }
                    }

                    if (due)
                    {
                        var unloadWatch = Stopwatch.StartNew();
                        var unloadedModelId = Current?.ModelId;
                        StateChanged?.Invoke(this, new EngineStateChange(_kind, EngineState.Stopping, 0, reason));
                        var exitElapsed = await StopCoreAsync(reason, alreadyStopping: true, unloadWatch: unloadWatch).ConfigureAwait(false);
                        if (exitElapsed is { } lag)
                        {
                            _o.Log?.Invoke(FormatIdleUnloadLog(_kind, lag));
                            IdleUnloaded?.Invoke(this, new EngineIdleUnloadEvent(_kind, unloadedModelId, (long)lag.TotalMilliseconds));
                        }
                    }
                }
                finally
                {
                    _gate.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal static string FormatIdleUnloadLog(string kind, TimeSpan elapsed)
    {
        var ms = Math.Max(0, (long)Math.Round(elapsed.TotalMilliseconds));
        return FormattableString.Invariant($"idle unload {kind}: engine exited in {ms} ms");
    }

    // ---- requests -----------------------------------------------------------------

    private Run Acquire()
    {
        lock (_sync)
        {
            switch (_state)
            {
                case EngineState.Ready:
                    Interlocked.Increment(ref _active);
                    return _run!;
                case EngineState.Starting:
                case EngineState.Loading:
                    throw new EngineException(_restarting ? ErrorCodes.EngineRestarting : ErrorCodes.ModelLoading, "The model is loading.");
                case EngineState.Stopped:
                    throw new EngineException(ErrorCodes.NoModel, "No model is loaded.");
                case EngineState.Failed:
                    throw new EngineException(ErrorCodes.EngineError, "The engine failed.");
                default:
                    throw new EngineException(ErrorCodes.EngineRestarting, "The engine is restarting.");
            }
        }
    }

    private void Release()
    {
        lock (_sync)
        {
            Interlocked.Decrement(ref _active);
            _lastActivityTicks = Stopwatch.GetTimestamp();
        }
    }

    private static Exception Translate(Run run, CancellationToken callerCt, Exception e)
    {
        if (callerCt.IsCancellationRequested && e is OperationCanceledException)
        {
            return e;
        }

        if (run.StopRequested)
        {
            return new EngineException(ErrorCodes.EngineRestarting, "The engine is restarting.", e);
        }

        return new EngineCrashedException("The engine stopped while serving the request.", e);
    }

    private async Task<HttpResponseMessage> SendAsync(Run run, HttpRequestMessage req, HttpCompletionOption option, CancellationToken linked, CancellationToken callerCt)
    {
        try
        {
            var resp = await run.Http.SendAsync(req, option, linked).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                var ex = await MapErrorAsync(resp).ConfigureAwait(false);
                resp.Dispose();
                throw ex;
            }

            return resp;
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
        {
            throw Translate(run, callerCt, e);
        }
    }

    private static async Task<Exception> MapErrorAsync(HttpResponseMessage resp)
    {
        string body = "";
        try
        {
            body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
        }

        var code = (int)resp.StatusCode;
        if (code == 503)
        {
            return new EngineException(ErrorCodes.ModelLoading, "The model is loading.");
        }

        if (code == 400 && (body.Contains("exceed_context_size", StringComparison.Ordinal)
            || body.Contains("exceeds the available context", StringComparison.OrdinalIgnoreCase)
            || body.Contains("context size", StringComparison.OrdinalIgnoreCase)))
        {
            return new EngineException(ErrorCodes.ContextLengthExceeded, "The prompt is longer than the context window.");
        }

        if (code == 400)
        {
            return new EngineException(ErrorCodes.InvalidRequest, "The engine rejected the request.");
        }

        return new EngineException(ErrorCodes.EngineError, $"The engine answered {code}.");
    }

    private static StringContent JsonBody(JsonNode node) =>
        new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static JsonObject ChatNode(ChatCompletionRequest request, bool stream)
    {
        var node = JsonSerializer.SerializeToNode(request, AiHostJsonContext.Default.ChatCompletionRequest)!.AsObject();
        node["stream"] = stream;
        if (stream)
        {
            node["stream_options"] = new JsonObject { ["include_usage"] = true };
        }
        else
        {
            node.Remove("stream_options");
        }

        return node;
    }

    public async Task<ChatCompletionResponse> ChatAsync(ChatCompletionRequest request, CancellationToken ct)
    {
        var run = Acquire();
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, run.Dead.Token);
            using var req = new HttpRequestMessage(HttpMethod.Post, _adapter.ChatPath) { Content = JsonBody(ChatNode(request, false)) };
            using var resp = await SendAsync(run, req, HttpCompletionOption.ResponseContentRead, linked.Token, ct).ConfigureAwait(false);
            try
            {
                var text = await resp.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
                return JsonSerializer.Deserialize(text, AiHostJsonContext.Default.ChatCompletionResponse)
                    ?? throw new EngineException(ErrorCodes.EngineError, "Empty engine reply.");
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
            {
                throw Translate(run, ct, e);
            }
        }
        finally
        {
            Release();
        }
    }

    public async IAsyncEnumerable<ChatCompletionChunk> StreamChatAsync(
        ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        var run = Acquire();
        CancellationTokenSource? linked = null;
        HttpRequestMessage? req = null;
        HttpResponseMessage? resp = null;
        StreamReader? reader = null;
        try
        {
            linked = CancellationTokenSource.CreateLinkedTokenSource(ct, run.Dead.Token);
            req = new HttpRequestMessage(HttpMethod.Post, _adapter.ChatPath) { Content = JsonBody(ChatNode(request, true)) };
            resp = await SendAsync(run, req, HttpCompletionOption.ResponseHeadersRead, linked.Token, ct).ConfigureAwait(false);
            Stream body;
            try
            {
                body = await resp.Content.ReadAsStreamAsync(linked.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
            {
                throw Translate(run, ct, e);
            }

            reader = new StreamReader(body, Encoding.UTF8);
            while (true)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(linked.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
                {
                    throw Translate(run, ct, e);
                }

                if (line == null)
                {
                    if (run.Dead.IsCancellationRequested && !ct.IsCancellationRequested)
                    {
                        throw Translate(run, ct, new IOException("Engine closed the stream."));
                    }

                    yield break;
                }

                if (!line.StartsWith("data:", StringComparison.Ordinal))
                {
                    continue; // blank separators, SSE comments, event names
                }

                var data = line.AsSpan(5).Trim();
                if (data.SequenceEqual("[DONE]"))
                {
                    yield break;
                }

                var chunk = JsonSerializer.Deserialize(data.ToString(), AiHostJsonContext.Default.ChatCompletionChunk);
                if (chunk != null)
                {
                    yield return chunk;
                }
            }
        }
        finally
        {
            // Disposing the response closes the socket, which is what makes llama-server free the slot.
            reader?.Dispose();
            resp?.Dispose();
            req?.Dispose();
            linked?.Dispose();
            Release();
        }
    }

    public async Task<EmbeddingsResponse> EmbedAsync(EmbeddingsRequest request, CancellationToken ct)
    {
        var run = Acquire();
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, run.Dead.Token);
            var node = JsonSerializer.SerializeToNode(request, AiHostJsonContext.Default.EmbeddingsRequest)!;
            using var req = new HttpRequestMessage(HttpMethod.Post, _adapter.EmbeddingsPath) { Content = JsonBody(node) };
            using var resp = await SendAsync(run, req, HttpCompletionOption.ResponseContentRead, linked.Token, ct).ConfigureAwait(false);
            try
            {
                var text = await resp.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
                return JsonSerializer.Deserialize(text, AiHostJsonContext.Default.EmbeddingsResponse)
                    ?? throw new EngineException(ErrorCodes.EngineError, "Empty engine reply.");
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
            {
                throw Translate(run, ct, e);
            }
        }
        finally
        {
            Release();
        }
    }

    public async Task<RerankResponse> RerankAsync(RerankRequest request, CancellationToken ct)
    {
        var run = Acquire();
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, run.Dead.Token);
            var node = JsonSerializer.SerializeToNode(request, AiHostJsonContext.Default.RerankRequest)!;
            using var req = new HttpRequestMessage(HttpMethod.Post, _adapter.RerankPath) { Content = JsonBody(node) };
            using var resp = await SendAsync(run, req, HttpCompletionOption.ResponseContentRead, linked.Token, ct).ConfigureAwait(false);
            try
            {
                var text = await resp.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
                return JsonSerializer.Deserialize(text, AiHostJsonContext.Default.RerankResponse)
                    ?? throw new EngineException(ErrorCodes.EngineError, "Empty engine reply.");
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
            {
                throw Translate(run, ct, e);
            }
        }
        finally
        {
            Release();
        }
    }

    public async Task<int> CountTokensAsync(TokenizeRequest request, CancellationToken ct)
    {
        var run = Acquire();
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, run.Dead.Token);
            string text;
            if (request.Text != null)
            {
                text = request.Text;
            }
            else
            {
                var chat = new ChatCompletionRequest { Messages = request.Messages ?? new List<ChatMessage>() };
                var messages = JsonSerializer.SerializeToNode(chat, AiHostJsonContext.Default.ChatCompletionRequest)!["messages"]!.DeepClone();
                using var tReq = new HttpRequestMessage(HttpMethod.Post, _adapter.ApplyTemplatePath)
                {
                    Content = JsonBody(new JsonObject { ["messages"] = messages }),
                };
                using var tResp = await SendAsync(run, tReq, HttpCompletionOption.ResponseContentRead, linked.Token, ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(await ReadSafeAsync(run, tResp, ct, linked.Token).ConfigureAwait(false));
                text = doc.RootElement.GetProperty("prompt").GetString() ?? "";
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, _adapter.TokenizePath)
            {
                Content = JsonBody(new JsonObject { ["content"] = text, ["parse_special"] = true }),
            };
            using var resp = await SendAsync(run, req, HttpCompletionOption.ResponseContentRead, linked.Token, ct).ConfigureAwait(false);
            using var result = JsonDocument.Parse(await ReadSafeAsync(run, resp, ct, linked.Token).ConfigureAwait(false));
            return result.RootElement.GetProperty("tokens").GetArrayLength();
        }
        finally
        {
            Release();
        }
    }

    private static async Task<string> ReadSafeAsync(Run run, HttpResponseMessage resp, CancellationToken callerCt, CancellationToken linked)
    {
        try
        {
            return await resp.Content.ReadAsStringAsync(linked).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
        {
            throw Translate(run, callerCt, e);
        }
    }

    /// <summary>
    /// Raw pass-through for the front end (SSE stays unbuffered). Only the four proxied routes are
    /// allowed. Dispose the result to end the upstream call and release the busy count.
    /// </summary>
    public async Task<EngineForwardResult> ForwardAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        if (Array.IndexOf(AllowedForwardPaths, path) < 0)
        {
            throw new EngineException(ErrorCodes.NotFound, "Route is not proxied.");
        }

        var run = Acquire();
        CancellationTokenSource? linked = null;
        HttpRequestMessage? req = null;
        try
        {
            linked = CancellationTokenSource.CreateLinkedTokenSource(ct, run.Dead.Token);
            req = new HttpRequestMessage(method, path) { Content = content };
            HttpResponseMessage resp;
            try
            {
                resp = await run.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or HttpRequestException or IOException)
            {
                throw Translate(run, ct, e);
            }

            var l = linked;
            var r = req;
            linked = null;
            req = null;
            return new EngineForwardResult(resp, () =>
            {
                r.Dispose();
                l.Dispose();
                Release();
            });
        }
        catch
        {
            req?.Dispose();
            linked?.Dispose();
            Release();
            throw;
        }
    }

    // ---- internals ----------------------------------------------------------------

    private sealed class Run
    {
        private readonly object _progressSync = new();
        private double _stderrFraction;
        private long _stderrBytesRead;

        public Run(
            Process proc,
            HttpClient http,
            OutputRing ring,
            EngineBinary binary,
            EngineLaunchSpec spec,
            EngineLaunchSpec requested,
            IReadOnlyList<string> args,
            Task stdoutDone,
            Task stderrDone,
            long totalBytes)
        {
            Proc = proc;
            Http = http;
            Ring = ring;
            Binary = binary;
            Spec = spec;
            Requested = requested;
            Args = args;
            StdoutDone = stdoutDone;
            StderrDone = stderrDone;
            TotalBytes = totalBytes;
        }

        public Process Proc { get; }
        public HttpClient Http { get; }
        public OutputRing Ring { get; }
        public EngineBinary Binary { get; }
        public EngineLaunchSpec Spec { get; }
        public EngineLaunchSpec Requested { get; }
        public IReadOnlyList<string> Args { get; }
        public Task StdoutDone { get; }
        public Task StderrDone { get; }
        public long TotalBytes { get; }
        public CancellationTokenSource Dead { get; } = new();
        public volatile bool StopRequested;

        public void UpdateStderrProgress(double fraction, long bytesRead)
        {
            lock (_progressSync)
            {
                if (fraction > _stderrFraction)
                {
                    _stderrFraction = fraction;
                }

                if (bytesRead > _stderrBytesRead)
                {
                    _stderrBytesRead = bytesRead;
                }
            }
        }

        public (double Fraction, long BytesRead) GetStderrProgress()
        {
            lock (_progressSync)
            {
                return (_stderrFraction, _stderrBytesRead);
            }
        }

        public async Task DrainOutputAsync()
        {
            try
            {
                await Task.WhenAll(StdoutDone, StderrDone).WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
        }
    }
}

/// <summary>An upstream response being passed through. Dispose ends the call.</summary>
public sealed class EngineForwardResult : IDisposable
{
    private readonly Action _onDispose;
    private int _done;

    internal EngineForwardResult(HttpResponseMessage response, Action onDispose)
    {
        Response = response;
        _onDispose = onDispose;
    }

    public HttpResponseMessage Response { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _done, 1) != 0)
        {
            return;
        }

        Response.Dispose();
        _onDispose();
    }
}

/// <summary>An idle unload finished: the engine kind, the model it held and the exit lag in milliseconds.</summary>
public sealed record EngineIdleUnloadEvent(string Kind, string? ModelId, long ExitLagMs);

/// <summary>An unexpected engine exit: the kind, the model and whether the supervisor restarts the engine.</summary>
public sealed record EngineCrashEvent(string Kind, string? ModelId, bool WillRetry);
