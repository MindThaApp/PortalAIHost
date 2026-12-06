using System.IO.Pipes;
using System.Text.Json.Nodes;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine.Vision;
using HelperClient = Portal.AiHost.Engine.Vision.VisionHelper;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>Stub model: each output is the first input times a factor, under a fixed output name.</summary>
internal sealed class TimesSession(float factor) : ITensorSession
{
    public string Device => "cpu";
    public string? Fallback => null;
    public IReadOnlyList<TensorMeta> Inputs { get; } = [new("x", [1, -1])];
    public IReadOnlyList<TensorMeta> Outputs { get; } = [new("y", [1, -1]), new("z", [1])];
    public bool Disposed { get; private set; }

    public IReadOnlyList<TensorData> Run(IReadOnlyList<TensorData> inputs)
    {
        var x = inputs[0];
        return [new TensorData("y", x.Shape, [.. x.Data.Select(v => v * factor)]), new TensorData("z", [1], [x.Data.Sum()])];
    }

    public void Dispose() => Disposed = true;
}

/// <summary>Stub model with an int64 input (token ids): the output is the sum of the ids, and of the float input if there is one.</summary>
internal sealed class IdsSession : ITensorSession
{
    public string Device => "cpu";
    public string? Fallback => null;
    public IReadOnlyList<TensorMeta> Inputs { get; } = [new("ids", [-1, 4], "int64")];
    public IReadOnlyList<TensorMeta> Outputs { get; } = [new("sum", [-1, 1])];

    public IReadOnlyList<TensorData> Run(IReadOnlyList<TensorData> inputs)
    {
        var ids = inputs[0].Int64 ?? throw new InvalidDataException("not int64");
        var rows = (int)inputs[0].Shape[0];
        var o = new float[rows];
        for (var r = 0; r < rows; r++)
        {
            o[r] = ids.Skip(r * 4).Take(4).Sum();
        }

        return [new TensorData("sum", [rows, 1], o)];
    }

    public void Dispose()
    {
    }
}

/// <summary>A helper session in this process, joined to the host client by anonymous pipes.</summary>
internal sealed class InProcessHelper : IDisposable
{
    private readonly AnonymousPipeServerStream _toSession = new(PipeDirection.Out);
    private readonly AnonymousPipeClientStream _sessionIn;
    private readonly AnonymousPipeServerStream _fromSession = new(PipeDirection.In);
    private readonly AnonymousPipeClientStream _sessionOut;
    private bool _killed;

    public InProcessHelper(Func<JsonObject, ITensorSession> open)
    {
        _sessionIn = new AnonymousPipeClientStream(PipeDirection.In, _toSession.ClientSafePipeHandle);
        _sessionOut = new AnonymousPipeClientStream(PipeDirection.Out, _fromSession.ClientSafePipeHandle);
        Run = Task.Run(() => new VisionSession(_sessionIn, _sessionOut, open).Run());
    }

    public Task<int> Run { get; }

    public VisionHelperConnection Connection => new(_toSession, _fromSession, Dispose, () => !_killed && !Run.IsCompleted);

    public void Dispose()
    {
        _killed = true;
        _toSession.Dispose();
        _fromSession.Dispose();
        _sessionIn.Dispose();
        _sessionOut.Dispose();
    }
}

public sealed class ProtocolTests
{
    [Fact]
    public async Task Load_reports_the_model_io_and_run_round_trips_tensors()
    {
        var sessions = new List<TimesSession>();
        using var helper = new InProcessHelper(req =>
        {
            var s = new TimesSession(float.Parse((string)req["model"]!, System.Globalization.CultureInfo.InvariantCulture));
            sessions.Add(s);
            return s;
        });
        await using var client = new HelperClient(_ => Task.FromResult(helper.Connection));

        var io = await client.LoadAsync("a", "2", CancellationToken.None);
        Assert.Equal("cpu", io.Device);
        Assert.Equal("x", Assert.Single(io.Inputs).Name);
        Assert.Equal([1, -1], io.Inputs[0].Shape);
        Assert.Equal(["y", "z"], io.Outputs.Select(o => o.Name));

        var outs = await client.RunAsync("a", [new VisionTensor("x", [1, 3], [1f, 2f, 3.5f])], CancellationToken.None);
        Assert.Equal([2f, 4f, 7f], outs[0].Data);
        Assert.Equal([1, 3], outs[0].Shape);
        Assert.Equal([6.5f], outs[1].Data);

        // A second load in the same slot replaces (and disposes) the first model.
        await client.LoadAsync("a", "10", CancellationToken.None);
        Assert.True(sessions[0].Disposed);
        var again = await client.RunAsync("a", [new VisionTensor("x", [1, 1], [3f])], CancellationToken.None);
        Assert.Equal([30f], again[0].Data);
    }

    [Fact]
    public async Task Int64_inputs_travel_with_their_type_and_load_reports_the_element_types()
    {
        using var helper = new InProcessHelper(_ => new IdsSession());
        await using var client = new HelperClient(_ => Task.FromResult(helper.Connection));
        var io = await client.LoadAsync("t", "m", CancellationToken.None);
        Assert.Equal("int64", Assert.Single(io.Inputs).Dtype);
        Assert.Equal("float32", io.Outputs[0].Dtype);

        var outs = await client.RunAsync("t", [VisionTensor.OfInt64("ids", [2, 4], [1, 2, 3, 4, 10, 20, 30, 1L << 40])], CancellationToken.None);
        Assert.Equal([2, 1], outs[0].Shape);
        Assert.Equal([10f, (float)(60 + (1L << 40))], outs[0].Data);

        // The shape must match the number of ids, as for floats.
        await Assert.ThrowsAsync<ArgumentException>(() => client.RunAsync("t", [VisionTensor.OfInt64("ids", [2, 4], [1, 2, 3])], CancellationToken.None));
    }

