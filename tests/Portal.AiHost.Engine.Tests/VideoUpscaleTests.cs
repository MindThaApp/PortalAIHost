using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Engine.Upscale;

namespace Portal.AiHost.Engine.Tests;

public sealed class VideoUpscaleSegmentingTests
{
    [Theory]
    [InlineData(10.0, 24, 1, 3.0, 72, 4)]
    [InlineData(9.0, 24, 1, 3.0, 72, 3)]
    [InlineData(1.0, 30000, 1001, 3.0, 90, 1)]
    [InlineData(61.0, 25, 1, 2.0, 50, 31)]
    public void PlanCoversEveryFrameOnceInWholeFrames(double seconds, int num, int den, double segSeconds, int expectedSegFrames, int expectedSegments)
    {
        var total = UpscaleSegmenter.FrameCount(seconds, num, den);
        var segFrames = UpscaleSegmenter.SegmentFrames(segSeconds, num, den);
        Assert.Equal(expectedSegFrames, segFrames);
        var plan = UpscaleSegmenter.Plan(total, segFrames);
        Assert.Equal(expectedSegments, plan.Count);
        Assert.Equal(total, plan.Sum(s => (long)s.FrameCount));
        long next = 0;
        foreach (var s in plan)
        {
            Assert.Equal(next, s.StartFrame);
            Assert.InRange(s.FrameCount, 1, segFrames);
            next += s.FrameCount;
        }

        Assert.Equal(Enumerable.Range(0, plan.Count), plan.Select(s => s.Index));
    }

    [Fact]
    public void RejectsEmptyRangesAndSegments()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UpscaleSegmenter.Plan(0, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => UpscaleSegmenter.Plan(10, 0));
    }

    [Fact]
    public void ParseProbeUsesAverageRateAndFindsAudio()
    {
        const string json = """
            {"streams":[{"codec_name":"h264","codec_type":"video","width":640,"height":360,"r_frame_rate":"60/1","avg_frame_rate":"30000/1001"},
                        {"codec_name":"opus","codec_type":"audio"}],"format":{"duration":"12.5"}}
            """;
        var info = VideoUpscaleArgs.ParseProbe(json);
        Assert.NotNull(info);
        Assert.Equal((640, 360, 30000, 1001), (info.Width, info.Height, info.FpsNum, info.FpsDen));
        Assert.Equal("opus", info.AudioCodec);
        Assert.Equal(12.5, info.DurationSeconds);
    }

    [Theory]
    [InlineData("""{"streams":[{"codec_type":"audio","codec_name":"aac"}],"format":{"duration":"3"}}""")]
    [InlineData("""{"streams":[{"codec_type":"video","width":64,"height":64,"avg_frame_rate":"0/0","r_frame_rate":"0/0"}],"format":{"duration":"3"}}""")]
    [InlineData("not json")]
    public void ParseProbeRefusesUnusableOutput(string json) => Assert.Null(VideoUpscaleArgs.ParseProbe(json));
}

public sealed class VideoUpscaleArgsTests
{
    private static readonly VideoSourceInfo Info = new(640, 360, 24, 1, 10, "aac");
    private const string Src = @"C:\in\clip.mp4";

    [Fact]
    public void ExtractSeeksHalfAFrameIntoTheSegmentAndLimitsFrames()
    {
        var a = VideoUpscaleArgs.ExtractFrames(Src, @"C:\job\work\in\%06d.png", new UpscaleSegment(1, 72, 72), Info, rangeStartSeconds: 2);
        Assert.Equal("5.020833", a[a.ToList().IndexOf("-ss") + 1]);
        Assert.Equal("72", a[a.ToList().IndexOf("-frames:v") + 1]);
        Assert.Contains("-n", a);
        Assert.Equal(@"C:\job\work\in\%06d.png", a[^1]);
        Assert.Equal("fps=24/1", a[a.ToList().IndexOf("-vf") + 1]);
    }

