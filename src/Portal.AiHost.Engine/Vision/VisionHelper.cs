using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Vision;

/// <summary>
/// One named tensor in row-major order. A float32 tensor holds its values in <see cref="Data"/>; an int64 tensor (token
/// ids) holds them in <see cref="Int64"/> and leaves <see cref="Data"/> empty.
/// </summary>
public sealed record VisionTensor(string Name, int[] Shape, float[] Data, long[]? Int64 = null)
{
    /// <summary>Number of values the tensor holds.</summary>
    public int Length => Int64?.Length ?? Data.Length;

    /// <summary>An int64 tensor of token ids.</summary>
    public static VisionTensor OfInt64(string name, int[] shape, long[] ids) => new(name, shape, [], ids);

    public static int Count(IReadOnlyList<int> shape)
    {
        var n = 1;
        foreach (var d in shape)
        {
            n = d >= 0 ? checked(n * d) : throw new ArgumentException("A tensor dimension is negative.");
        }

        return n;
    }
}

/// <summary>Name, shape and element type ("float32" or "int64") of a model input or output; -1 marks an open dimension.</summary>
public sealed record VisionTensorMeta(string Name, int[] Shape, string Dtype = "float32");

/// <summary>What a model slot holds after a load.</summary>
public sealed record VisionModelIo(string Device, string? Fallback, IReadOnlyList<VisionTensorMeta> Inputs, IReadOnlyList<VisionTensorMeta> Outputs);

/// <summary>Runs ONNX models on tensors. A slot names one loaded model.</summary>
public interface ITensorRunner
{
    Task<VisionModelIo> LoadAsync(string slot, string modelPath, CancellationToken ct);

    Task<IReadOnlyList<VisionTensor>> RunAsync(string slot, IReadOnlyList<VisionTensor> inputs, CancellationToken ct);

