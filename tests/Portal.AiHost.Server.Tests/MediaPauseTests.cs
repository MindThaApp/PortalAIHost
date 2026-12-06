using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>A pause the test switches by hand (the hysteresis itself is tested on <see cref="GamingPause"/>).</summary>
internal sealed class ManualPause : IMediaPause
{
    private readonly Lock _lock = new();
    private TaskCompletionSource _clear = Done();

    public bool IsPaused { get; private set; }

    public event Action? Changed;

    public Task WaitUntilClearAsync(CancellationToken ct)
    {
        Task t;
        lock (_lock)
        {
            t = _clear.Task;
        }

        return t.IsCompleted ? Task.CompletedTask : t.WaitAsync(ct);
    }

    public void Set(bool paused)
    {
        lock (_lock)
        {
            if (IsPaused == paused)
            {
                return;
            }

            IsPaused = paused;
            if (paused)
            {
                _clear = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            else
            {
                _clear.TrySetResult();
            }
        }

        Changed?.Invoke();
    }

    private static TaskCompletionSource Done()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult();
        return tcs;
    }
}

/// <summary>A pipeline that finishes one segment per permit, so a test decides where a pause lands.</summary>
internal sealed class SegmentedUpscaler : IVideoUpscaler
{
    public int Total { get; init; } = 3;
    public int Finished { get; private set; }
    public int RunCount { get; private set; }
    public SemaphoreSlim Permits { get; } = new(0);

    public string? Blocker(string tier) => null;

    public Task<VideoClipInfo?> ProbeAsync(string path, CancellationToken ct) => Task.FromResult<VideoClipInfo?>(new(10, 640, 360, 30));

    public async Task RunAsync(VideoUpscaleRun run, IProgress<VideoUpscaleProgressInfo>? progress, CancellationToken ct)
    {
        RunCount++;
        Directory.CreateDirectory(run.JobDir);
        progress?.Report(new VideoUpscaleProgressInfo("upscaling", Finished, Total, Finished * 10, Total * 10));
        while (Finished < Total)
        {
            await Permits.WaitAsync(ct);
            Finished++;
            await File.WriteAllBytesAsync(Path.Combine(run.JobDir, $"segment-{Finished}.done"), [1], CancellationToken.None);
            progress?.Report(new VideoUpscaleProgressInfo("upscaling", Finished, Total, Finished * 10, Total * 10));
        }

        await File.WriteAllBytesAsync(run.OutputPath, [0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70], ct);
    }
}

/// <summary>
/// The setting pause_media_jobs_while_gaming at the job level: queued video jobs wait, a running video upscale stops at the
/// end of its current segment, both continue when the game ends, and nothing else (images, chat) is ever held.
/// </summary>
public sealed class MediaPauseTests : IAsyncLifetime
{
    private const string VideoBody = """{ "prompt": "waves", "frames": 9 }""";
    private const string ImageBody = """{ "prompt": "a cat" }""";