    [Fact]
    public async Task Unloading_the_last_slot_ends_the_helper_and_a_restart_loads_only_the_slot_in_use()
    {
        var helpers = new List<InProcessHelper>();
        var opened = new List<string>();
        await using var client = new HelperClient(_ =>
        {
            var h = new InProcessHelper(req =>
            {
                opened.Add((string)req["model"]!);
                return new TimesSession(2);
            });
            helpers.Add(h);
            return Task.FromResult(h.Connection);
        });
        try
        {
            await client.LoadAsync("a", "ma", CancellationToken.None);
            await client.LoadAsync("b", "mb", CancellationToken.None);
            await client.UnloadAsync("a", CancellationToken.None);
            Assert.True(client.IsRunning); // "b" is still loaded.
            Assert.Equal(new[] { 4f }, (await client.RunAsync("b", [new VisionTensor("x", [1], [2f])], CancellationToken.None))[0].Data);
            await Assert.ThrowsAsync<EngineException>(() => client.RunAsync("a", [new VisionTensor("x", [1], [2f])], CancellationToken.None));

            client.Stop(); // Idle stop: both would have been loaded again by an eager restart; only "b" is, and only when it is used.
            opened.Clear();
            Assert.Equal(new[] { 4f }, (await client.RunAsync("b", [new VisionTensor("x", [1], [2f])], CancellationToken.None))[0].Data);
            Assert.Equal(["mb"], opened);

            await client.UnloadAsync("b", CancellationToken.None);
            Assert.False(client.IsRunning); // Nothing left to hold: the process ended.
        }
        finally
        {
            foreach (var h in helpers)
            {
                h.Dispose();
            }
        }
    }

    [Fact]
    public async Task An_unknown_slot_or_a_failing_load_is_an_engine_error_and_the_helper_keeps_going()
    {
        using var helper = new InProcessHelper(req => (string)req["model"]! == "bad" ? throw new FileNotFoundException("nope") : new TimesSession(1));
        await using var client = new HelperClient(_ => Task.FromResult(helper.Connection));

        var e1 = await Assert.ThrowsAsync<EngineException>(() => client.RunAsync("none", [new VisionTensor("x", [1], [1f])], CancellationToken.None));
        Assert.Equal("engine_error", e1.ErrorCode);
        await Assert.ThrowsAsync<EngineException>(() => client.LoadAsync("b", "bad", CancellationToken.None));
        await client.LoadAsync("b", "ok", CancellationToken.None);
        Assert.Equal(new[] { 5f }, (await client.RunAsync("b", [new VisionTensor("x", [1], [5f])], CancellationToken.None))[0].Data);
    }

    [Fact]
    public async Task A_tensor_whose_data_does_not_match_its_shape_is_refused_before_sending()
    {
        using var helper = new InProcessHelper(_ => new TimesSession(1));
        await using var client = new HelperClient(_ => Task.FromResult(helper.Connection));
        await client.LoadAsync("a", "m", CancellationToken.None);
        await Assert.ThrowsAsync<ArgumentException>(() => client.RunAsync("a", [new VisionTensor("x", [2, 2], [1f])], CancellationToken.None));
        Assert.Equal(new[] { 1f }, (await client.RunAsync("a", [new VisionTensor("x", [1], [1f])], CancellationToken.None))[0].Data);
    }

    [Fact]
    public async Task After_the_helper_dies_the_next_call_starts_a_new_one_and_loads_the_models_again()
    {
        var helpers = new List<InProcessHelper>();
        await using var client = new HelperClient(_ =>
        {
            var h = new InProcessHelper(req => new TimesSession(3));
            helpers.Add(h);
            return Task.FromResult(h.Connection);
        });
        try
        {
            await client.LoadAsync("a", "m", CancellationToken.None);
            helpers[0].Dispose(); // The helper process is gone.
            var outs = await client.RunAsync("a", [new VisionTensor("x", [1], [2f])], CancellationToken.None);
            Assert.Equal([6f], outs[0].Data);
            Assert.Equal(2, helpers.Count);
        }
        finally
        {
            foreach (var h in helpers)
            {
                h.Dispose();
            }
        }
    }

    [Fact]
    public async Task A_malformed_run_header_ends_the_session_with_an_error()
    {
        using var helper = new InProcessHelper(_ => new TimesSession(1));
        var conn = helper.Connection;
        await conn.Input.WriteAsync("{\"op\":\"run\",\"id\":\"7\",\"slot\":\"a\",\"inputs\":[{\"name\":\"x\",\"shape\":[2],\"bytes\":4}]}\n"u8.ToArray());
        await conn.Input.FlushAsync();
        var reader = new StreamReader(conn.Output);
        Assert.Contains("ready", await reader.ReadLineAsync());
        var err = JsonNode.Parse((await reader.ReadLineAsync())!)!;
        Assert.Equal("error", (string?)err["event"]);
        Assert.Equal("7", (string?)err["id"]);
        Assert.Equal(2, await helper.Run.WaitAsync(TimeSpan.FromSeconds(10)));
    }
}