    /// <summary>Frees the model of a slot (it is not loaded again after a helper restart). The default does nothing.</summary>
    Task UnloadAsync(string slot, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>A started helper: its pipes and what ends it.</summary>
public sealed record VisionHelperConnection(Stream Input, Stream Output, Action Kill, Func<bool> Alive);

/// <summary>
/// How long each single helper call may take. A call that runs over ends the helper (it is started again by the next
/// call) and fails with <c>engine_restarting</c>, which is retryable.
/// </summary>
public sealed record VisionHelperTimeouts
{
    public TimeSpan Ready { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan Load { get; init; } = TimeSpan.FromSeconds(120);
    /// <summary>A run of one item (a batch of one picture or text).</summary>
    public TimeSpan Run { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Added to <see cref="Run"/> for each further item of a batch (the first dimension of the first input).</summary>
    public TimeSpan RunPerItem { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The most a run of a large batch may take.</summary>
    public TimeSpan RunMax { get; init; } = TimeSpan.FromMinutes(10);

    public TimeSpan Ping { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time limit of a run whose first input has <paramref name="items"/> rows.</summary>
    public TimeSpan RunFor(long items)
    {
        var cap = Math.Max(Run.Ticks, RunMax.Ticks);
        var extra = Math.Max(0, items - 1);
        if (extra == 0 || RunPerItem <= TimeSpan.Zero)
        {
            return Run;
        }

        // Counted in steps so a huge batch cannot overflow.
        var steps = Math.Min(extra, (cap / RunPerItem.Ticks) + 1);
        return TimeSpan.FromTicks(Math.Min(cap, Run.Ticks + (steps * RunPerItem.Ticks)));
    }
}

/// <summary>
/// Client and supervisor for the vision helper (<c>portal-vision.exe</c>, ONNX Runtime with DirectML or CPU). It starts
/// the helper in its own Job Object (so it ends with the host), speaks the helper's line protocol, restarts it on the
/// next call after it died (loading the same models again), and kills only the one child process it started. One request
/// runs at a time. Neither this class nor the helper writes a file.
/// <para>
/// Every call has a time limit (<see cref="VisionHelperTimeouts"/>) and can be cancelled. On a timeout, a cancel or any
/// failure while a request is in flight the helper is killed, because bytes may be left unread in its pipe; the next
/// call starts a new one. A timeout is <c>engine_restarting</c> (503, retryable); a helper that cannot start is
/// <c>engine_missing</c>. <see cref="Stop"/> and <see cref="DisposeAsync"/> never wait for a call: they kill the process
/// at once, which ends the call in flight.
/// </para>
/// </summary>
public sealed class VisionHelper : ITensorRunner, IAsyncDisposable
{
    private readonly Func<CancellationToken, Task<VisionHelperConnection>> _connect;
    private readonly string _device;
    private readonly int _threads;
    private readonly VisionHelperTimeouts _timeouts;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _sync = new(); // Guards _models and _loaded (Stop changes them without the gate).
    private readonly Dictionary<string, string> _models = new(StringComparer.Ordinal); // Slot -> model path, until unloaded.
    private readonly HashSet<string> _loaded = new(StringComparer.Ordinal); // Slots the running process holds now.
    private VisionHelperConnection? _conn;
    private int _nextId;
    private int _disposed;

    /// <summary>Starts <paramref name="exePath"/> on first use. <paramref name="device"/> is "cpu", "dml" or "dml:N".</summary>
    public VisionHelper(string exePath, string device = "dml", int threads = 0, ISmartAppControlProbe? smartAppControl = null, VisionHelperTimeouts? timeouts = null)
        : this(ct => Task.FromResult(StartProcess(exePath, smartAppControl)), device, threads, timeouts)
    {
    }

    /// <summary>For tests: <paramref name="connect"/> hands over a helper's pipes.</summary>
    public VisionHelper(Func<CancellationToken, Task<VisionHelperConnection>> connect, string device = "cpu", int threads = 0, VisionHelperTimeouts? timeouts = null)
    {
        _connect = connect;
        _device = device;
        _threads = threads;
        _timeouts = timeouts ?? new VisionHelperTimeouts();
    }

    /// <summary>True while a helper process is alive.</summary>
    public bool IsRunning => _conn is { } c && c.Alive();

    /// <summary>The model slots the running helper holds now (empty after <see cref="Stop"/> or a restart).</summary>
    public IReadOnlyCollection<string> LoadedSlots
    {
        get
        {
            lock (_sync)
            {
                return [.. _loaded];
            }
        }
    }

    public async Task<VisionModelIo> LoadAsync(string slot, string modelPath, CancellationToken ct)
    {
        await EnterAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureStartedAsync(ct).ConfigureAwait(false);
            var conn = _conn;
            var io = await LoadCoreAsync(slot, modelPath, ct).ConfigureAwait(false);
            lock (_sync)
            {
                // A later call reloads this slot after a restart, so its path is kept even if the helper changed meanwhile.
                _models[slot] = modelPath;
                // Marked as held only if the helper that loaded it is still the current one (Stop or a restart may have run meanwhile).
                if (conn is not null && ReferenceEquals(_conn, conn))
                {
                    _loaded.Add(slot);
                }
            }

            return io;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Asks a running (or newly started) helper to answer; throws when it does not.</summary>
    public async Task PingAsync(CancellationToken ct)
    {
        await EnterAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureStartedAsync(ct).ConfigureAwait(false);
            await RequestAsync(new JsonObject { ["op"] = "ping" }, null, _timeouts.Ping, (_, _, _) => Task.FromResult(true), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<VisionTensor>> RunAsync(string slot, IReadOnlyList<VisionTensor> inputs, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        await EnterAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureStartedAsync(ct).ConfigureAwait(false);
            var conn = _conn;
            string? path;
            lock (_sync)
            {
                if (_loaded.Contains(slot) || !_models.TryGetValue(slot, out path))
                {
                    path = null;
                }
            }

            if (path is not null)
            {
                // The helper restarted (or was stopped) since this slot was loaded: load just this one again (the others
                // when they are used).
                await LoadCoreAsync(slot, path, ct).ConfigureAwait(false);
                lock (_sync)
                {
                    if (conn is not null && ReferenceEquals(_conn, conn))
                    {
                        _loaded.Add(slot);
                    }
                }
            }

            var list = new JsonArray();
            foreach (var t in inputs)
            {
                if (t.Length != VisionTensor.Count(t.Shape))
                {
                    throw new ArgumentException("A tensor's data does not match its shape.", nameof(inputs));
                }

                var spec = new JsonObject { ["name"] = t.Name, ["shape"] = ShapeArray(t.Shape), ["bytes"] = (long)t.Length * (t.Int64 is null ? 4 : 8) };
                if (t.Int64 is not null)
                {
                    spec["dtype"] = "int64";
                }

                list.Add((JsonNode)spec);
            }

            var req = new JsonObject { ["op"] = "run", ["slot"] = slot, ["inputs"] = list };
            // The reply header and the float payloads are read inside the request, so any failure ends the helper.
            // A batch of many items (embeddings) gets a longer limit than a single picture.
            var items = inputs.Count > 0 && inputs[0].Shape.Length > 1 ? inputs[0].Shape[0] : 1;
            return await RequestAsync(req, inputs, _timeouts.RunFor(items), ReadOutputsAsync, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Frees one slot. The slot is forgotten, so a restart of the helper does not load it again. When no slot is left the
    /// helper process ends too, so an idle host holds no memory for it.
    /// </summary>
    public async Task UnloadAsync(string slot, CancellationToken ct)
    {
        await EnterAsync(ct).ConfigureAwait(false);
        try
        {
            bool wasLive;
            bool none;
            lock (_sync)
            {
                if (!_models.Remove(slot))
                {
                    return;
                }

                wasLive = _loaded.Remove(slot);
                none = _models.Count == 0;
            }

            if (none)
            {
                Kill();
                return;
            }

            if (wasLive && _conn is { } c && c.Alive())
            {
                await RequestAsync(new JsonObject { ["op"] = "unload", ["slot"] = slot }, null, _timeouts.Ping, (_, _, _) => Task.FromResult(true), ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<IReadOnlyList<VisionTensor>> ReadOutputsAsync(JsonObject reply, Stream output, CancellationToken ct)
    {
        var outputs = new List<VisionTensor>();
        foreach (var node in reply["outputs"]!.AsArray())
        {
            var o = node!.AsObject();
            var shape = o["shape"]!.AsArray().Select(d => (int)d!).ToArray();
            var bytes = (long)o["bytes"]!;
            if (bytes != (long)VisionTensor.Count(shape) * 4 || bytes > 256L * 1024 * 1024)
            {
                throw new IOException("The vision helper sent a malformed result.");
            }

            var data = new float[bytes / 4];
            await ReadFloatsAsync(output, data, ct).ConfigureAwait(false);
            outputs.Add(new VisionTensor((string)o["name"]!, shape, data));
        }

        return outputs;
    }

    /// <summary>
    /// Ends the helper process now. No model stays loaded; the next call loads only the slot it uses (its path is kept).
    /// Never waits for a call in flight: killing the process ends that call.
    /// </summary>
    public void Stop()
    {
        lock (_sync)
        {
            _loaded.Clear();
        }

        Kill();
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try
            {
                _lifetime.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }

            Kill();
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Waits for the one-at-a-time gate; fails at once when the helper is disposed.</summary>
    private async Task EnterAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        try
        {
            using var link = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            await _gate.WaitAsync(link.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw Stopping();
        }

        if (_disposed != 0)
        {
            _gate.Release();
            throw Stopping();
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed != 0)
        {
            throw Stopping();
        }
    }

    private static EngineException Stopping() => new(ErrorCodes.HostStopping, "The vision helper has been shut down.");

    private void Kill() => Kill(null);

    /// <summary>Ends <paramref name="only"/> (or whatever is current when null); another, newer helper is left alone.</summary>
    private void Kill(VisionHelperConnection? only)
    {
        VisionHelperConnection? c;
        if (only is null)
        {
            c = Interlocked.Exchange(ref _conn, null);
        }
        else
        {
            c = only;
            Interlocked.CompareExchange(ref _conn, null, only);
        }

        if (c is not null)
        {
            try
            {
                c.Kill();
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception or IOException or ObjectDisposedException)
            {
                // Already gone.
            }
        }
    }

    private async Task EnsureStartedAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        if (_conn is { } c && c.Alive())
        {
            return;
        }

        Kill();
        lock (_sync)
        {
            _loaded.Clear(); // A new process holds no model yet.
        }

        using (var start = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token))
        {
            start.CancelAfter(_timeouts.Ready);
            VisionHelperConnection conn;
            try
            {
                conn = await _connect(start.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw CancelReason(ct, start);
            }

            _conn = conn;
            if (_disposed != 0)
            {
                Kill(conn);
                throw Stopping();
            }

            try
            {
                using var reg = start.Token.Register(static s => KillQuietly((VisionHelperConnection)s!), conn);
                var ready = await ReadLineAsync(conn.Output, start.Token).ConfigureAwait(false);
                if ((string?)ready["event"] != "ready")
                {
                    throw new IOException("The vision helper did not say it was ready.");
                }
            }
            catch (Exception e)
            {
                Kill(conn);
                ct.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                throw new EngineException(start.IsCancellationRequested ? ErrorCodes.EngineRestarting : ErrorCodes.EngineError,
                    "The vision helper did not say it was ready.", e);
            }
        }

        // Models loaded before a restart are loaded again when their slot is next used (RunAsync), so a crash is invisible to
        // the caller and a restart loads only what the next call needs.
    }

    private Exception CancelReason(CancellationToken ct, CancellationTokenSource limit)
    {
        if (ct.IsCancellationRequested)
        {
            return new OperationCanceledException(ct);
        }

        return _disposed != 0 ? Stopping() : new EngineException(ErrorCodes.EngineRestarting, "The vision helper did not answer in time. Try again.");
    }

    private static void KillQuietly(VisionHelperConnection c)
    {
        try
        {
            c.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or IOException or ObjectDisposedException)
        {
            // Already gone.
        }
    }

    private async Task<VisionModelIo> LoadCoreAsync(string slot, string modelPath, CancellationToken ct)
    {
        var req = new JsonObject { ["op"] = "load", ["slot"] = slot, ["model"] = modelPath, ["device"] = _device };
        if (_threads > 0)
        {
            req["threads"] = _threads;
        }

        return await RequestAsync(req, null, _timeouts.Load,
            (r, _, _) => Task.FromResult(new VisionModelIo((string?)r["device"] ?? "cpu", (string?)r["fallback"], Metas(r["inputs"]), Metas(r["outputs"]))), ct).ConfigureAwait(false);
    }

    private static List<VisionTensorMeta> Metas(JsonNode? node) =>
        [.. (node?.AsArray() ?? []).Select(n => new VisionTensorMeta((string)n!["name"]!, n["shape"]!.AsArray().Select(d => (int)d!).ToArray(), (string?)n["dtype"] ?? "float32"))];

    private static JsonArray ShapeArray(int[] shape)
    {
        var a = new JsonArray();
        foreach (var d in shape)
        {
            a.Add((JsonNode)JsonValue.Create(d));
        }

        return a;
    }

    /// <summary>A reply the helper itself called an error: the pipe is in step, so the helper stays up.</summary>
    private sealed class HelperReportedException() : Exception("The vision helper reported an error.");

    /// <summary>
    /// Sends one request (and its payload), reads its reply and everything <paramref name="readReply"/> reads after it, all
    /// within <paramref name="timeout"/>. Any failure but an error the helper reported ends the helper: its state is unknown
    /// and its pipe may still hold bytes of this request.
    /// </summary>
    private async Task<T> RequestAsync<T>(JsonObject req, IReadOnlyList<VisionTensor>? payload, TimeSpan timeout,
        Func<JsonObject, Stream, CancellationToken, Task<T>> readReply, CancellationToken ct)
    {
        var conn = _conn ?? throw new EngineException(ErrorCodes.EngineError, "The vision helper is not running.");
        var id = Interlocked.Increment(ref _nextId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        req["id"] = id;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        limit.CancelAfter(timeout);
        // Killing the process is what unblocks a pipe read that ignores the token.
        using var reg = limit.Token.Register(static s => KillQuietly((VisionHelperConnection)s!), conn);
        try
        {
            await conn.Input.WriteAsync(Encoding.UTF8.GetBytes(req.ToJsonString() + "\n"), limit.Token).ConfigureAwait(false);
            if (payload is not null)
            {
                foreach (var t in payload)
                {
                    var bytes = t.Int64 is { } ids ? MemoryMarshal.AsBytes(ids.AsSpan()).ToArray() : MemoryMarshal.AsBytes(t.Data.AsSpan()).ToArray();
                    await conn.Input.WriteAsync(bytes, limit.Token).ConfigureAwait(false);
                }
            }

            await conn.Input.FlushAsync(limit.Token).ConfigureAwait(false);
            while (true)
            {
                var msg = await ReadLineAsync(conn.Output, limit.Token).ConfigureAwait(false);
                if ((string?)msg["id"] != id)
                {
                    continue; // A stray line (an earlier error without an id): skip it.
                }

                if ((string?)msg["event"] == "error")
                {
                    // The helper's own text can hold model or program paths, so it is never passed on.
                    throw new HelperReportedException();
                }

                return await readReply(msg, conn.Output, limit.Token).ConfigureAwait(false);
            }
        }
        catch (HelperReportedException)
        {
            throw new EngineException(ErrorCodes.EngineError, "The vision helper reported an error.");
        }
        catch (Exception e)
        {
            Kill(conn);
            if (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }

            if (_disposed != 0)
            {
                throw Stopping();
            }

            if (limit.IsCancellationRequested)
            {
                throw new EngineException(ErrorCodes.EngineRestarting, "The vision helper did not answer in time. Try again.", e);
            }

            if (e is EngineException)
            {
                throw;
            }

            throw new EngineException(ErrorCodes.EngineError, "The vision helper stopped or sent something unexpected.", e);
        }
    }

    private static async Task<JsonObject> ReadLineAsync(Stream s, CancellationToken ct)
    {
        var buf = new List<byte>(256);
        var one = new byte[1];
        while (true)
        {
            if (await s.ReadAsync(one, ct).ConfigureAwait(false) == 0)
            {
                throw new EndOfStreamException();
            }

            if (one[0] == '\n')
            {
                break;
            }

            if (buf.Count > 1 << 20)
            {
                throw new IOException("The vision helper sent an overlong line.");
            }

            buf.Add(one[0]);
        }

        try
        {
            return JsonNode.Parse(Encoding.UTF8.GetString([.. buf]))?.AsObject() ?? throw new IOException("The vision helper sent an empty line.");
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException)
        {
            throw new IOException("The vision helper sent a malformed line.", e);
        }
    }

    private static async Task ReadFloatsAsync(Stream s, float[] target, CancellationToken ct)
    {
        var bytes = new byte[target.Length * 4];
        await s.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
        Buffer.BlockCopy(bytes, 0, target, 0, bytes.Length);
    }

    private static VisionHelperConnection StartProcess(string exe, ISmartAppControlProbe? smartAppControl)
    {
        if (!File.Exists(exe))
        {
            throw new EngineException(ErrorCodes.EngineMissing, "The vision helper is not installed on this PC.");
        }

        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
        };
        var job = new JobObject();
        var proc = new Process { StartInfo = psi };
        try
        {
            if (!proc.Start())
            {
                throw new EngineException(ErrorCodes.EngineError, "The vision helper did not start.");
            }

            job.Assign(proc);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            KillProcess(proc);
            proc.Dispose();
            job.Dispose();
            var sacState = smartAppControl?.GetState() ?? SmartAppControlState.Unknown;
            if (SmartAppControlPolicy.IsBlockedByWindows(e, null, sacState))
            {
                throw new EngineException(ErrorCodes.EngineBlockedByWindows,
                    SmartAppControlPolicy.BlockedByWindowsGuidance("The vision helper", hasFallback: false), e);
            }

            throw new EngineException(ErrorCodes.EngineError, "The vision helper did not start.", e);
        }

        _ = proc.StandardError.ReadToEndAsync(); // Drained so the helper never blocks on a full pipe.
        return new VisionHelperConnection(proc.StandardInput.BaseStream, proc.StandardOutput.BaseStream,
            () =>
            {
                KillProcess(proc);
                proc.Dispose();
                job.Dispose();
            },
            () =>
            {
                try
                {
                    return !proc.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            });
    }

    /// <summary>Ends the one process this class started and its children (never any other process).</summary>
    private static void KillProcess(Process p)
    {
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already gone.
        }
    }
}
