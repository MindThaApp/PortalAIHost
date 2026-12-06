using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine;
using Portal.AiHost.Engine.Vision;
using HelperClient = Portal.AiHost.Engine.Vision.VisionHelper;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>A session that can be made to hang in Run, and that can answer with a large tensor.</summary>
internal sealed class SwitchSession(Func<bool> wedge, ManualResetEventSlim entered, ManualResetEventSlim release, int outputFloats = 0) : ITensorSession
{
    public string Device => "cpu";
    public string? Fallback => null;
    public IReadOnlyList<TensorMeta> Inputs { get; } = [new("x", [1, -1])];
    public IReadOnlyList<TensorMeta> Outputs { get; } = [new("y", [-1])];

    public IReadOnlyList<TensorData> Run(IReadOnlyList<TensorData> inputs)
    {
        if (wedge())
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(30));
        }

        if (outputFloats > 0)
        {
            return [new TensorData("y", [outputFloats], [.. Enumerable.Range(0, outputFloats).Select(i => (float)(i % 1000))])];
        }

        return [new TensorData("y", inputs[0].Shape, [.. inputs[0].Data.Select(v => v + 1)])];
    }

    public void Dispose()
    {
    }
}

/// <summary>Reads through to an inner stream and reports the running byte count.</summary>
internal sealed class TapStream(Stream inner, Action<long> onRead) : Stream
{
    private long _total;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var n = Count(await inner.ReadAsync(buffer, ct).ConfigureAwait(false));
        ct.ThrowIfCancellationRequested(); // Like a stream that honours its token.
        return n;
    }

    private int Count(int n)
    {
        _total += n;
        onRead(_total);
        return n;
    }
}

/// <summary>A scripted helper: its replies are fixed bytes, then end of stream.</summary>
internal sealed class ScriptedConnection
{
    public ScriptedConnection(byte[] replies)
    {
        Output = new MemoryStream(replies);
        Input = new MemoryStream();
    }

    public MemoryStream Output { get; }
    public MemoryStream Input { get; }
    public bool Killed { get; private set; }

    public VisionHelperConnection Connection => new(Input, Output, () => Killed = true, () => !Killed);

    public static byte[] Lines(params string[] lines) => Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + "\n")));
}

public sealed class HelperResilienceTests
{
    private static readonly VisionHelperTimeouts Fast = new()
    {
        Ready = TimeSpan.FromSeconds(5),
        Load = TimeSpan.FromSeconds(5),
        Run = TimeSpan.FromMilliseconds(400),
        Ping = TimeSpan.FromMilliseconds(400),
    };

    private static VisionTensor Input() => new("x", [1, 2], [1f, 2f]);

    [Fact]
    public async Task A_wedged_helper_times_out_is_killed_and_the_next_call_starts_a_new_one()
    {
        var wedge = true;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var helpers = new List<InProcessHelper>();
        var connects = 0;
        await using var client = new HelperClient(_ =>
        {
            connects++;
            var h = new InProcessHelper(_ => new SwitchSession(() => wedge, entered, release));
            helpers.Add(h);
            return Task.FromResult(h.Connection);
        }, timeouts: Fast);
        try
        {
            await client.LoadAsync("a", "m", CancellationToken.None);
            var sw = Stopwatch.StartNew();
            var ex = await Assert.ThrowsAsync<EngineException>(() => client.RunAsync("a", [Input()], CancellationToken.None));
            Assert.Equal(ErrorCodes.EngineRestarting, ex.ErrorCode);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), "The timeout did not end the call.");
            Assert.False(client.IsRunning);

