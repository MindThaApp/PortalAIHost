using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Music;

/// <summary>Settings of the add-on adapter. Times are options so tests can shorten them.</summary>
public sealed class AddonMusicWorkerOptions
{
    public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(180);

    /// <summary>A running job must report progress at least this often.</summary>
    public TimeSpan ProgressTimeout { get; init; } = TimeSpan.FromSeconds(120);

    public TimeSpan CancelGrace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Idle time before the worker is asked to free its model, and before it quits.</summary>
    public TimeSpan UnloadAfterIdle { get; init; } = TimeSpan.FromMinutes(10);

    public TimeSpan QuitAfterIdle { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>The processor-thread setting of the PC owner, passed as OMP_NUM_THREADS. 0 leaves it to the worker.</summary>
    public int Threads { get; init; }

    /// <summary>CUDA_VISIBLE_DEVICES, or null to leave it unset.</summary>
    public string? CudaVisibleDevices { get; init; }

    /// <summary>Extra environment for the child (tests use it to switch on the self-test backend).</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    /// <summary>Puts the child in a job object (the Host passes one) so it cannot outlive the Host. May return null.</summary>
    public Func<Process, IDisposable?>? Contain { get; init; }

    public Action<string>? Log { get; init; }
}

/// <summary>
/// The personal build's music and stems worker: one long-lived Python child that speaks JSON lines
/// (docs/design/music-stems.md section 5). A packaged Host never creates it (<see cref="MusicAddon.Resolve"/>).
/// Prompts, lyrics and the worker's own messages are never logged.
/// </summary>
public sealed class AddonMusicWorker : IMusicWorker, IAsyncDisposable, IDisposable
{
    private static readonly HashSet<string> KnownCodes =
    [
        ErrorCodes.EngineError, ErrorCodes.EngineMissing, ErrorCodes.InsufficientMemory, ErrorCodes.EngineBlockedByWindows, ErrorCodes.EngineRestarting,
    ];

    private readonly MusicAddonInstall _install;
    private readonly AddonMusicWorkerOptions _o;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _idleTimer;
    private Process? _proc;
    private IDisposable? _containment;
    private HashSet<string>? _supportedOps;
    private DateTime _lastUse = DateTime.UtcNow;
    private bool _modelLoaded;
    private int _disposed;
    private int _jobSeq;

