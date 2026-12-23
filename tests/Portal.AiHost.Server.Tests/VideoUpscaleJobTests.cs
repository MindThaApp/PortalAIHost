using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>A stand-in for the video upscale pipeline: leaves a marker in the job's run folder and writes the result.</summary>
internal sealed class FakeVideoUpscaler : IVideoUpscaler
{
    public string? BlockerNow { get; set; }
    public bool Hold { get; set; }
    public string? FailOnceWith { get; set; }
    public VideoClipInfo? Clip { get; set; } = new(10, 640, 360, 30);
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public List<(VideoUpscaleRun Run, bool MarkerFromEarlierRun)> Runs { get; } = [];

    public string? Blocker(string tier) => BlockerNow;

    public Task<VideoClipInfo?> ProbeAsync(string path, CancellationToken ct) => Task.FromResult(Clip);

    public async Task RunAsync(VideoUpscaleRun run, IProgress<VideoUpscaleProgressInfo>? progress, CancellationToken ct)
    {
        var marker = Path.Combine(run.JobDir, "segment-1.done");
        Runs.Add((run, File.Exists(marker)));
        Directory.CreateDirectory(run.JobDir);
        await File.WriteAllBytesAsync(marker, [1], ct);
        progress?.Report(new VideoUpscaleProgressInfo("upscaling", 1, 4, 30, 300));
        Started.TrySetResult();
        if (FailOnceWith is { } code)
        {
            FailOnceWith = null;
            throw new EngineException(code, "The engine stopped.");
        }

        if (Hold)
        {
            await Task.Delay(Timeout.Infinite, ct);
        }

        await File.WriteAllBytesAsync(run.OutputPath, [0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70], ct);
    }
}

/// <summary>Video upscale jobs: routes, pause and resume, cancel, and resuming after a Host restart (docs/api-v1.md).</summary>
public sealed class VideoUpscaleJobTests : IAsyncLifetime
{
    private const string VideoBody = """{ "prompt": "waves", "frames": 9 }""";

