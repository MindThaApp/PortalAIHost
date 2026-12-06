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
/// Client and supervisor for the vision helper (<c>portal-vision.exe</c>, ONNX Runtime with DirectML or CPU). It starts
/// the helper in its own Job Object (so it ends with the host), speaks the helper's line protocol, restarts it on the
/// next call after it died (loading the same models again), and kills only the one child process it started. One request
/// runs at a time. Neither this class nor the helper writes a file.
/// </summary>
public sealed class VisionHelper : ITensorRunner, IAsyncDisposable
{
    private readonly Func<CancellationToken, Task<VisionHelperConnection>> _connect;
    private readonly string _device;
    private readonly int _threads;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, string> _loaded = new(StringComparer.Ordinal);
    private readonly HashSet<string> _live = new(StringComparer.Ordinal); // Slots the running process holds now.
    private VisionHelperConnection? _conn;
    private int _nextId;
    private int _disposed;

    /// <summary>Starts <paramref name="exePath"/> on first use. <paramref name="device"/> is "cpu", "dml" or "dml:N".</summary>
    public VisionHelper(string exePath, string device = "dml", int threads = 0, ISmartAppControlProbe? smartAppControl = null)
        : this(ct => Task.FromResult(StartProcess(exePath, smartAppControl)), device, threads)
    {
    }

    /// <summary>For tests: <paramref name="connect"/> hands over a helper's pipes.</summary>
    public VisionHelper(Func<CancellationToken, Task<VisionHelperConnection>> connect, string device = "cpu", int threads = 0)
    {
        _connect = connect;
        _device = device;
        _threads = threads;
    }

    /// <summary>True while a helper process is alive.</summary>
    public bool IsRunning => _conn is { } c && c.Alive();

    public async Task<VisionModelIo> LoadAsync(string slot, string modelPath, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureStartedAsync(ct).ConfigureAwait(false);
            var io = await LoadCoreAsync(slot, modelPath, ct).ConfigureAwait(false);
            _loaded[slot] = modelPath;
            _live.Add(slot);
            return io;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<VisionTensor>> RunAsync(string slot, IReadOnlyList<VisionTensor> inputs, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureStartedAsync(ct).ConfigureAwait(false);
            if (!_live.Contains(slot) && _loaded.TryGetValue(slot, out var path))
            {
                // The helper restarted since this slot was loaded: load just this one again (the others when they are used).
                await LoadCoreAsync(slot, path, ct).ConfigureAwait(false);
                _live.Add(slot);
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
            var reply = await RequestAsync(req, inputs, ct).ConfigureAwait(false);
            var outputs = new List<VisionTensor>();
            var conn = _conn!;
            foreach (var node in reply["outputs"]!.AsArray())
            {
                var o = node!.AsObject();
                var shape = o["shape"]!.AsArray().Select(d => (int)d!).ToArray();
                var bytes = (long)o["bytes"]!;
                if (bytes != (long)VisionTensor.Count(shape) * 4 || bytes > 256L * 1024 * 1024)
                {
                    Kill();
                    throw new EngineException(ErrorCodes.EngineError, "The vision helper sent a malformed result.");
                }

                var data = new float[bytes / 4];
                await ReadFloatsAsync(conn.Output, data, ct).ConfigureAwait(false);
                outputs.Add(new VisionTensor((string)o["name"]!, shape, data));
            }

            return outputs;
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
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_loaded.Remove(slot))
            {
                return;
            }

            var wasLive = _live.Remove(slot);
            if (_loaded.Count == 0)
            {
                Kill();
                return;
            }

            if (wasLive && _conn is { } c && c.Alive())
            {
                await RequestAsync(new JsonObject { ["op"] = "unload", ["slot"] = slot }, null, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Ends the helper process (models are loaded again on the next call).</summary>
    public void Stop()
    {
        _gate.Wait();
        try
        {
            Kill();
        }
        finally
        {
            _gate.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Kill();
        }

        return ValueTask.CompletedTask;
    }

    private void Kill()
    {
        var c = _conn;
        _conn = null;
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
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        if (_conn is { } c && c.Alive())
        {
            return;
        }

        Kill();
        _live.Clear();
        _conn = await _connect(ct).ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var ready = await ReadLineAsync(_conn.Output, limit.Token).ConfigureAwait(false);
            if ((string?)ready["event"] != "ready")
            {
                throw new EngineException(ErrorCodes.EngineError, "The vision helper did not say it was ready.");
            }
        }
        catch (Exception e) when (e is OperationCanceledException or EngineException)
        {
            Kill();
            ct.ThrowIfCancellationRequested();
            throw e as EngineException ?? new EngineException(ErrorCodes.EngineError, "The vision helper did not say it was ready.");
        }

        // Models loaded before a restart are loaded again when their slot is next used (RunAsync), so a crash is invisible to the caller.
    }

    private async Task<VisionModelIo> LoadCoreAsync(string slot, string modelPath, CancellationToken ct)
    {
        var req = new JsonObject { ["op"] = "load", ["slot"] = slot, ["model"] = modelPath, ["device"] = _device };
        if (_threads > 0)
        {
            req["threads"] = _threads;
        }

        var r = await RequestAsync(req, null, ct).ConfigureAwait(false);
        return new VisionModelIo((string?)r["device"] ?? "cpu", (string?)r["fallback"], Metas(r["inputs"]), Metas(r["outputs"]));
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

    /// <summary>Sends one request (and its payload) and reads its reply. A cancel or broken pipe ends the helper: its state is unknown.</summary>
    private async Task<JsonObject> RequestAsync(JsonObject req, IReadOnlyList<VisionTensor>? payload, CancellationToken ct)
    {
        var conn = _conn ?? throw new EngineException(ErrorCodes.EngineError, "The vision helper is not running.");
        var id = (++_nextId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        req["id"] = id;
        try
        {
            await conn.Input.WriteAsync(Encoding.UTF8.GetBytes(req.ToJsonString() + "\n"), ct).ConfigureAwait(false);
            if (payload is not null)
            {
                foreach (var t in payload)
                {
                    var bytes = t.Int64 is { } ids ? MemoryMarshal.AsBytes(ids.AsSpan()).ToArray() : MemoryMarshal.AsBytes(t.Data.AsSpan()).ToArray();
                    await conn.Input.WriteAsync(bytes, ct).ConfigureAwait(false);
                }
            }

            await conn.Input.FlushAsync(ct).ConfigureAwait(false);
            while (true)
            {
                var msg = await ReadLineAsync(conn.Output, ct).ConfigureAwait(false);
                if ((string?)msg["id"] != id)
                {
                    continue; // A stray line (an earlier error without an id): skip it.
                }

                if ((string?)msg["event"] == "error")
                {
                    throw new EngineException(ErrorCodes.EngineError, (string?)msg["message"] ?? "The vision helper reported an error.");
                }

                return msg;
            }
        }
        catch (OperationCanceledException)
        {
            Kill();
            throw;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or EndOfStreamException)
        {
            Kill();
            throw new EngineException(ErrorCodes.EngineError, "The vision helper stopped.", e);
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

            throw new EngineException(ErrorCodes.EngineError, "The vision helper did not start: " + e.Message, e);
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
