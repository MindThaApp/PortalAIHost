using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Portal.AiHost.VisionHelper;

/// <summary>
/// The helper's pipe protocol: a generic tensor runner. Requests are one JSON line each on the input; replies are one
/// JSON line each on the output, answered in order.
/// <list type="bullet">
/// <item><c>load {id, slot, model, device, threads}</c> opens a model in a named slot (replacing what the slot held) and
/// answers <c>loaded</c> with the device, the input and output names and shapes (-1 for an open dimension).</item>
/// <item><c>run {id, slot, inputs:[{name, shape, bytes}]}</c> is followed by the inputs' float32 little-endian values,
/// one after another; the <c>result {id, outputs:[{name, shape, bytes}], bytes}</c> reply is followed by the outputs'
/// values the same way.</item>
/// <item><c>unload {id, slot}</c>, <c>ping</c>, <c>quit</c>.</item>
/// </list>
/// A failure answers <c>error {id, message}</c>. The helper reads only the model files it is given and writes no file.
/// </summary>
internal sealed class VisionSession
{
    public const long MaxPayloadBytes = 256L * 1024 * 1024;

    private readonly Stream _in;
    private readonly Stream _out;
    private readonly Func<JsonObject, ITensorSession> _open;
    private readonly Dictionary<string, ITensorSession> _slots = new(StringComparer.Ordinal);

    public VisionSession(Stream input, Stream output, Func<JsonObject, ITensorSession> open)
    {
        _in = input;
        _out = output;
        _open = open;
    }

    public int Run()
    {
        Send(new JsonObject { ["event"] = "ready", ["version"] = 1 });
        try
        {
            while (ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                JsonObject req;
                try
                {
                    req = JsonNode.Parse(line)?.AsObject() ?? throw new FormatException("Not an object.");
                }
                catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or InvalidOperationException)
                {
                    SendError(null, "Bad request: " + e.Message);
                    continue;
                }

                var id = (string?)req["id"];
                switch ((string?)req["op"])
                {
                    case "ping":
                        Send(new JsonObject { ["event"] = "pong", ["id"] = id });
                        break;
                    case "quit":
                        Send(new JsonObject { ["event"] = "bye", ["id"] = id });
                        return 0;
                    case "load":
                        Guard(id, () => Load(req, id));
                        break;
                    case "unload":
                        Guard(id, () => Unload(req, id));
                        break;
                    case "run":
                        if (!TryReadInputs(req, id, out var inputs))
                        {
                            return 2; // The stream position is unknown now.
                        }

                        Guard(id, () => RunModel(req, id, inputs));
                        break;
                    default:
                        SendError(id, "Unknown op.");
                        break;
                }
            }
        }
        catch (EndOfStreamException)
        {
            // The host went away mid-payload.
        }
        finally
        {
            foreach (var s in _slots.Values)
            {
                s.Dispose();
            }

            _slots.Clear();
        }