            wedge = false;
            var outs = await client.RunAsync("a", [Input()], CancellationToken.None);
            Assert.Equal([2f, 3f], outs[0].Data);
            Assert.Equal(2, connects); // The model was loaded again by the restart.
        }
        finally
        {
            release.Set();
            foreach (var h in helpers)
            {
                h.Dispose();
            }
        }
    }

    [Fact]
    public async Task A_cancel_while_a_payload_streams_leaves_nothing_unread_for_the_next_request()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var helpers = new List<InProcessHelper>();
        var connects = 0;
        using var cts = new CancellationTokenSource();
        await using var client = new HelperClient(_ =>
        {
            connects++;
            var first = connects == 1;
            var h = new InProcessHelper(_ => new SwitchSession(() => false, entered, release, outputFloats: 2_000_000));
            helpers.Add(h);
            var c = h.Connection;
            // The first helper's reply is cut off by a cancel once 100 kB of the 8 MB payload were read.
            return Task.FromResult(first ? new VisionHelperConnection(c.Input, new TapStream(c.Output, n =>
            {
                if (n > 100_000)
                {
                    cts.Cancel();
                }
            }), c.Kill, c.Alive) : c);
        }, timeouts: new VisionHelperTimeouts { Run = TimeSpan.FromSeconds(20), Load = TimeSpan.FromSeconds(20), Ready = TimeSpan.FromSeconds(20) });
        try
        {
            await client.LoadAsync("a", "m", CancellationToken.None);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.RunAsync("a", [Input()], cts.Token));
            Assert.False(client.IsRunning);

            var outs = await client.RunAsync("a", [Input()], CancellationToken.None);
            Assert.Equal(2_000_000, outs[0].Data.Length);
            Assert.Equal(999f, outs[0].Data[999]);
            Assert.Equal(1f, outs[0].Data[1_001_001]);
            Assert.Equal(2, connects);
        }
        finally
        {
            foreach (var h in helpers)
            {
                h.Dispose();
            }
        }
    }

    [Theory]
    [InlineData("short")]
    [InlineData("shape_mismatch")]
    [InlineData("negative_shape")]
    [InlineData("overflow")]
    [InlineData("missing_field")]
    public async Task A_short_or_garbled_reply_kills_the_helper_and_the_next_call_restarts_it(string kind)
    {
        var reply = kind switch
        {
            "short" => "{\"id\":\"1\",\"event\":\"result\",\"outputs\":[{\"name\":\"y\",\"shape\":[4],\"bytes\":16}]}",
            "shape_mismatch" => "{\"id\":\"1\",\"event\":\"result\",\"outputs\":[{\"name\":\"y\",\"shape\":[4],\"bytes\":8}]}",
            "negative_shape" => "{\"id\":\"1\",\"event\":\"result\",\"outputs\":[{\"name\":\"y\",\"shape\":[-4],\"bytes\":16}]}",
            "overflow" => "{\"id\":\"1\",\"event\":\"result\",\"outputs\":[{\"name\":\"y\",\"shape\":[65536,65536],\"bytes\":16}]}",
            _ => "{\"id\":\"1\",\"event\":\"result\",\"outputs\":[{\"name\":\"y\"}]}",
        };
        var bytes = ScriptedConnection.Lines("{\"event\":\"ready\"}", reply).Concat(new byte[8]).ToArray(); // Two floats, then the end.
        var first = new ScriptedConnection(bytes);
        var second = new ScriptedConnection(ScriptedConnection.Lines("{\"event\":\"ready\"}",
            "{\"id\":\"2\",\"event\":\"result\",\"outputs\":[{\"name\":\"y\",\"shape\":[1],\"bytes\":4}]}").Concat(BitConverter.GetBytes(7f)).ToArray());
        var queue = new Queue<ScriptedConnection>([first, second]);
        await using var client = new HelperClient(_ => Task.FromResult(queue.Dequeue().Connection), timeouts: Fast);

        var ex = await Assert.ThrowsAsync<EngineException>(() => client.RunAsync("a", [Input()], CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineError, ex.ErrorCode);
        Assert.True(first.Killed);

        var outs = await client.RunAsync("a", [Input()], CancellationToken.None);
        Assert.Equal([7f], outs[0].Data);
        Assert.False(second.Killed);
    }

    [Fact]
    public async Task Dispose_and_Stop_while_a_call_is_hung_return_at_once_and_fail_the_call()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var helpers = new List<InProcessHelper>();
        var client = new HelperClient(_ =>
        {
            var h = new InProcessHelper(_ => new SwitchSession(() => true, entered, release));
            helpers.Add(h);
            return Task.FromResult(h.Connection);
        }, timeouts: new VisionHelperTimeouts { Run = TimeSpan.FromSeconds(60), Load = TimeSpan.FromSeconds(60), Ready = TimeSpan.FromSeconds(60) });
        try
        {
            await client.LoadAsync("a", "m", CancellationToken.None);
            var call = client.RunAsync("a", [Input()], CancellationToken.None);
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));

            var sw = Stopwatch.StartNew();
            client.Stop(); // Must not wait for the gate.
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
            Assert.Empty(client.LoadedSlots);
            await Assert.ThrowsAsync<EngineException>(() => call).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            release.Set();
        }

        // A hung call and a queued one, both ended by Dispose.
        using var entered2 = new ManualResetEventSlim();
        using var release2 = new ManualResetEventSlim();
        var client2 = new HelperClient(_ =>
        {
            var h = new InProcessHelper(_ => new SwitchSession(() => true, entered2, release2));
            helpers.Add(h);
            return Task.FromResult(h.Connection);
        }, timeouts: new VisionHelperTimeouts { Run = TimeSpan.FromSeconds(60), Load = TimeSpan.FromSeconds(60), Ready = TimeSpan.FromSeconds(60) });
        try
        {
            await client2.LoadAsync("a", "m", CancellationToken.None);
            var hung = client2.RunAsync("a", [Input()], CancellationToken.None);
            Assert.True(entered2.Wait(TimeSpan.FromSeconds(10)));
            var queued = client2.RunAsync("a", [Input()], CancellationToken.None); // Waits on the gate.

            var sw = Stopwatch.StartNew();
            await client2.DisposeAsync();
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
            var e1 = await Assert.ThrowsAsync<EngineException>(() => hung).WaitAsync(TimeSpan.FromSeconds(10));
            var e2 = await Assert.ThrowsAsync<EngineException>(() => queued).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(ErrorCodes.HostStopping, e1.ErrorCode);
            Assert.Equal(ErrorCodes.HostStopping, e2.ErrorCode);

            // After dispose a call fails fast and never starts a helper.
            var count = helpers.Count;
            var late = await Assert.ThrowsAsync<EngineException>(() => client2.RunAsync("a", [Input()], CancellationToken.None));
            Assert.Equal(ErrorCodes.HostStopping, late.ErrorCode);
            Assert.Equal(count, helpers.Count);
        }
        finally
        {
            release2.Set();
            foreach (var h in helpers)
            {
                h.Dispose();
            }
        }
    }

    [Fact]
    public async Task Stop_forgets_the_loaded_models_so_a_restart_loads_only_what_the_next_call_needs()
    {
        var loads = new List<string>();
        var helpers = new List<InProcessHelper>();
        await using var client = new HelperClient(_ =>
        {
            var h = new InProcessHelper(req =>
            {
                loads.Add((string)req["model"]!);
                return new TimesSession(1);
            });
            helpers.Add(h);
            return Task.FromResult(h.Connection);
        }, timeouts: Fast);
        try
        {
            await client.LoadAsync("a", "one", CancellationToken.None);
            await client.LoadAsync("b", "two", CancellationToken.None);
            client.Stop();
            Assert.Empty(client.LoadedSlots);
            loads.Clear();
            await client.LoadAsync("a", "three", CancellationToken.None);
            Assert.Equal(["three"], loads); // "two" is not loaded again.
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
    public async Task A_helper_error_reply_keeps_the_helper_running()
    {
        var first = new ScriptedConnection(ScriptedConnection.Lines("{\"event\":\"ready\"}", "{\"id\":\"1\",\"event\":\"error\",\"message\":\"nope\"}"));
        await using var client = new HelperClient(_ => Task.FromResult(first.Connection), timeouts: Fast);
        var ex = await Assert.ThrowsAsync<EngineException>(() => client.RunAsync("a", [Input()], CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineError, ex.ErrorCode);
        Assert.False(first.Killed);
    }

    [Fact]
    public async Task A_stop_followed_by_an_embed_call_reloads_only_the_embed_slot()
    {
        var loads = new List<string>();
        var helpers = new List<InProcessHelper>();
        await using var client = new HelperClient(_ =>
        {
            var h = new InProcessHelper(req =>
            {
                var model = (string)req["model"]!;
                loads.Add(model);
                return model == "text-tower" ? new IdsSession() : new TimesSession(2);
            });
            helpers.Add(h);
            return Task.FromResult(h.Connection);
        }, timeouts: Fast);
        try
        {
            await client.LoadAsync("face-detect", "detector", CancellationToken.None);
            await client.LoadAsync(VisionEmbedder.TextSlot, "text-tower", CancellationToken.None);
            client.Stop(); // As the face analyser's idle stop does: the embedder still thinks its tower is loaded.
            Assert.Empty(client.LoadedSlots);
            loads.Clear();

            var outs = await client.RunAsync(VisionEmbedder.TextSlot, [VisionTensor.OfInt64("ids", [2, 4], [1, 2, 3, 4, 5, 6, 7, 8])], CancellationToken.None);
            Assert.Equal([10f, 26f], outs[0].Data);
            Assert.Equal(["text-tower"], loads); // The face model is not loaded again.
            Assert.Equal([VisionEmbedder.TextSlot], client.LoadedSlots);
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
    public async Task An_embed_call_that_times_out_kills_the_helper_and_the_next_call_succeeds()
    {
        var wedge = true;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var helpers = new List<InProcessHelper>();
        var connects = 0;
        var timeouts = new VisionHelperTimeouts
        {
            Ready = TimeSpan.FromSeconds(5),
            Load = TimeSpan.FromSeconds(5),
            Run = TimeSpan.FromMilliseconds(300),
            RunPerItem = TimeSpan.FromMilliseconds(100),
            RunMax = TimeSpan.FromSeconds(1),
        };
        await using var client = new HelperClient(_ =>
        {
            connects++;
            var h = new InProcessHelper(_ => new WedgeIdsSession(() => wedge, entered, release));
            helpers.Add(h);
            return Task.FromResult(h.Connection);
        }, timeouts: timeouts);
        try
        {
            await client.LoadAsync(VisionEmbedder.TextSlot, "text-tower", CancellationToken.None);
            var batch = VisionTensor.OfInt64("ids", [3, 4], [.. Enumerable.Range(1, 12).Select(i => (long)i)]);
            var sw = Stopwatch.StartNew();
            var ex = await Assert.ThrowsAsync<EngineException>(() => client.RunAsync(VisionEmbedder.TextSlot, [batch], CancellationToken.None));
            Assert.Equal(ErrorCodes.EngineRestarting, ex.ErrorCode);
            Assert.True(entered.IsSet);
            Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(450), "A batch of three should get more than the one-item limit.");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), "The timeout did not end the call.");
            Assert.False(client.IsRunning);

            wedge = false;
            var outs = await client.RunAsync(VisionEmbedder.TextSlot, [batch], CancellationToken.None);
            Assert.Equal([10f, 26f, 42f], outs[0].Data);
            Assert.Equal(2, connects); // A new helper, with the text tower loaded again.
        }
        finally
        {
            release.Set();
            foreach (var h in helpers)
            {
                h.Dispose();
            }
        }
    }

    [Fact]
    public void The_run_limit_grows_with_the_batch_and_stops_at_the_cap()
    {
        var t = new VisionHelperTimeouts { Run = TimeSpan.FromSeconds(60), RunPerItem = TimeSpan.FromSeconds(5), RunMax = TimeSpan.FromMinutes(10) };
        Assert.Equal(TimeSpan.FromSeconds(60), t.RunFor(1));
        Assert.Equal(TimeSpan.FromSeconds(60), t.RunFor(0));
        Assert.Equal(TimeSpan.FromSeconds(95), t.RunFor(8));
        Assert.Equal(TimeSpan.FromMinutes(10), t.RunFor(int.MaxValue));
        Assert.Equal(TimeSpan.FromSeconds(60), (t with { RunPerItem = TimeSpan.Zero }).RunFor(16));
    }
}

/// <summary>An int64 session (like a text tower) that can be made to hang in Run.</summary>
internal sealed class WedgeIdsSession(Func<bool> wedge, ManualResetEventSlim entered, ManualResetEventSlim release) : ITensorSession
{
    private readonly IdsSession _inner = new();
    public string Device => "cpu";
    public string? Fallback => null;
    public IReadOnlyList<TensorMeta> Inputs => _inner.Inputs;
    public IReadOnlyList<TensorMeta> Outputs => _inner.Outputs;

    public IReadOnlyList<TensorData> Run(IReadOnlyList<TensorData> inputs)
    {
        if (wedge())
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(30));
        }

        return _inner.Run(inputs);
    }

    public void Dispose()
    {
    }
}

