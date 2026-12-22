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

namespace Portal.AiHost.Server.Tests;

/// <summary>End-to-end Host generation API routes wired to Automatic1111 / Forge fake HTTP server.</summary>
public sealed class A1111GenerationApiTests : IAsyncLifetime
{
    private TestHost _host = null!;
    private FakeA1111Server _a1111Server = null!;
    private A1111Store _store = null!;
    private A1111Backend _backend = null!;
    private GenerationOutputFolder _output = null!;
    private GenerationService _service = null!;
    private bool _fallbackToLocal;

    public async ValueTask InitializeAsync()
    {
        _a1111Server = new FakeA1111Server();
        _host = await TestHost.StartAsync(withModels: false);
        _store = new A1111Store(_host.RootPath);
        _backend = new A1111Backend(_store, new A1111BackendOptions
        {
            Resolver = new StaticLanResolver("a1111.local", IPAddress.Loopback),
            HealthCheckInterval = TimeSpan.Zero,
            PollInterval = TimeSpan.FromMilliseconds(20),
            CacheFor = TimeSpan.Zero,
            ConnectTimeout = TimeSpan.FromMilliseconds(250),
            TestTimeout = TimeSpan.FromMilliseconds(500),
        });
        await _backend.SaveConfigAsync(new A1111SaveCommand
        {
            Enabled = true,
            Url = $"http://a1111.local:{_a1111Server.Port}",
        }, CancellationToken.None);

        _output = new GenerationOutputFolder(Path.Combine(_host.RootPath, "generated"));
        _service = new GenerationService(new GenerationServiceOptions
        {
            Runtime = _host.Runtime,
            Scheduler = _host.Scheduler,
            Engine = new StubEngine(),
            Models = new StubModels(),
            Output = _output,
            A1111 = _backend,
            FallbackToLocal = () => _fallbackToLocal,
            CancelWait = TimeSpan.FromSeconds(5),
        });
        _service.MapRoutes(_host.Runtime.Pipeline);
    }

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        _backend.Dispose();
        _a1111Server.Dispose();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task ImageModelsAndJobs_RouteToA1111_Txt2Img_Img2Img_AndFallback()
    {
        var token = await _host.GetTokenAsync("com.portal.mediastudio");

        // 1. GET /host/image/models exposes A1111 checkpoints as Host engines.
        using (var modelsResp = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, "/host/image/models", token)))
        {
            Assert.Equal(HttpStatusCode.OK, modelsResp.StatusCode);
            var modelsJson = JsonDocument.Parse(await modelsResp.Content.ReadAsStringAsync()).RootElement;
            var ids = modelsJson.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
            Assert.Contains("a1111/flux1-dev", ids);
        }

        // 2. POST /host/image/jobs runs txt2img and returns unique output file bytes.
        var job1Id = await CreateJobAsync(token, """
        {
          "model": "a1111/flux1-dev",
          "prompt": "alpine lake at dawn",
          "negative_prompt": "fog",
          "width": 512,
          "height": 512,
          "steps": 6,
          "seed": 123
        }
        """);
        var job1 = await WaitJobAsync(token, job1Id);
        Assert.Equal(GenerationJobStates.Succeeded, job1.GetProperty("state").GetString());
        Assert.Equal("/sdapi/v1/txt2img", _a1111Server.LastEndpoint);

        using (var resultResp = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, $"{Routes.ImageJobs}/{job1Id}/result", token)))
        {
            Assert.Equal(HttpStatusCode.OK, resultResp.StatusCode);
            var bytes = await resultResp.Content.ReadAsByteArrayAsync();
            Assert.Equal(FakeA1111Server.TinyPng, bytes);
        }

        // 3. POST /host/image/jobs with init_image runs img2img.
        var initB64 = PngBase64(512, 512);
        var job2Id = await CreateJobAsync(token, $$"""
        {
          "model": "a1111/flux1-dev",
          "prompt": "watercolor style",
          "init_image": "{{initB64}}",
          "strength": 0.6,
          "width": 512,
          "height": 512,
          "steps": 4,
          "seed": 456
        }
        """);
        var job2 = await WaitJobAsync(token, job2Id);
        Assert.Equal(GenerationJobStates.Succeeded, job2.GetProperty("state").GetString());
        Assert.Equal("/sdapi/v1/img2img", _a1111Server.LastEndpoint);
        Assert.NotEqual(
            job1.GetProperty("result").GetProperty("file_name").GetString(),
            job2.GetProperty("result").GetProperty("file_name").GetString());

        // 4. Offline A1111 server fails fast (503) unless FallbackToLocal is enabled.
        _a1111Server.Dispose();

        using (var failResp = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.ImageJobs, token,
            """{ "model": "a1111/flux1-dev", "prompt": "offline test" }""")))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, failResp.StatusCode);
            var errJson = JsonDocument.Parse(await failResp.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(ErrorCodes.BackendUnavailable, errJson.GetProperty("error").GetProperty("code").GetString());
        }

        _fallbackToLocal = true;
        var fallbackId = await CreateJobAsync(token, """{ "model": "a1111/flux1-dev", "prompt": "fallback test" }""");
        var fallbackDone = await WaitJobAsync(token, fallbackId);
        Assert.Equal(GenerationJobStates.Succeeded, fallbackDone.GetProperty("state").GetString());
        Assert.Equal("local-sdxl", fallbackDone.GetProperty("model").GetString());
        Assert.Equal("a1111/flux1-dev", fallbackDone.GetProperty("fallback_from_model").GetString());
        Assert.Equal("backend_unavailable", fallbackDone.GetProperty("fallback_reason").GetString());
    }

    [Fact]
    public async Task RuntimeA1111Fallback_UpdatesJobModelAndRecordsReason()
    {
        var token = await _host.GetTokenAsync("com.portal.mediastudio");
        _fallbackToLocal = true;
        _a1111Server.FailTxt2Img = true;

        var id = await CreateJobAsync(token, """{ "model": "a1111/flux1-dev", "prompt": "runtime fallback test" }""");
        var done = await WaitJobAsync(token, id);
        Assert.Equal(GenerationJobStates.Succeeded, done.GetProperty("state").GetString());
        Assert.Equal("local-sdxl", done.GetProperty("model").GetString());
        Assert.Equal("a1111/flux1-dev", done.GetProperty("fallback_from_model").GetString());
        Assert.Equal("backend_unavailable", done.GetProperty("fallback_reason").GetString());
    }

    private async Task<string> CreateJobAsync(string token, string json)
    {
        using var resp = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.ImageJobs, token, json));
        var body = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.Accepted, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("id").GetString()!;
    }

    private async Task<JsonElement> WaitJobAsync(string token, string id)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(60);
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var resp = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, $"{Routes.ImageJobs}/{id}", token));
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var el = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.Clone();
            if (GenerationJobStates.IsFinal(el.GetProperty("state").GetString()!))
            {
                return el;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("Job did not finish in time.");
    }

    private static string PngBase64(int width, int height)
    {
        byte[] b = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52,
            (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
            (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 6, 0, 0, 0];
        return Convert.ToBase64String(b);
    }

    private sealed class StaticLanResolver(string hostName, IPAddress ip) : IHostResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct) =>
            string.Equals(host, hostName, StringComparison.OrdinalIgnoreCase)
                ? Task.FromResult(new[] { ip })
                : SystemHostResolver.Instance.ResolveAsync(host, ct);
    }

    private sealed class StubEngine : IGenerationEngine
    {
        public GenerationEngineCheck Check() => new(true, false, null);
        public bool SupportsFamily(string family, string kind) => kind == ModelKinds.Image;
        public async Task RunAsync(GenerationLaunch launch, IProgress<GenerationProgress>? progress, CancellationToken ct)
        {
            await File.WriteAllBytesAsync(launch.OutputPath, FakeA1111Server.TinyPng, ct);
        }
    }

    private sealed class StubModels : IGenerationModelSource
    {
        private static readonly IReadOnlyList<GenerationModel> List =
        [
            new GenerationModel("local-sdxl", "Local SDXL", ModelKinds.Image, GenerationFamilies.Sdxl,
                [new GenerationComponent(GenerationFileRoles.Model, "sdxl.safetensors", 1_000_000)]),
        ];

        public Task<IReadOnlyList<GenerationModel>> ListAsync(string kind, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<GenerationModel>>(kind == ModelKinds.Image ? List : []);
    }

    private sealed class FakeA1111Server : IDisposable
    {
        // Valid 1x1 PNG header + bytes (enough for GenerationService ImageInput decoding if needed)
        public static readonly byte[] TinyPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private int _disposed;

        public int Port { get; }
        public string? LastEndpoint { get; private set; }
        public bool FailTxt2Img { get; set; }

        public FakeA1111Server()
        {
            Port = FreePort();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _ = Task.Run(ServeAsync);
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
                    if (ctx.Request.HttpMethod == "GET" && path == "/sdapi/v1/sd-models")
                    {
                        await WriteJsonAsync(ctx, """[{ "title": "flux1-dev.safetensors [abcd]", "model_name": "flux1-dev" }]""");
                    }
                    else if (ctx.Request.HttpMethod == "POST" && (path == "/sdapi/v1/txt2img" || path == "/sdapi/v1/img2img"))
                    {
                        if (FailTxt2Img)
                        {
                            ctx.Response.StatusCode = 503;
                            ctx.Response.Close();
                            continue;
                        }

                        LastEndpoint = path;
                        var b64 = Convert.ToBase64String(TinyPng);
                        await WriteJsonAsync(ctx, $$"""{ "images": ["{{b64}}"], "info": "{}" }""");
                    }
                    else if (ctx.Request.HttpMethod == "GET" && path == "/sdapi/v1/progress")
                    {
                        await WriteJsonAsync(ctx, """{ "progress": 0.5, "state": { "sampling_step": 3, "sampling_steps": 6 } }""");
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
