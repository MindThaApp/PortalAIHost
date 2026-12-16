using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Tests.Remote;
using Portal.AiHost.FakeEngine;
using Portal.AiHost.Server;

namespace Portal.AiHost.Server.Tests;

public sealed class LanServerExternalGrantTests
{
    [Fact]
    public async Task SignedExternalModelRequest_RefusedWhenGrantOff_AllowedWhenGrantOn()
    {
        using var root = new TestRoot();
        await using var upstream = FakeOpenAiServer.Start();
        using var hub = new ExternalBackendHub(
            new BackendStore(root.Path, new XorSecretProtector()),
            new ExternalBackendHubOptions { ProbePortsFor = _ => [] });
        var listing = await hub.AddAsync(new BackendAddCommand
        {
            ProfileId = BuiltInProfiles.GenericId,
            Address = upstream.Address,
            Name = "ext",
        }, CancellationToken.None);
        var backendId = listing.Backends[0].Id;
        await hub.SetEnabledAsync(new BackendEnableCommand { Enabled = true }, CancellationToken.None);

        await using var host = await TestHost.StartAsync(external: hub);
        const string localApp = "com.mindthaapp.aiportal";
        var localToken = await host.GetTokenAsync(localApp);
        await host.Registry.SetUseExternalModelsAsync(localApp, true, CancellationToken.None);

        using var localModelsReq = host.Authed(HttpMethod.Get, Routes.Models, localToken);
        using var localModelsRes = await host.Http.SendAsync(localModelsReq);
        using var doc = JsonDocument.Parse(await localModelsRes.Content.ReadAsStringAsync());
        var extModel = doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(e => e.GetProperty("id").GetString()!)
            .First(id => id.StartsWith(backendId + "/", StringComparison.Ordinal));

        await using var remote = new RemoteAccess(host.Runtime, new RemoteAccessOptions
        {
            DataDirectory = host.RootPath,
            KeyProtector = new TestKeyProtector(),
            RevokeDevice = id => host.Registry.RevokeDevice(id),
            BindAddress = IPAddress.Loopback,
            AllowSource = _ => true,
            PortOverride = 0,
            HostName = "Desk PC",
            Addresses = () => ["127.0.0.1"],
        });
        await remote.ApplyAsync(new RemoteSettings { Enabled = true, Relay = false });

        var pinned = remote.Snapshot().Fingerprint;
        using var http = new HttpClient(new SocketsHttpHandler
        {
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    cert is not null && RemoteCodec.Encode(SHA256.HashData(cert.GetRawCertData())) == pinned,
            },
        })
        {
            BaseAddress = new Uri($"https://127.0.0.1:{remote.Port}"),
            Timeout = TimeSpan.FromSeconds(30),
        };

        // Pair a real client device over HTTPS
        var offer = remote.StartPairing();
        var client = new PairingClient("Laptop");
        using var started = await http.PostAsync(RemoteApi.PairStartPath,
            Json(JsonSerializer.Serialize(client.Start(offer.Code), AiHostJsonContext.Default.PairStartRequest)));
        var start = JsonSerializer.Deserialize(await started.Content.ReadAsStringAsync(), AiHostJsonContext.Default.PairStartResponse)!;
        Assert.True(client.VerifyHost(start, offer.Code, Convert.FromBase64String(Pad(offer.Fingerprint))));

        using var finished = await http.PostAsync(RemoteApi.PairFinishPath,
            Json(JsonSerializer.Serialize(client.Finish(offer.Code, start), AiHostJsonContext.Default.PairFinishRequest)));
        var done = JsonSerializer.Deserialize(await finished.Content.ReadAsStringAsync(), AiHostJsonContext.Default.PairFinishResponse)!;
        Assert.True(client.VerifyDone(done, offer.Code, start));

        // Obtain a device-bound app token through LanServer's signed auth flow
        var (authStatus, authCreatedBody) = await SendSignedAsync(http, client, null, HttpMethod.Post, Routes.AuthRequests,
            """{ "app_id": "com.mindthaapp.aiportal", "app_name": "AI Portal" }""");
        Assert.Equal(HttpStatusCode.Accepted, authStatus);
        var reqId = JsonDocument.Parse(authCreatedBody).RootElement.GetProperty("request_id").GetString()!;
        await host.Registry.ApproveAsync(reqId, CancellationToken.None);
        var (_, pollBody) = await SendSignedAsync(http, client, null, HttpMethod.Get, $"{Routes.AuthRequests}/{reqId}?wait_ms=1000", null);
        var deviceToken = JsonDocument.Parse(pollBody).RootElement.GetProperty("token").GetString()!;

        var payload = JsonSerializer.Serialize(new
        {
            model = extModel,
            messages = new[] { new { role = "user", content = "hi" } },
            stream = false,
        });

        // 1. Default: per-device UseExternalModels grant is OFF -> signed request through LanServer must be refused (403)
        var (statusOff, _) = await SendSignedAsync(http, client, deviceToken, HttpMethod.Post, Routes.ChatCompletions, payload);
        Assert.Equal(HttpStatusCode.Forbidden, statusOff);

        // 2. Turn per-device grant ON -> signed request through LanServer must be allowed (200)
        var deviceId = Assert.Single(remote.Snapshot().Devices).DeviceId;
        Assert.True(remote.Devices.SetUseExternalModels(deviceId, true));

        var (statusOn, bodyOn) = await SendSignedAsync(http, client, deviceToken, HttpMethod.Post, Routes.ChatCompletions, payload);
        Assert.Equal(HttpStatusCode.OK, statusOn);
        Assert.False(string.IsNullOrWhiteSpace(bodyOn));
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static string Pad(string b64Url)
    {
        var s = b64Url.Replace('-', '+').Replace('_', '/');
        return s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendSignedAsync(
        HttpClient http, PairingClient client, string? bearerToken, HttpMethod method, string target, string? json)
    {
        var body = json is null ? [] : Encoding.UTF8.GetBytes(json);
        using var msg = new HttpRequestMessage(method, target);
        foreach (var (name, value) in client.SignedHeaders(method.Method, target, DateTimeOffset.UtcNow, body))
        {
            msg.Headers.TryAddWithoutValidation(name, value);
        }
        if (bearerToken is not null)
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }
        if (json is not null)
        {
            msg.Content = Json(json);
        }
        using var resp = await http.SendAsync(msg);
        return (resp.StatusCode, await resp.Content.ReadAsStringAsync());
    }
}