public sealed class MediaHardeningTests
{
    private static byte[] Riff(params (string Type, byte[] Body)[] chunks)
    {
        var body = new MemoryStream();
        body.Write("WEBP"u8);
        foreach (var (type, data) in chunks)
        {
            body.Write(Encoding.ASCII.GetBytes(type));
            var len = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(len, (uint)data.Length);
            body.Write(len);
            body.Write(data);
            if (data.Length % 2 == 1)
            {
                body.WriteByte(0);
            }
        }

        var all = new MemoryStream();
        all.Write("RIFF"u8);
        var total = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(total, (uint)body.Length);
        all.Write(total);
        all.Write(body.ToArray());
        return all.ToArray();
    }

    private static byte[] Vp8x(int w, int h)
    {
        var x = new byte[10];
        x[4] = (byte)((w - 1) & 0xFF);
        x[5] = (byte)(((w - 1) >> 8) & 0xFF);
        x[6] = (byte)(((w - 1) >> 16) & 0xFF);
        x[7] = (byte)((h - 1) & 0xFF);
        x[8] = (byte)(((h - 1) >> 8) & 0xFF);
        x[9] = (byte)(((h - 1) >> 16) & 0xFF);
        return x;
    }

    private static byte[] Vp8l(int w, int h)
    {
        var x = new byte[6];
        x[0] = 0x2F;
        BinaryPrimitives.WriteUInt32LittleEndian(x.AsSpan(1), (uint)(w - 1) | ((uint)(h - 1) << 14));
        return x;
    }