    private readonly string _jobsFolder = Path.Combine(Path.GetTempPath(), "aihost-mpause-" + Guid.NewGuid().ToString("N"));
    private readonly ManualPause _pause = new();
    private TestHost _host = null!;
    private SegmentedUpscaler _upscaler = null!;
    private GenerationService _service = null!;
    private string _token = "";

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        _upscaler = new SegmentedUpscaler();
        _service = StartService(_host, _upscaler, _pause);
        _token = await _host.GetTokenAsync();
    }

    private GenerationService StartService(TestHost host, IVideoUpscaler upscaler, IMediaPause? pause)
    {
        var service = new GenerationService(new GenerationServiceOptions
        {
            Runtime = host.Runtime,
            Scheduler = host.Scheduler,
            Engine = new FakeGenerationEngine(),
            Models = new FakeGenerationModels(Path.Combine(host.RootPath, "models")),
            Output = new GenerationOutputFolder(Path.Combine(host.RootPath, "generated")),
            VideoUpscaler = upscaler,
            UpscaleJobsFolder = _jobsFolder,
            MediaPause = pause,
            CancelWait = TimeSpan.FromSeconds(5),
        });
        service.MapRoutes(host.Runtime.Pipeline);
        return service;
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

    private async Task<JsonElement> GetAsync(string route, string id) => (await SendAsync(_host, HttpMethod.Get, $"{route}/{id}", _token)).Body;

    private static async Task<JsonElement> WaitAsync(Func<Task<JsonElement>> read, Func<JsonElement, bool> done, string what)
    {
        JsonElement job = default;
        for (var i = 0; i < 400; i++)
        {
            job = await read();
            if (done(job))
            {
                return job;
            }

            await Task.Delay(25);
        }

        Assert.Fail($"Never reached {what}: {job}");
        return job;
    }

    private Task<JsonElement> WaitStateAsync(string route, string id, string state) =>
        WaitAsync(() => GetAsync(route, id), j => j.GetProperty("state").GetString() == state, state);

    private async Task<string> PostAsync(string route, string body)
    {
        var (status, job) = await SendAsync(_host, HttpMethod.Post, route, _token, body);
        Assert.True(status == HttpStatusCode.Accepted, job.ToString());
        return job.GetProperty("id").GetString()!;
    }

    private async Task<string> FinishedVideoAsync()
    {
        var id = await PostAsync(Routes.VideoJobs, VideoBody);
        await WaitStateAsync(Routes.VideoJobs, id, GenerationJobStates.Succeeded);
        return id;
    }

    private static string UpscaleBody(string id) => $$"""{ "source": { "job": "{{id}}" } }""";

    [Fact]
    public async Task AQueuedVideoJobDoesNotStartWhileAGameRunsAndStartsWhenItEnds()
    {
        _pause.Set(true);
        var id = await PostAsync(Routes.VideoJobs, VideoBody);
        var held = await WaitAsync(() => GetAsync(Routes.VideoJobs, id), j => j.TryGetProperty("paused_reason", out _), "the hold reason");
        Assert.Equal(GenerationJobStates.Queued, held.GetProperty("state").GetString());
        Assert.Equal("paused_for_game", held.GetProperty("paused_reason").GetString());

        await Task.Delay(300);
        Assert.Equal(GenerationJobStates.Queued, (await GetAsync(Routes.VideoJobs, id)).GetProperty("state").GetString());

        _pause.Set(false);
        var done = await WaitStateAsync(Routes.VideoJobs, id, GenerationJobStates.Succeeded);
        Assert.False(done.TryGetProperty("paused_reason", out _));
    }

    [Fact]
    public async Task ImageJobsAreNeverHeld()
    {
        _pause.Set(true);
        var id = await PostAsync(Routes.ImageJobs, ImageBody);
        var done = await WaitStateAsync(Routes.ImageJobs, id, GenerationJobStates.Succeeded);
        Assert.False(done.TryGetProperty("paused_reason", out _));
    }

    [Fact]
    public async Task WithoutAPauseNothingIsHeld()
    {
        await _service.DisposeAsync();
        _service = StartService(_host, _upscaler, pause: null);
        var id = await FinishedVideoAsync();
        Assert.False((await GetAsync(Routes.VideoJobs, id)).TryGetProperty("paused_reason", out _));
    }

    [Fact]
    public async Task AnUpscaleThatHasNotStartedWaitsPausedForTheGame()
    {
        var source = await FinishedVideoAsync();
        _pause.Set(true);
        var id = await PostAsync(Routes.VideoUpscales, UpscaleBody(source));
        var paused = await WaitStateAsync(Routes.VideoUpscales, id, GenerationJobStates.Paused);
        Assert.Equal("paused_for_game", paused.GetProperty("paused_reason").GetString());
        Assert.Equal(0, _upscaler.RunCount);

        _pause.Set(false);
        _upscaler.Permits.Release(3);
        await WaitStateAsync(Routes.VideoUpscales, id, GenerationJobStates.Succeeded);
        Assert.Equal(1, _upscaler.RunCount);
    }

    [Fact]
    public async Task ARunningUpscaleStopsAtTheEndOfItsSegmentAndContinuesFromThere()
    {
        var source = await FinishedVideoAsync();
        var id = await PostAsync(Routes.VideoUpscales, UpscaleBody(source));
        _upscaler.Permits.Release(); // Segment 1 finishes with no game about.
        await WaitAsync(() => GetAsync(Routes.VideoUpscales, id),
            j => j.TryGetProperty("segments_done", out var d) && d.GetInt32() == 1, "segment 1");

        _pause.Set(true);
        await Task.Delay(200);
        Assert.Equal(GenerationJobStates.Running, (await GetAsync(Routes.VideoUpscales, id)).GetProperty("state").GetString()); // Not stopped mid-segment.

        _upscaler.Permits.Release(); // Segment 2 finishes: the run stops there.
        var paused = await WaitStateAsync(Routes.VideoUpscales, id, GenerationJobStates.Paused);
        Assert.Equal("paused_for_game", paused.GetProperty("paused_reason").GetString());
        Assert.Equal(2, paused.GetProperty("segments_done").GetInt32());
        Assert.Equal(2, _upscaler.Finished);
        Assert.True(File.Exists(Path.Combine(_jobsFolder, id, "run", "segment-2.done"))); // The finished segments stay.

        _pause.Set(false);
        _upscaler.Permits.Release();
        var done = await WaitStateAsync(Routes.VideoUpscales, id, GenerationJobStates.Succeeded);
        Assert.Equal(2, _upscaler.RunCount); // The same job, a second run, nothing started over.
        Assert.Equal(3, _upscaler.Finished);
        Assert.EndsWith(".mp4", done.GetProperty("result").GetProperty("file_name").GetString());
    }

    [Fact]
    public async Task EndingTheGameBeforeASegmentFinishesLetsTheRunGoOn()
    {
        var source = await FinishedVideoAsync();
        var id = await PostAsync(Routes.VideoUpscales, UpscaleBody(source));
        _pause.Set(true);
        _pause.Set(false); // A short game: no segment finished in between.
        _upscaler.Permits.Release(3);
        await WaitStateAsync(Routes.VideoUpscales, id, GenerationJobStates.Succeeded);
        Assert.Equal(1, _upscaler.RunCount);
    }

    [Fact]
    public async Task APausedJobCanStillBeCancelledAndIsNotRestartedByTheGameEnding()
    {
        var source = await FinishedVideoAsync();
        _pause.Set(true);
        var id = await PostAsync(Routes.VideoUpscales, UpscaleBody(source));
        await WaitStateAsync(Routes.VideoUpscales, id, GenerationJobStates.Paused);

        var (status, cancelled) = await SendAsync(_host, HttpMethod.Delete, $"{Routes.VideoUpscales}/{id}", _token);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(GenerationJobStates.Cancelled, cancelled.GetProperty("state").GetString());

        _pause.Set(false);
        await Task.Delay(300);
        Assert.Equal(GenerationJobStates.Cancelled, (await GetAsync(Routes.VideoUpscales, id)).GetProperty("state").GetString());
        Assert.Equal(0, _upscaler.RunCount);
    }

    [Fact]
    public async Task AHostRestartWhilePausedForTheGameContinuesTheJobAtTheNextStart()
    {
        var source = await FinishedVideoAsync();
        var id = await PostAsync(Routes.VideoUpscales, UpscaleBody(source));
        _upscaler.Permits.Release();
        await WaitAsync(() => GetAsync(Routes.VideoUpscales, id), j => j.TryGetProperty("segments_done", out var d) && d.GetInt32() == 1, "segment 1");
        _pause.Set(true);
        _upscaler.Permits.Release();
        await WaitStateAsync(Routes.VideoUpscales, id, GenerationJobStates.Paused);

        await _service.DisposeAsync(); // The Host quits while the job waits for the game to end.
        var record = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_jobsFolder, id, "job.json"))).RootElement;
        Assert.Equal(GenerationJobStates.Paused, record.GetProperty("state").GetString());
        Assert.True(File.Exists(Path.Combine(_jobsFolder, id, "run", "segment-2.done")));

        await using var host2 = await TestHost.StartAsync(withModels: false);
        var upscaler2 = new SegmentedUpscaler { Total = 1 };
        upscaler2.Permits.Release();
        var service2 = StartService(host2, upscaler2, pause: null);
        try
        {
            var token2 = await host2.GetTokenAsync();
            var done = await WaitAsync(async () => (await SendAsync(host2, HttpMethod.Get, $"{Routes.VideoUpscales}/{id}", token2)).Body,
                j => j.GetProperty("state").GetString() == GenerationJobStates.Succeeded, "succeeded after the restart");
            Assert.Equal(1, upscaler2.RunCount);
            Assert.EndsWith(".mp4", done.GetProperty("result").GetProperty("file_name").GetString());
        }
        finally
        {
            await service2.DisposeAsync();
        }
    }
}

/// <summary>The window learns about music and stems through the control status; apps keep the status they had.</summary>
public sealed class MusicForWindowTests
{
    [Fact]
    public async Task OnlyTheWindowSectionCarriesMusicAndStems()
    {
        await using var host = await TestHost.StartAsync(withModels: false);
        host.Runtime.MusicInfo = () => new MusicAvailability(
            new MusicCapability { Available = false, Detail = GenerationDetailStates.NoModel },
            new MusicCapability { Available = false, Detail = GenerationDetailStates.NoModel });

        var forApps = host.Runtime.BuildStatus(null).Generation;
        Assert.Null(forApps?.Music);

        var forWindow = host.Runtime.WithMusicForWindow(new GenerationAvailability());
        Assert.Equal(GenerationDetailStates.NoModel, forWindow?.Music?.Detail);
        Assert.Equal(GenerationDetailStates.NoModel, forWindow?.Stems?.Detail);
    }
}