        return 0;
    }

    private void Guard(string? id, Action work)
    {
        try
        {
            work();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            SendError(id, e.Message);
        }
    }

    private static string Slot(JsonObject req)
    {
        var slot = (string?)req["slot"];
        return string.IsNullOrWhiteSpace(slot) || slot.Length > 64 ? throw new ArgumentException("slot is required (1-64 characters).") : slot;
    }

    private void Load(JsonObject req, string? id)
    {
        var slot = Slot(req);
        var next = _open(req);
        if (_slots.Remove(slot, out var old))
        {
            old.Dispose();
        }

        _slots[slot] = next;
        var msg = new JsonObject
        {
            ["event"] = "loaded",
            ["id"] = id,
            ["slot"] = slot,
            ["device"] = next.Device,
            ["inputs"] = Metas(next.Inputs),
            ["outputs"] = Metas(next.Outputs),
        };
        if (next.Fallback is { } why)
        {
            msg["fallback"] = why;
        }

        AddMemory(msg);
        Send(msg);
    }

    private void Unload(JsonObject req, string? id)
    {
        if (_slots.Remove(Slot(req), out var old))
        {
            old.Dispose();
        }

        Send(new JsonObject { ["event"] = "unloaded", ["id"] = id });
    }

    private static JsonArray Metas(IReadOnlyList<TensorMeta> list)
    {
        var a = new JsonArray();
        foreach (var m in list)
        {
            a.Add(new JsonObject { ["name"] = m.Name, ["shape"] = Shape(m.Shape), ["dtype"] = m.Dtype });
        }

        return a;
    }

    private static JsonArray Shape(long[] shape)
    {
        var a = new JsonArray();
        foreach (var d in shape)
        {
            a.Add(d);
        }

        return a;
    }

    /// <summary>Reads the payload a run request announces. False when the request is malformed (the stream is then out of step).</summary>
    private bool TryReadInputs(JsonObject req, string? id, out List<TensorData> inputs)
    {
        inputs = [];
        var specs = new List<(string Name, long[] Shape, long Bytes, bool Int64)>();
        long total = 0;
        try
        {
            foreach (var node in req["inputs"]?.AsArray() ?? throw new ArgumentException("inputs is required."))
            {
                var o = node!.AsObject();
                var name = (string?)o["name"] ?? throw new ArgumentException("An input has no name.");
                var shape = (o["shape"]?.AsArray() ?? throw new ArgumentException("An input has no shape.")).Select(d => (long)d!).ToArray();
                var bytes = (long?)o["bytes"] ?? -1;
                var dtype = (string?)o["dtype"] ?? "float32";
                var wide = dtype switch
                {
                    "float32" => false,
                    "int64" => true,
                    _ => throw new ArgumentException("An input's dtype must be float32 or int64."),
                };
                if (bytes != TensorData.Count(shape) * (wide ? 8 : 4))
                {
                    throw new ArgumentException("An input's byte count does not match its shape.");
                }

                total += bytes;
                if (total > MaxPayloadBytes)
                {
                    throw new ArgumentException("The inputs are too large.");
                }

                specs.Add((name, shape, bytes, wide));
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or OverflowException)
        {
            SendError(id, e.Message);
            return false;
        }

        foreach (var (name, shape, bytes, wide) in specs)
        {
            if (wide)
            {
                var ids = new long[bytes / 8];
                _in.ReadExactly(MemoryMarshal.AsBytes(ids.AsSpan()));
                inputs.Add(new TensorData(name, shape, [], ids));
            }
            else
            {
                var data = new float[bytes / 4];
                _in.ReadExactly(MemoryMarshal.AsBytes(data.AsSpan()));
                inputs.Add(new TensorData(name, shape, data));
            }
        }

        return true;
    }

    private void RunModel(JsonObject req, string? id, List<TensorData> inputs)
    {
        var slot = Slot(req);
        if (!_slots.TryGetValue(slot, out var model))
        {
            throw new InvalidOperationException("No model is loaded in that slot.");
        }

        var outputs = model.Run(inputs);
        var list = new JsonArray();
        long total = 0;
        foreach (var o in outputs)
        {
            var bytes = (long)o.Data.Length * 4;
            total += bytes;
            list.Add(new JsonObject { ["name"] = o.Name, ["shape"] = Shape(o.Shape), ["bytes"] = bytes });
        }

        var msg = new JsonObject { ["event"] = "result", ["id"] = id, ["outputs"] = list, ["bytes"] = total };
        WriteLine(msg);
        foreach (var o in outputs)
        {
            _out.Write(MemoryMarshal.AsBytes(o.Data.AsSpan()));
        }

        _out.Flush();
    }

    private static void AddMemory(JsonObject msg)
    {
        using var p = Process.GetCurrentProcess();
        msg["peakWorkingSetBytes"] = p.PeakWorkingSet64;
    }

    private void SendError(string? id, string message) => Send(new JsonObject { ["event"] = "error", ["id"] = id, ["message"] = message });

    private void Send(JsonObject o)
    {
        WriteLine(o);
        _out.Flush();
    }

    private void WriteLine(JsonObject o) => _out.Write(Encoding.UTF8.GetBytes(o.ToJsonString() + "\n"));

    private string? ReadLine()
    {
        var buf = new List<byte>();
        while (true)
        {
            var b = _in.ReadByte();
            if (b < 0)
            {
                return buf.Count == 0 ? null : Encoding.UTF8.GetString([.. buf]);
            }

            if (b == '\n')
            {
                return Encoding.UTF8.GetString([.. buf]).TrimEnd('\r');
            }

            if (buf.Count > 1 << 20)
            {
                throw new InvalidDataException("Request line too long.");
            }

            buf.Add((byte)b);
        }
    }
}