    [Theory]
    [InlineData(10, 10, 4000, 3000, 4000, 3000)] // A small canvas over a big bitstream.
    [InlineData(5000, 4000, 10, 10, 5000, 4000)] // A big canvas over a small bitstream.
    [InlineData(300, 200, 300, 200, 300, 200)]
    public void WebP_size_is_the_larger_of_the_canvas_and_the_bitstream(int cw, int ch, int bw, int bh, int w, int h)
    {
        var info = ImageHeader.Read(new MemoryStream(Riff(("VP8X", Vp8x(cw, ch)), ("VP8L", Vp8l(bw, bh)))));
        Assert.Equal(("webp", w, h), (info!.Value.Format, info.Value.Width, info.Value.Height));
    }

    [Fact]
    public void WebP_without_a_canvas_chunk_uses_the_bitstream_size()
    {
        var info = ImageHeader.Read(new MemoryStream(Riff(("VP8L", Vp8l(64, 32)))));
        Assert.Equal((64, 32), (info!.Value.Width, info.Value.Height));
    }

    [Theory]
    [InlineData(0xC0)]
    [InlineData(0xC1)]
    [InlineData(0xC2)]
    public void Jpeg_baseline_extended_and_progressive_frames_give_the_size(byte sof)
    {
        var bytes = PictureTests.JpegHeader(640, 480, 0);
        bytes[Array.IndexOf(bytes, (byte)0xC0)] = sof;
        var info = ImageHeader.Read(new MemoryStream(bytes));
        Assert.Equal((640, 480), (info!.Value.Width, info.Value.Height));
    }

