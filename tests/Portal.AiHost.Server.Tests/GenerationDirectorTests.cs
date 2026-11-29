using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>Four small video models with different abilities, for the director modes.</summary>
internal sealed class DirectorModels : IGenerationModelSource
{
    private readonly IReadOnlyList<GenerationModel> _video;

    public DirectorModels(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var name in new[] { "d.gguf", "t.gguf", "v.safetensors" })
        {
            File.WriteAllText(Path.Combine(folder, name), "model bytes of " + name);
        }

        GenerationModel Make(string id, CatalogueGeneration? g) => new(id, id, ModelKinds.Video, "wan",
        [
            new(GenerationFileRoles.Diffusion, Path.Combine(folder, "d.gguf"), 1400L << 20),
            new(GenerationFileRoles.T5xxl, Path.Combine(folder, "t.gguf"), 2L << 30),
            new(GenerationFileRoles.Vae, Path.Combine(folder, "v.safetensors"), 250L << 20),
        ], g is null ? null : new CatalogueEntry { Id = id, Family = "wan", Generation = g });

        _video =
        [
            Make("t2v", null),
            Make("i2v", new CatalogueGeneration { ImageToVideo = true }),
            Make("flf2v", new CatalogueGeneration { FirstLastFrame = true }),
            Make("vace", new CatalogueGeneration { ReferenceImages = 1 }),
        ];
    }

    public Task<IReadOnlyList<GenerationModel>> ListAsync(string kind, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<GenerationModel>>(kind == ModelKinds.Video ? _video : []);
}