    private readonly string _jobsFolder = Path.Combine(Path.GetTempPath(), "aihost-vup-" + Guid.NewGuid().ToString("N"));
    private TestHost _host = null!;
    private FakeVideoUpscaler _upscaler = null!;
    private GenerationOutputFolder _output = null!;
    private GenerationService _service = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        _upscaler = new FakeVideoUpscaler();
        (_service, _output) = StartService(_host, _upscaler);
    }

    private (GenerationService Service, GenerationOutputFolder Output) StartService(TestHost host, FakeVideoUpscaler upscaler)
    {
        var output = new GenerationOutputFolder(Path.Combine(host.RootPath, "generated"));
        var service = new GenerationService(new GenerationServiceOptions
        {
            Runtime = host.Runtime,
            Scheduler = host.Scheduler,
            Engine = new FakeGenerationEngine(),
            Models = new FakeGenerationModels(Path.Combine(host.RootPath, "models")),
            Output = output,
            VideoUpscaler = upscaler,
            UpscaleJobsFolder = _jobsFolder,
            CancelWait = TimeSpan.FromSeconds(5),
        });
        service.MapRoutes(host.Runtime.Pipeline);
        return (service, output);
    }

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        await _host.DisposeAsync();
        if (Directory.Exists(_jobsFolder))
        {
            Directory.Delete(_jobsFolder, recursive: true); // This test's own temp folder.
        }
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(TestHost host, HttpMethod method, string path, string token, string? json = null)
    {
        using var response = await host.Http.SendAsync(host.Authed(method, path, token, json));
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 || response.Content.Headers.ContentType?.MediaType != "application/json"
            ? default
            : JsonDocument.Parse(text).RootElement.Clone());
    }

    private Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string token, string? json = null) =>
        SendAsync(_host, method, path, token, json);

    private static async Task<JsonElement> WaitAsync(TestHost host, string token, string id, string state)
    {
        JsonElement job = default;
        for (var i = 0; i < 400; i++)
        {
            (_, job) = await SendAsync(host, HttpMethod.Get, $"{Routes.VideoUpscales}/{id}", token);
            if (job.GetProperty("state").GetString() == state)
            {
                return job;
            }

            await Task.Delay(25);
        }

        Assert.Fail($"Upscale {id} never reached {state}: {job}");
        return job;
    }

    private static async Task<string> VideoJobAsync(TestHost host, string token)
    {
        var (status, job) = await SendAsync(host, HttpMethod.Post, Routes.VideoJobs, token, VideoBody);
        Assert.True(status == HttpStatusCode.Accepted, job.ToString());
        var id = job.GetProperty("id").GetString()!;
        for (var i = 0; i < 400; i++)
        {
            (_, job) = await SendAsync(host, HttpMethod.Get, $"{Routes.VideoJobs}/{id}", token);
            if (job.GetProperty("state").GetString() == GenerationJobStates.Succeeded)
            {
                return id;
            }

            await Task.Delay(25);
        }

        Assert.Fail("The video job never finished.");
        return id;
    }

    private static string Body(string id, string extra = "") => $$"""{ "source": { "job": "{{id}}" }{{extra}} }""";

    private static void AssertError(HttpStatusCode status, JsonElement body, HttpStatusCode expected, string code)
    {
        Assert.Equal(expected, status);
        Assert.Equal(code, body.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task AFinishedVideoIsUpscaledToANewFileAndTheInputIsKept()
    {
        var token = await _host.GetTokenAsync();
        var id = await VideoJobAsync(_host, token);
        var inputPath = Directory.GetFiles(_output.FinishedFolder(ModelKinds.Video)).Single();
        var before = await File.ReadAllBytesAsync(inputPath);

        var (_, caps) = await SendAsync(HttpMethod.Get, Routes.Capabilities, token);
        Assert.True(caps.GetProperty("generation").GetProperty("upscale").GetProperty("video").GetBoolean());
        Assert.Contains(EndpointNames.VideoUpscales, caps.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()));

        var (status, job) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, token, Body(id, """, "tier": "fast", "scale": 3, "audio": "none", "range": { "start_seconds": 1, "end_seconds": 5 } """));
        Assert.True(status == HttpStatusCode.Accepted, job.ToString());
        Assert.Equal("generation.upscale", job.GetProperty("object").GetString());
        Assert.Equal("video", job.GetProperty("kind").GetString());
        var upId = job.GetProperty("id").GetString()!;
        var done = await WaitAsync(_host, token, upId, GenerationJobStates.Succeeded);

        var run = Assert.Single(_upscaler.Runs).Run;
        Assert.Equal(("fast", 3, "none", 1.0, 5.0), (run.Tier, run.Scale, run.Audio, run.StartSeconds, run.EndSeconds));
        Assert.Equal(inputPath, run.InputPath);
        Assert.Equal(2, Directory.GetFiles(_output.FinishedFolder(ModelKinds.Video)).Length);
        Assert.Equal(before, await File.ReadAllBytesAsync(inputPath));
        Assert.EndsWith(".mp4", done.GetProperty("result").GetProperty("file_name").GetString());
        var runDir = Path.Combine(_jobsFolder, upId, "run");
        for (var i = 0; i < 80 && Directory.Exists(runDir); i++)
        {
            await Task.Delay(25);
        }

        Assert.False(Directory.Exists(runDir)); // The segments go once the result exists.

        using var download = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, done.GetProperty("result").GetProperty("url").GetString()!, token));
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        var (_, list) = await SendAsync(HttpMethod.Get, Routes.VideoUpscales, token);
        Assert.Single(list.GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task BadRequestsAreRefusedWithTheDocumentedCodes()
    {
        var owner = await _host.GetTokenAsync();
        var other = await _host.GetTokenAsync("com.example.other");
        var id = await VideoJobAsync(_host, owner);

        var (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, Body(id, """, "tier": "best" """));
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter);
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, Body(id, """, "target_height": 100 """));
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter);
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, Body(id, """, "scale": 5 """));
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter);
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, """{ "source": {} }""");
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest);
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, other, Body(id));
        AssertError(s, b, HttpStatusCode.NotFound, ErrorCodes.NotFound);

        _upscaler.Clip = new VideoClipInfo(10, 640, 360, 240);
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, Body(id));
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter);
        _upscaler.Clip = new VideoClipInfo(10, 640, 2160, 30);
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, Body(id, """, "scale": 4 """));
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter);
        _upscaler.Clip = null;
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, Body(id));
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest);

        _upscaler.Clip = new VideoClipInfo(10, 640, 360, 30);
        _upscaler.BlockerNow = "no_model";
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, Body(id));
        AssertError(s, b, HttpStatusCode.NotFound, ErrorCodes.ModelNotInstalled);
        _upscaler.BlockerNow = "no_engine";
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, owner, Body(id));
        AssertError(s, b, HttpStatusCode.ServiceUnavailable, ErrorCodes.EngineMissing);

        _upscaler.BlockerNow = null;
        (s, b) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales + "/estimate", owner, Body(id, """, "scale": 2 """));
        Assert.Equal(HttpStatusCode.OK, s);
        Assert.Equal(300, b.GetProperty("frames").GetInt64());
        Assert.True(b.GetProperty("seconds_total").GetDouble() > 0);
        Assert.Empty(Directory.Exists(_jobsFolder) ? Directory.GetDirectories(_jobsFolder) : []); // An estimate queues nothing.
    }

    [Fact]
    public async Task AnEngineStopPausesTheJobAndResumeFinishesIt()
    {
        var token = await _host.GetTokenAsync();
        var id = await VideoJobAsync(_host, token);
        _upscaler.FailOnceWith = ErrorCodes.EngineError;
        var (_, job) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, token, Body(id));
        var upId = job.GetProperty("id").GetString()!;
        var paused = await WaitAsync(_host, token, upId, GenerationJobStates.Paused);
        Assert.Equal(ErrorCodes.EngineError, paused.GetProperty("paused_reason").GetString());

        var (s, b) = await SendAsync(HttpMethod.Post, $"{Routes.VideoUpscales}/{id}/resume", token, "{}");
        Assert.True(s == HttpStatusCode.NotFound, b.ToString());
        (s, b) = await SendAsync(HttpMethod.Post, $"{Routes.VideoUpscales}/{upId}/resume", token, "{}");
        Assert.Equal(HttpStatusCode.Accepted, s);
        await WaitAsync(_host, token, upId, GenerationJobStates.Succeeded);
        Assert.Equal(2, _upscaler.Runs.Count);
        Assert.True(_upscaler.Runs[1].MarkerFromEarlierRun); // Same run folder: the pipeline continues from what is there.

        (s, b) = await SendAsync(HttpMethod.Post, $"{Routes.VideoUpscales}/{upId}/resume", token, "{}");
        AssertError(s, b, HttpStatusCode.Conflict, ErrorCodes.NotPaused);
    }

    [Fact]
    public async Task CancelEndsARunningJobAndRemovesItsFolder()
    {
        var token = await _host.GetTokenAsync();
        var id = await VideoJobAsync(_host, token);
        _upscaler.Hold = true;
        var (_, job) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, token, Body(id));
        var upId = job.GetProperty("id").GetString()!;
        await _upscaler.Started.Task;
        Assert.True(Directory.Exists(Path.Combine(_jobsFolder, upId, "run")));

        var (status, cancelled) = await SendAsync(HttpMethod.Delete, $"{Routes.VideoUpscales}/{upId}", token);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(GenerationJobStates.Cancelled, cancelled.GetProperty("state").GetString());
        Assert.False(Directory.Exists(Path.Combine(_jobsFolder, upId)));
        Assert.Single(Directory.GetFiles(_output.FinishedFolder(ModelKinds.Video))); // Only the source clip.
    }

    [Fact]
    public async Task AJobThatWasRunningWhenTheHostStoppedResumesAtTheNextStart()
    {
        var token = await _host.GetTokenAsync();
        var id = await VideoJobAsync(_host, token);
        _upscaler.Hold = true;
        var (_, job) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, token, Body(id));
        var upId = job.GetProperty("id").GetString()!;
        await _upscaler.Started.Task;

        await _service.DisposeAsync(); // The Host quits mid-job.
        var record = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_jobsFolder, upId, "job.json"))).RootElement;
        Assert.Equal(GenerationJobStates.Running, record.GetProperty("state").GetString());
        Assert.True(File.Exists(Path.Combine(_jobsFolder, upId, "run", "segment-1.done")));

        await using var host2 = await TestHost.StartAsync(withModels: false);
        var upscaler2 = new FakeVideoUpscaler();
        var (service2, _) = StartService(host2, upscaler2);
        try
        {
            var token2 = await host2.GetTokenAsync();
            var done = await WaitAsync(host2, token2, upId, GenerationJobStates.Succeeded);
            var again = Assert.Single(upscaler2.Runs);
            Assert.True(again.MarkerFromEarlierRun);
            Assert.Equal(upId, Path.GetFileName(Path.GetDirectoryName(again.Run.JobDir)));
            Assert.EndsWith(".mp4", done.GetProperty("result").GetProperty("file_name").GetString());
        }
        finally
        {
            await service2.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("""{"version":1,"tier":"\uD800"}""")]
    [InlineData("""{"version":1,"\uD800":"x"}""")]
    [InlineData("""{"version":"one"}""")]
    [InlineData("""{"version":1,"version":1}""")]
    public async Task ADamagedJobRecordIsSkippedAndDoesNotStopTheStart(string json)
    {
        var token = await _host.GetTokenAsync();
        var id = await VideoJobAsync(_host, token);
        _upscaler.FailOnceWith = ErrorCodes.EngineError;
        var (_, job) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, token, Body(id));
        var upId = job.GetProperty("id").GetString()!;
        await WaitAsync(_host, token, upId, GenerationJobStates.Paused);
        await _service.DisposeAsync();
        var record = Path.Combine(_jobsFolder, upId, "job.json");
        await File.WriteAllTextAsync(record, json);

        await using var host2 = await TestHost.StartAsync(withModels: false);
        var (service2, _) = StartService(host2, new FakeVideoUpscaler());
        try
        {
            var (status, _) = await SendAsync(host2, HttpMethod.Get, $"{Routes.VideoUpscales}/{upId}", await host2.GetTokenAsync());
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.Equal(json, await File.ReadAllTextAsync(record));
        }
        finally
        {
            await service2.DisposeAsync();
        }
    }

    [Fact]
    public async Task APausedJobStaysPausedAfterARestartAndCanBeCancelled()
    {
        var token = await _host.GetTokenAsync();
        var id = await VideoJobAsync(_host, token);
        _upscaler.FailOnceWith = ErrorCodes.EngineError;
        var (_, job) = await SendAsync(HttpMethod.Post, Routes.VideoUpscales, token, Body(id));
        var upId = job.GetProperty("id").GetString()!;
        await WaitAsync(_host, token, upId, GenerationJobStates.Paused);
        await _service.DisposeAsync();

        await using var host2 = await TestHost.StartAsync(withModels: false);
        var upscaler2 = new FakeVideoUpscaler();
        var (service2, _) = StartService(host2, upscaler2);
        try
        {
            var token2 = await host2.GetTokenAsync();
            var (_, still) = await SendAsync(host2, HttpMethod.Get, $"{Routes.VideoUpscales}/{upId}", token2);
            Assert.Equal(GenerationJobStates.Paused, still.GetProperty("state").GetString());
            Assert.Empty(upscaler2.Runs);

            var (status, cancelled) = await SendAsync(host2, HttpMethod.Delete, $"{Routes.VideoUpscales}/{upId}", token2);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(GenerationJobStates.Cancelled, cancelled.GetProperty("state").GetString());
            Assert.False(Directory.Exists(Path.Combine(_jobsFolder, upId)));
        }
        finally
        {
            await service2.DisposeAsync();
        }
    }
}
