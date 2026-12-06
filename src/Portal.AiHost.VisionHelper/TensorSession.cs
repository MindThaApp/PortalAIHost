using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Portal.AiHost.VisionHelper;

/// <summary>
/// One named tensor: its shape and its values in row-major order. Float32 tensors use <see cref="Data"/>; an int64 tensor
/// (token ids) uses <see cref="Int64"/> and leaves <see cref="Data"/> empty.
/// </summary>
internal sealed record TensorData(string Name, long[] Shape, float[] Data, long[]? Int64 = null)
{
    public static long Count(long[] shape)
    {
        long n = 1;
        foreach (var d in shape)
        {
            if (d < 0)
            {
                throw new ArgumentException("A tensor dimension is negative.");
            }

            n = checked(n * d);
        }

        return n;
    }
}

/// <summary>Name, shape and element type ("float32" or "int64") of a model input or output; -1 marks a dimension the model leaves open.</summary>
internal sealed record TensorMeta(string Name, long[] Shape, string Dtype = "float32");

/// <summary>A loaded model that maps named float32 inputs to its float32 outputs.</summary>
internal interface ITensorSession : IDisposable
{
    /// <summary>The device that really runs the model ("cpu" or "dml:N").</summary>
    string Device { get; }

    /// <summary>Set when DirectML was asked for but the CPU provider is in use.</summary>
    string? Fallback { get; }

    IReadOnlyList<TensorMeta> Inputs { get; }

    IReadOnlyList<TensorMeta> Outputs { get; }

    /// <summary>Runs the model; returns every output in the order of <see cref="Outputs"/>.</summary>
    IReadOnlyList<TensorData> Run(IReadOnlyList<TensorData> inputs);
}

/// <summary>Where to run: the CPU, or a DirectML adapter by index.</summary>
internal readonly record struct DeviceChoice(bool Cpu, int Adapter)
{
    public static DeviceChoice Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Equals("cpu", StringComparison.OrdinalIgnoreCase))
        {
            return new DeviceChoice(true, 0);
        }

        var t = text.Trim();
        if (t.Equals("dml", StringComparison.OrdinalIgnoreCase))
        {
            return new DeviceChoice(false, 0);
        }

        if (t.StartsWith("dml:", StringComparison.OrdinalIgnoreCase) && int.TryParse(t.AsSpan(4), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var i) && i >= 0)
        {
            return new DeviceChoice(false, i);
        }

        throw new ArgumentException("The device must be cpu, dml or dml:N (an adapter number).");
    }

    public override string ToString() => Cpu ? "cpu" : "dml:" + Adapter;
}

/// <summary>ONNX Runtime session over a model file. DirectML when asked and available; otherwise the CPU provider.</summary>
internal sealed class OnnxTensorSession : ITensorSession
{
    private readonly InferenceSession _session;

    private OnnxTensorSession(InferenceSession session, string device, string? fallback)
    {
        _session = session;
        Device = device;
        Fallback = fallback;
        Inputs = [.. session.InputMetadata.Select(m => Meta(m.Key, m.Value))];
        Outputs = [.. session.OutputMetadata.Select(m => Meta(m.Key, m.Value))];
        if (Outputs.Any(o => o.Dtype != "float32"))
        {
            throw new InvalidDataException("Only models with float32 outputs are supported.");
        }
    }

    public string Device { get; }
    public string? Fallback { get; }
    public IReadOnlyList<TensorMeta> Inputs { get; }
    public IReadOnlyList<TensorMeta> Outputs { get; }

    private static TensorMeta Meta(string name, NodeMetadata m)
    {
        var dtype = m.ElementDataType switch
        {
            TensorElementType.Float => "float32",
            TensorElementType.Int64 => "int64",
            _ => throw new InvalidDataException("Only models with float32 or int64 inputs and float32 outputs are supported."),
        };
        return new TensorMeta(name, [.. m.Dimensions.Select(d => (long)d)], dtype);
    }

    public static OnnxTensorSession Open(string modelPath, DeviceChoice device, int threads)
    {
        string? fallback = null;
        InferenceSession? session = null;
        var used = device.ToString();
        if (!device.Cpu)
        {
            try
            {
                using var o = new SessionOptions { EnableMemoryPattern = false, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
                o.AppendExecutionProvider_DML(device.Adapter);
                session = new InferenceSession(modelPath, o);
            }
            catch (Exception e) when (e is OnnxRuntimeException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                fallback = "DirectML did not start: " + e.Message;
                session?.Dispose();
                session = null;
            }
        }

        if (session is null)
        {
            using var o = new SessionOptions { LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
            if (threads > 0)
            {
                o.IntraOpNumThreads = threads;
            }

            session = new InferenceSession(modelPath, o);
            used = "cpu";
        }

        try
        {
            return new OnnxTensorSession(session, used, fallback);
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public IReadOnlyList<TensorData> Run(IReadOnlyList<TensorData> inputs)
    {
        var values = new List<OrtValue>(inputs.Count);
        try
        {
            foreach (var t in inputs)
            {
                values.Add(t.Int64 is { } ids
                    ? OrtValue.CreateTensorValueFromMemory(ids, t.Shape)
                    : OrtValue.CreateTensorValueFromMemory(t.Data, t.Shape));
            }

            var outNames = Outputs.Select(o => o.Name).ToArray();
            using var run = new RunOptions();
            using var results = _session.Run(run, [.. inputs.Select(i => i.Name)], values, outNames);
            var list = new List<TensorData>(outNames.Length);
            var i = 0;
            foreach (var r in results)
            {
                if (r.GetTensorTypeAndShape().ElementDataType != TensorElementType.Float)
                {
                    throw new InvalidDataException("The model gave an output that is not float32.");
                }

                var shape = r.GetTensorTypeAndShape().Shape;
                list.Add(new TensorData(outNames[i++], shape, r.GetTensorDataAsSpan<float>().ToArray()));
            }

            return list;
        }
        finally
        {
            foreach (var v in values)
            {
                v.Dispose();
            }
        }
    }

    public void Dispose() => _session.Dispose();
}
