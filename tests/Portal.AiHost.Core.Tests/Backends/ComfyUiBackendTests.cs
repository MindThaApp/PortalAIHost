using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Backends.ComfyUi;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Runtime;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class ComfyUiBackendTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "pah-comfyui-" + Guid.NewGuid().ToString("N"));

    private const string SampleWorkflowJson = """
    {
      "3": {
        "class_type": "KSampler",
        "inputs": {
          "seed": 1,
          "steps": 20,
          "cfg": 7,
          "sampler_name": "euler",
          "scheduler": "normal",
          "denoise": 1,
          "positive": ["6", 0],
          "negative": ["7", 0],
          "latent_image": ["5", 0]
        }
      },
      "5": {
        "class_type": "EmptyLatentImage",
        "inputs": { "width": 512, "height": 512, "batch_size": 1 }
      },
      "6": {
        "class_type": "CLIPTextEncode",
        "inputs": { "text": "default prompt" }
      },
      "7": {
        "class_type": "CLIPTextEncode",
        "inputs": { "text": "default negative" }
      },
      "10": {
        "class_type": "LoadImage",
        "inputs": { "image": "placeholder.png" }
      }
    }
    """;

    public ComfyUiBackendTests() => Directory.CreateDirectory(_tempDir);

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
    [InlineData("http://127.0.0.1:8188", true)]
    [InlineData("http://192.168.1.50:8188", true)]
    [InlineData("http://10.0.0.12:8188", true)]
    [InlineData("http://172.16.5.4:8188", true)]
    [InlineData("http://8.8.8.8:8188", false)]
    [InlineData("https://127.0.0.1:8188", false)]
    [InlineData("http://127.0.0.1:41890", false)]
    public void Guard_AllowsLoopbackAndLanOnly(string url, bool expectedValid)
    {
        var parsed = ComfyUiGuard.Parse(url, out _);
        Assert.Equal(expectedValid, parsed is not null);
    }

    [Fact]
    public void WorkflowValidation_AutoDetectsNodes_AndRejectsUiFormat()
    {
        var (_, mapping) = ComfyUiWorkflowHelper.ValidateAndResolve(SampleWorkflowJson, null);
        Assert.Equal("6", mapping.PromptNodeId);
        Assert.Equal("7", mapping.NegativeNodeId);
        Assert.Equal("3", mapping.SeedNodeId);
        Assert.Equal("5", mapping.SizeNodeId);
        Assert.Equal("3", mapping.StepsNodeId);
        Assert.Equal("10", mapping.InputImageNodeId);

        var uiFormat = """{"nodes": [{"id": 1}], "links": []}""";
        Assert.Throws<ApiException>(() => ComfyUiWorkflowHelper.ValidateAndResolve(uiFormat, null));
        Assert.Throws<ApiException>(() => ComfyUiWorkflowHelper.ValidateAndResolve("not json", null));
        Assert.Throws<ApiException>(() => ComfyUiWorkflowHelper.ValidateAndResolve(
            SampleWorkflowJson, new ComfyUiNodeMapping { PromptNodeId = "999" }));
    }

    [Fact]
    public async Task TestConnection_AndRunWorkflow_AgainstFakeComfyUiServer()
    {
        using var server = new FakeComfyUiServer();
        var store = new ComfyUiStore(_tempDir);
        using var backend = new ComfyUiBackend(store, new ComfyUiBackendOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(20),
            TestTimeout = TimeSpan.FromSeconds(3),
        });

        await backend.SaveConfigAsync(new ComfyUiSaveCommand { Enabled = true, Url = server.Origin }, CancellationToken.None);
        var testResult = await backend.TestConnectionAsync(null, CancellationToken.None);
        Assert.True(testResult.Reachable);
        Assert.Equal(BackendStatuses.Running, testResult.Status);

        var cfg = backend.ImportWorkflow(new ComfyUiImportCommand
        {
            Name = "Flux Schnell",
            Kind = ModelKinds.Image,
            WorkflowJson = SampleWorkflowJson,
        });
        Assert.Single(cfg.Workflows);
        var wf = backend.FindWorkflow(cfg.Workflows[0].ModelId, ModelKinds.Image);
        Assert.NotNull(wf);

        var initPath = Path.Combine(_tempDir, "init.png");
        await File.WriteAllBytesAsync(initPath, FakeComfyUiServer.TinyPng);

        var output = await backend.RunWorkflowAsync(
            wf!, "job_1", "a red fox", "blurry", 42, 768, 512, 12, initPath, CancellationToken.None);

        Assert.Equal(".png", output.Extension);
        Assert.Equal(FakeComfyUiServer.TinyPng, output.Bytes);
        Assert.Equal("a red fox", server.LastPromptText);
        Assert.Equal("blurry", server.LastNegativeText);
        Assert.Equal(42, server.LastSeed);
        Assert.Equal(768, server.LastWidth);
        Assert.Equal(512, server.LastHeight);
        Assert.Equal(12, server.LastSteps);
        Assert.Equal("uploaded_init.png", server.LastInputImage);
        Assert.True(server.HistoryPollCount >= 2);
    }

    [Fact]
    public async Task GenerationService_ExposesComfyUiEngines_AndSavesUniqueNewFiles()
    {
        using var server = new FakeComfyUiServer();
        var store = new ComfyUiStore(_tempDir);
        using var backend = new ComfyUiBackend(store, new ComfyUiBackendOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(20),
        });
        await backend.SaveConfigAsync(new ComfyUiSaveCommand { Enabled = true, Url = server.Origin }, CancellationToken.None);
        backend.ImportWorkflow(new ComfyUiImportCommand
        {
            Name = "My Comfy Workflow",
            Kind = ModelKinds.Image,
            WorkflowJson = SampleWorkflowJson,
        });

        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Portal.AiHost.Core.Auth.ClientRegistry(
                new Portal.AiHost.Core.Auth.ClientRegistryOptions { DataDirectory = _tempDir },
                new StubKeyProtector()),
            Scheduler = new Portal.AiHost.Core.Scheduling.FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor>(),
            Hardware = new FakeHardware(),
        });
        var outputFolder = new GenerationOutputFolder(Path.Combine(_tempDir, "generated"));
        await using var gen = new GenerationService(new GenerationServiceOptions
        {
            Runtime = runtime,
            Scheduler = new Portal.AiHost.Core.Scheduling.FairScheduler(),
            Engine = new MissingEngine(),
            Models = new EmptyModelSource(),
            Output = outputFolder,
            ComfyUi = backend,
        });

        var models = await gen.ListModelsAsync(ModelKinds.Image, CancellationToken.None);
        Assert.Contains(models.Data, m => m.Id == "comfyui/my-comfy-workflow" && m.DisplayName == "My Comfy Workflow" && m.Runnable);

        var job1 = await gen.CreateAsync(ModelKinds.Image, ("media-studio", ClientPrincipal.LocalDevice), new GenerationJobRequest
        {
            Model = "comfyui/my-comfy-workflow",
            Prompt = "sunset over mountains",
            Width = 512,
            Height = 512,
            Steps = 10,
            Seed = 7,
        }, CancellationToken.None);

        var job2 = await gen.CreateAsync(ModelKinds.Image, ("media-studio", ClientPrincipal.LocalDevice), new GenerationJobRequest
        {
            Model = "comfyui/my-comfy-workflow",
            Prompt = "sunset over mountains",
            Width = 512,
            Height = 512,
            Steps = 10,
            Seed = 7,
        }, CancellationToken.None);

        var done1 = await WaitForFinalAsync(gen, ("media-studio", ClientPrincipal.LocalDevice), job1.Id);
        var done2 = await WaitForFinalAsync(gen, ("media-studio", ClientPrincipal.LocalDevice), job2.Id);

        Assert.Equal(GenerationJobStates.Succeeded, done1.State);
        Assert.Equal(GenerationJobStates.Succeeded, done2.State);
        Assert.NotNull(done1.Result);
        Assert.NotNull(done2.Result);
        Assert.NotEqual(done1.Result!.FileName, done2.Result!.FileName);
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

    private sealed class MissingEngine : IGenerationEngine
    {
        public GenerationEngineCheck Check() => new(false, false, "not installed");
        public bool SupportsFamily(string family, string kind) => false;
        public Task RunAsync(GenerationLaunch launch, IProgress<GenerationProgress>? progress, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class EmptyModelSource : IGenerationModelSource
    {
        public Task<IReadOnlyList<GenerationModel>> ListAsync(string kind, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<GenerationModel>>([]);
    }

    private sealed class StubKeyProtector : Portal.AiHost.Core.Auth.IHostKeyProtector
    {
        public byte[] Protect(byte[] plaintext) => plaintext;
        public byte[] Unprotect(byte[] protectedData) => protectedData;
    }

    private sealed class FakeHardware : IHardwareProbe
    {
        public bool IsOnBattery => false;
        public MemorySnapshot GetMemory() => new(16L << 30, 8L << 30, []);
        public Task<HardwareProfile> ProbeAsync(CancellationToken ct) =>
            Task.FromResult(new HardwareProfile("windows", "x64", 8, 16L << 30, [], [], "test"));
    }

    private sealed class FakeComfyUiServer : IDisposable
    {
        public static readonly byte[] TinyPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;

        public string Origin { get; }
        public string? LastPromptText { get; private set; }
        public string? LastNegativeText { get; private set; }
        public long LastSeed { get; private set; }
        public int LastWidth { get; private set; }
        public int LastHeight { get; private set; }
        public int LastSteps { get; private set; }
        public string? LastInputImage { get; private set; }
        public int HistoryPollCount { get; private set; }

        public FakeComfyUiServer()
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

                try
                {
                    var path = ctx.Request.Url?.AbsolutePath ?? "/";
                    if (ctx.Request.HttpMethod == "GET" && path == "/system_stats")
                    {
                        await WriteJsonAsync(ctx, """{"system":{"os":"windows"}}""");
                    }
                    else if (ctx.Request.HttpMethod == "POST" && path == "/upload/image")
                    {
                        await WriteJsonAsync(ctx, """{"name":"uploaded_init.png","subfolder":"","type":"input"}""");
                    }
                    else if (ctx.Request.HttpMethod == "POST" && path == "/prompt")
                    {
                        using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                        var body = await reader.ReadToEndAsync();
                        using var doc = JsonDocument.Parse(body);
                        var prompt = doc.RootElement.GetProperty("prompt");
                        LastPromptText = prompt.GetProperty("6").GetProperty("inputs").GetProperty("text").GetString();
                        LastNegativeText = prompt.GetProperty("7").GetProperty("inputs").GetProperty("text").GetString();
                        LastSeed = prompt.GetProperty("3").GetProperty("inputs").GetProperty("seed").GetInt64();
                        LastSteps = prompt.GetProperty("3").GetProperty("inputs").GetProperty("steps").GetInt32();
                        LastWidth = prompt.GetProperty("5").GetProperty("inputs").GetProperty("width").GetInt32();
                        LastHeight = prompt.GetProperty("5").GetProperty("inputs").GetProperty("height").GetInt32();
                        LastInputImage = prompt.GetProperty("10").GetProperty("inputs").GetProperty("image").GetString();
                        await WriteJsonAsync(ctx, """{"prompt_id":"pid_123"}""");
                    }
                    else if (ctx.Request.HttpMethod == "GET" && path == "/history/pid_123")
                    {
                        HistoryPollCount++;
                        if (HistoryPollCount == 1)
                        {
                            await WriteJsonAsync(ctx, "{}");
                        }
                        else
                        {
                            await WriteJsonAsync(ctx, """
                            {
                              "pid_123": {
                                "outputs": {
                                  "9": {
                                    "images": [
                                      { "filename": "out_00001.png", "subfolder": "", "type": "output" }
                                    ]
                                  }
                                }
                              }
                            }
                            """);
                        }
                    }
                    else if (ctx.Request.HttpMethod == "GET" && path == "/view")
                    {
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "image/png";
                        ctx.Response.ContentLength64 = TinyPng.Length;
                        await ctx.Response.OutputStream.WriteAsync(TinyPng);
                        ctx.Response.Close();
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
        }

        private static async Task WriteJsonAsync(HttpListenerContext ctx, string json)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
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
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            _cts.Dispose();
        }
    }
}