    public AddonMusicWorker(MusicAddonInstall install, AddonMusicWorkerOptions? options = null)
    {
        _install = install;
        _o = options ?? new AddonMusicWorkerOptions();
        _idleTimer = new Timer(_ => _ = IdleTickAsync(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public bool IsAddon => true;

    public MusicWorkerCheck Check()
    {
        var check = _install.Check(out _);
        if (!check.Present)
        {
            return check;
        }

        return _install.ListModels().Count == 0 ? new MusicWorkerCheck(false, "No music or stems model is installed in the add-on.") : check;
    }

    public IReadOnlyList<MusicModel> ListModels() => [.. _install.ListModels().Select(m => m.Model)];

    public async Task<IReadOnlyList<MusicWorkerOutput>> RunAsync(MusicWorkRequest request, IProgress<MusicWorkerProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);
        var model = _install.ListModels().FirstOrDefault(m => m.Model.Id == request.Model.Id)
            ?? throw new MusicWorkerException(ErrorCodes.ModelNotInstalled, "The model is not installed.");
        if (!_install.Check(out var launch).Present || launch is null)
        {
            throw new MusicWorkerException(ErrorCodes.EngineMissing, "The add-on is not installed.");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _lastUse = DateTime.UtcNow;
            var seq = Interlocked.Increment(ref _jobSeq);
            var proc = await EnsureStartedAsync(launch, ct).ConfigureAwait(false);
            if (_supportedOps is not null && !_supportedOps.Contains(request.Op))
            {
                throw new MusicWorkerException(ErrorCodes.EngineMissing,
                    $"The music add-on on this PC needs an update before it can run {request.Op}.", clientMessage: true);
            }

            await SendAsync(proc, BuildCommand(request, model.Folder, _install.AddonRoot), ct).ConfigureAwait(false);
            _modelLoaded = true;
            using var cancelReg = ct.Register(() => RequestCancel(proc, seq));
            var outputs = new List<MusicWorkerOutput>();
            var hardCap = HardCap(request);
            var started = DateTime.UtcNow;
            while (true)
            {
                var left = hardCap - (DateTime.UtcNow - started);
                if (left <= TimeSpan.Zero)
                {
                    StopWorker();
                    throw new MusicWorkerException(ErrorCodes.EngineRestarting, "The music engine took too long and was restarted.");
                }

                JsonElement? ev;
                try
                {
                    ev = await ReadEventAsync(proc, CancellationToken.None, left < _o.ProgressTimeout ? left : _o.ProgressTimeout).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    StopWorker();
                    ct.ThrowIfCancellationRequested();
                    throw new MusicWorkerException(ErrorCodes.EngineRestarting, "The music engine stopped answering and was restarted.");
                }

                if (ev is null)
                {
                    StopWorker();
                    ct.ThrowIfCancellationRequested();
                    throw new MusicWorkerException(ErrorCodes.EngineRestarting, "The music engine stopped unexpectedly.");
                }

                var e = ev.Value;
                switch (e.GetProperty("event").GetString())
                {
                    case "progress":
                        progress.Report(new MusicWorkerProgress(
                            e.TryGetProperty("stage", out var st) ? st.GetString() ?? "" : "",
                            e.TryGetProperty("fraction", out var fr) && fr.ValueKind == JsonValueKind.Number ? fr.GetDouble() : 0,
                            e.TryGetProperty("output", out var o) && o.ValueKind == JsonValueKind.Number ? o.GetInt32() : 0));
                        break;
                    case "output":
                        if (e.TryGetProperty("role", out var role) && e.TryGetProperty("file", out var file)
                            && role.GetString() is { Length: > 0 } r && file.GetString() is { Length: > 0 } f)
                        {
                            outputs.Add(new MusicWorkerOutput(r, f));
                        }

                        break;
                    case "done":
                        _lastUse = DateTime.UtcNow;
                        return outputs;
                    case "cancelled":
                        throw new OperationCanceledException(ct);
                    case "error":
                        var code = e.TryGetProperty("code", out var c) ? c.GetString() : null;
                        throw new MusicWorkerException(code is not null && KnownCodes.Contains(code) ? code : ErrorCodes.EngineError, "The music engine failed.");
                }
            }
        }
        finally
        {
            _lastUse = DateTime.UtcNow;
            _gate.Release();
        }
    }

    internal static string BuildCommand(MusicWorkRequest r, string modelFolder, string addonRoot)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("op", r.Op);
            w.WriteString("job", r.JobId);
            w.WriteString("model", r.Model.Id);
            w.WriteString("model_dir", modelFolder);
            w.WriteString("work_dir", r.WorkDir);
            w.WriteString("prompt", r.Prompt);
            if (r.Lyrics is not null)
            {
                w.WriteString("lyrics", r.Lyrics);
            }

            w.WriteBoolean("instrumental", r.Instrumental);
            w.WriteNumber("duration_s", r.DurationS);
            if (r.Bpm is { } bpm)
            {
                w.WriteNumber("bpm", bpm);
            }

            if (r.Key is not null)
            {
                w.WriteString("key", r.Key);
            }

            w.WriteNumber("seed", r.Seed);
            w.WriteNumber("count", r.Count);
            if (r.SourcePath is not null)
            {
                w.WriteString("source", r.SourcePath);
            }

            if (r.Bars is { } bars)
            {
                w.WriteNumber("bars", bars);
            }

            if (r.Strength is { } strength)
            {
                w.WriteNumber("strength", strength);
            }

            w.WriteStartArray("stems");
            foreach (var s in r.Stems)
            {
                w.WriteStringValue(s);
            }

            w.WriteEndArray();
            w.WriteStartArray("roles");
            foreach (var s in r.Roles)
            {
                w.WriteStringValue(s);
            }

            w.WriteEndArray();
            w.WriteNumber("need_vram_bytes", r.Model.SizeBytes);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>3 x the estimate plus 10 minutes.</summary>
    private TimeSpan HardCap(MusicWorkRequest r)
    {
        var seconds = Math.Max(r.DurationS, r.Op == "separate" ? 60 : 0) * Math.Max(1, r.Count) * r.Model.SecondsPerOutputSecond;
        return TimeSpan.FromSeconds(Math.Max(0, seconds) * 3) + TimeSpan.FromMinutes(10);
    }

    private async Task<Process> EnsureStartedAsync(MusicAddonLaunch launch, CancellationToken ct)
    {
        if (_proc is { HasExited: false } alive)
        {
            return alive;
        }

        StopWorker();
        var psi = new ProcessStartInfo(launch.Exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = launch.WorkDir,
        };
        foreach (var a in launch.Args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PORTAL_MUSIC_DEVICE"] = launch.Device;
        if (_o.Threads > 0)
        {
            psi.Environment["OMP_NUM_THREADS"] = _o.Threads.ToString(CultureInfo.InvariantCulture);
        }

        if (_o.CudaVisibleDevices is { Length: > 0 } cuda)
        {
            psi.Environment["CUDA_VISIBLE_DEVICES"] = cuda;
        }

        foreach (var (k, v) in _o.Environment)
        {
            psi.Environment[k] = v;
        }

        var proc = new Process { StartInfo = psi };
        try
        {
            proc.Start();
        }
        catch (Win32Exception e)
        {
            proc.Dispose();
            // 1260: blocked by group policy (Smart App Control, WDAC); 4551: application control policy.
            var blocked = e.NativeErrorCode is 1260 or 4551 or 225;
            throw new MusicWorkerException(blocked ? ErrorCodes.EngineBlockedByWindows : ErrorCodes.EngineMissing, "The music add-on did not start.");
        }
        catch (InvalidOperationException)
        {
            proc.Dispose();
            throw new MusicWorkerException(ErrorCodes.EngineMissing, "The music add-on did not start.");
        }

        _proc = proc;
        try
        {
            proc.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }

        try
        {
            _containment = _o.Contain?.Invoke(proc);
        }
        catch (Exception e) when (e is Win32Exception or PlatformNotSupportedException)
        {
            StopWorker();
            throw new MusicWorkerException(ErrorCodes.EngineMissing, "The music add-on could not be contained.");
        }

        _ = Task.Run(async () =>
        {
            try
            {
                while (await proc.StandardError.ReadLineAsync().ConfigureAwait(false) is not null)
                {
                    // Drained so the child never blocks; the lines can hold request details, so they are not kept or logged.
                }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
            {
            }
        }, CancellationToken.None);

        try
        {
            var first = await ReadEventAsync(proc, ct, _o.ReadyTimeout).ConfigureAwait(false);
            if (first is null || first.Value.GetProperty("event").GetString() != "ready")
            {
                StopWorker();
                throw new MusicWorkerException(ErrorCodes.EngineMissing, "The music add-on did not start correctly.");
            }

            _supportedOps = ReadSupportedOps(first.Value);
        }
        catch (TimeoutException)
        {
            StopWorker();
            throw new MusicWorkerException(ErrorCodes.EngineMissing, "The music add-on took too long to start.");
        }

        _modelLoaded = false;
        _o.Log?.Invoke("Music add-on started.");
        return proc;
    }

    private static async Task SendAsync(Process proc, string line, CancellationToken ct)
    {
        try
        {
            await proc.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            throw new MusicWorkerException(ErrorCodes.EngineRestarting, "The music engine stopped unexpectedly.");
        }
    }

    /// <summary>Next JSON event, or null when the worker closed its output. Lines that are not JSON events are ignored and never logged.</summary>
    private static async Task<JsonElement?> ReadEventAsync(Process proc, CancellationToken ct, TimeSpan? timeout = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout is { } t)
        {
            cts.CancelAfter(t);
        }

        while (true)
        {
            string? line;
            try
            {
                line = await proc.StandardOutput.ReadLineAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException();
            }

            if (line is null)
            {
                return null;
            }

            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("event", out _))
                {
                    return doc.RootElement.Clone();
                }
            }
            catch (JsonException)
            {
            }
        }
    }

    /// <summary>Asks the worker to cancel; if it has not ended the job after the grace period, kills it (our own child only).</summary>
    private void RequestCancel(Process proc, int seq)
    {
        try
        {
            proc.StandardInput.WriteLine("{\"op\":\"cancel\"}");
            proc.StandardInput.Flush();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(_o.CancelGrace).ConfigureAwait(false);
            // Still holding the gate means the job did not end: kill the child. The next job starts a new one.
            if (!_gate.Wait(0))
            {
                if (ReferenceEquals(_proc, proc) && Volatile.Read(ref _jobSeq) == seq)
                {
                    KillQuietly(proc);
                }
            }
            else
            {
                _gate.Release();
            }
        });
    }

