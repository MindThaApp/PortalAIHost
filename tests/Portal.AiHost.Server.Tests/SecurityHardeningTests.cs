using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Tests.Remote;
using Portal.AiHost.Core.Voice;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// Regression tests for P0/P1 security hardening: DeviceId ownership in VoiceService & GenerationService.Media,
/// DeviceGate enforcement across heavy LanServer routes, remote ease-off refusal & reserved_bytes cap,
/// and SameUser enforcement on loopback routes.
/// </summary>
public sealed class SecurityHardeningTests
{
    private sealed class FakeSpeechEngine : ISpeechEngine
    {
        public VoiceAvailability Availability => new(
            Cloning: true,
            BuiltIn: true,
            BuiltInVoices: [new BuiltInVoiceInfo { Id = "af_heart", Name = "Heart", Language = "en-US" }]);

        public Task<PcmAudio> SynthesizeAsync(SpeechChunkRequest request, CancellationToken ct) =>
            Task.FromResult(new PcmAudio(new short[2400], 24000));
    }

    private sealed class FailingCallerResolver(CallerIdentity? result) : ICallerIdentityResolver
    {
        public CallerIdentity? Resolve(IPEndPoint remote, IPEndPoint local) => result;
    }

    private static byte[] SampleWav(int seconds = 5)
    {
        var samples = new short[24000 * seconds];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)(Math.Sin(i * 0.05) * 4000);
        }

        return WavAudio.WritePcm16(new PcmAudio(samples, 24000));
    }

    private static HttpClient CreatePinnedLanClient(RemoteAccess remote)
    {
        var pinned = remote.Snapshot().Fingerprint;
        var handler = new SocketsHttpHandler
        {
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, cert, _, _) =>
                    cert is not null && RemoteCodec.Encode(SHA256.HashData(cert.GetRawCertData())) == pinned,
            },
        };
        return new HttpClient(handler)
        {
            BaseAddress = new Uri($"https://127.0.0.1:{remote.Port}"),
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    private static string Pad(string b64Url)
    {
        var s = b64Url.Replace('-', '+').Replace('_', '/');
        return s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
    }

    private static async Task<PairingClient> PairDeviceAsync(RemoteAccess remote, HttpClient http, string name)
    {
        var offer = remote.StartPairing();
        var client = new PairingClient(name);
        using var r1 = await http.PostAsync(RemoteApi.PairStartPath,
            TestHost.Json(JsonSerializer.Serialize(client.Start(offer.Code), AiHostJsonContext.Default.PairStartRequest)));
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var start = JsonSerializer.Deserialize(await r1.Content.ReadAsStringAsync(), AiHostJsonContext.Default.PairStartResponse)!;
        Assert.True(client.VerifyHost(start, offer.Code, Convert.FromBase64String(Pad(offer.Fingerprint))));

        using var r2 = await http.PostAsync(RemoteApi.PairFinishPath,
            TestHost.Json(JsonSerializer.Serialize(client.Finish(offer.Code, start), AiHostJsonContext.Default.PairFinishRequest)));
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var done = JsonSerializer.Deserialize(await r2.Content.ReadAsStringAsync(), AiHostJsonContext.Default.PairFinishResponse)!;
        Assert.True(client.VerifyDone(done, offer.Code, start));
        return client;
    }

    private static HttpRequestMessage Signed(PairingClient client, HttpMethod method, string target, string? json = null, string? token = null)
    {
        var body = json is null ? [] : Encoding.UTF8.GetBytes(json);
        var message = new HttpRequestMessage(method, target);
        foreach (var (k, v) in client.SignedHeaders(method.Method, target, DateTimeOffset.UtcNow, body))
        {
            message.Headers.TryAddWithoutValidation(k, v);
        }

        if (json is not null)
        {
            message.Content = TestHost.Json(json);
        }

        if (token is not null)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return message;
    }

    private static async Task<string> ApproveRemoteAppAsync(TestHost host, HttpClient lanHttp, PairingClient client, string appId)
    {
        using var create = await lanHttp.SendAsync(Signed(client, HttpMethod.Post, Routes.AuthRequests,
            JsonSerializer.Serialize(new AuthRequestCreate { AppId = appId, AppName = "Voice Portal" },
                AiHostJsonContext.Default.AuthRequestCreate)));
        Assert.Equal(HttpStatusCode.Accepted, create.StatusCode);
        var reqId = JsonSerializer.Deserialize(await create.Content.ReadAsStringAsync(), AiHostJsonContext.Default.AuthRequestCreated)!.RequestId;
        await host.Registry.ApproveAsync(reqId, default);

        using var poll = await lanHttp.SendAsync(Signed(client, HttpMethod.Get, Routes.AuthRequests + "/" + reqId));
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        var status = JsonSerializer.Deserialize(await poll.Content.ReadAsStringAsync(), AiHostJsonContext.Default.AuthRequestStatus)!;
        return status.Token!;
    }

    [Fact]
    public async Task Paired_devices_with_same_app_id_cannot_access_each_others_voices_or_speech_jobs()
    {
        using var voiceDir = new TestRoot();
        var voice = new VoiceService(new VoiceServiceOptions
        {
            VoicesDirectory = Path.Combine(voiceDir.Path, "voices"),
            OutputDirectory = Path.Combine(voiceDir.Path, "out"),
        }, new FakeSpeechEngine());
        await using var host = await TestHost.StartAsync(voice: voice);
        await using var remote = new RemoteAccess(host.Runtime, new RemoteAccessOptions
        {
            DataDirectory = host.RootPath,
            KeyProtector = new TestKeyProtector(),
            RevokeDevice = id => host.Registry.RevokeDevice(id),
            BindAddress = IPAddress.Loopback,
            AllowSource = _ => true,
            PortOverride = 0,
            HostName = "Desk PC",
            Addresses = () => ["192.168.1.20"],
        });
        await remote.ApplyAsync(new RemoteSettings { Enabled = true });
        using var lan = CreatePinnedLanClient(remote);

        const string sharedApp = "com.mindthaapp.voiceportal";
        var localToken = await host.GetTokenAsync(sharedApp);
        var devA = await PairDeviceAsync(remote, lan, "Laptop A");
        var devB = await PairDeviceAsync(remote, lan, "Laptop B");
        var tokenA = await ApproveRemoteAppAsync(host, lan, devA, sharedApp);
        var tokenB = await ApproveRemoteAppAsync(host, lan, devB, sharedApp);

        // Device A creates a cloned voice; Device B (same app_id!) cannot rename or delete it.
        var voiceReq = JsonSerializer.Serialize(new VoiceCreateRequest
        {
            Name = "Device A Voice",
            Consent = VoiceConsent.OwnVoice,
            SampleBase64 = Convert.ToBase64String(SampleWav()),
        }, AiHostJsonContext.Default.VoiceCreateRequest);
        using var createVoiceA = await lan.SendAsync(Signed(devA, HttpMethod.Post, Routes.Voices, voiceReq, tokenA));
        Assert.Equal(HttpStatusCode.Created, createVoiceA.StatusCode);
        var voiceAId = JsonSerializer.Deserialize(await createVoiceA.Content.ReadAsStringAsync(), AiHostJsonContext.Default.VoiceInfo)!.Id;

        using var renameByB = await lan.SendAsync(Signed(devB, HttpMethod.Patch, Routes.Voices + "/" + voiceAId, """{"name":"Hijacked"}""", tokenB));
        Assert.Equal(HttpStatusCode.Forbidden, renameByB.StatusCode);

        using var deleteByB = await lan.SendAsync(Signed(devB, HttpMethod.Delete, Routes.Voices + "/" + voiceAId, token: tokenB));
        Assert.Equal(HttpStatusCode.Forbidden, deleteByB.StatusCode);

        // Host creates a local voice; Device B cannot delete it even with matching app_id.
        using var createLocalVoice = await host.Http.SendAsync(host.Authed(HttpMethod.Post, Routes.Voices, localToken, voiceReq));
        Assert.Equal(HttpStatusCode.Created, createLocalVoice.StatusCode);
        var localVoiceId = JsonSerializer.Deserialize(await createLocalVoice.Content.ReadAsStringAsync(), AiHostJsonContext.Default.VoiceInfo)!.Id;
        using var deleteLocalByB = await lan.SendAsync(Signed(devB, HttpMethod.Delete, Routes.Voices + "/" + localVoiceId, token: tokenB));
        Assert.Equal(HttpStatusCode.Forbidden, deleteLocalByB.StatusCode);

        // Device A creates a speech job and waits for completion.
        var speechReq = JsonSerializer.Serialize(new SpeechJobRequest { BuiltinVoice = "af_heart", Text = "Private audio for device A." },
            AiHostJsonContext.Default.SpeechJobRequest);
        using var createJobA = await lan.SendAsync(Signed(devA, HttpMethod.Post, Routes.SpeechJobs, speechReq, tokenA));
        Assert.Equal(HttpStatusCode.Accepted, createJobA.StatusCode);
        var jobAId = JsonSerializer.Deserialize(await createJobA.Content.ReadAsStringAsync(), AiHostJsonContext.Default.SpeechJobInfo)!.Id;

        // Wait until Device A's job finishes.
        for (var i = 0; i < 100; i++)
        {
            using var pollA = await lan.SendAsync(Signed(devA, HttpMethod.Get, Routes.SpeechJobs + "/" + jobAId, token: tokenA));
            Assert.Equal(HttpStatusCode.OK, pollA.StatusCode);
            var info = JsonSerializer.Deserialize(await pollA.Content.ReadAsStringAsync(), AiHostJsonContext.Default.SpeechJobInfo)!;
            if (info.Status == SpeechJobStatuses.Completed)
            {
                break;
            }

            await Task.Delay(25);
        }

        // Device A can read its own audio.
        using var audioA = await lan.SendAsync(Signed(devA, HttpMethod.Get, Routes.SpeechJobs + "/" + jobAId + "/audio", token: tokenA));
        Assert.Equal(HttpStatusCode.OK, audioA.StatusCode);

        // Device B (same app_id!) cannot read job status, cancel it, or download its audio.
        using var getByB = await lan.SendAsync(Signed(devB, HttpMethod.Get, Routes.SpeechJobs + "/" + jobAId, token: tokenB));
        Assert.Equal(HttpStatusCode.NotFound, getByB.StatusCode);
        using var cancelByB = await lan.SendAsync(Signed(devB, HttpMethod.Delete, Routes.SpeechJobs + "/" + jobAId, token: tokenB));
        Assert.Equal(HttpStatusCode.NotFound, cancelByB.StatusCode);
        using var audioByB = await lan.SendAsync(Signed(devB, HttpMethod.Get, Routes.SpeechJobs + "/" + jobAId + "/audio", token: tokenB));
        Assert.Equal(HttpStatusCode.NotFound, audioByB.StatusCode);

        // OwnerKey formatting isolates Device A's speech audio from Device B and local host.
        Assert.NotNull(voice.Jobs.ReadResult(ClientPrincipal.FormatOwnerKey(sharedApp, devA.DeviceId), jobAId));
        Assert.Null(voice.Jobs.ReadResult(ClientPrincipal.FormatOwnerKey(sharedApp, devB.DeviceId), jobAId));
        Assert.Null(voice.Jobs.ReadResult(ClientPrincipal.FormatOwnerKey(sharedApp, ClientPrincipal.LocalDevice), jobAId));
    }

    [Fact]
    public async Task Paused_paired_device_is_blocked_on_all_heavy_lan_routes_and_remote_ease_off_is_forbidden()
    {
        using var voiceDir = new TestRoot();
        var voice = new VoiceService(new VoiceServiceOptions
        {
            VoicesDirectory = Path.Combine(voiceDir.Path, "voices"),
            OutputDirectory = Path.Combine(voiceDir.Path, "out"),
        }, new FakeSpeechEngine());
        await using var host = await TestHost.StartAsync(voice: voice);
        await using var remote = new RemoteAccess(host.Runtime, new RemoteAccessOptions
        {
            DataDirectory = host.RootPath,
            KeyProtector = new TestKeyProtector(),
            RevokeDevice = id => host.Registry.RevokeDevice(id),
            BindAddress = IPAddress.Loopback,
            AllowSource = _ => true,
            PortOverride = 0,
            HostName = "Desk PC",
            Addresses = () => ["192.168.1.20"],
        });
        await remote.ApplyAsync(new RemoteSettings { Enabled = true });
        using var lan = CreatePinnedLanClient(remote);

        var dev = await PairDeviceAsync(remote, lan, "Laptop");
        var token = await ApproveRemoteAppAsync(host, lan, dev, "com.mindthaapp.client");

        // Even before pausing, a remote device cannot invoke POST /host/ease-off.
        using var remoteEaseOff = await lan.SendAsync(Signed(dev, HttpMethod.Post, Routes.EaseOff,
            """{"reason":"remote","ttl_ms":30000,"reserved_bytes":1000000}""", token));
        Assert.Equal(HttpStatusCode.Forbidden, remoteEaseOff.StatusCode);

        // Now pause the device: DeviceGate.Check must block every heavy/stateful route with 403 device_paused.
        remote.SetPaused(dev.DeviceId!, app: null, paused: true);
        var heavyRoutes = new (HttpMethod Method, string Path, string? Body)[]
        {
            (HttpMethod.Post, Routes.ImageUpscales, "{}"),
            (HttpMethod.Post, Routes.VideoJoins, "{}"),
            (HttpMethod.Post, Routes.SpeechJobs, """{"builtin_voice":"af_heart","text":"hi"}"""),
            (HttpMethod.Post, Routes.Voices, """{"name":"v","consent":"own_voice","sample_base64":""}"""),
            (HttpMethod.Post, Routes.Tokenize, """{"input":"hello"}"""),
            (HttpMethod.Post, Routes.DeviceModelLoad, """{"model":"m"}"""),
            (HttpMethod.Put, Routes.DevicePlacement, """{"compute":"auto"}"""),
            (HttpMethod.Post, Routes.EaseOff, """{"ttl_ms":5000}"""),
        };

        foreach (var (method, path, body) in heavyRoutes)
        {
            using var resp = await lan.SendAsync(Signed(dev, method, path, body, token));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
            var text = await resp.Content.ReadAsStringAsync();
            Assert.Contains(ErrorCodes.DevicePaused, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Loopback_server_refuses_different_user_and_unresolved_caller_on_ping_and_status()
    {
        foreach (var badResult in new CallerIdentity?[]
        {
            new CallerIdentity(42, null, @"C:\other\app.exe", Verified: false, SameUser: false),
            null,
        })
        {
            await using var host = await TestHost.StartAsync();
            var token = await host.GetTokenAsync();
            await using var server = await AiHostServer.StartAsync(host.Runtime, new AiHostServerOptions
            {
                TestMode = true,
                Ports = [0],
                CallerResolver = new FailingCallerResolver(badResult),
            });
            using var http = new HttpClient { BaseAddress = new Uri(server.BaseUrl) };

            using var ping = await http.GetAsync(Routes.Ping);
            Assert.Equal(HttpStatusCode.Forbidden, ping.StatusCode);
            Assert.Contains(ErrorCodes.AccessDenied, await ping.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            using var statusReq = new HttpRequestMessage(HttpMethod.Get, Routes.Status);
            statusReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var status = await http.SendAsync(statusReq);
            Assert.Equal(HttpStatusCode.Forbidden, status.StatusCode);
            Assert.Contains(ErrorCodes.AccessDenied, await status.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }
}
