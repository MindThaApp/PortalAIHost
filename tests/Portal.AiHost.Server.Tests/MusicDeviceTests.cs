using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Music;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Tests.Remote;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>Over the LAN (real TLS, loopback only) every music and stems route answers 404 feature_disabled.</summary>
public sealed class MusicDeviceTests : IAsyncLifetime
{
    private TestHost _host = null!;
    private RemoteAccess _remote = null!;
    private HttpClient _http = null!;
    private FakeMusicWorker _worker = null!;
    private MusicService _music = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        _worker = new FakeMusicWorker();
        _music = new MusicService(new MusicServiceOptions
        {
            Scheduler = _host.Scheduler,
            Output = new MusicOutputFolder(_host.RootPath),
            Worker = _worker,
            FreeSpace = _ => 1L << 40,
        });
        _music.MapRoutes(_host.Runtime.Pipeline);
        _host.Runtime.MusicInfo = _music.Availability;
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
        await _music.DisposeAsync();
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
    public async Task Every_music_route_is_feature_disabled_for_a_paired_device_and_capabilities_leave_music_out()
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

        var job = "mus_00000000000000000000000000000000";
        foreach (var (method, path, json) in new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Get, Routes.MusicModels, null),
            (HttpMethod.Post, Routes.MusicJobs, """{ "prompt": "x" }"""),
            (HttpMethod.Post, Routes.MusicEstimate, """{ "prompt": "x" }"""),
            (HttpMethod.Post, Routes.StemsJobs, """{ "source": { "upload": "upl_00000000000000000000000000000000" } }"""),
            (HttpMethod.Get, Routes.MusicJobs, null),
            (HttpMethod.Get, Routes.StemsJobs, null),
            (HttpMethod.Get, $"{Routes.MusicJobs}/{job}", null),
            (HttpMethod.Delete, $"{Routes.MusicJobs}/{job}", null),
            (HttpMethod.Get, $"{Routes.MusicJobs}/{job}/result", null),
            (HttpMethod.Get, $"{Routes.StemsJobs}/stm_00000000000000000000000000000000/result/out_1", null),

            // The device check comes before the body is read: a malformed body still answers feature_disabled.
            (HttpMethod.Post, Routes.MusicJobs, """{ "prompt": """),
            (HttpMethod.Post, Routes.MusicEstimate, """[1, 2"""),
            (HttpMethod.Post, Routes.StemsJobs, """{ "source": 7 }"""),
        })
        {
            var (s, body) = await CallAsync(client, method, path, json, token);
            Assert.True(s == HttpStatusCode.NotFound, $"{method} {path}: {s} {body}");
            Assert.Equal(ErrorCodes.FeatureDisabled, body.GetProperty("error").GetProperty("code").GetString());
        }

        var (_, caps) = await CallAsync(client, HttpMethod.Get, Routes.Capabilities, token: token);
        if (caps.TryGetProperty("generation", out var gen))
        {
            Assert.False(gen.TryGetProperty("music", out _));
            Assert.False(gen.TryGetProperty("stems", out _));
        }

        Assert.DoesNotContain(EndpointNames.MusicJobs, caps.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()));
        Assert.Empty(_worker.Requests);
    }
}