    private static void KillQuietly(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
        }
    }

    private async Task IdleTickAsync()
    {
        if (Volatile.Read(ref _disposed) != 0 || !await _gate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var idle = DateTime.UtcNow - _lastUse;
            if (_proc is not { HasExited: false } p)
            {
                return;
            }

            if (idle >= _o.QuitAfterIdle)
            {
                await QuitAsync(p).ConfigureAwait(false);
            }
            else if (idle >= _o.UnloadAfterIdle && _modelLoaded)
            {
                await SendAsync(p, "{\"op\":\"unload\"}", CancellationToken.None).ConfigureAwait(false);
                await ReadEventAsync(p, CancellationToken.None, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                _modelLoaded = false;
            }
        }
        catch (Exception e) when (e is MusicWorkerException or TimeoutException or IOException or InvalidOperationException)
        {
            StopWorker();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task QuitAsync(Process p)
    {
        try
        {
            await p.StandardInput.WriteLineAsync("{\"op\":\"quit\"}").ConfigureAwait(false);
            await p.StandardInput.FlushAsync().ConfigureAwait(false);
            using var cts = new CancellationTokenSource(_o.CancelGrace);
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or InvalidOperationException)
        {
        }

        StopWorker();
    }

    /// <summary>Stops only the worker this adapter started, by its process handle.</summary>
    private void StopWorker()
    {
        var p = _proc;
        _proc = null;
        _supportedOps = null;
        _modelLoaded = false;
        if (p is not null)
        {
            KillQuietly(p);
            p.Dispose();
        }

        _containment?.Dispose();
        _containment = null;
    }

    private static HashSet<string>? ReadSupportedOps(JsonElement ready)
    {
        if (ready.TryGetProperty("ops", out var ops) && ops.ValueKind == JsonValueKind.Array)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in ops.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s)
                {
                    set.Add(s);
                }
            }

            return set;
        }

        var version = ready.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)
            ? n
            : 1;
        return version < 2 ? new HashSet<string>(["generate", "extend", "loop", "separate"], StringComparer.Ordinal) : null;
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _idleTimer.DisposeAsync().ConfigureAwait(false);
        // Host shutdown kills at once; a running job's loop sees the closed output and ends.
        StopWorker();
    }
}
