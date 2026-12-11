using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Voice;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

internal static class DashboardHookAsserts
{
    public static List<DashboardModelDay> Rows(DashboardStore store, string kind)
    {
        var today = store.Today();
        return store.ReadDays(today, today).SelectMany(d => d.Models).Where(m => m.Kind == kind).ToList();
    }

    public static DashboardModelDay One(DashboardStore store, string kind) => Assert.Single(Rows(store, kind));

    /// <summary>All text in the dashboard folder after a flush.</summary>
    public static string AllStatsText(DashboardStore store)
    {
        store.Flush();
        return string.Concat(Directory.EnumerateFiles(store.Folder, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
    }
}

internal sealed class ThrowingUpscaleHelper : IUpscaleHelper
{
    public bool EnginePresent => true;

    public Task UpscaleAsync(string modelPath, string input, string outputPath, int scale, string device,
        Action<double> progress, CancellationToken ct) =>
        throw new EngineException(ErrorCodes.EngineError, "The upscaler stopped.");
}

/// <summary>Image jobs and upscale jobs reach the dashboard through a real <see cref="DashboardStore"/> (docs/design/dashboard-core.md).</summary>
public sealed class DashboardGenerationHookTests : IAsyncLifetime
{
    private const string Prompt = "SECRET-PROMPT-lighthouse-9f3a at dusk";
    private static readonly string ImageBody = $$"""{ "prompt": "{{Prompt}}", "width": 512, "height": 512, "steps": 4, "seed": 42 }""";

    private TestHost _host = null!;
    private DashboardStore _store = null!;
    private FakeGenerationEngine _engine = null!;
    private FakeUpscaleHelper _helper = null!;
    private FakeVideoUpscaler _videoUpscaler = null!;
    private GenerationService _service = null!;
    private UploadService _uploads = null!;
    private IUpscaleHelper _activeHelper = null!;
    private string _token = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        _store = new DashboardStore(Path.Combine(_host.RootPath, "dash"));
        _engine = new FakeGenerationEngine();
        _helper = new FakeUpscaleHelper();
        _activeHelper = _helper;
        _videoUpscaler = new FakeVideoUpscaler();
        var modelFolder = Path.Combine(_host.RootPath, "models", "upscale");
        Directory.CreateDirectory(modelFolder);
        await File.WriteAllBytesAsync(Path.Combine(modelFolder, "x4.onnx"), [1, 2, 3]);
        _uploads = new UploadService(new UploadServiceOptions { Folder = Path.Combine(_host.RootPath, "uploads"), SweepInterval = TimeSpan.Zero });
        _uploads.MapRoutes(_host.Runtime.Pipeline);
        _service = new GenerationService(new GenerationServiceOptions
        {
            Runtime = _host.Runtime,
            Scheduler = _host.Scheduler,
            Engine = _engine,
            Models = new FakeGenerationModels(Path.Combine(_host.RootPath, "models")),
            Output = new GenerationOutputFolder(Path.Combine(_host.RootPath, "generated")),
            Uploads = _uploads,
            Upscaler = new Switch(this),
            UpscaleModelFolder = modelFolder,
            VideoUpscaler = _videoUpscaler,
            UpscaleJobsFolder = Path.Combine(_host.RootPath, "upscale-jobs"),
            Dashboard = _store,
            CancelWait = TimeSpan.FromSeconds(5),
        });
        _service.MapRoutes(_host.Runtime.Pipeline);
        _token = await _host.GetTokenAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        _uploads.Dispose();
        _store.Dispose();
        await _host.DisposeAsync();
    }

    private sealed class Switch(DashboardGenerationHookTests owner) : IUpscaleHelper
    {
        public bool EnginePresent => true;

        public Task UpscaleAsync(string modelPath, string input, string outputPath, int scale, string device,
            Action<double> progress, CancellationToken ct) =>
            owner._activeHelper.UpscaleAsync(modelPath, input, outputPath, scale, device, progress, ct);
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string? json = null)
    {
        using var response = await _host.Http.SendAsync(_host.Authed(method, path, _token, json));
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 || response.Content.Headers.ContentType?.MediaType != "application/json"
            ? default
            : JsonDocument.Parse(text).RootElement.Clone());
    }

    private async Task<string> StartAsync(string route, string body)
    {
        var (status, job) = await SendAsync(HttpMethod.Post, route, body);
        Assert.True(status == HttpStatusCode.Accepted, job.ToString());
        return job.GetProperty("id").GetString()!;
    }