    [Fact]
    public void EncodeSegmentIsClosedGopWithoutAudioAndEvenSides()
    {
        var a = VideoUpscaleArgs.EncodeSegment(@"C:\job\o\%06d.png", Info, @"C:\job\seg.partial", null, null, steady: false);
        var vf = a[a.ToList().IndexOf("-vf") + 1];
        Assert.Equal("scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p", vf);
        Assert.Contains("-an", a);
        Assert.Contains("+cgop", a);
        Assert.Equal(FfmpegArgs.VideoEncoder, a[a.ToList().IndexOf("-c:v") + 1]);
    }

    [Fact]
    public void SteadyAndTargetHeightShapeTheFilterChain()
    {
        var a = VideoUpscaleArgs.EncodeSegment(@"C:\job\o\%06d.png", Info, @"C:\job\seg.partial", null, 1081, steady: true);
        var vf = a[a.ToList().IndexOf("-vf") + 1];
        Assert.StartsWith(VideoUpscaleArgs.SteadyFilter + ",", vf, StringComparison.Ordinal);
        Assert.Contains("scale=-2:1080:flags=lanczos", vf, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("copy", "aac", "copy")]
    [InlineData("copy", "mp3", "copy")]
    [InlineData("copy", "opus", "aac")]
    [InlineData("copy", "pcm_s16le", "aac")]
    [InlineData("aac", "aac", "aac")]
    [InlineData("none", "aac", "none")]
    [InlineData("copy", null, "none")]
    public void AudioModeFallsBackToAacWhenMp4CannotHoldTheCodec(string requested, string? codec, string expected) =>
        Assert.Equal(expected, VideoUpscaleArgs.ResolveAudio(requested, codec));

    [Fact]
    public void ConcatCopiesVideoAndTakesAudioFromTheSourceRangeReadOnly()
    {
        var a = VideoUpscaleArgs.ConcatWithAudio(@"C:\job\concat.txt", Src, 2, 9.5, "copy", @"C:\job\result.partial.mp4").ToList();
        Assert.Contains("-n", a);
        Assert.Equal("concat", a[a.IndexOf("-f") + 1]);
        Assert.Equal("copy", a[a.IndexOf("-c:v") + 1]);
        Assert.Equal("copy", a[a.IndexOf("-c:a") + 1]);
        Assert.Equal("2", a[a.IndexOf("-ss") + 1]);
        Assert.Equal("9.5", a[a.IndexOf("-t") + 1]);
        Assert.Contains("1:a:0", a);
        Assert.Contains("-shortest", a);
        Assert.Equal(@"C:\job\result.partial.mp4", a[^1]);
        Assert.Equal(1, a.Count(x => x == Src)); // the source is only ever an input
        Assert.True(a.IndexOf(Src) < a.Count - 1);
        Assert.Equal("-i", a[a.IndexOf(Src) - 1]);
    }

    [Fact]
    public void ConcatReencodesToAacAndCanDropAudio()
    {
        var aac = VideoUpscaleArgs.ConcatWithAudio(@"C:\job\concat.txt", Src, 0, 4, "aac", @"C:\job\r.mp4").ToList();
        Assert.Equal("aac_mf", aac[aac.IndexOf("-c:a") + 1]);
        Assert.Contains("-b:a", aac);

        var none = VideoUpscaleArgs.ConcatWithAudio(@"C:\job\concat.txt", null, 0, 4, "none", @"C:\job\r.mp4").ToList();
        Assert.DoesNotContain("-c:a", none);
        Assert.DoesNotContain("1:a:0", none);
        Assert.Single(none, x => x == "-i");
    }

    [Fact]
    public void ConcatListQuotesPathsAndKeepsOrder()
    {
        var text = VideoUpscaleArgs.ConcatList([@"C:\j\seg-00000.mp4", @"C:\it's\seg-00001.mp4"]);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(@"file 'C:\j\seg-00000.mp4'", lines[0]);
        Assert.Equal(@"file 'C:\it'\''s\seg-00001.mp4'", lines[1]);
    }

    [Theory]
    [InlineData("clip.mp4")]
    [InlineData("http://example.test/a.mp4")]
    [InlineData("pipe:0")]
    public void BuildersRefuseRelativePathsAndUrls(string path)
    {
        Assert.Throws<ArgumentException>(() => VideoUpscaleArgs.Probe(path));
        Assert.Throws<ArgumentException>(() => VideoUpscaleArgs.ConcatWithAudio(@"C:\a\c.txt", path, 0, 1, "copy", @"C:\a\o.mp4"));
    }
}

public sealed class VideoUpscalePipelineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pah-vup-" + Guid.NewGuid().ToString("N"));

