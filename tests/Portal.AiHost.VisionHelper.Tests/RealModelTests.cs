using System.Diagnostics;
using Portal.AiHost.Contracts;
using Portal.AiHost.Engine;
using Portal.AiHost.Engine.Vision;
using HelperClient = Portal.AiHost.Engine.Vision.VisionHelper;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>
/// The real helper exe with the real YuNet and SFace models on the CPU. Skipped unless both models are in %TEMP%\vis
/// (they are read in place, never written). The ffmpeg parts also need an ffmpeg build in an engine\ffmpeg folder above
/// the test folder.
/// </summary>
public sealed class RealModelTests : IAsyncLifetime
{
    private static readonly string Vis = Path.Combine(Path.GetTempPath(), "vis");
    private readonly string _work = Path.Combine(Path.GetTempPath(), "portal-vision-real-" + Guid.NewGuid().ToString("N"));
    private HelperClient? _helper;

    private static bool ModelsPresent => VisionModelRegistry.BuiltIn.Where(b => b.Task != VisionTasks.Embed).All(b => File.Exists(Path.Combine(Vis, b.File)));

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_work);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_helper is not null)
        {
            await _helper.DisposeAsync();
        }

        if (_work.Contains("portal-vision-real-", StringComparison.Ordinal) && Directory.Exists(_work))
        {
            Directory.Delete(_work, recursive: true); // Only this test's own folder.
        }
    }

    private (VisionModelRegistry Registry, HelperClient Helper) Real()
    {
        Assert.SkipUnless(ModelsPresent, "The face models are not in %TEMP%\\vis.");
        var exe = Path.Combine(AppContext.BaseDirectory, "portal-vision.exe");
        Assert.True(File.Exists(exe), "portal-vision.exe is next to the test assembly");
        _helper = new HelperClient(exe, device: "cpu");
        return (new VisionModelRegistry(Vis, null), _helper);
    }

    private static string? FfmpegExe()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var exe = Path.Combine(d.FullName, "engine", "ffmpeg", "ffmpeg.exe");
            if (File.Exists(exe) && File.Exists(Path.Combine(d.FullName, "engine", "ffmpeg", "ffprobe.exe")))
            {
                return exe;
            }
        }

        return null;
    }

    private static DecodedPicture Picture(RgbImage img) => new(img, img.Width, img.Height);

    [Fact]
    public async Task Blank_and_noise_pictures_give_no_crash_and_no_faces_on_a_blank_one()
    {
        var (reg, helper) = Real();
        var models = reg.List();
        var det = models.Single(m => m.Id == VisionModelRegistry.DetectorId);
        var face = models.Single(m => m.Id == VisionModelRegistry.DefaultFaceId);
        reg.Verify(det);
        reg.Verify(face);
        var pipeline = new FacePipeline(helper);

        var grey = RgbImage.Create(800, 600);
        Array.Fill(grey.Rgb, (byte)128);
        Assert.Empty(await pipeline.RunAsync(Picture(grey), det, face, CancellationToken.None));

        var noise = RgbImage.Create(1280, 720);
        new Random(1).NextBytes(noise.Rgb);
        var found = await pipeline.RunAsync(Picture(noise), det, face, CancellationToken.None);
        Assert.All(found, f => Assert.Equal(128 * 4, Convert.FromBase64String(f.Embedding).Length));
    }

    [Fact]
    public async Task Sface_gives_a_stable_128_value_embedding()
    {
        var (reg, helper) = Real();
        var face = reg.List().Single(m => m.Id == VisionModelRegistry.DefaultFaceId);
        var io = await helper.LoadAsync(FacePipeline.FaceSlot, face.Path, CancellationToken.None);
        Assert.Equal([1, 3, 112, 112], io.Inputs[0].Shape);
        var crop = RgbImage.Create(112, 112);
        new Random(3).NextBytes(crop.Rgb);
        var input = new VisionTensor(io.Inputs[0].Name, [1, 3, 112, 112], FaceAlign.ToSFaceInput(crop));
        var a = FaceVectors.L2Normalise((await helper.RunAsync(FacePipeline.FaceSlot, [input], CancellationToken.None))[0].Data);
        var b = FaceVectors.L2Normalise((await helper.RunAsync(FacePipeline.FaceSlot, [input], CancellationToken.None))[0].Data);
        Assert.Equal(128, a.Length);
        Assert.Equal(1.0, Math.Sqrt(a.Sum(x => (double)x * x)), 4);
        Assert.Equal(a, b);
    }

    [Fact]
    public async Task The_analyser_decodes_with_ffmpeg_and_applies_the_exif_orientation_once()
    {
        var (reg, helper) = Real();
        var ffmpegExe = FfmpegExe();
        Assert.SkipWhen(ffmpegExe is null, "No engine\\ffmpeg above the test folder.");
        var ffmpeg = new FfmpegRunner(new FfmpegRunnerOptions { ExePath = ffmpegExe! });

        // 64 x 32: left half red, right half blue. Saved as JPEG, then given EXIF orientation 6 (turn right to stand up).
        var img = RgbImage.Create(64, 32);
        for (var y = 0; y < 32; y++)
        {
            for (var x = 0; x < 64; x++)
            {
                img.Rgb[(y * 64 + x) * 3 + (x < 32 ? 0 : 2)] = 255;
            }
        }

        var png = Path.Combine(_work, "in.png");
        await File.WriteAllBytesAsync(png, PictureTests.Png(img));
        var jpg = Path.Combine(_work, "plain.jpg");
        var psi = new ProcessStartInfo(ffmpegExe!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-n", "-i", png, "-q:v", "2", jpg })
        {
            psi.ArgumentList.Add(a);
        }

        using (var p = Process.Start(psi)!)
        {
            await p.WaitForExitAsync();
            Assert.Equal(0, p.ExitCode);
        }

        var plain = await File.ReadAllBytesAsync(jpg);
        var app1 = new List<byte> { 0xFF, 0xE1 };
        var tiff = PictureTests.Tiff(6, little: false);
        var len = 2 + 6 + tiff.Length;
        app1.AddRange([(byte)(len >> 8), (byte)len]);
        app1.AddRange("Exif\0\0"u8.ToArray());
        app1.AddRange(tiff);
        var rotated = Path.Combine(_work, "rotated.jpg");
        await File.WriteAllBytesAsync(rotated, [.. plain[..2], .. app1, .. plain[2..]]);

        var decoder = new FfmpegPictureDecoder(ffmpeg);
        var pic = await decoder.DecodeAsync(rotated, 1280, CancellationToken.None);
        Assert.Equal((32, 64, 32, 64), (pic.Image.Width, pic.Image.Height, pic.SourceWidth, pic.SourceHeight));
        var top = (8 * 32 + 16) * 3;
        var bottom = (56 * 32 + 16) * 3;
        Assert.True(pic.Image.Rgb[top] > 200 && pic.Image.Rgb[top + 2] < 60, "the red half is on top");
        Assert.True(pic.Image.Rgb[bottom + 2] > 200 && pic.Image.Rgb[bottom] < 60, "the blue half is at the bottom");

        using var analyser = new FaceAnalyser(new FaceAnalyserOptions
        {
            Models = reg,
            Decoder = decoder,
            Runner = helper,
            StopRunner = helper.Stop,
            IdleUnload = TimeSpan.Zero,
        });
        Assert.Null(analyser.Blocker);
        var result = await analyser.AnalyseAsync(rotated, null, CancellationToken.None);
        Assert.Equal((32, 64), (result.Width, result.Height));
        Assert.Empty(result.Faces);
        Assert.Equal(("sface-2021dec", 128), (result.Model.Id, result.Model.Dim));

        var broken = Path.Combine(_work, "broken.jpg");
        await File.WriteAllBytesAsync(broken, plain[..20]); // A JPEG start with no frame header.
        var e = await Assert.ThrowsAsync<Portal.AiHost.Core.Abstractions.ApiException>(() => analyser.AnalyseAsync(broken, null, CancellationToken.None));
        Assert.Equal("decode_failed", e.Code);
    }
}