    private async Task WaitForAsync(string root, string id, params string[] states)
    {
        JsonElement job = default;
        for (var i = 0; i < 400; i++)
        {
            (_, job) = await SendAsync(HttpMethod.Get, $"{root}/{id}");
            if (states.Contains(job.GetProperty("state").GetString()))
            {
                return;
            }

            await Task.Delay(25);
        }

        Assert.Fail($"Job {id} never reached {string.Join("/", states)}: {job}");
    }

    private async Task<string> FinishedImageAsync()
    {
        var id = await StartAsync(Routes.ImageJobs, ImageBody);
        await WaitForAsync(Routes.ImageJobs, id, GenerationJobStates.Succeeded);
        return id;
    }

    [Fact]
    public async Task A_succeeded_image_job_counts_one_request_its_steps_and_one_image()
    {
        await FinishedImageAsync();

        var row = DashboardHookAsserts.One(_store, ModelKinds.Image);
        Assert.Equal("sd15", row.ModelId);
        Assert.Equal(1, row.Requests);
        Assert.Equal(1, row.ImagesCompleted);
        Assert.Equal(4, row.StepsDone);
        Assert.Equal(1, row.RenderJobs);
        Assert.Equal(0, row.RequestErrors);
    }

    [Fact]
    public async Task A_failed_image_job_counts_an_error_with_its_code_and_no_finished_image()
    {
        _engine.FailWith = ErrorCodes.EngineError;
        var id = await StartAsync(Routes.ImageJobs, ImageBody);
        await WaitForAsync(Routes.ImageJobs, id, GenerationJobStates.Failed);

        var row = DashboardHookAsserts.One(_store, ModelKinds.Image);
        Assert.Equal(1, row.RequestErrors);
        Assert.Equal(1, row.ErrorCodes[ErrorCodes.EngineError]);
        Assert.Equal(0, row.ImagesCompleted);
        Assert.Equal(0, row.Requests);
    }