/// <summary>Start and end pictures, extend and reference pictures of video jobs (docs/api-v1.md, "Video director modes").</summary>
public sealed class GenerationDirectorTests : IAsyncLifetime
{
    // A tiny PNG signature is all the checks read; the fake engine never decodes it.
    private static readonly string Png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);
    private static readonly string Jpg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);
    private static readonly string Webp = Convert.ToBase64String("RIFF....WEBPVP8 "u8.ToArray());

    private TestHost _host = null!;
    private FakeGenerationEngine _engine = null!;
    private FakeMediaTools _media = null!;
    private GenerationOutputFolder _output = null!;
    private GenerationService _service = null!;

    public async ValueTask InitializeAsync() => await StartAsync(new FakeMediaTools());

    private async Task StartAsync(FakeMediaTools media)
    {
        _media = media;
        _host = await TestHost.StartAsync(withModels: false);
        _engine = new FakeGenerationEngine();
        _output = new GenerationOutputFolder(Path.Combine(_host.RootPath, "generated"));
        _service = new GenerationService(new GenerationServiceOptions
        {
            Runtime = _host.Runtime,
            Scheduler = _host.Scheduler,
            Engine = _engine,
            Models = new DirectorModels(Path.Combine(_host.RootPath, "models")),
            Output = _output,
            Media = _media,
            CancelWait = TimeSpan.FromSeconds(5),
        });
        _service.MapRoutes(_host.Runtime.Pipeline);
    }

    public async ValueTask DisposeAsync()
    {
        _engine.Gate?.TrySetResult();
        await _service.DisposeAsync();
        await _host.DisposeAsync();
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string token, string json)
    {
        using var response = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.VideoJobs, token, json));
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private async Task<JsonElement> GetAsync(string token, string path)
    {
        using var response = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, path, token));
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private async Task<string> FinishedJobAsync(string token, string json)
    {
        var (status, job) = await PostAsync(token, json);
        Assert.True(status == HttpStatusCode.Accepted, job.ToString());
        var id = job.GetProperty("id").GetString()!;
        for (var i = 0; i < 300; i++)
        {
            job = await GetAsync(token, $"{Routes.VideoJobs}/{id}");
            if (job.GetProperty("state").GetString() == GenerationJobStates.Succeeded)
            {
                return id;
            }

            Assert.NotEqual(GenerationJobStates.Failed, job.GetProperty("state").GetString());
            await Task.Delay(25);
        }

        Assert.Fail("The job never finished: " + job);
        return id;
    }

    private async Task AssertRefusedAsync(string json, HttpStatusCode status, string code, string param)
    {
        var token = await _host.GetTokenAsync();
        var (got, body) = await PostAsync(token, json);
        Assert.Equal(status, got);
        Assert.Equal(code, body.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(param, body.GetProperty("error").GetProperty("param").GetString());
        Assert.Empty(_engine.Launches);
    }

    [Fact]
    public async Task TheModelListAndTheCapabilitiesReportWhatEachModelCanDo()
    {
        var token = await _host.GetTokenAsync();
        var list = await GetAsync(token, "/host/video/models");
        var byId = list.GetProperty("data").EnumerateArray().ToDictionary(m => m.GetProperty("id").GetString()!);
        string[] Features(string id) => [.. byId[id].GetProperty("features").EnumerateArray().Select(f => f.GetString()!)];
        Assert.Empty(Features("t2v"));
        Assert.Equal(["video.i2v", "video.extend"], Features("i2v"));
        Assert.Equal(["video.flf2v"], Features("flf2v"));
        Assert.Equal(["video.reference"], Features("vace"));
        Assert.Equal(0, byId["i2v"].GetProperty("max_reference_images").GetInt32());
        Assert.Equal(1, byId["vace"].GetProperty("max_reference_images").GetInt32());

        var caps = await GetAsync(token, Routes.Capabilities);
        var union = caps.GetProperty("generation").GetProperty("video_features").EnumerateArray().Select(f => f.GetString()!).Order().ToArray();
        Assert.Equal(["video.extend", "video.flf2v", "video.i2v", "video.reference"], union);
    }

    [Fact]
    public async Task WithoutFfmpegTheExtendFeatureIsNotOffered()
    {
        await _service.DisposeAsync();
        await _host.DisposeAsync();
        await StartAsync(new FakeMediaTools { Present = false });
        var token = await _host.GetTokenAsync();
        var list = await GetAsync(token, "/host/video/models");
        var i2v = list.GetProperty("data").EnumerateArray().Single(m => m.GetProperty("id").GetString() == "i2v");
        Assert.Equal("video.i2v", Assert.Single(i2v.GetProperty("features").EnumerateArray()).GetString());
        var caps = await GetAsync(token, Routes.Capabilities);
        Assert.DoesNotContain("video.extend", caps.GetProperty("generation").GetProperty("video_features").EnumerateArray().Select(f => f.GetString()));
    }

    [Fact]
    public async Task AStartAndAnEndPictureAreCopiedIntoTheJobFolderAndHandedToTheEngine()
    {
        _engine.Gate = new TaskCompletionSource();
        var token = await _host.GetTokenAsync();
        var (status, job) = await PostAsync(token, $$"""{ "model": "flf2v", "prompt": "a flower", "init_image": "{{Png}}", "end_image": "data:image/jpeg;base64,{{Jpg}}", "frames": 9 }""");
        Assert.Equal(HttpStatusCode.Accepted, status);
        for (var i = 0; i < 200 && _engine.Launches.IsEmpty; i++)
        {
            await Task.Delay(25);
        }

        var launch = Assert.Single(_engine.Launches);
        Assert.Equal("init.png", Path.GetFileName(launch.InitImagePath));
        Assert.Equal("end.jpg", Path.GetFileName(launch.EndImagePath));
        Assert.True(File.Exists(launch.InitImagePath));
        Assert.True(File.Exists(launch.EndImagePath));
        Assert.Equal(Path.GetDirectoryName(launch.InitImagePath), Path.GetDirectoryName(launch.EndImagePath));
        Assert.Empty(launch.ReferenceImagePaths);
        _engine.Gate.SetResult();
        await FinishedJobAsync(token, """{ "model": "t2v", "prompt": "x", "frames": 9 }"""); // Waits behind the first job.
        Assert.Empty(Directory.Exists(_output.WorkRoot) ? Directory.GetDirectories(_output.WorkRoot) : []);
        Assert.Equal(job.GetProperty("id").GetString(), (await GetAsync(token, Routes.VideoJobs)).GetProperty("data").EnumerateArray()
            .Select(j => j.GetProperty("id").GetString()).Last());
    }

    [Fact]
    public async Task AReferencePictureGoesToTheEngineAsTheOnlyPicture()
    {
        var token = await _host.GetTokenAsync();
        await FinishedJobAsync(token, $$"""{ "model": "vace", "prompt": "a fox", "reference_images": ["{{Png}}"], "frames": 9 }""");
        var launch = Assert.Single(_engine.Launches);
        Assert.Equal("ref0.png", Path.GetFileName(Assert.Single(launch.ReferenceImagePaths)));
        Assert.Null(launch.InitImagePath);
        Assert.Null(launch.EndImagePath);
    }

    [Theory]
    [InlineData("""{ "model": "i2v", "prompt": "x", "end_image": "PNG", "init_image": "PNG" }""", "unsupported_parameter", "end_image")]
    [InlineData("""{ "model": "flf2v", "prompt": "x", "init_image": "PNG" }""", "unsupported_parameter", "init_image")]
    [InlineData("""{ "model": "t2v", "prompt": "x", "init_image": "PNG" }""", "unsupported_parameter", "init_image")]
    [InlineData("""{ "model": "t2v", "prompt": "x", "reference_images": ["PNG"] }""", "unsupported_parameter", "reference_images")]
    [InlineData("""{ "model": "vace", "prompt": "x", "reference_images": ["PNG"], "init_image": "PNG" }""", "unsupported_parameter", "init_image")]
    [InlineData("""{ "model": "vace", "prompt": "x", "reference_images": ["PNG", "PNG"] }""", "invalid_request", "reference_images")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "reference_images": ["PNG","PNG","PNG","PNG","PNG"] }""", "invalid_request", "reference_images")]
    [InlineData("""{ "model": "flf2v", "prompt": "x", "end_image": "PNG" }""", "invalid_request", "end_image")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "extend_from": "gen_00000000000000000000000000000000", "init_image": "PNG" }""", "invalid_request", "extend_from")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "join_previous": false }""", "invalid_request", "join_previous")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "init_image": "" }""", "invalid_request", "init_image")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "init_image": "not base64!" }""", "invalid_request", "init_image")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "init_image": "WEBP" }""", "invalid_request", "init_image")]
    [InlineData("""{ "model": "flf2v", "prompt": "x", "init_image": "PNG", "end_image": "WEBP" }""", "invalid_request", "end_image")]
    [InlineData("""{ "model": "vace", "prompt": "x", "reference_images": ["WEBP"] }""", "invalid_request", "reference_images[0]")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "init_image": "upl_00000000000000000000000000000000" }""", "not_found", "init_image")]
    [InlineData("""{ "model": "t2v", "prompt": "x", "extend_from": "gen_00000000000000000000000000000000" }""", "unsupported_parameter", "extend_from")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "extend_from": "gen_00000000000000000000000000000000" }""", "not_found", "extend_from")]
    [InlineData("""{ "model": "i2v", "prompt": "x", "extend_from": "../etc/passwd" }""", "invalid_request", "extend_from")]
    public async Task AnInputTheModelCannotTakeIsRefusedBeforeTheJobIsQueued(string body, string code, string param)
    {
        var json = body.Replace("\"PNG\"", $"\"{Png}\"", StringComparison.Ordinal).Replace("\"WEBP\"", $"\"{Webp}\"", StringComparison.Ordinal);
        var status = code == "not_found" ? HttpStatusCode.NotFound : HttpStatusCode.BadRequest;
        await AssertRefusedAsync(json, status, code, param);
    }

    [Fact]
    public async Task ImageJobsRefuseTheVideoOnlyFields()
    {
        var token = await _host.GetTokenAsync();
        using var response = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.ImageJobs, token,
            $$"""{ "prompt": "x", "end_image": "{{Png}}" }"""));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("unsupported_parameter", body.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("end_image", body.GetProperty("error").GetProperty("param").GetString());
    }

    [Fact]
    public async Task ExtendTakesTheLastFrameAsTheStartPictureAdoptsTheSizeAndJoinsTheClips()
    {
        var token = await _host.GetTokenAsync();
        var first = await FinishedJobAsync(token, """{ "model": "i2v", "prompt": "a walk", "frames": 9 }""");
        var firstFile = Directory.GetFiles(_output.FinishedFolder(ModelKinds.Video)).Single();
        var before = File.ReadAllText(firstFile);

        var second = await FinishedJobAsync(token, $$"""{ "model": "i2v", "prompt": "she walks on", "extend_from": "{{first}}", "frames": 9 }""");
        var launch = _engine.Launches.Last();
        Assert.Equal("init.png", Path.GetFileName(launch.InitImagePath));
        Assert.Equal((640, 352), (launch.Width, launch.Height)); // 640x360 of the probe, rounded down to multiples of 16
        var plan = Assert.Single(_media.Joins);
        Assert.Equal(2, plan.Clips.Count);
        Assert.Equal(firstFile, plan.Clips[0]);
        Assert.Equal("output.avi", Path.GetFileName(plan.Clips[1]));
        Assert.Equal(MediaTransitions.Cut, Assert.Single(plan.Transitions).Kind);

        var job = await GetAsync(token, $"{Routes.VideoJobs}/{second}");
        Assert.Equal(first, job.GetProperty("extend_from").GetString());
        var result = job.GetProperty("result");
        Assert.True(result.GetProperty("joined").GetBoolean());
        Assert.Equal("video/mp4", result.GetProperty("content_type").GetString());
        Assert.Equal(2, Directory.GetFiles(_output.FinishedFolder(ModelKinds.Video)).Length);
        Assert.Equal(before, File.ReadAllText(firstFile)); // The extended clip is never changed.
        Assert.Empty(Directory.Exists(_output.WorkRoot) ? Directory.GetDirectories(_output.WorkRoot) : []);
    }

    [Fact]
    public async Task ExtendWithoutJoinKeepsOnlyTheNewPartAndAGivenSizeWins()
    {
        var token = await _host.GetTokenAsync();
        var first = await FinishedJobAsync(token, """{ "model": "i2v", "prompt": "a walk", "frames": 9 }""");
        var second = await FinishedJobAsync(token,
            $$"""{ "model": "i2v", "prompt": "on", "extend_from": "{{first}}", "join_previous": false, "width": 256, "height": 256, "frames": 9 }""");
        Assert.Empty(_media.Joins);
        Assert.Equal((256, 256), (_engine.Launches.Last().Width, _engine.Launches.Last().Height));
        var result = (await GetAsync(token, $"{Routes.VideoJobs}/{second}")).GetProperty("result");
        Assert.False(result.TryGetProperty("joined", out var joined) && joined.ValueKind != JsonValueKind.Null);
        Assert.Equal("video/x-msvideo", result.GetProperty("content_type").GetString());
    }

    [Fact]
    public async Task AFailedJoinKeepsTheNewPartAndSaysItWasNotJoined()
    {
        _media.FailJoin = true;
        var token = await _host.GetTokenAsync();
        var first = await FinishedJobAsync(token, """{ "model": "i2v", "prompt": "a walk", "frames": 9 }""");
        var second = await FinishedJobAsync(token, $$"""{ "model": "i2v", "prompt": "on", "extend_from": "{{first}}", "frames": 9 }""");
        var result = (await GetAsync(token, $"{Routes.VideoJobs}/{second}")).GetProperty("result");
        Assert.False(result.GetProperty("joined").GetBoolean());
        Assert.Equal("video/x-msvideo", result.GetProperty("content_type").GetString());
        Assert.Equal(2, Directory.GetFiles(_output.FinishedFolder(ModelKinds.Video)).Length);
    }

    [Fact]
    public async Task ExtendNeedsFfmpegAndAFinishedClipOfTheSameApp()
    {
        var token = await _host.GetTokenAsync();
        var (status, body) = await PostAsync(token, """{ "model": "i2v", "prompt": "x", "extend_from": "gen_ffffffffffffffffffffffffffffffff" }""");
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("not_found", body.GetProperty("error").GetProperty("code").GetString());

        await _service.DisposeAsync();
        await _host.DisposeAsync();
        await StartAsync(new FakeMediaTools { Present = false });
        token = await _host.GetTokenAsync();
        (status, body) = await PostAsync(token, """{ "model": "i2v", "prompt": "x", "extend_from": "gen_ffffffffffffffffffffffffffffffff" }""");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("engine_missing", body.GetProperty("error").GetProperty("code").GetString());
    }
}