    [Theory]
    [InlineData(0xC3)]
    [InlineData(0xC5)]
    [InlineData(0xC6)]
    [InlineData(0xC7)]
    [InlineData(0xC9)]
    [InlineData(0xCA)]
    [InlineData(0xCB)]
    [InlineData(0xCD)]
    [InlineData(0xCE)]
    [InlineData(0xCF)]
    public void Jpeg_lossless_hierarchical_and_arithmetic_frames_are_unsupported(byte sof)
    {
        var bytes = PictureTests.JpegHeader(640, 480, 0);
        var at = Array.IndexOf(bytes, (byte)0xC0);
        Assert.Equal(0xFF, bytes[at - 1]);
        bytes[at] = sof;
        Assert.Throws<UnsupportedImageException>(() => ImageHeader.Read(new MemoryStream(bytes)));
    }

    [Fact]
    public void Decode_arguments_cap_the_pixels_before_the_input()
    {
        var args = FfmpegArgs.DecodeImageRgb("C:\\x\\a.webp", 10, 10);
        var max = args.ToList().IndexOf("-max_pixels");
        Assert.True(max > 0);
        Assert.Equal("150000000", args[max + 1]);
        Assert.True(max < args.ToList().IndexOf("-i"));
    }

    [Fact]
    public async Task A_picture_that_vanished_after_the_lookup_is_not_found()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mh-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var exe = Path.Combine(dir, "ffmpeg.exe");
            File.WriteAllBytes(exe, [0]);
            File.WriteAllBytes(Path.Combine(dir, "ffprobe.exe"), [0]);
            var decoder = new FfmpegPictureDecoder(new FfmpegRunner(new FfmpegRunnerOptions { ExePath = exe }));
            Assert.True(decoder.Available);
            var ex = await Assert.ThrowsAsync<Portal.AiHost.Core.Abstractions.ApiException>(
                () => decoder.DecodeAsync(Path.Combine(dir, "gone.jpg"), 640, CancellationToken.None));
            Assert.Equal(ErrorCodes.NotFound, ex.Code);

            var odd = PictureTests.JpegHeader(10, 10, 0);
            odd[Array.IndexOf(odd, (byte)0xC0)] = 0xC3;
            File.WriteAllBytes(Path.Combine(dir, "odd.jpg"), odd);
            var ex2 = await Assert.ThrowsAsync<Portal.AiHost.Core.Abstractions.ApiException>(
                () => decoder.DecodeAsync(Path.Combine(dir, "odd.jpg"), 640, CancellationToken.None));
            Assert.Equal(ErrorCodes.UnsupportedMedia, ex2.Code);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
