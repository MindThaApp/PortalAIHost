using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine;
using Portal.AiHost.FakeEngine;
using PortalAIHost.Service;

namespace Portal.AiHost.Server.Tests;

public sealed class HostShellUpscaleTests
{
    private static readonly byte[] Png =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 2, 0, 0, 0, 2, 0, 8, 2];

    [Fact]
    public async Task HostShell_wires_upscaler_model_folder_best_flag_and_rate_into_GenerationService()
    {
        using var root = new TestRoot();
        var modelFolder = Path.Combine(root.Path, "models", "upscale");
        Directory.CreateDirectory(modelFolder);
        await File.WriteAllBytesAsync(Path.Combine(modelFolder, "realesr-general-x4v3.onnx"), [1, 2, 3]);

        var helper = new FakeUpscaleHelper();
        var bestInstalled = false;
        double rate = 0.5; // 512*2 x 512*2 = 1.048576 MP / 0.5 = 2.1 s (none); scale 4 => 4.194 MP / 0.5 = 8.4 s

        await using var shell = await StartShellAsync(root, helper, modelFolder, () => bestInstalled, (_, _) => rate);
        var token = await ApproveLocalAppAsync(shell);
        using var http = new HttpClient { BaseAddress = new Uri(shell.Server.BaseUrl!) };

        // Capabilities report upscale ready, best needs_download, and image.upscales in endpoints.
        var caps = await GetJsonAsync(http, Routes.Capabilities, token);
        var upscale = caps.GetProperty("generation").GetProperty("upscale");
        Assert.True(upscale.GetProperty("image").GetBoolean());
        Assert.Equal("ready", upscale.GetProperty("detail").GetString());
        Assert.Equal("needs_download", upscale.GetProperty("tiers").GetProperty("best").GetString());
        Assert.Contains(EndpointNames.ImageUpscales,
            caps.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()));

        // Flipping bestInstalled updates capabilities immediately.
        bestInstalled = true;
        var capsWithBest = await GetJsonAsync(http, Routes.Capabilities, token);
        Assert.Equal("ready", capsWithBest.GetProperty("generation").GetProperty("upscale")
            .GetProperty("tiers").GetProperty("best").GetString());

        // Upload a picture, estimate with wired rate, then upscale end-to-end.
        var uploadId = await UploadPngAsync(http, token);

        rate = 0.05; // 4.194 MP / 0.05 = 83.9 s -> slow warning
        var (estStatus, est) = await SendJsonAsync(http, HttpMethod.Post, Routes.ImageUpscales + "/estimate", token,
            $$"""{ "source": { "upload": "{{uploadId}}" }, "tier": "fast", "scale": 4, "device": "cpu" }""");
        Assert.Equal(HttpStatusCode.OK, estStatus);
        Assert.True(est.GetProperty("available").GetBoolean());
        Assert.Equal(UpscaleWarnings.Slow, est.GetProperty("warning").GetString());

        var (createStatus, created) = await SendJsonAsync(http, HttpMethod.Post, Routes.ImageUpscales, token,
            $$"""{ "source": { "upload": "{{uploadId}}" }, "tier": "fast", "scale": 2, "device": "cpu" }""");
        Assert.Equal(HttpStatusCode.Accepted, createStatus);
        var upscaleId = created.GetProperty("id").GetString()!;

        JsonElement done = default;
        for (var i = 0; i < 200; i++)
        {
            done = await GetJsonAsync(http, $"{Routes.ImageUpscales}/{upscaleId}", token);
            if (done.GetProperty("state").GetString() == GenerationJobStates.Succeeded)
            {
                break;
            }

            await Task.Delay(25);
        }

        Assert.Equal(GenerationJobStates.Succeeded, done.GetProperty("state").GetString());
        var call = Assert.Single(helper.Calls);
        Assert.Equal((2, "cpu"), (call.Scale, call.Device));

        using var req = Authed(HttpMethod.Get, done.GetProperty("result").GetProperty("url").GetString()!, token);
        using var dl = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
    }

    [Fact]
    public async Task HostShell_without_upscaler_reports_no_engine_and_omits_image_upscales_endpoint()
    {
        using var root = new TestRoot();
        await using var shell = await StartShellAsync(root, upscaler: null, modelFolder: null, bestInstalled: null, rate: null);
        var token = await ApproveLocalAppAsync(shell);
        using var http = new HttpClient { BaseAddress = new Uri(shell.Server.BaseUrl!) };

        var caps = await GetJsonAsync(http, Routes.Capabilities, token);
        var upscale = caps.GetProperty("generation").GetProperty("upscale");
        Assert.False(upscale.GetProperty("image").GetBoolean());
        Assert.Equal("no_engine", upscale.GetProperty("detail").GetString());
        Assert.DoesNotContain(EndpointNames.ImageUpscales,
            caps.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task UpscaleHelperRunner_reports_missing_exe_and_refuses_existing_output()
    {
        using var root = new TestRoot();
        var missing = new UpscaleHelperRunner(Path.Combine(root.Path, "missing-portal-upscale.exe"));
        Assert.False(missing.EnginePresent);
        var ex = await Assert.ThrowsAsync<EngineException>(() =>
            missing.UpscaleAsync("m.onnx", "in.png", Path.Combine(root.Path, "out.png"), 2, "cpu", _ => { }, CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineMissing, ex.ErrorCode);

        var fakeExe = Path.Combine(root.Path, "portal-upscale.exe");
        var existingOut = Path.Combine(root.Path, "existing.png");
        await File.WriteAllBytesAsync(fakeExe, [0]);
        await File.WriteAllBytesAsync(existingOut, [1]);

        var present = new UpscaleHelperRunner(fakeExe);
        Assert.True(present.EnginePresent);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            present.UpscaleAsync("m.onnx", "in.png", existingOut, 2, "cpu", _ => { }, CancellationToken.None));
    }

    private static async Task<HostShell> StartShellAsync(TestRoot root, IUpscaleHelper? upscaler, string? modelFolder,
        Func<bool>? bestInstalled, Func<string, bool, double>? rate)
    {
        var options = new HostShellOptions
        {
            Paths = HostPaths.Resolve(n => n == HostPaths.TestRootVariable ? root.Path : null)!,
            Supervisors = new Dictionary<string, IEngineSupervisor>
            {
                [ModelKinds.Chat] = new FakeEngineSupervisor(ModelKinds.Chat),
                [ModelKinds.Embedding] = new FakeEngineSupervisor(ModelKinds.Embedding),
            },
            KeyProtector = new TestKeyProtector(),
            CallerResolver = new SameUserResolver(),
            QuitGrace = TimeSpan.FromMilliseconds(200),
            Upscaler = upscaler,
            UpscaleModelFolder = modelFolder,
            UpscaleBestInstalled = bestInstalled,
            UpscaleRate = rate,
        };
        return await HostShell.StartAsync(options) ?? throw new InvalidOperationException("pipe already owned");
    }

    private static async Task<string> ApproveLocalAppAsync(HostShell shell)
    {
        using var http = new HttpClient { BaseAddress = new Uri(shell.Server.BaseUrl!) };
        using var create = await http.PostAsync(Routes.AuthRequests, TestHost.Json(
            """{ "app_id": "com.example.upscale", "app_name": "Upscale Test" }"""));
        Assert.Equal(HttpStatusCode.Accepted, create.StatusCode);
        var reqId = JsonDocument.Parse(await create.Content.ReadAsStringAsync()).RootElement
            .GetProperty("request_id").GetString()!;
        await shell.Runtime.Registry.ApproveAsync(reqId, CancellationToken.None);
        using var poll = await http.GetAsync($"{Routes.AuthRequests}/{reqId}?wait_ms=0");
        return JsonDocument.Parse(await poll.Content.ReadAsStringAsync()).RootElement
            .GetProperty("token").GetString()!;
    }

    private static HttpRequestMessage Authed(HttpMethod method, string path, string token, string? json = null)
    {
        var msg = new HttpRequestMessage(method, path);
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (json is not null)
        {
            msg.Content = TestHost.Json(json);
        }

        return msg;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient http, string path, string token)
    {
        using var req = Authed(HttpMethod.Get, path, token);
        using var resp = await http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendJsonAsync(HttpClient http, HttpMethod method,
        string path, string token, string json)
    {
        using var req = Authed(method, path, token, json);
        using var resp = await http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        return (resp.StatusCode, JsonDocument.Parse(text).RootElement.Clone());
    }

    private static async Task<string> UploadPngAsync(HttpClient http, string token)
    {
        using var req = Authed(HttpMethod.Post, Routes.Uploads, token);
        req.Content = new ByteArrayContent(Png);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var resp = await http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.Created, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetString()!;
    }
}