    [Fact]
    public async Task A_prompt_used_in_a_job_never_appears_in_the_stats_files()
    {
        await FinishedImageAsync();
        _engine.FailWith = ErrorCodes.EngineError;
        var failed = await StartAsync(Routes.ImageJobs, ImageBody);
        await WaitForAsync(Routes.ImageJobs, failed, GenerationJobStates.Failed);

        var text = DashboardHookAsserts.AllStatsText(_store);
        Assert.NotEmpty(text);
        Assert.DoesNotContain("SECRET-PROMPT", text);
        Assert.DoesNotContain("lighthouse", text);
        Assert.DoesNotContain(_host.RootPath, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_succeeded_image_upscale_counts_one_job_and_one_image_under_the_model_name_only()
    {
        var id = await FinishedImageAsync();
        var up = await StartAsync(Routes.ImageUpscales, $$"""{ "source": { "job": "{{id}}" } }""");
        await WaitForAsync(Routes.ImageUpscales, up, GenerationJobStates.Succeeded);

        var row = DashboardHookAsserts.One(_store, "upscale");
        Assert.Equal("x4", row.ModelId);
        Assert.Equal(1, row.Requests);
        Assert.Equal(1, row.ImagesCompleted);
        Assert.Equal(1, row.RenderJobs);
        Assert.Equal(0, row.RequestErrors);
        Assert.DoesNotContain(_host.RootPath, DashboardHookAsserts.AllStatsText(_store), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_failed_image_upscale_counts_an_error_only()
    {
        var id = await FinishedImageAsync();
        _activeHelper = new ThrowingUpscaleHelper();
        var up = await StartAsync(Routes.ImageUpscales, $$"""{ "source": { "job": "{{id}}" } }""");
        await WaitForAsync(Routes.ImageUpscales, up, GenerationJobStates.Failed);

        var row = DashboardHookAsserts.One(_store, "upscale");
        Assert.Equal(0, row.Requests);
        Assert.Equal(1, row.RequestErrors);
        Assert.Equal(1, row.ErrorCodes[ErrorCodes.EngineError]);
    }

    private async Task<string> FinishedVideoAsync()
    {
        var id = await StartAsync(Routes.VideoJobs, """{ "prompt": "waves", "frames": 9 }""");
        await WaitForAsync(Routes.VideoJobs, id, GenerationJobStates.Succeeded);
        return id;
    }

    [Fact]
    public async Task A_succeeded_video_upscale_counts_one_job_under_its_tier()
    {
        var id = await FinishedVideoAsync();
        var up = await StartAsync(Routes.VideoUpscales, $$"""{ "source": { "job": "{{id}}" }, "tier": "fast" }""");
        await WaitForAsync(Routes.VideoUpscales, up, GenerationJobStates.Succeeded);

        var row = DashboardHookAsserts.One(_store, "upscale");
        Assert.Equal("video-fast", row.ModelId);
        Assert.Equal(1, row.Requests);
        Assert.Equal(1, row.RenderJobs);
        Assert.Equal(0, row.RequestErrors);
    }

    [Fact]
    public async Task A_failed_video_upscale_counts_an_error_code()
    {
        var id = await FinishedVideoAsync();
        _videoUpscaler.FailOnceWith = ErrorCodes.EngineError;
        var up = await StartAsync(Routes.VideoUpscales, $$"""{ "source": { "job": "{{id}}" } }""");
        await WaitForAsync(Routes.VideoUpscales, up, GenerationJobStates.Paused, GenerationJobStates.Failed);

        var row = DashboardHookAsserts.One(_store, "upscale");
        Assert.Equal("video-balanced", row.ModelId);
        Assert.Equal(0, row.Requests);
        Assert.Equal(1, row.ErrorCodes[ErrorCodes.EngineError]);
    }
}

/// <summary>Speech jobs and transcriptions reach the dashboard (kind, model id, wall time, audio seconds, error code only).</summary>
public sealed class DashboardVoiceHookTests : IAsyncLifetime
{
    private readonly TestRoot _root = new();
    private readonly FakeSpeechEngine _engine = new();
    private TestHost _host = null!;
    private DashboardStore _store = null!;
    private string _token = null!;

    public async ValueTask InitializeAsync()
    {
        var voice = new VoiceService(new VoiceServiceOptions
        {
            VoicesDirectory = Path.Combine(_root.Path, "voices"),
            OutputDirectory = Path.Combine(_root.Path, "out"),
        }, _engine);
        _store = new DashboardStore(Path.Combine(_root.Path, "dash"));
        voice.Dashboard = _store;
        _host = await TestHost.StartAsync(voice: voice);
        _token = await _host.GetTokenAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _store.Dispose();
        _root.Dispose();
    }

    private static byte[] Tone(double seconds)
    {
        var n = (int)(seconds * 24000);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + n * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(24000);
        w.Write(48000);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(n * 2);
        for (var i = 0; i < n; i++)
        {
            w.Write((short)(Math.Sin(i * 0.05) * 6000));
        }

        return ms.ToArray();
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string? json = null)
    {
        using var req = _host.Authed(method, path, _token, json);
        using var resp = await _host.Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        return (resp.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private async Task WaitForSpeechAsync(string text, string status)
    {
        var (_, created) = await SendAsync(HttpMethod.Post, Routes.SpeechJobs, $$"""{ "builtin_voice": "af_heart", "text": "{{text}}" }""");
        var id = created.GetProperty("id").GetString()!;
        for (var i = 0; i < 200; i++)
        {
            var (_, job) = await SendAsync(HttpMethod.Get, $"{Routes.SpeechJobs}/{id}");
            if (job.GetProperty("status").GetString() == status)
            {
                return;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException();
    }

    [Fact]
    public async Task A_completed_speech_job_records_the_audio_seconds_without_its_text()
    {
        await WaitForSpeechAsync("Private sentence about Anna.", "completed");

        var row = DashboardHookAsserts.One(_store, "speech");
        Assert.Equal("portal-voice", row.ModelId);
        Assert.Equal(1, row.Requests);
        Assert.InRange(row.AudioSecondsTotal, 0.05, 1.0); // the fake reads 0.1 s per chunk
        Assert.Equal(0, row.RequestErrors);
        Assert.DoesNotContain("Anna", DashboardHookAsserts.AllStatsText(_store));
    }

    [Fact]
    public async Task A_failed_speech_job_records_an_error_code_only()
    {
        await WaitForSpeechAsync("Please FAIL here.", "failed");

        var row = DashboardHookAsserts.One(_store, "speech");
        Assert.Equal(0, row.Requests);
        Assert.Equal(1, row.ErrorCodes[ErrorCodes.EngineError]);
        Assert.DoesNotContain("FAIL here", DashboardHookAsserts.AllStatsText(_store));
    }

    [Fact]
    public async Task A_transcription_records_the_recording_length_but_not_the_text()
    {
        var json = $$"""{ "audio_base64": "{{Convert.ToBase64String(Tone(2))}}", "language": "en" }""";
        var (status, body) = await SendAsync(HttpMethod.Post, Routes.AudioTranscriptions, json);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("hello from the fake", body.GetProperty("text").GetString());

        var row = DashboardHookAsserts.One(_store, "transcription");
        Assert.Equal("portal-voice", row.ModelId);
        Assert.Equal(1, row.Requests);
        Assert.Equal(2.0, row.AudioSecondsTotal, 1);
        Assert.DoesNotContain("hello from the fake", DashboardHookAsserts.AllStatsText(_store));
    }

    [Fact]
    public async Task A_refused_transcription_records_an_error_code()
    {
        var notAudio = $$"""{ "audio_base64": "{{Convert.ToBase64String("hello, not audio"u8.ToArray())}}" }""";
        var (status, _) = await SendAsync(HttpMethod.Post, Routes.AudioTranscriptions, notAudio);
        Assert.Equal(HttpStatusCode.BadRequest, status);

        var row = DashboardHookAsserts.One(_store, "transcription");
        Assert.Equal(0, row.Requests);
        Assert.Equal(1, row.ErrorCodes[ErrorCodes.UnsupportedAudio]);
    }
}

/// <summary>Embeddings and rerank requests reach the dashboard through the runtime's dashboard collector.</summary>
public sealed class DashboardEmbeddingHookTests : IAsyncLifetime
{
    private TestHost _host = null!;
    private DashboardStore _store = null!;
    private string _token = null!;

    public async ValueTask InitializeAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "aihost-dash-" + Guid.NewGuid().ToString("N"));
        _store = new DashboardStore(root);
        var settings = new HostSettings { Llama = new LlamaFeatureSettings() };
        _host = await TestHost.StartAsync(settings: settings, dashboard: new DashboardCollector(_store),
            llamaCapabilities: () => new LlamaEngineFeatureCapabilities { Probed = true, Embeddings = true, Rerank = true, EmbeddingsAndRerank = true });
        _token = await _host.GetTokenAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        var folder = _store.Folder;
        _store.Dispose();
        if (Directory.Exists(folder) && Path.GetFileName(folder) == DashboardStore.FolderName)
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true); // This test's own temp folder.
        }
    }

    private async Task<HttpStatusCode> PostAsync(string route, string json)
    {
        using var resp = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, route, _token, json));
        return resp.StatusCode;
    }

    [Fact]
    public async Task An_embeddings_request_counts_the_prompt_tokens_without_the_input_text()
    {
        Assert.Equal(HttpStatusCode.OK, await PostAsync(Routes.Embeddings, """{ "input": ["alpha beta gamma", "delta"] }"""));

        var row = DashboardHookAsserts.One(_store, "embedding");
        Assert.Equal("embed-small-q8", row.ModelId);
        Assert.Equal(1, row.Requests);
        Assert.Equal(4, row.PromptTokens);
        Assert.Equal(0, row.CompletionTokens);
        Assert.Equal(0, row.RequestErrors);
        Assert.DoesNotContain("alpha", DashboardHookAsserts.AllStatsText(_store));
    }

    [Fact]
    public async Task A_rerank_request_is_its_own_kind()
    {
        var body = """{ "query": "vulkan memory", "documents": ["cooking recipe", "vulkan memory guide"] }""";
        Assert.Equal(HttpStatusCode.OK, await PostAsync(Routes.Rerank, body));

        var row = DashboardHookAsserts.One(_store, "rerank");
        Assert.Equal("embed-small-q8", row.ModelId);
        Assert.Equal(1, row.Requests);
        Assert.True(row.PromptTokens > 0);
        Assert.Empty(DashboardHookAsserts.Rows(_store, "embedding"));
        Assert.DoesNotContain("cooking", DashboardHookAsserts.AllStatsText(_store));
    }

    [Fact]
    public async Task A_failing_embeddings_request_counts_an_error_code()
    {
        _host.Embed.Options.FailLoadWithCode = ErrorCodes.InsufficientMemory;
        _host.Embed.SimulateCrash();
        var status = await PostAsync(Routes.Embeddings, """{ "input": ["alpha"] }""");
        Assert.NotEqual(HttpStatusCode.OK, status);

        var row = DashboardHookAsserts.One(_store, "embedding");
        Assert.Equal(1, row.RequestErrors);
        Assert.Equal(1, row.ErrorCodes.Values.Sum());
        Assert.Equal(0, row.PromptTokens);
    }
}
