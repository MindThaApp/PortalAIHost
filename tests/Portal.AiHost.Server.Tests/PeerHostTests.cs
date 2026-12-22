using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Remote.Peers;
using Portal.AiHost.Core.Voice;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// Two in-process Portal AI Host instances testing real Peer Host pairing, pinned+signed E2E forwarding
/// for ALL job types (chat, image, video, speech), unpaired-target rejection, and offline/local-fallback transitions.
/// </summary>
public sealed class PeerHostTests : IAsyncLifetime
{
    private readonly TestRoot _peerStoreRoot = new();
    private readonly FakeGenerationEngine _genEngineA = new();
    private readonly FakeGenerationEngine _genEngineB = new();
    private readonly FakeSpeechEngine _speechEngineA = new();
    private readonly FakeSpeechEngine _speechEngineB = new();

    private TestHost _hostA = null!;
    private TestHost _hostB = null!;
    private RemoteAccess _remoteB = null!;
    private PeerHostHub _peersA = null!;
    private GenerationService _genA = null!;
    private GenerationService _genB = null!;
    private bool _fallbackToLocal;

    private sealed class TestSecretProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => [0x7B, .. plaintext.Select(b => (byte)(b ^ 0x5A))];
        public byte[] Unprotect(byte[] protectedData) =>
            protectedData.Length > 0 && protectedData[0] == 0x7B
                ? protectedData[1..].Select(b => (byte)(b ^ 0x5A)).ToArray()
                : throw new InvalidOperationException("Corrupt test secret.");
    }

    public async ValueTask InitializeAsync()
    {
        var voicesDirB = Path.Combine(_peerStoreRoot.Path, "voices-b");
        var outDirB = Path.Combine(_peerStoreRoot.Path, "speech-b");
        var voiceB = new VoiceService(new VoiceServiceOptions
        {
            VoicesDirectory = voicesDirB,
            OutputDirectory = outDirB,
        }, _speechEngineB);

        _hostB = await TestHost.StartAsync(
            chat: new FakeEngineOptions { Reply = "hello from studio pc", TokenDelay = TimeSpan.FromMilliseconds(5) },
            withModels: true,
            voice: voiceB);

        _genB = new GenerationService(new GenerationServiceOptions
        {
            Runtime = _hostB.Runtime,
            Scheduler = _hostB.Scheduler,
            Engine = _genEngineB,
            Models = new FakeGenerationModels(Path.Combine(_hostB.RootPath, "gen-models")),
            Output = new GenerationOutputFolder(Path.Combine(_hostB.RootPath, "gen-out")),
            CancelWait = TimeSpan.FromSeconds(5),
        });
        _genB.MapRoutes(_hostB.Runtime.Pipeline);

        var portB = ReserveLoopbackPort();
        _remoteB = new RemoteAccess(_hostB.Runtime, new RemoteAccessOptions
        {
            DataDirectory = _hostB.RootPath,
            KeyProtector = new TestKeyProtector(),
            RevokeDevice = id => _hostB.Registry.RevokeDevice(id),
            BindAddress = IPAddress.Loopback,
            AllowSource = _ => true,
            PortOverride = portB,
            HostName = "Studio PC",
            Addresses = () => ["127.0.0.1"],
        });
        await _remoteB.ApplyAsync(new RemoteSettings { Enabled = true });

        var peerStore = new PeerHostStore(_peerStoreRoot.Path, new TestSecretProtector(), allowLoopback: true);
        _peersA = new PeerHostHub(peerStore, new PeerHostHubOptions
        {
            AllowLoopback = true,
            HealthCheckInterval = Timeout.InfiniteTimeSpan,
            AutoRequestToken = false,
            FallbackToLocal = () => Volatile.Read(ref _fallbackToLocal),
            RetryAfterMs = 250,
        });

        var voiceA = new VoiceService(new VoiceServiceOptions
        {
            VoicesDirectory = Path.Combine(_peerStoreRoot.Path, "voices-a"),
            OutputDirectory = Path.Combine(_peerStoreRoot.Path, "speech-a"),
        }, _speechEngineA);

        _hostA = await TestHost.StartAsync(
            chat: new FakeEngineOptions { Reply = "local host fallback", TokenDelay = TimeSpan.FromMilliseconds(5) },
            withModels: true,
            voice: voiceA,
            peerHosts: _peersA);

        _genA = new GenerationService(new GenerationServiceOptions
        {
            Runtime = _hostA.Runtime,
            Scheduler = _hostA.Scheduler,
            Engine = _genEngineA,
            Models = new FakeGenerationModels(Path.Combine(_hostA.RootPath, "gen-models-a")),
            Output = new GenerationOutputFolder(Path.Combine(_hostA.RootPath, "gen-out-a")),
            CancelWait = TimeSpan.FromSeconds(5),
        });
        _genA.MapRoutes(_hostA.Runtime.Pipeline);
    }

    public async ValueTask DisposeAsync()
    {
        _peersA.Dispose();
        await _remoteB.DisposeAsync();
        await _genA.DisposeAsync();
        await _genB.DisposeAsync();
        await _hostA.DisposeAsync();
        await _hostB.DisposeAsync();
        _peerStoreRoot.Dispose();
    }

    private static int ReserveLoopbackPort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private async Task<PeerHostSummary> PairAndApproveAsync(string name = "Studio PC")
    {
        var offer = _remoteB.StartPairing();
        var listing = await _peersA.PairAsync(new PeerPairCommand
        {
            Address = "127.0.0.1",
            Port = _remoteB.Port,
            Code = offer.Code,
            Name = name,
            DeviceName = "Desk PC",
        });
        var peer = Assert.Single(listing.Peers, p => p.Name == name);
        Assert.True(peer.Paired);

        var tokenTask = _peersA.RequestTokenAsync(peer.Id);
        AccessRequestInfo? pending = null;
        for (var i = 0; i < 60; i++)
        {
            pending = _hostB.Registry.PendingRequests.FirstOrDefault();
            if (pending is not null)
            {
                break;
            }

            await Task.Delay(25);
        }

        Assert.NotNull(pending);
        await _hostB.Registry.ApproveAsync(pending.RequestId, default);
        var tokenOutcome = await tokenTask;
        Assert.Equal(TokenOutcome.Approved, tokenOutcome);
        Assert.True(_remoteB.SetModelControl(peer.DeviceId!, true));

        var tested = await _peersA.TestAsync(peer.Id);
        var updated = Assert.Single(tested.Peers, p => p.Id == peer.Id);
        Assert.Equal(BackendStatuses.Running, updated.Status);
        Assert.True(updated.HasToken);
        return updated;
    }

    private async Task<JsonElement> WaitForJobAsync(
        string routePrefix,
        string jobId,
        string appToken,
        string peerId,
        string statusField = "state",
        params string[] targetStates)
    {
        JsonElement last = default;
        for (var i = 0; i < 120; i++)
        {
            using var req = _hostA.Authed(HttpMethod.Get, $"{routePrefix}/{jobId}", appToken);
            req.Headers.Add(HeaderNames.PeerHost, peerId);
            using var resp = await _hostA.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            last = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.Clone();
            var state = last.GetProperty(statusField).GetString();
            if (targetStates.Contains(state, StringComparer.Ordinal))
            {
                return last;
            }

            await Task.Delay(25);
        }

        Assert.Fail($"Job {routePrefix}/{jobId} did not reach [{string.Join(",", targetStates)}]: {last}");
        return last;
    }

    [Fact]
    public async Task Paired_peer_host_executes_chat_image_video_and_speech_over_e2e_channel()
    {
        var peer = await PairAndApproveAsync();
        Assert.True(peer.SupportsChat);
        Assert.True(peer.SupportsImage);
        Assert.True(peer.SupportsVideo);
        Assert.True(peer.SupportsSpeech);

        var appToken = await _hostA.GetTokenAsync();

        // /host/capabilities reflects peer capabilities.
        using (var capReq = _hostA.Authed(HttpMethod.Get, Routes.Capabilities, appToken))
        using (var capResp = await _hostA.Http.SendAsync(capReq))
        {
            Assert.Equal(HttpStatusCode.OK, capResp.StatusCode);
            var caps = JsonDocument.Parse(await capResp.Content.ReadAsStringAsync()).RootElement;
            Assert.True(caps.GetProperty("generation").GetProperty("image").GetBoolean());
            Assert.True(caps.GetProperty("generation").GetProperty("video").GetBoolean());
            Assert.True(caps.GetProperty("voice").GetProperty("speech").GetBoolean());
        }

        // 1. Chat job (non-streaming + model prefix) -> routed to Host B over E2E channel.
        var chatLoadsA = _hostA.Chat.LoadCount;
        using (var chatReq = _hostA.Authed(HttpMethod.Post, Routes.ChatCompletions, appToken,
            $$"""{ "model": "{{peer.Id}}/qwen3-30b-a3b-q4km", "messages": [{ "role": "user", "content": "hi peer" }] }"""))
        using (var chatResp = await _hostA.Http.SendAsync(chatReq))
        {
            Assert.Equal(HttpStatusCode.OK, chatResp.StatusCode);
            var json = JsonDocument.Parse(await chatResp.Content.ReadAsStringAsync()).RootElement;
            var content = json.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            Assert.Equal("hello from studio pc", content);
        }
        Assert.Equal(chatLoadsA, _hostA.Chat.LoadCount);

        // 2. Chat job (streaming SSE) -> routed to Host B over E2E channel.
        using (var streamReq = _hostA.Authed(HttpMethod.Post, Routes.ChatCompletions, appToken,
            """{ "messages": [{ "role": "user", "content": "stream" }], "stream": true }"""))
        {
            streamReq.Headers.Add(HeaderNames.PeerHost, peer.Id);
            using var streamResp = await _hostA.Http.SendAsync(streamReq);
            Assert.Equal(HttpStatusCode.OK, streamResp.StatusCode);
            var sse = await streamResp.Content.ReadAsStringAsync();
            Assert.Contains("studio", sse);
            Assert.Contains("pc", sse);
            Assert.Contains("[DONE]", sse);
        }
        Assert.Equal(chatLoadsA, _hostA.Chat.LoadCount);

        // 3. Image job -> created on Host B, polled on Host A, downloaded via E2E channel.
        using (var imgReq = _hostA.Authed(HttpMethod.Post, Routes.ImageJobs, appToken,
            """{ "prompt": "a mountain sunrise", "width": 512, "height": 512, "steps": 4, "seed": 42 }"""))
        {
            imgReq.Headers.Add(HeaderNames.PeerHost, peer.Id);
            using var imgResp = await _hostA.Http.SendAsync(imgReq);
            Assert.Equal(HttpStatusCode.Accepted, imgResp.StatusCode);
            var imgId = JsonDocument.Parse(await imgResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
            var doneImg = await WaitForJobAsync(Routes.ImageJobs, imgId, appToken, peer.Id, "state", GenerationJobStates.Succeeded);
            Assert.Equal(1.0, doneImg.GetProperty("progress").GetDouble());

            using var dlReq = _hostA.Authed(HttpMethod.Get, $"{Routes.ImageJobs}/{imgId}/result", appToken);
            using var dlResp = await _hostA.Http.SendAsync(dlReq);
            Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);
            Assert.True((await dlResp.Content.ReadAsByteArrayAsync()).Length > 0);
        }
        Assert.Contains(_genEngineB.Launches, l => l.Kind == ModelKinds.Image);
        Assert.Empty(_genEngineA.Launches);

        // 4. Video job -> created on Host B, polled on Host A, downloaded via E2E channel.
        using (var vidReq = _hostA.Authed(HttpMethod.Post, Routes.VideoJobs, appToken,
            """{ "prompt": "waves on shore", "width": 512, "height": 512, "steps": 4, "frames": 9, "seed": 7 }"""))
        {
            vidReq.Headers.Add(HeaderNames.PeerHost, peer.Id);
            using var vidResp = await _hostA.Http.SendAsync(vidReq);
            Assert.Equal(HttpStatusCode.Accepted, vidResp.StatusCode);
            var vidId = JsonDocument.Parse(await vidResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
            await WaitForJobAsync(Routes.VideoJobs, vidId, appToken, peer.Id, "state", GenerationJobStates.Succeeded);

            using var dlReq = _hostA.Authed(HttpMethod.Get, $"{Routes.VideoJobs}/{vidId}/result", appToken);
            using var dlResp = await _hostA.Http.SendAsync(dlReq);
            Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);
            Assert.True((await dlResp.Content.ReadAsByteArrayAsync()).Length > 0);
        }
        Assert.Contains(_genEngineB.Launches, l => l.Kind == ModelKinds.Video);
        Assert.DoesNotContain(_genEngineA.Launches, l => l.Kind == ModelKinds.Video);

        // 5. Speech job -> synthesized on Host B, downloaded as WAV from Host A over E2E channel.
        using (var ttsReq = _hostA.Authed(HttpMethod.Post, Routes.SpeechJobs, appToken,
            """{ "builtin_voice": "af_heart", "text": "Hello from the peer host.", "speed": 1.0 }"""))
        {
            ttsReq.Headers.Add(HeaderNames.PeerHost, peer.Id);
            using var ttsResp = await _hostA.Http.SendAsync(ttsReq);
            Assert.Equal(HttpStatusCode.Accepted, ttsResp.StatusCode);
            var ttsId = JsonDocument.Parse(await ttsResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
            await WaitForJobAsync(Routes.SpeechJobs, ttsId, appToken, peer.Id, "status", "completed");

            using var audioReq = _hostA.Authed(HttpMethod.Get, $"{Routes.SpeechJobs}/{ttsId}/audio", appToken);
            using var audioResp = await _hostA.Http.SendAsync(audioReq);
            Assert.Equal(HttpStatusCode.OK, audioResp.StatusCode);
            var wav = await audioResp.Content.ReadAsByteArrayAsync();
            Assert.True(wav.Length > 44);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        }
        Assert.NotEmpty(_speechEngineB.Chunks);
        Assert.Empty(_speechEngineA.Chunks);
    }

    [Fact]
    public async Task Unpaired_or_removed_peer_target_is_rejected_and_never_forwarded()
    {
        Volatile.Write(ref _fallbackToLocal, true); // even with fallback on, unpaired targets are rejected loudly
        var appToken = await _hostA.GetTokenAsync();
        var chatLoadsB = _hostB.Chat.LoadCount;

        // Direct VerifyPairedPeer rejection check.
        var ex = Assert.Throws<ApiException>(() => _peersA.VerifyPairedPeer("unpaired-host"));
        Assert.Equal(ErrorCodes.AccessDenied, ex.Code);

        // 1. Explicit X-Portal-Peer-Host header for an unpaired host across all 4 job types.
        foreach (var (path, body) in new (string, string)[]
        {
            (Routes.ChatCompletions, """{ "messages": [{ "role": "user", "content": "hi" }] }"""),
            (Routes.ImageJobs, """{ "prompt": "cat", "width": 512, "height": 512, "steps": 4 }"""),
            (Routes.VideoJobs, """{ "prompt": "dog", "width": 512, "height": 512, "steps": 4, "frames": 9 }"""),
            (Routes.SpeechJobs, """{ "builtin_voice": "af_heart", "text": "hello" }"""),
        })
        {
            using var req = _hostA.Authed(HttpMethod.Post, path, appToken, body);
            req.Headers.Add(HeaderNames.PeerHost, "rogue-pc");
            using var resp = await _hostA.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            var err = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("error");
            Assert.Equal(ErrorCodes.AccessDenied, err.GetProperty("code").GetString());
        }

        // 2. Explicit peer:<id>/model or peer/model syntax for an unpaired host.
        using (var req = _hostA.Authed(HttpMethod.Post, Routes.ChatCompletions, appToken,
            """{ "model": "peer:rogue/llama3", "messages": [{ "role": "user", "content": "hi" }] }"""))
        using (var resp = await _hostA.Http.SendAsync(req))
        {
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            var err = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("error");
            Assert.Equal(ErrorCodes.AccessDenied, err.GetProperty("code").GetString());
        }

        // 3. Pair then remove -> unpaired target is immediately rejected and never hits Host B.
        var peer = await PairAndApproveAsync();
        _peersA.Remove(peer.Id);

        using (var afterRemove = _hostA.Authed(HttpMethod.Post, Routes.ChatCompletions, appToken,
            """{ "messages": [{ "role": "user", "content": "hi" }] }"""))
        {
            afterRemove.Headers.Add(HeaderNames.PeerHost, peer.Id);
            using var resp = await _hostA.Http.SendAsync(afterRemove);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }

        Assert.Equal(chatLoadsB, _hostB.Chat.LoadCount);
        Assert.Empty(_genEngineB.Launches);
        Assert.Empty(_speechEngineB.Chunks);
    }

    [Fact]
    public async Task Offline_peer_fails_fast_when_fallback_off_and_falls_back_locally_when_enabled()
    {
        var peer = await PairAndApproveAsync();
        var appToken = await _hostA.GetTokenAsync();

        // Take Host B offline and run health check -> peer becomes NotRunning (offline) while remaining paired.
        await _remoteB.ApplyAsync(new RemoteSettings { Enabled = false });
        await _peersA.RunHealthCheckAsync();

        var afterDrop = Assert.Single(_peersA.GetListing().Peers);
        Assert.Equal(BackendStatuses.NotRunning, afterDrop.Status);
        Assert.True(afterDrop.Paired);

        // Fallback OFF -> fail fast with 503 backend_unavailable on chat, image, video, and speech; never execute locally.
        var chatLoadsA = _hostA.Chat.LoadCount;
        Volatile.Write(ref _fallbackToLocal, false);
        foreach (var (path, body) in new (string, string)[]
        {
            (Routes.ChatCompletions, """{ "messages": [{ "role": "user", "content": "hi" }] }"""),
            (Routes.ImageJobs, """{ "prompt": "lake", "width": 512, "height": 512, "steps": 4 }"""),
            (Routes.VideoJobs, """{ "prompt": "wind", "width": 512, "height": 512, "steps": 4, "frames": 9 }"""),
            (Routes.SpeechJobs, """{ "builtin_voice": "af_heart", "text": "offline check" }"""),
        })
        {
            using var req = _hostA.Authed(HttpMethod.Post, path, appToken, body);
            req.Headers.Add(HeaderNames.PeerHost, peer.Id);
            using var resp = await _hostA.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
            var err = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("error");
            Assert.Equal(ErrorCodes.BackendUnavailable, err.GetProperty("code").GetString());
        }
        Assert.Equal(chatLoadsA, _hostA.Chat.LoadCount);
        Assert.Empty(_genEngineA.Launches);
        Assert.Empty(_speechEngineA.Chunks);

        // Enable "Fall back to this PC" -> Host A executes chat, image, and speech locally cleanly.
        Volatile.Write(ref _fallbackToLocal, true);
        using (var chatReq = _hostA.Authed(HttpMethod.Post, Routes.ChatCompletions, appToken,
            """{ "messages": [{ "role": "user", "content": "fallback" }] }"""))
        using (var chatResp = await _hostA.Http.SendAsync(chatReq))
        {
            Assert.Equal(HttpStatusCode.OK, chatResp.StatusCode);
            var reply = JsonDocument.Parse(await chatResp.Content.ReadAsStringAsync()).RootElement
                .GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            Assert.Equal("local host fallback", reply);
        }

        using (var imgReq = _hostA.Authed(HttpMethod.Post, Routes.ImageJobs, appToken,
            """{ "prompt": "local fallback lake", "width": 512, "height": 512, "steps": 4 }"""))
        using (var imgResp = await _hostA.Http.SendAsync(imgReq))
        {
            Assert.Equal(HttpStatusCode.Accepted, imgResp.StatusCode);
            var localImgId = JsonDocument.Parse(await imgResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
            await WaitForLocalJobAsync(Routes.ImageJobs, localImgId, appToken, "state", GenerationJobStates.Succeeded);
        }
        Assert.NotEmpty(_genEngineA.Launches);

        using (var ttsReq = _hostA.Authed(HttpMethod.Post, Routes.SpeechJobs, appToken,
            """{ "builtin_voice": "af_heart", "text": "local speech" }"""))
        using (var ttsResp = await _hostA.Http.SendAsync(ttsReq))
        {
            Assert.Equal(HttpStatusCode.Accepted, ttsResp.StatusCode);
            var localTtsId = JsonDocument.Parse(await ttsResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
            await WaitForLocalJobAsync(Routes.SpeechJobs, localTtsId, appToken, "status", "completed");
        }
        Assert.NotEmpty(_speechEngineA.Chunks);

        async Task WaitForLocalJobAsync(string prefix, string id, string token, string field, string want)
        {
            for (var i = 0; i < 120; i++)
            {
                using var req = _hostA.Authed(HttpMethod.Get, $"{prefix}/{id}", token);
                using var resp = await _hostA.Http.SendAsync(req);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement;
                if (doc.GetProperty(field).GetString() == want)
                {
                    return;
                }

                await Task.Delay(25);
            }

            Assert.Fail($"Local fallback job {prefix}/{id} did not reach {want}.");
        }

        // Bring Host B back online -> health check / TestAsync recovers peer to Running.
        await _remoteB.ApplyAsync(new RemoteSettings { Enabled = true });
        var recovered = Assert.Single((await _peersA.TestAsync(peer.Id)).Peers);
        Assert.Equal(BackendStatuses.Running, recovered.Status);
    }

    [Fact]
    public async Task Multiple_enabled_peers_refuse_unprefixed_requests_and_keep_capabilities_consistent()
    {
        // Pair Peer 1 (Host B) and turn it offline, then pair Peer 2 (Host C) online.
        var peer1 = await PairAndApproveAsync("Studio PC");
        await _remoteB.ApplyAsync(new RemoteSettings { Enabled = false });
        await _peersA.RunHealthCheckAsync();

        using var voiceRootC = new TestRoot();
        var voiceC = new VoiceService(new VoiceServiceOptions
        {
            VoicesDirectory = Path.Combine(voiceRootC.Path, "voices-c"),
            OutputDirectory = Path.Combine(voiceRootC.Path, "speech-c"),
        }, new FakeSpeechEngine());
        await using var hostC = await TestHost.StartAsync(
            chat: new FakeEngineOptions { Reply = "hello from peer c", TokenDelay = TimeSpan.FromMilliseconds(5) },
            withModels: true,
            voice: voiceC);
        await using var genC = new GenerationService(new GenerationServiceOptions
        {
            Runtime = hostC.Runtime,
            Scheduler = hostC.Scheduler,
            Engine = new FakeGenerationEngine(),
            Models = new FakeGenerationModels(Path.Combine(hostC.RootPath, "gen-models-c")),
            Output = new GenerationOutputFolder(Path.Combine(hostC.RootPath, "gen-out-c")),
            CancelWait = TimeSpan.FromSeconds(5),
        });
        genC.MapRoutes(hostC.Runtime.Pipeline);

        await using var remoteC = new RemoteAccess(hostC.Runtime, new RemoteAccessOptions
        {
            DataDirectory = hostC.RootPath,
            KeyProtector = new TestKeyProtector(),
            RevokeDevice = id => hostC.Registry.RevokeDevice(id),
            BindAddress = IPAddress.Loopback,
            AllowSource = _ => true,
            PortOverride = 0,
            HostName = "Render Rig",
            Addresses = () => ["127.0.0.1"],
        });
        await remoteC.ApplyAsync(new RemoteSettings { Enabled = true });
        Assert.True(remoteC.Listening, remoteC.Problem);

        var offerC = remoteC.StartPairing();
        var listingC = await _peersA.PairAsync(new PeerPairCommand
        {
            Address = "127.0.0.1",
            Port = remoteC.Port,
            Code = offerC.Code,
            Name = "Render Rig",
            DeviceName = "Desk PC",
        });
        var peer2 = Assert.Single(listingC.Peers, p => p.Name == "Render Rig");
        var tokTask = _peersA.RequestTokenAsync(peer2.Id);
        AccessRequestInfo? pending = null;
        for (var i = 0; i < 60 && pending is null; i++)
        {
            pending = hostC.Registry.PendingRequests.FirstOrDefault();
            if (pending is null) await Task.Delay(25);
        }
        Assert.NotNull(pending);
        await hostC.Registry.ApproveAsync(pending.RequestId, default);
        Assert.Equal(TokenOutcome.Approved, await tokTask);
        await _peersA.TestAsync(peer2.Id);

        // Both Peer 1 (offline) and Peer 2 (online) are Enabled.
        // 1. ActiveCapabilities must NOT advertise Peer 2's unprefixed capabilities while unprefixed requests are ambiguous.
        Assert.Null(_peersA.ActiveCapabilities());

        // 2. Unprefixed request must be refused clearly instead of silently picking Peer 1 (and failing offline) or falling back to Peer 2.
        var appToken = await _hostA.GetTokenAsync();
        using (var unprefixedReq = _hostA.Authed(HttpMethod.Post, Routes.ChatCompletions, appToken,
            """{ "messages": [{ "role": "user", "content": "hi" }] }"""))
        using (var unprefixedResp = await _hostA.Http.SendAsync(unprefixedReq))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unprefixedResp.StatusCode);
            var err = JsonDocument.Parse(await unprefixedResp.Content.ReadAsStringAsync()).RootElement.GetProperty("error");
            Assert.Equal(ErrorCodes.InvalidRequest, err.GetProperty("code").GetString());
        }

        // 3. Explicit peer2 prefix still routes cleanly to Peer 2.
        using (var explicitReq = _hostA.Authed(HttpMethod.Post, Routes.ChatCompletions, appToken,
            $$"""{ "model": "{{peer2.Id}}/qwen3-30b-a3b-q4km", "messages": [{ "role": "user", "content": "hi peer 2" }] }"""))
        using (var explicitResp = await _hostA.Http.SendAsync(explicitReq))
        {
            Assert.Equal(HttpStatusCode.OK, explicitResp.StatusCode);
            var content = JsonDocument.Parse(await explicitResp.Content.ReadAsStringAsync()).RootElement
                .GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            Assert.Equal("hello from peer c", content);
        }
    }
}
