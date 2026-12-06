using System.Diagnostics;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine;
using Portal.AiHost.Engine.Vision;
using HelperClient = Portal.AiHost.Engine.Vision.VisionHelper;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>
/// The real helper exe with the real SigLIP 2 files on the CPU. Skipped unless the files are in %TEMP%\vis-embed (read in
/// place, never written; the file names there are the ones of the Hugging Face repository). The picture part also needs
/// ffmpeg (an engine\ffmpeg folder above the test folder, or ffmpeg and ffprobe on PATH). Each run appends its numbers to
/// %TEMP%\vis-embed\report.txt.
/// </summary>
public sealed class EmbedRealModelTests : IAsyncLifetime
{
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "vis-embed");
    private readonly string _work = Path.Combine(Path.GetTempPath(), "portal-embed-real-" + Guid.NewGuid().ToString("N"));
    private HelperClient? _helper;
    private VisionEmbedder? _embedder;

    private static bool Present => File.Exists(Path.Combine(Dir, "vision_model.onnx"))
        && File.Exists(Path.Combine(Dir, "text_model_int8.onnx")) && File.Exists(Path.Combine(Dir, "tokenizer.json"));

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_work);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _embedder?.Dispose();
        if (_helper is not null)
        {
            await _helper.DisposeAsync();
        }

        if (_work.Contains("portal-embed-real-", StringComparison.Ordinal) && Directory.Exists(_work))
        {
            Directory.Delete(_work, recursive: true); // Only this test's own folder.
        }
    }

    private static void Report(string line) => File.AppendAllText(Path.Combine(Dir, "report.txt"), line + Environment.NewLine);

    private static string? Tool(string name)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var exe = Path.Combine(d.FullName, "engine", "ffmpeg", name + ".exe");
            if (File.Exists(exe))
            {
                return exe;
            }
        }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var p = dir.Trim().Length > 0 ? Path.Combine(dir.Trim(), name + ".exe") : "";
            if (p.Length > 0 && File.Exists(p))
            {
                return p;
            }
        }

        return null;
    }

    private static readonly Dictionary<string, (long Size, string Sha)> Pins = [];

    private static (long Size, string Sha) PinOf(string file)
    {
        lock (Pins)
        {
            if (!Pins.TryGetValue(file, out var p))
            {
                using var fs = new FileStream(Path.Combine(Dir, file), FileMode.Open, FileAccess.Read, FileShare.Read);
                p = (fs.Length, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fs)));
                Pins[file] = p;
            }

            return p;
        }
    }

    /// <summary>The embedding model as the files in %TEMP%\vis-embed (Hugging Face names); size and checksum are those of the files.</summary>
    private static BuiltInVisionModel RealPins(string visionFile, string textFile)
    {
        var b = VisionModelRegistry.BuiltIn.Single(m => m.Id == VisionModelRegistry.DefaultEmbedId);
        var (vs, vh) = PinOf(visionFile);
        var (ts, th) = PinOf(textFile);
        var (ks, kh) = PinOf("tokenizer.json");
        return b with
        {
            File = visionFile,
            Size = vs,
            Sha256 = vh,
            Parts = [new(VisionModelRegistry.TextTowerRole, textFile, th, ts), new(VisionModelRegistry.TokenizerRole, "tokenizer.json", kh, ks)],
        };
    }

    private VisionEmbedder Embedder(string device = "cpu", IPictureDecoder? decoder = null, string vision = "vision_model.onnx", string text = "text_model_int8.onnx")
    {
        Assert.SkipUnless(Present, "The SigLIP 2 files are not in %TEMP%\\vis-embed.");
        var exe = Path.Combine(AppContext.BaseDirectory, "portal-vision.exe");
        Assert.True(File.Exists(exe), "portal-vision.exe is next to the test assembly");
        _helper = new HelperClient(exe, device);
        var registry = new VisionModelRegistry(Dir, null, null, [RealPins(vision, text)]);
        return _embedder = new VisionEmbedder(new VisionEmbedderOptions
        {
            Models = registry,
            Decoder = decoder ?? new NoDecoder(),
            Runner = _helper,
            IdleUnload = TimeSpan.Zero,
        });
    }

    /// <summary>Hands out prepared pictures by name (no ffmpeg).</summary>
    private sealed class MapDecoder(Dictionary<string, RgbImage> pictures) : IPictureDecoder
    {
        public bool Available => true;

        public Task<DecodedPicture> DecodeAsync(string path, int maxEdge, CancellationToken ct) =>
            Task.FromResult(new DecodedPicture(pictures[path], pictures[path].Width, pictures[path].Height));
    }

    private sealed class NoDecoder : IPictureDecoder
    {
        public bool Available => false;

        public Task<DecodedPicture> DecodeAsync(string path, int maxEdge, CancellationToken ct) => throw new NotSupportedException();
    }

    private static float Dot(string a, string b)
    {
        var x = FaceVectors.FromBase64(a);
        var y = FaceVectors.FromBase64(b);
        double s = 0;
        for (var i = 0; i < x.Length; i++)
        {
            s += (double)x[i] * y[i];
        }

        return (float)s;
    }

    [Fact]
    public async Task Texts_are_unit_vectors_and_related_texts_are_closer()
    {
        var e = Embedder();
        var sw = Stopwatch.StartNew();
        var r = await e.EmbedAsync(
            [new(null, "a dog"), new(null, "a photo of a dog"), new(null, "a car"), new(null, "ein Hund"), new(null, "a photo of a puppy")],
            null, CancellationToken.None);
        var first = sw.Elapsed;
        Assert.Equal((VisionModelRegistry.DefaultEmbedId, 768), (r.Model.Id, r.Model.Dim));
        Assert.Equal([0, 1, 2, 3, 4], r.Vectors.Select(v => v.Index));
        foreach (var v in r.Vectors)
        {
            var f = FaceVectors.FromBase64(v.Embedding);
            Assert.Equal(768, f.Length);
            Assert.Equal(1.0, Math.Sqrt(f.Sum(x => (double)x * x)), 3);
        }

        var dogPhoto = Dot(r.Vectors[0].Embedding, r.Vectors[1].Embedding);
        var dogCar = Dot(r.Vectors[0].Embedding, r.Vectors[2].Embedding);
        var dogHund = Dot(r.Vectors[0].Embedding, r.Vectors[3].Embedding);
        var photoPuppy = Dot(r.Vectors[1].Embedding, r.Vectors[4].Embedding);
        var photoCar = Dot(r.Vectors[1].Embedding, r.Vectors[2].Embedding);
        Report($"text: 'a dog'~'a photo of a dog' {dogPhoto:F4}, 'a dog'~'a car' {dogCar:F4}, 'a dog'~'ein Hund' {dogHund:F4}, 'a photo of a dog'~'a photo of a puppy' {photoPuppy:F4}, 'a photo of a dog'~'a car' {photoCar:F4}; first call (load+5 texts) {first.TotalMilliseconds:F0} ms");
        Assert.True(dogPhoto > dogCar, $"{dogPhoto} vs {dogCar}");
        Assert.True(photoPuppy > photoCar);

        sw.Restart();
        var again = await e.EmbedAsync([new(null, "a dog")], null, CancellationToken.None);
        Report($"text: one more text after loading {sw.Elapsed.TotalMilliseconds:F0} ms");
        Assert.True(Dot(r.Vectors[0].Embedding, again.Vectors[0].Embedding) > 0.999f); // Batch size changes the last digits of a quantised model.
    }

    [Fact]
    public async Task A_flat_red_picture_is_closest_to_the_word_red()
    {
        var ffmpeg = Tool("ffmpeg");
        Assert.SkipWhen(ffmpeg is null || Tool("ffprobe") is null, "No ffmpeg and ffprobe found.");
        var decoder = new FfmpegPictureDecoder(new FfmpegRunner(new FfmpegRunnerOptions { ExePath = ffmpeg!, ProbePath = Tool("ffprobe")! }));
        var e = Embedder(decoder: decoder);

        string Flat(string name, byte r, byte g, byte b)
        {
            var img = RgbImage.Create(640, 480);
            for (var i = 0; i < img.Rgb.Length; i += 3)
            {
                img.Rgb[i] = r;
                img.Rgb[i + 1] = g;
                img.Rgb[i + 2] = b;
            }

            var path = Path.Combine(_work, name + ".png");
            File.WriteAllBytes(path, PictureTests.Png(img));
            return path;
        }

        var red = Flat("red", 255, 0, 0);
        var blue = Flat("blue", 0, 0, 255);
        var sw = Stopwatch.StartNew();
        var r = await e.EmbedAsync(
            [new(red, null), new(blue, null), new(null, "red"), new(null, "blue"), new(null, "green"), new(null, "a red background"), new(null, "rot")],
            null, CancellationToken.None);
        Report($"mixed batch (2 pictures + 5 texts, models loading) {sw.Elapsed.TotalMilliseconds:F0} ms");
        var v = r.Vectors.Select(x => x.Embedding).ToArray();
        var line = $"red picture: red {Dot(v[0], v[2]):F4}, blue {Dot(v[0], v[3]):F4}, green {Dot(v[0], v[4]):F4}, 'a red background' {Dot(v[0], v[5]):F4}, rot {Dot(v[0], v[6]):F4}; "
            + $"blue picture: red {Dot(v[1], v[2]):F4}, blue {Dot(v[1], v[3]):F4}, green {Dot(v[1], v[4]):F4}";
        Report(line);
        Assert.True(Dot(v[0], v[2]) > Dot(v[0], v[3]), line);
        Assert.True(Dot(v[0], v[2]) > Dot(v[0], v[4]), line);
        Assert.True(Dot(v[1], v[3]) > Dot(v[1], v[2]), line);

        // Speed per picture: a batch of 8 realistic pictures (1920 x 1080 JPEG, noisy) through decode, resize and the model.
        var jpg = await MakeJpegAsync(ffmpeg!);
        var items = Enumerable.Range(0, 8).Select(_ => new EmbedInput(jpg, null)).ToArray();
        sw.Restart();
        var batch = await e.EmbedAsync(items, null, CancellationToken.None);
        var ms = sw.Elapsed.TotalMilliseconds;
        Report($"8 pictures 1920x1080 JPEG, cpu fp32 pictures: {ms:F0} ms in total, {ms / 8:F0} ms per picture");
        Assert.Equal(8, batch.Vectors.Count);
        Assert.All(batch.Vectors, x => Assert.True(Dot(batch.Vectors[0].Embedding, x.Embedding) > 0.999f));
    }

    /// <summary>A 1920 x 1080 noisy JPEG (a hard case for the decoder) in this test's folder.</summary>
    private async Task<string> MakeJpegAsync(string ffmpeg)
    {
        var jpg = Path.Combine(_work, "photo.jpg");
        var big = RgbImage.Create(1920, 1080);
        var rnd = new Random(7);
        for (var y = 0; y < 1080; y++)
        {
            for (var x = 0; x < 1920; x++)
            {
                var p = (y * 1920 + x) * 3;
                big.Rgb[p] = (byte)((x / 8 + rnd.Next(20)) & 255);
                big.Rgb[p + 1] = (byte)((y / 4 + rnd.Next(20)) & 255);
                big.Rgb[p + 2] = (byte)(((x + y) / 10 + rnd.Next(20)) & 255);
            }
        }

        var src = Path.Combine(_work, "photo.png");
        File.WriteAllBytes(src, PictureTests.Png(big));
        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-n", "-i", src, "-q:v", "3", jpg })
        {
            psi.ArgumentList.Add(a);
        }

        using var p2 = Process.Start(psi)!;
        await p2.WaitForExitAsync();
        Assert.Equal(0, p2.ExitCode);
        return jpg;
    }

    [Fact]
    public async Task Pictures_run_on_directml_too_and_give_the_same_vector_as_on_the_cpu()
    {
        var ffmpeg = Tool("ffmpeg");
        Assert.SkipWhen(ffmpeg is null || Tool("ffprobe") is null, "No ffmpeg and ffprobe found.");
        var decoder = new FfmpegPictureDecoder(new FfmpegRunner(new FfmpegRunnerOptions { ExePath = ffmpeg!, ProbePath = Tool("ffprobe")! }));
        var jpg = await MakeJpegAsync(ffmpeg!);
        var items = Enumerable.Range(0, 8).Select(_ => new EmbedInput(jpg, null)).ToArray();

        var cpu = await Embedder("cpu", decoder).EmbedAsync(items, null, CancellationToken.None);
        _embedder!.Dispose();
        await _helper!.DisposeAsync();

        var dml = Embedder("dml", decoder);
        await dml.EmbedAsync(items[..1], null, CancellationToken.None); // Loads the model.
        var sw = Stopwatch.StartNew();
        var r = await dml.EmbedAsync(items, null, CancellationToken.None);
        var ms = sw.Elapsed.TotalMilliseconds;
        Report($"8 pictures 1920x1080 JPEG, directml fp32 pictures: {ms:F0} ms in total, {ms / 8:F0} ms per picture");
        Assert.True(Dot(cpu.Vectors[0].Embedding, r.Vectors[0].Embedding) > 0.999f);
    }

    private static double Spearman(double[] a, double[] b)
    {
        static double[] Ranks(double[] v)
        {
            var order = Enumerable.Range(0, v.Length).OrderBy(i => v[i]).ToArray();
            var r = new double[v.Length];
            for (var k = 0; k < order.Length; k++)
            {
                r[order[k]] = k;
            }

            return r;
        }

        var ra = Ranks(a);
        var rb = Ranks(b);
        var ma = ra.Average();
        var mb = rb.Average();
        double num = 0, da = 0, db = 0;
        for (var i = 0; i < ra.Length; i++)
        {
            num += (ra[i] - ma) * (rb[i] - mb);
            da += (ra[i] - ma) * (ra[i] - ma);
            db += (rb[i] - mb) * (rb[i] - mb);
        }

        return num / Math.Sqrt(da * db);
    }

    [Fact]
    public async Task Search_rankings_of_the_shipped_models_follow_the_full_precision_ones()
    {
        Assert.SkipUnless(File.Exists(Path.Combine(Dir, "vision_model.onnx")) && File.Exists(Path.Combine(Dir, "text_model.onnx")), "The full-precision files are not in %TEMP%\\vis-embed.");
        var rnd = new Random(5);
        var pictures = new Dictionary<string, RgbImage>();
        for (var n = 0; n < 40; n++)
        {
            var img = RgbImage.Create(320, 240);
            byte[] bg = [(byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256)];
            for (var y = 0; y < 240; y++)
            {
                for (var x = 0; x < 320; x++)
                {
                    var p = (y * 320 + x) * 3;
                    img.Rgb[p] = (byte)(bg[0] * (0.5 + y / 480.0));
                    img.Rgb[p + 1] = (byte)(bg[1] * (0.5 + x / 640.0));
                    img.Rgb[p + 2] = bg[2];
                }
            }

            for (var k = 0; k < 3; k++)
            {
                int x0 = rnd.Next(250), y0 = rnd.Next(180), w = 30 + rnd.Next(60), h = 30 + rnd.Next(60);
                byte[] c = [(byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256)];
                var round = rnd.Next(2) == 0;
                for (var y = y0; y < Math.Min(240, y0 + h); y++)
                {
                    for (var x = x0; x < Math.Min(320, x0 + w); x++)
                    {
                        double dx = (x - x0 - w / 2.0) / (w / 2.0), dy = (y - y0 - h / 2.0) / (h / 2.0);
                        if (!round || dx * dx + dy * dy <= 1)
                        {
                            var p = (y * 320 + x) * 3;
                            (img.Rgb[p], img.Rgb[p + 1], img.Rgb[p + 2]) = (c[0], c[1], c[2]);
                        }
                    }
                }
            }

            pictures["p" + n] = img;
        }

        string[] prompts = ["red", "blue", "green", "yellow", "a red square", "a blue circle", "a photo of a dog", "text on paper", "a sunset", "night sky", "a green field", "black and white"];
        var items = pictures.Keys.Select(k => new EmbedInput(k, null)).Concat(prompts.Select(t => new EmbedInput(null, t))).ToList();

        async Task<double[][]> Scores(string vision, string text)
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "portal-vision.exe");
            await using var helper = new HelperClient(exe, "cpu");
            var registry = new VisionModelRegistry(Dir, null, null, [RealPins(vision, text)]);
            using var e = new VisionEmbedder(new VisionEmbedderOptions { Models = registry, Decoder = new MapDecoder(pictures), Runner = helper, IdleUnload = TimeSpan.Zero });
            var all = new List<EmbedVector>();
            for (var at = 0; at < items.Count; at += 32)
            {
                all.AddRange((await e.EmbedAsync(items.Skip(at).Take(32).ToList(), null, CancellationToken.None)).Vectors);
            }

            var v = all.Select(x => FaceVectors.FromBase64(x.Embedding)).ToArray();
            return [.. Enumerable.Range(40, prompts.Length).Select(t => Enumerable.Range(0, 40).Select(i => (double)v[t].Zip(v[i], (a, b) => a * b).Sum()).ToArray())];
        }

        var full = await Scores("vision_model.onnx", "text_model.onnx");
        // The 8-bit picture tower is measured to show why it is not the one shipped.
        var configs = new[] { ("uint8 pictures + int8 texts", "vision_model_uint8.onnx", "text_model_int8.onnx", false), ("full pictures + int8 texts (shipped)", "vision_model.onnx", "text_model_int8.onnx", true) };
        foreach (var (name, v, t, shipped) in configs)
        {
            var q = await Scores(v, t);
            var rho = Enumerable.Range(0, prompts.Length).Select(i => Spearman(full[i], q[i])).ToArray();
            var top1 = Enumerable.Range(0, prompts.Length).Count(i => Array.IndexOf(full[i], full[i].Max()) == Array.IndexOf(q[i], q[i].Max()));
            Report($"ranking vs full precision, {name}: mean Spearman {rho.Average():F3}, min {rho.Min():F3}, top-1 same for {top1}/{prompts.Length} queries over 40 pictures");
            if (shipped)
            {
                Assert.True(rho.Average() > 0.9, "mean Spearman " + rho.Average());
            }
        }
    }

    [Fact]
    public async Task The_shipped_models_agree_with_the_full_precision_ones_and_directml_with_the_cpu()
    {
        Assert.SkipUnless(File.Exists(Path.Combine(Dir, "vision_model.onnx")) && File.Exists(Path.Combine(Dir, "text_model.onnx")), "The full-precision files are not in %TEMP%\\vis-embed.");
        var pictures = new Dictionary<string, RgbImage>();
        var rnd = new Random(11);
        foreach (var name in new[] { "gradient", "noise", "stripes", "red" })
        {
            var img = RgbImage.Create(800, 600);
            for (var y = 0; y < 600; y++)
            {
                for (var x = 0; x < 800; x++)
                {
                    var p = (y * 800 + x) * 3;
                    (img.Rgb[p], img.Rgb[p + 1], img.Rgb[p + 2]) = name switch
                    {
                        "gradient" => ((byte)(x / 4), (byte)(y / 3), (byte)((x + y) / 6)),
                        "noise" => ((byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256)),
                        "stripes" => (x / 40 % 2 == 0 ? (byte)255 : (byte)0, (byte)(y / 3), (byte)40),
                        _ => ((byte)255, (byte)0, (byte)0),
                    };
                }
            }

            pictures[name] = img;
        }

        var items = new List<EmbedInput> { new("gradient", null), new("noise", null), new("stripes", null), new("red", null) };
        items.AddRange(new[] { "a dog", "a photo of a dog", "a car on a road", "ein Hund im Garten", "sunset over the sea", "red" }.Select(t => new EmbedInput(null, t)));

        async Task<EmbedResponse> Run(string device, string vision, string text)
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "portal-vision.exe");
            await using var helper = new HelperClient(exe, device);
            var registry = new VisionModelRegistry(Dir, null, null, [RealPins(vision, text)]);
            using var e = new VisionEmbedder(new VisionEmbedderOptions { Models = registry, Decoder = new MapDecoder(pictures), Runner = helper, IdleUnload = TimeSpan.Zero });
            var sw = Stopwatch.StartNew();
            var r = await e.EmbedAsync(items, null, CancellationToken.None);
            Report($"{device} {vision} + {text}: {items.Count} items in {sw.ElapsedMilliseconds} ms (models loading included)");
            return r;
        }

        var full = await Run("cpu", "vision_model.onnx", "text_model.onnx");
        var quant = await Run("cpu", "vision_model.onnx", "text_model_int8.onnx");
        var dml = await Run("dml", "vision_model.onnx", "text_model_int8.onnx");
        var cos = items.Select((_, i) => Dot(full.Vectors[i].Embedding, quant.Vectors[i].Embedding)).ToArray();
        var cosDml = items.Select((_, i) => Dot(quant.Vectors[i].Embedding, dml.Vectors[i].Embedding)).ToArray();
        Report($"cosine of shipped (float32 pictures, int8 texts) vs all float32: pictures {string.Join(' ', cos.Take(4).Select(c => c.ToString("F4")))}; texts {string.Join(' ', cos.Skip(4).Select(c => c.ToString("F4")))}");
        Report($"cosine of dml vs cpu (shipped models): min {cosDml.Min():F4}");
        Assert.All(cos.Take(4), c => Assert.True(c > 0.999f, "pictures, float32 on both sides: " + c));
        Assert.All(cos.Skip(4), c => Assert.True(c > 0.9f, "int8 text vs float32 text: " + c));
        Assert.All(cosDml, c => Assert.True(c > 0.99f, "dml vs cpu: " + c));
    }
}
