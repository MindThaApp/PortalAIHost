using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Backends.A1111;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Runtime;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class A1111BackendTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "pah-a1111-" + Guid.NewGuid().ToString("N"));

    public A1111BackendTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Theory]
    [InlineData("http://127.0.0.1:7860", true)]
    [InlineData("http://[::1]:7860", true)]
    [InlineData("http://localhost:7860", true)]
    [InlineData("http://192.168.1.50:7860", true)]
    [InlineData("http://10.0.0.12:7860", true)]
    [InlineData("http://172.16.5.4:7860", true)]
    [InlineData("http://8.8.8.8:7860", false)]
    [InlineData("https://127.0.0.1:7860", false)]
    [InlineData("http://127.0.0.1:41890", false)]
    [InlineData("http://127.0.0.1:7860/sdapi/v1/sd-models", false)]
    [InlineData("http://127.0.0.1:7860?foo=1", false)]
    public void Guard_AllowsLoopbackAndLanOnly(string url, bool expectedValid)
    {
        var parsed = A1111Guard.Parse(url, out _);
        Assert.Equal(expectedValid, parsed is not null);
    }

    [Fact]
    public async Task TestConnection_ListsModels_AndHandlesOfflineAndInvalidResponses()
    {
        using var server = new FakeA1111Server();
        var store = new A1111Store(_tempDir);
        using var backend = new A1111Backend(store, new A1111BackendOptions
        {
            HealthCheckInterval = TimeSpan.Zero,
            PollInterval = TimeSpan.FromMilliseconds(20),
            TestTimeout = TimeSpan.FromSeconds(15),
        });

        await backend.SaveConfigAsync(new A1111SaveCommand { Enabled = true, Url = server.Origin }, CancellationToken.None);

        var ok = await backend.TestConnectionAsync(null, CancellationToken.None);
        Assert.True(ok.Reachable);
        Assert.Equal(BackendStatuses.Running, ok.Status);
        Assert.Equal(2, ok.ModelCount);
        Assert.Equal("a1111/sd_xl_base_1.0", ok.Models[0].EngineId);
        Assert.Equal("sd_xl_base_1.0.safetensors [31e35c80fc]", ok.Models[0].Title);
        Assert.Equal("a1111/v1-5-pruned-emaonly", ok.Models[1].EngineId);

        server.Mode = FakeA1111Server.ResponseMode.HttpError;
        var httpErr = await backend.TestConnectionAsync(null, CancellationToken.None);
        Assert.False(httpErr.Reachable);
        Assert.Equal(BackendStatuses.Error, httpErr.Status);
        Assert.Equal("http_error", httpErr.ErrorCode);

        server.Mode = FakeA1111Server.ResponseMode.InvalidJson;
        var invalidJson = await backend.TestConnectionAsync(null, CancellationToken.None);
        Assert.False(invalidJson.Reachable);
        Assert.Equal(BackendStatuses.Error, invalidJson.Status);
        Assert.Equal("invalid_response", invalidJson.ErrorCode);

        server.Dispose();
        var offline = await backend.TestConnectionAsync(null, CancellationToken.None);
        Assert.False(offline.Reachable);
        Assert.Equal(BackendStatuses.NotRunning, offline.Status);
        Assert.Equal("offline", offline.ErrorCode);
    }

    [Fact]
    public async Task RunGeneration_Txt2Img_Img2Img_AndProgressPolling()
    {
        using var server = new FakeA1111Server { GenerationDelayMs = 120 };
        var store = new A1111Store(_tempDir);
        using var backend = new A1111Backend(store, new A1111BackendOptions
        {
            HealthCheckInterval = TimeSpan.Zero,
            PollInterval = TimeSpan.FromMilliseconds(20),
            TestTimeout = TimeSpan.FromSeconds(15),
        });

        await backend.SaveConfigAsync(new A1111SaveCommand { Enabled = true, Url = server.Origin }, CancellationToken.None);
        var model = await backend.ResolveModelForJobAsync("a1111/sd_xl_base_1.0", CancellationToken.None);

        var progressReports = new List<GenerationProgress>();
        var txtProgress = new SyncProgress<GenerationProgress>(p => progressReports.Add(p));

        var txtOut = await backend.RunGenerationAsync(
            model, "a serene fjord", "blurry", 42, 1024, 768, 12, 7.5,
            "euler_a", null, null, null, txtProgress, CancellationToken.None);

        Assert.Equal(".png", txtOut.Extension);
        Assert.Equal(FakeA1111Server.TinyPng, txtOut.Bytes);
        Assert.Equal("/sdapi/v1/txt2img", server.LastEndpoint);
        Assert.Equal("a serene fjord", server.LastPrompt);
        Assert.Equal("blurry", server.LastNegativePrompt);
        Assert.Equal(42, server.LastSeed);
        Assert.Equal(1024, server.LastWidth);
        Assert.Equal(768, server.LastHeight);
        Assert.Equal(12, server.LastSteps);
        Assert.Equal("sd_xl_base_1.0.safetensors [31e35c80fc]", server.LastCheckpointOverride);
        Assert.True(server.ProgressPollCount >= 1);
        Assert.Contains(progressReports, p => p.Stage == GenerationStages.Sampling && p.Fraction > 0 && p.Step > 0);

        var initPath = Path.Combine(_tempDir, "init.png");
        var maskPath = Path.Combine(_tempDir, "mask.png");
        await File.WriteAllBytesAsync(initPath, FakeA1111Server.TinyPng);
        await File.WriteAllBytesAsync(maskPath, FakeA1111Server.TinyMaskPng);

        var imgOut = await backend.RunGenerationAsync(
            model, "repaint sky", "dark", 99, 512, 512, 10, 6.0,
            null, 0.45, initPath, maskPath, null, CancellationToken.None);

        Assert.Equal(".png", imgOut.Extension);
        Assert.Equal(FakeA1111Server.TinyPng, imgOut.Bytes);
        Assert.Equal("/sdapi/v1/img2img", server.LastEndpoint);
        Assert.Equal(Convert.ToBase64String(FakeA1111Server.TinyPng), server.LastInitImageBase64);
        Assert.Equal(Convert.ToBase64String(FakeA1111Server.TinyMaskPng), server.LastMaskBase64);
        Assert.Equal(0.45, server.LastDenoisingStrength!.Value, 3);
    }

    [Fact]
    public async Task RunGeneration_CancellationIsCleanAndInterrupts()
    {
        using var server = new FakeA1111Server { GenerationDelayMs = 2000 };
        var store = new A1111Store(_tempDir);
        using var backend = new A1111Backend(store, new A1111BackendOptions
        {
            HealthCheckInterval = TimeSpan.Zero,
            PollInterval = TimeSpan.FromMilliseconds(20),
        });

        await backend.SaveConfigAsync(new A1111SaveCommand { Enabled = true, Url = server.Origin }, CancellationToken.None);
        var model = await backend.ResolveModelForJobAsync("a1111/sd_xl_base_1.0", CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backend.RunGenerationAsync(
            model, "cancel me", null, 1, 512, 512, 10, 7.0,
            null, null, null, null, null, cts.Token));
        Assert.True(server.InterruptCalled);
    }

    [Fact]
    public async Task GenerationService_ExposesA1111Engines_SavesUniqueNewFiles_AndSupportsFallback()
    {
        using var server = new FakeA1111Server();
        var store = new A1111Store(_tempDir);
        using var backend = new A1111Backend(store, new A1111BackendOptions
        {
            HealthCheckInterval = TimeSpan.Zero,
            PollInterval = TimeSpan.FromMilliseconds(20),
            CacheFor = TimeSpan.Zero,
            ConnectTimeout = TimeSpan.FromMilliseconds(250),
            TestTimeout = TimeSpan.FromMilliseconds(500),
        });
        await backend.SaveConfigAsync(new A1111SaveCommand { Enabled = true, Url = server.Origin }, CancellationToken.None);

        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Portal.AiHost.Core.Auth.ClientRegistry(
                new Portal.AiHost.Core.Auth.ClientRegistryOptions { DataDirectory = _tempDir },
                new StubKeyProtector()),
            Scheduler = new Portal.AiHost.Core.Scheduling.FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor>(),
            Hardware = new FakeHardware(),
        });

        var fallbackEnabled = false;
        var outputFolder = new GenerationOutputFolder(Path.Combine(_tempDir, "generated"));
        var localEngine = new StubLocalEngine();
        var localModels = new StubLocalModels();
        await using var gen = new GenerationService(new GenerationServiceOptions
        {
            Runtime = runtime,
            Scheduler = new Portal.AiHost.Core.Scheduling.FairScheduler(),
            Engine = localEngine,
            Models = localModels,
            Output = outputFolder,
            A1111 = backend,
            FallbackToLocal = () => fallbackEnabled,
        });

        var models = await gen.ListModelsAsync(ModelKinds.Image, CancellationToken.None);
        Assert.Contains(models.Data, m => m.Id == "a1111/sd_xl_base_1.0" && m.DisplayName == "sd_xl_base_1.0" && m.Runnable);
        Assert.Contains(models.Data, m => m.Id == "a1111/v1-5-pruned-emaonly" && m.Runnable);

        var owner = ("media-studio", ClientPrincipal.LocalDevice);
        var job1 = await gen.CreateAsync(ModelKinds.Image, owner, new GenerationJobRequest
        {
            Model = "a1111/sd_xl_base_1.0",
            Prompt = "sunset over mountains",
            Width = 512,
            Height = 512,
            Steps = 10,
            Seed = 7,
        }, CancellationToken.None);

        var job2 = await gen.CreateAsync(ModelKinds.Image, owner, new GenerationJobRequest
        {
            Model = "a1111/sd_xl_base_1.0",
            Prompt = "sunset over mountains",
            Width = 512,
            Height = 512,
            Steps = 10,
            Seed = 7,
        }, CancellationToken.None);

        var done1 = await WaitForFinalAsync(gen, owner, job1.Id);
        var done2 = await WaitForFinalAsync(gen, owner, job2.Id);

        Assert.Equal(GenerationJobStates.Succeeded, done1.State);
        Assert.Equal(GenerationJobStates.Succeeded, done2.State);
        Assert.NotNull(done1.Result);
        Assert.NotNull(done2.Result);
        Assert.NotEqual(done1.Result!.FileName, done2.Result!.FileName);
        var imageFiles = Directory.GetFiles(outputFolder.FinishedFolder(ModelKinds.Image));
        Assert.Equal(2, imageFiles.Length);

        // Take A1111 server offline -> fail fast when FallbackToLocal is false, fall back to local when true.
        server.Dispose();

        var err = await Assert.ThrowsAsync<ApiException>(() => gen.CreateAsync(ModelKinds.Image, owner, new GenerationJobRequest
        {
            Model = "a1111/sd_xl_base_1.0",
            Prompt = "offline check",
        }, CancellationToken.None));
        Assert.Equal(ErrorCodes.BackendUnavailable, err.Code);

        fallbackEnabled = true;
        var fallbackJob = await gen.CreateAsync(ModelKinds.Image, owner, new GenerationJobRequest
        {
            Model = "a1111/sd_xl_base_1.0",
            Prompt = "fallback to local",
        }, CancellationToken.None);
        var fallbackDone = await WaitForFinalAsync(gen, owner, fallbackJob.Id);
        Assert.Equal(GenerationJobStates.Succeeded, fallbackDone.State);
        Assert.True(localEngine.RanCount >= 1);
    }

    [Fact]
    public async Task ExplicitA1111Model_OnVideoJob_DoesNotFallbackToLocalVideoModel()
    {
        var outputFolder = new GenerationOutputFolder(Path.Combine(_tempDir, "generated-video"));
        var localEngine = new StubAllKindsEngine();
        var localModels = new StubVideoAndImageModels();
        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Portal.AiHost.Core.Auth.ClientRegistry(
                new Portal.AiHost.Core.Auth.ClientRegistryOptions { DataDirectory = _tempDir },
                new StubKeyProtector()),
            Scheduler = new Portal.AiHost.Core.Scheduling.FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor>(),
            Hardware = new FakeHardware(),
        });
        await using var gen = new GenerationService(new GenerationServiceOptions
        {
            Runtime = runtime,
            Scheduler = new Portal.AiHost.Core.Scheduling.FairScheduler(),
            Engine = localEngine,
            Models = localModels,
            Output = outputFolder,
            FallbackToLocal = () => false,
        });

        var owner = ("media-studio", ClientPrincipal.LocalDevice);
        var err = await Assert.ThrowsAsync<ApiException>(() => gen.CreateAsync(ModelKinds.Video, owner, new GenerationJobRequest
        {
            Model = "a1111/sd_xl_base_1.0",
            Prompt = "should not run local video model",
        }, CancellationToken.None));
        Assert.Equal(ErrorCodes.ModelNotInstalled, err.Code);
        Assert.Equal(0, localEngine.RanCount);
    }

    private sealed class StubAllKindsEngine : IGenerationEngine
    {
        public int RanCount { get; private set; }
        public GenerationEngineCheck Check() => new(true, false, null);
        public bool SupportsFamily(string family, string kind) => true;
        public async Task RunAsync(GenerationLaunch launch, IProgress<GenerationProgress>? progress, CancellationToken ct)
        {
            RanCount++;
            progress?.Report(new GenerationProgress(GenerationStages.Sampling, launch.Steps, launch.Steps, 1));
            await File.WriteAllBytesAsync(launch.OutputPath, FakeA1111Server.TinyPng, ct);
        }
    }

    private sealed class StubVideoAndImageModels : IGenerationModelSource
    {
        public Task<IReadOnlyList<GenerationModel>> ListAsync(string kind, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<GenerationModel>>(kind switch
            {
                ModelKinds.Image => [new("sdxl-local", "SDXL Local", kind, GenerationFamilies.Sdxl,
                    [new(GenerationFileRoles.Model, "sdxl.safetensors", 1_000_000)])],
                ModelKinds.Video => [new("wan-1.3b", "Wan 1.3B", kind, GenerationFamilies.Wan,
                    [new(GenerationFileRoles.Diffusion, "wan.gguf", 1_000_000)])],
                _ => [],
            });
    }

    private static async Task<GenerationJob> WaitForFinalAsync(GenerationService gen, (string AppId, string DeviceId) owner, string id)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var job = gen.Get(ModelKinds.Image, owner, id);
            if (GenerationJobStates.IsFinal(job.State))
            {
                return job;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("Generation job did not finish in time.");
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class StubLocalEngine : IGenerationEngine
    {
        public int RanCount { get; private set; }
        public GenerationEngineCheck Check() => new(true, false, null);
        public bool SupportsFamily(string family, string kind) => kind == ModelKinds.Image;
        public async Task RunAsync(GenerationLaunch launch, IProgress<GenerationProgress>? progress, CancellationToken ct)
        {
            RanCount++;
            progress?.Report(new GenerationProgress(GenerationStages.Sampling, launch.Steps, launch.Steps, 1));
            await File.WriteAllBytesAsync(launch.OutputPath, FakeA1111Server.TinyPng, ct);
        }
    }

    private sealed class StubLocalModels : IGenerationModelSource
    {
        private static readonly IReadOnlyList<GenerationModel> List =
        [
            new GenerationModel("sdxl-local", "SDXL Local", ModelKinds.Image, GenerationFamilies.Sdxl,
                [new GenerationComponent(GenerationFileRoles.Model, "sdxl.safetensors", 1_000_000)]),
        ];

        public Task<IReadOnlyList<GenerationModel>> ListAsync(string kind, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<GenerationModel>>(kind == ModelKinds.Image ? List : []);
    }

    private sealed class StubKeyProtector : Portal.AiHost.Core.Auth.IHostKeyProtector
    {
        public byte[] Protect(byte[] plaintext) => plaintext;
        public byte[] Unprotect(byte[] protectedData) => protectedData;
    }

    private sealed class FakeHardware : IHardwareProbe
    {
        public bool IsOnBattery => false;
        public MemorySnapshot GetMemory() => new(32L << 30, 24L << 30, []);
        public Task<HardwareProfile> ProbeAsync(CancellationToken ct) =>
            Task.FromResult(new HardwareProfile("windows", "x64", 8, 32L << 30, [], [], "test"));
    }

    private sealed class FakeA1111Server : IDisposable
    {
        public enum ResponseMode { Normal, HttpError, InvalidJson }

        public static readonly byte[] TinyPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
        public static readonly byte[] TinyMaskPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02, 0x03, 0x04];
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private int _disposed;

        public string Origin { get; }
        public ResponseMode Mode { get; set; } = ResponseMode.Normal;
        public int GenerationDelayMs { get; set; }
        public string? LastEndpoint { get; private set; }
        public string? LastPrompt { get; private set; }
        public string? LastNegativePrompt { get; private set; }
        public long LastSeed { get; private set; }
        public int LastWidth { get; private set; }
        public int LastHeight { get; private set; }
        public int LastSteps { get; private set; }
        public string? LastCheckpointOverride { get; private set; }
        public string? LastInitImageBase64 { get; private set; }
        public string? LastMaskBase64 { get; private set; }
        public double? LastDenoisingStrength { get; private set; }
        public int ProgressPollCount { get; private set; }
        public bool InterruptCalled { get; private set; }

        public FakeA1111Server()
        {
            var port = FreePort();
            Origin = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(Origin + "/");
            _listener.Start();
            _loop = Task.Run(ServeAsync);
        }

        private async Task ServeAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync().ConfigureAwait(false);
                }
                catch
                {
                    break;
                }

                _ = Task.Run(() => HandleAsync(ctx));
            }
        }

        private async Task HandleAsync(HttpListenerContext ctx)
        {
            try
            {
                var path = ctx.Request.Url?.AbsolutePath ?? "/";
                if (ctx.Request.HttpMethod == "GET" && path == "/sdapi/v1/sd-models")
                {
                    if (Mode == ResponseMode.HttpError)
                    {
                        ctx.Response.StatusCode = 500;
                        ctx.Response.Close();
                        return;
                    }

                    if (Mode == ResponseMode.InvalidJson)
                    {
                        await WriteTextAsync(ctx, "not-json");
                        return;
                    }

                    await WriteJsonAsync(ctx, """
                    [
                      { "title": "sd_xl_base_1.0.safetensors [31e35c80fc]", "model_name": "sd_xl_base_1.0" },
                      { "title": "v1-5-pruned-emaonly.safetensors [6ce0161689]", "model_name": "v1-5-pruned-emaonly" }
                    ]
                    """);
                }
                else if (ctx.Request.HttpMethod == "POST" && (path == "/sdapi/v1/txt2img" || path == "/sdapi/v1/img2img"))
                {
                    LastEndpoint = path;
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    var body = await reader.ReadToEndAsync();
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    LastPrompt = root.GetProperty("prompt").GetString();
                    LastNegativePrompt = root.GetProperty("negative_prompt").GetString();
                    LastSeed = root.GetProperty("seed").GetInt64();
                    LastWidth = root.GetProperty("width").GetInt32();
                    LastHeight = root.GetProperty("height").GetInt32();
                    LastSteps = root.GetProperty("steps").GetInt32();
                    LastCheckpointOverride = root.GetProperty("override_settings").GetProperty("sd_model_checkpoint").GetString();
                    if (path == "/sdapi/v1/img2img")
                    {
                        LastInitImageBase64 = root.GetProperty("init_images")[0].GetString();
                        LastDenoisingStrength = root.GetProperty("denoising_strength").GetDouble();
                        LastMaskBase64 = root.TryGetProperty("mask", out var maskEl) ? maskEl.GetString() : null;
                    }

                    if (GenerationDelayMs > 0)
                    {
                        await Task.Delay(GenerationDelayMs, _cts.Token);
                    }

                    var b64 = Convert.ToBase64String(TinyPng);
                    await WriteJsonAsync(ctx, $$"""{ "images": ["{{b64}}"], "info": "{}" }""");
                }
                else if (ctx.Request.HttpMethod == "GET" && path == "/sdapi/v1/progress")
                {
                    ProgressPollCount++;
                    await WriteJsonAsync(ctx, """
                    {
                      "progress": 0.5,
                      "eta_relative": 1.0,
                      "state": { "sampling_step": 6, "sampling_steps": 12 }
                    }
                    """);
                }
                else if (ctx.Request.HttpMethod == "POST" && path == "/sdapi/v1/interrupt")
                {
                    InterruptCalled = true;
                    await WriteJsonAsync(ctx, "{}");
                }
                else
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                }
            }
            catch
            {
                try { ctx.Response.Close(); } catch { }
            }
        }

        private static async Task WriteJsonAsync(HttpListenerContext ctx, string json)
        {
            ctx.Response.ContentType = "application/json";
            await WriteTextAsync(ctx, json);
        }

        private static async Task WriteTextAsync(HttpListenerContext ctx, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }

        private static int FreePort()
        {
            using var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            return ((IPEndPoint)l.LocalEndpoint).Port;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            _cts.Dispose();
        }
    }
}
