using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Vision;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Tests.Remote;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>Over the LAN (real TLS, loopback only) the caption and OCR routes answer 404 feature_disabled; tool tokens are refused.</summary>
public sealed class CaptionOcrDeviceTests : IAsyncLifetime
{
    private TestHost _host = null!;
    private RemoteAccess _remote = null!;
    private HttpClient _http = null!;
    private FakeCaptionWorker _caption = null!;
    private FakeOcrWorker _ocr = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        _caption = new FakeCaptionWorker();
        _ocr = new FakeOcrWorker();
        var vision = new VisionService(new VisionServiceOptions { Captioner = _caption, Ocr = _ocr, Uploads = null });
        vision.MapRoutes(_host.Runtime.Pipeline);
        _host.Runtime.VisionInfo = vision.Capabilities;
        _remote = new RemoteAccess(_host.Runtime, new RemoteAccessOptions
        {
            DataDirectory = _host.RootPath,
            KeyProtector = new TestKeyProtector(),
            RevokeDevice = id => _host.Registry.RevokeDevice(id),
            BindAddress = IPAddress.Loopback,
            AllowSource = _ => true,
            PortOverride = 0,
            HostName = "Desk PC",
            Addresses = () => ["192.168.1.20"],
        });
        await _remote.ApplyAsync(new RemoteSettings { Enabled = true, Relay = false });
        var pinned = _remote.Snapshot().Fingerprint;
        _http = new HttpClient(new SocketsHttpHandler
        {
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    cert is not null && RemoteCodec.Encode(SHA256.HashData(cert.GetRawCertData())) == pinned,
            },
        })
        {
            BaseAddress = new Uri($"https://127.0.0.1:{_remote.Port}"),
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _remote.DisposeAsync();
        await _host.DisposeAsync();
    }

    private static string Pad(string b64Url)
    {
        var s = b64Url.Replace('-', '+').Replace('_', '/');
        return s.PadRight(s.Length + ((4 - (s.Length % 4)) % 4), '=');
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private async Task<PairingClient> PairAsync()
    {
        var offer = _remote.StartPairing();
        var client = new PairingClient("Laptop");
        using var started = await _http.PostAsync(RemoteApi.PairStartPath,
            Json(JsonSerializer.Serialize(client.Start(offer.Code), AiHostJsonContext.Default.PairStartRequest)));
        var start = JsonSerializer.Deserialize(await started.Content.ReadAsStringAsync(), AiHostJsonContext.Default.PairStartResponse)!;
        Assert.True(client.VerifyHost(start, offer.Code, Convert.FromBase64String(Pad(offer.Fingerprint))));
        using var finished = await _http.PostAsync(RemoteApi.PairFinishPath,
            Json(JsonSerializer.Serialize(client.Finish(offer.Code, start), AiHostJsonContext.Default.PairFinishRequest)));
        var done = JsonSerializer.Deserialize(await finished.Content.ReadAsStringAsync(), AiHostJsonContext.Default.PairFinishResponse)!;
        Assert.True(client.VerifyDone(done, offer.Code, start));
        return client;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> CallAsync(PairingClient client, HttpMethod method, string target,
        string? json = null, string? token = null)
    {
        var body = json is null ? [] : Encoding.UTF8.GetBytes(json);
        using var message = new HttpRequestMessage(method, target);
        foreach (var (name, value) in client.SignedHeaders(method.Method, target, DateTimeOffset.UtcNow, body))
        {
            message.Headers.TryAddWithoutValidation(name, value);
        }

        if (json is not null)
        {
            message.Content = Json(json);
        }

        if (token is not null)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await _http.SendAsync(message);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    [Fact]
    public async Task Both_routes_are_feature_disabled_for_a_paired_device_before_the_body_is_read_and_capabilities_leave_vision_out()
    {
        var client = await PairAsync();
        var (status, created) = await CallAsync(client, HttpMethod.Post, Routes.AuthRequests,
            """{ "app_id": "com.mindthaapp.musicportal", "app_name": "Music Portal" }""");
        Assert.Equal(HttpStatusCode.Accepted, status);
        var id = created.GetProperty("request_id").GetString()!;
        await _host.Registry.ApproveAsync(id, default);
        var (_, poll) = await CallAsync(client, HttpMethod.Get, $"{Routes.AuthRequests}/{id}?wait_ms=1000");
        var token = poll.GetProperty("token").GetString()!;
        Assert.True(_remote.SetModelControl(client.DeviceId!, true));

        foreach (var (path, json) in new[]
        {
            (Routes.VisionCaption, """{ "upload_id": "upl_00000000000000000000000000000000" }"""),
            (Routes.VisionOcr, """{ "upload_id": "upl_00000000000000000000000000000000" }"""),
            (Routes.FacesEmbed, """{ "upload_id": "upl_00000000000000000000000000000000", "box": [1, 2, 3, 4] }"""),
            (Routes.FacesEmbed, """{ "upload_id": """),

            // The device check comes before the body is read: a malformed body still answers feature_disabled.
            (Routes.VisionCaption, """{ "upload_id": """),
            (Routes.VisionOcr, """[1, 2"""),
        })
        {
            var (s, body) = await CallAsync(client, HttpMethod.Post, path, json, token);
            Assert.True(s == HttpStatusCode.NotFound, $"{path}: {s} {body}");
            Assert.Equal(ErrorCodes.FeatureDisabled, body.GetProperty("error").GetProperty("code").GetString());
        }

        var (_, caps) = await CallAsync(client, HttpMethod.Get, Routes.Capabilities, token: token);
        Assert.False(caps.TryGetProperty("vision", out _));
        var endpoints = caps.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.DoesNotContain(EndpointNames.VisionCaption, endpoints);
        Assert.DoesNotContain(EndpointNames.VisionOcr, endpoints);
        Assert.Empty(_caption.Calls);
        Assert.Empty(_ocr.Calls);
    }

    [Fact]
    public async Task A_tool_token_is_refused_on_both_routes_even_with_every_scope_and_a_malformed_body()
    {
        await _host.Registry.SetToolAccessAsync(true, CancellationToken.None);
        var created = await _host.Registry.CreateToolTokenAsync(new ToolTokenCreate
        {
            Name = "Script",
            Scopes = [ToolScopes.Chat, ToolScopes.Embeddings, ToolScopes.Images, ToolScopes.Video, ToolScopes.Speech],
            RequestsPerMinute = 10,
            MaxConcurrent = 1,
        }, CancellationToken.None);

        foreach (var route in new[] { Routes.VisionCaption, Routes.VisionOcr, Routes.FacesEmbed })
        {
            using var request = _host.Authed(HttpMethod.Post, route, created.Token, """{ "upload_id": """);
            using var response = await _host.Http.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error");
            Assert.Equal(ErrorCodes.ToolScopeDenied, error.GetProperty("code").GetString());
        }

        Assert.Empty(_caption.Calls);
        Assert.Empty(_ocr.Calls);
    }
}