    public VideoUpscalePipelineTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FakeMedia(VideoSourceInfo? info) : IVideoUpscaleMedia
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<VideoSourceInfo?> ProbeAsync(string path, CancellationToken ct) => Task.FromResult(info);

        public Task RunAsync(IReadOnlyList<string> args, CancellationToken ct)
        {
            Calls.Add(args);
            var output = args[^1];
            if (output.EndsWith("%06d.png", StringComparison.Ordinal))
            {
                var dir = Path.GetDirectoryName(output)!;
                var n = int.Parse(args[args.ToList().IndexOf("-frames:v") + 1], CultureInfo.InvariantCulture);
                for (var i = 1; i <= n; i++)
                {
                    File.WriteAllText(Path.Combine(dir, $"{i:D6}.png"), "decoded " + args[args.ToList().IndexOf("-ss") + 1] + " " + i);
                }
            }
            else if (!args.Contains("-f") || args[args.ToList().IndexOf("-f") + 1] != "image2pipe")
            {
                File.WriteAllText(output, "media:" + string.Join(' ', args.Where(a => a.EndsWith(".png", StringComparison.Ordinal) || a.EndsWith(".txt", StringComparison.Ordinal))));
            }

            return Task.CompletedTask;
        }

        public int Count(string flag) => Calls.Count(c => c.Contains(flag));
    }

    private sealed class FakeEngine(int? failOnSegment = null, UpscaleEngineStatus status = UpscaleEngineStatus.Ready) : IUpscaleEngine
    {
        public string Tier => "fast";

        public List<int> Segments { get; } = [];

        public Task<UpscaleEngineState> CheckAsync(CancellationToken ct) => Task.FromResult(new UpscaleEngineState(status, status == UpscaleEngineStatus.Ready ? null : "not now"));

        public Task UpscaleSegmentAsync(UpscaleSegmentRequest request, IProgress<UpscaleProgress>? progress, CancellationToken ct)
        {
            Segments.Add(request.Segment);
            if (request.Segment == failOnSegment)
            {
                // A crash half way through the segment: one frame is already on disk.
                Directory.CreateDirectory(request.OutputDir);
                var first = Directory.GetFiles(request.InputDir, "*.png").Order(StringComparer.Ordinal).First();
                File.WriteAllText(Path.Combine(request.OutputDir, Path.GetFileName(first)), "half");
                throw new UpscaleEngineException("engine_error", "boom");
            }

            Directory.CreateDirectory(request.OutputDir);
            foreach (var f in Directory.GetFiles(request.InputDir, "*.png"))
            {
                var target = Path.Combine(request.OutputDir, Path.GetFileName(f));
                if (!File.Exists(target))
                {
                    File.WriteAllText(target, "up:" + File.ReadAllText(f));
                }
            }

            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // 10 s at 10 fps with 3 s segments: 30,30,30,10 frames = 4 segments.
    private static readonly VideoSourceInfo Clip = new(64, 36, 10, 1, 10, "aac");

    private (string Input, string JobDir, string Output) Paths(string name = "a")
    {
        var input = Path.Combine(_root, name + "-in.mp4");
        if (!File.Exists(input))
        {
            File.WriteAllText(input, "original video bytes");
        }

        return (input, Path.Combine(_root, name + "-job"), Path.Combine(_root, "generated", name + "-out.mp4"));
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private VideoUpscaleJob Job((string Input, string JobDir, string Output) p, string audio = "copy") =>
        new(p.Input, p.JobDir, p.Output, "model", 2, Audio: audio);

    [Fact]
    public async Task RunsEverySegmentJoinsThemAndWritesANewFile()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
        var before = Sha(p.Input);
        var media = new FakeMedia(Clip);
        var engine = new FakeEngine();

        var result = await new VideoUpscalePipeline(media).RunAsync(Job(p), engine, null, CancellationToken.None);

        Assert.Equal([0, 1, 2, 3], engine.Segments);
        Assert.Equal(4, result.Segments);
        Assert.Equal(0, result.SegmentsKept);
        Assert.Equal("copy", result.Audio);
        Assert.Equal((128, 72), (result.Width, result.Height));
        Assert.True(File.Exists(p.Output));
        Assert.False(File.Exists(Path.Combine(p.JobDir, "result.partial.mp4")));
        Assert.Equal(before, Sha(p.Input)); // the input is untouched
        Assert.Equal(4, Directory.GetFiles(Path.Combine(p.JobDir, "segments"), "seg-*.mp4").Length);
        Assert.False(Directory.Exists(Path.Combine(p.JobDir, "work", "seg-00000"))); // finished frames were removed
        Assert.True(File.Exists(Path.Combine(p.JobDir, VideoUpscalePipeline.StateFileName)));
        var list = File.ReadAllLines(Path.Combine(p.JobDir, "concat.txt"));
        Assert.Equal(4, list.Length);
        Assert.EndsWith("seg-00003.mp4'", list[3], StringComparison.Ordinal);
        Assert.Contains("1:a:0", media.Calls[^1]);
        Assert.DoesNotContain(p.Output, media.Calls.SelectMany(c => c.Take(c.Count - 1)));
    }

    [Fact]
    public async Task ACrashedJobResumesFromItsLastFinishedSegment()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);

        var media1 = new FakeMedia(Clip);
        var crashing = new FakeEngine(failOnSegment: 2);
        await Assert.ThrowsAsync<UpscaleEngineException>(() => new VideoUpscalePipeline(media1).RunAsync(Job(p), crashing, null, CancellationToken.None));
        Assert.Equal([0, 1, 2], crashing.Segments);
        Assert.False(File.Exists(p.Output));
        var seg0 = VideoUpscalePipeline.SegmentFile(p.JobDir, 0);
        var seg0Bytes = File.ReadAllBytes(seg0);

        var media2 = new FakeMedia(Clip);
        var engine = new FakeEngine();
        var result = await new VideoUpscalePipeline(media2).RunAsync(Job(p), engine, null, CancellationToken.None);

        Assert.Equal([2, 3], engine.Segments); // finished segments are skipped
        Assert.Equal(2, result.SegmentsKept);
        Assert.Equal(2, media2.Calls.Count(c => c[^1].EndsWith("%06d.png", StringComparison.Ordinal) && c.Contains("-frames:v"))); // only 2 decodes
        Assert.Equal(seg0Bytes, File.ReadAllBytes(seg0));
        Assert.True(File.Exists(p.Output));
    }

    [Fact]
    public async Task AFinishedFrameOfTheStoppedSegmentIsKeptByTheEngine()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
        await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(p), new FakeEngine(failOnSegment: 0), null, CancellationToken.None));
        var half = Path.Combine(p.JobDir, "work", "seg-00000", "out", "000001.png");
        Assert.Equal("half", File.ReadAllText(half));

        // The decoded input is redone, the upscaled frame already on disk is not.
        await new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(p), new FakeEngine(), null, CancellationToken.None);
        Assert.True(File.Exists(p.Output));
    }

    [Fact]
    public async Task ASegmentWhoseFileChangedIsRedone()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
        var cancel = new CancellationTokenSource();
        await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(p), new FakeEngine(failOnSegment: 2), null, cancel.Token));
        File.WriteAllText(VideoUpscalePipeline.SegmentFile(p.JobDir, 1), "damaged");

        var engine = new FakeEngine();
        var result = await new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(p), engine, null, CancellationToken.None);

        Assert.Equal([1, 2, 3], engine.Segments);
        Assert.Equal(1, result.SegmentsKept);
    }

    [Fact]
    public async Task ChangedSettingsStartTheJobOver()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
        await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(p), new FakeEngine(failOnSegment: 2), null, CancellationToken.None));

        var engine = new FakeEngine();
        var other = Job(p) with { Scale = 4 };
        await new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(other, engine, null, CancellationToken.None);
        Assert.Equal([0, 1, 2, 3], engine.Segments);
    }

    [Fact]
    public async Task RangeLimitsSegmentsAndAudioWindow()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
        var media = new FakeMedia(Clip);
        var engine = new FakeEngine();
        var result = await new VideoUpscalePipeline(media).RunAsync(Job(p) with { StartSeconds = 2, EndSeconds = 6 }, engine, null, CancellationToken.None);

        Assert.Equal([0, 1], engine.Segments); // 4 s = 40 frames = 30 + 10
        Assert.Equal(4, result.DurationSeconds);
        var concat = media.Calls[^1].ToList();
        Assert.Equal("2", concat[concat.IndexOf("-ss") + 1]);
        Assert.Equal("4", concat[concat.IndexOf("-t") + 1]);
    }

    [Fact]
    public async Task NoAudioSourceOrNoneKeepsAudioOutOfTheJoin()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
        var media = new FakeMedia(Clip with { AudioCodec = null });
        var result = await new VideoUpscalePipeline(media).RunAsync(Job(p), new FakeEngine(), null, CancellationToken.None);
        Assert.Equal("none", result.Audio);
        Assert.DoesNotContain("1:a:0", media.Calls[^1]);
    }

    [Fact]
    public async Task RefusesAnExistingOutputAndAnEngineThatIsNotReady()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
        File.WriteAllText(p.Output, "someone else's file");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(p), new FakeEngine(), null, CancellationToken.None));
        Assert.Equal("someone else's file", File.ReadAllText(p.Output));

        var q = Paths("b");
        var ex = await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(q), new FakeEngine(status: UpscaleEngineStatus.NotInstalled), null, CancellationToken.None));
        Assert.Equal("engine_missing", ex.Code);
    }

    [Fact]
    public async Task LimitsAreRefusedBeforeAnyWork()
    {
        var p = Paths();
        var tall = await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip with { Height = 2200 })).RunAsync(Job(p) with { Scale = 2 }, new FakeEngine(), null, CancellationToken.None));
        Assert.Equal("unsupported_parameter", tall.Code);
        var fast = await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip with { FpsNum = 240 })).RunAsync(Job(p), new FakeEngine(), null, CancellationToken.None));
        Assert.Equal("unsupported_parameter", fast.Code);
        var long_ = await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip with { DurationSeconds = 1801 })).RunAsync(Job(p), new FakeEngine(), null, CancellationToken.None));
        Assert.Equal("unsupported_parameter", long_.Code);
        var unreadable = await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            new VideoUpscalePipeline(new FakeMedia(null)).RunAsync(Job(p), new FakeEngine(), null, CancellationToken.None));
        Assert.Equal("invalid_request", unreadable.Code);
        Assert.False(Directory.Exists(p.JobDir));
    }

    [Fact]
    public async Task CancellationStopsBetweenSegmentsAndLeavesTheStateForResume()
    {
        var p = Paths();
        Directory.CreateDirectory(Path.GetDirectoryName(p.Output)!);
        using var cts = new CancellationTokenSource();
        var engine = new CancelAfterFirstEngine(cts);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(p), engine, null, cts.Token));
        Assert.Equal([0], engine.Segments);

        var again = new FakeEngine();
        var result = await new VideoUpscalePipeline(new FakeMedia(Clip)).RunAsync(Job(p), again, null, CancellationToken.None);
        Assert.Equal([1, 2, 3], again.Segments);
        Assert.Equal(1, result.SegmentsKept);
    }

    private sealed class CancelAfterFirstEngine(CancellationTokenSource cts) : IUpscaleEngine
    {
        private readonly FakeEngine _inner = new();

        public string Tier => "fast";

        public List<int> Segments => _inner.Segments;

        public Task<UpscaleEngineState> CheckAsync(CancellationToken ct) => _inner.CheckAsync(ct);

        public async Task UpscaleSegmentAsync(UpscaleSegmentRequest request, IProgress<UpscaleProgress>? progress, CancellationToken ct)
        {
            await _inner.UpscaleSegmentAsync(request, progress, ct);
            await cts.CancelAsync();
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class OnnxUpscaleEngineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pah-onnx-" + Guid.NewGuid().ToString("N"));

    public OnnxUpscaleEngineTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class Frames(bool present = true) : IOnnxFrameUpscaler
    {
        public bool EnginePresent => present;

        public List<string> Loaded { get; } = [];

        public List<string> Done { get; } = [];

        public Task LoadAsync(string modelPath, string device, CancellationToken ct)
        {
            Loaded.Add(modelPath + "@" + device);
            return Task.CompletedTask;
        }

        public Task UpscaleFrameAsync(string input, string outputDir, string name, int scale, CancellationToken ct)
        {
            Done.Add(name);
            File.WriteAllText(Path.Combine(outputDir, name + ".png"), "x" + scale);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private (string In, string Out, string Model) Setup(int frames)
    {
        var inp = Path.Combine(_root, "in");
        Directory.CreateDirectory(inp);
        for (var i = 1; i <= frames; i++)
        {
            File.WriteAllText(Path.Combine(inp, $"{i:D6}.png"), "f");
        }

        var model = Path.Combine(_root, "m.onnx");
        File.WriteAllText(model, "onnx");
        return (inp, Path.Combine(_root, "out"), model);
    }

    [Fact]
    public async Task UpscalesFramesUnderTheirNamesLoadsTheModelOnceAndSkipsFinishedFrames()
    {
        var (inp, outp, model) = Setup(3);
        Directory.CreateDirectory(outp);
        File.WriteAllText(Path.Combine(outp, "000002.png"), "done earlier");
        var f = new Frames();
        await using var e = new OnnxUpscaleEngine("fast", f, _ => model);

        await e.UpscaleSegmentAsync(new UpscaleSegmentRequest(0, inp, outp, "m", 2), null, CancellationToken.None);
        await e.UpscaleSegmentAsync(new UpscaleSegmentRequest(1, inp, Path.Combine(_root, "out2"), "m", 2), null, CancellationToken.None);

        Assert.Equal(["000001", "000003", "000001", "000002", "000003"], f.Done);
        Assert.Single(f.Loaded);
        Assert.Equal("done earlier", File.ReadAllText(Path.Combine(outp, "000002.png")));
    }

    [Fact]
    public async Task ReportsMissingHelperAndMissingModel()
    {
        var (inp, outp, _) = Setup(1);
        await using var none = new OnnxUpscaleEngine("fast", new Frames(present: false), _ => null);
        Assert.Equal(UpscaleEngineStatus.NotInstalled, (await none.CheckAsync(CancellationToken.None)).Status);
        var ex = await Assert.ThrowsAsync<UpscaleEngineException>(() =>
            none.UpscaleSegmentAsync(new UpscaleSegmentRequest(0, inp, outp, "m", 2), null, CancellationToken.None));
        Assert.Equal("model_not_installed", ex.Code);
    }
}
