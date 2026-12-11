using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Tests.Remote;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// GET /host/inbox and per-capability consent for paired devices over real TLS with signed requests
/// (docs/api-v1.md "Inbox", docs/client-mode-v1.md 5.7 "Capabilities").
/// </summary>
public sealed class DeviceInboxTests : IAsyncLifetime
{
    private const string AppId = "com.mindthaapp.aiportal";
    private const string Prompt = "zebra-secret-prompt lighthouse";
    private const string Negative = "quokka-negative-text";
    private const long Seed = 918273645;

    private static readonly string ImageBody =
        $$"""{ "prompt": "{{Prompt}}", "negative_prompt": "{{Negative}}", "steps": 4, "seed": {{Seed}} }""";

    private const string VideoBody = """{ "prompt": "waves", "frames": 9 }""";

    private TestHost _host = null!;
    private RemoteAccess _remote = null!;
    private HttpClient _http = null!;
    private FakeGenerationEngine _engine = null!;
    private GenerationService _service = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        _engine = new FakeGenerationEngine();
        _service = new GenerationService(new GenerationServiceOptions
        {
            Runtime = _host.Runtime,
            Scheduler = _host.Scheduler,
            Engine = _engine,
            Models = new FakeGenerationModels(Path.Combine(_host.RootPath, "models")),
            Output = new GenerationOutputFolder(Path.Combine(_host.RootPath, "generated")),
        });
        _service.MapRoutes(_host.Runtime.Pipeline);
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
        await _service.DisposeAsync();
        await _remote.DisposeAsync();
        await _host.DisposeAsync();
    }

    private static string Pad(string b64Url)
    {
        var s = b64Url.Replace('-', '+').Replace('_', '/');
        return s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private sealed record Device(PairingClient Client, string Token)
    {
        public string Id => Client.DeviceId!;
    }

    private async Task<Device> PairWithTokenAsync(string name)
    {
        var offer = _remote.StartPairing();
        var client = new PairingClient(name);
        using var started = await _http.PostAsync(RemoteApi.PairStartPath,
            Json(JsonSerializer.Serialize(client.Start(offer.Code), AiHostJsonContext.Default.PairStartRequest)));
        var start = JsonSerializer.Deserialize(await started.Content.ReadAsStringAsync(), AiHostJsonContext.Default.PairStartResponse)!;
        Assert.True(client.VerifyHost(start, offer.Code, Convert.FromBase64String(Pad(offer.Fingerprint))));
        using var finished = await _http.PostAsync(RemoteApi.PairFinishPath,
            Json(JsonSerializer.Serialize(client.Finish(offer.Code, start), AiHostJsonContext.Default.PairFinishRequest)));
        var done = JsonSerializer.Deserialize(await finished.Content.ReadAsStringAsync(), AiHostJsonContext.Default.PairFinishResponse)!;
        Assert.True(client.VerifyDone(done, offer.Code, start));

        var (status, created, _) = await CallAsync(client, HttpMethod.Post, Routes.AuthRequests,
            $$"""{ "app_id": "{{AppId}}", "app_name": "AI Portal" }""");
        Assert.Equal(HttpStatusCode.Accepted, status);
        var id = created.GetProperty("request_id").GetString()!;
        await _host.Registry.ApproveAsync(id, default);
        var (_, poll, _) = await CallAsync(client, HttpMethod.Get, $"{Routes.AuthRequests}/{id}?wait_ms=1000");
        Assert.True(_remote.SetModelControl(client.DeviceId!, true));
        return new Device(client, poll.GetProperty("token").GetString()!);
    }

    private async Task<(HttpStatusCode Status, JsonElement Body, string Text)> CallAsync(PairingClient client, HttpMethod method,
        string target, string? json = null, string? token = null)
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
        var isJson = text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('[');
        return (response.StatusCode, isJson ? JsonDocument.Parse(text).RootElement.Clone() : default, text);
    }

    private Task<(HttpStatusCode Status, JsonElement Body, string Text)> CallAsync(Device d, HttpMethod method, string target,
        string? json = null) => CallAsync(d.Client, method, target, json, d.Token);

    private async Task<string> CreateAsync(Device d, string kind = ModelKinds.Image, string? body = null)
    {
        var (status, job, text) = await CallAsync(d, HttpMethod.Post, Routes.JobsFor(kind)!, body ?? (kind == ModelKinds.Image ? ImageBody : VideoBody));
        Assert.True(status == HttpStatusCode.Accepted, text);
        var id = job.GetProperty("id").GetString()!;
        await WaitDoneAsync(() => CallAsync(d, HttpMethod.Get, $"{Routes.JobsFor(kind)}/{id}"));
        return id;
    }

    private async Task<string> CreateLocalAsync(string token)
    {
        using var response = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.ImageJobs, token, ImageBody));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, text);
        var id = JsonDocument.Parse(text).RootElement.GetProperty("id").GetString()!;
        await WaitDoneAsync(async () =>
        {
            using var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, $"{Routes.ImageJobs}/{id}", token));
            var t = await r.Content.ReadAsStringAsync();
            return (r.StatusCode, JsonDocument.Parse(t).RootElement.Clone(), t);
        });
        return id;
    }

    private static async Task WaitDoneAsync(Func<Task<(HttpStatusCode, JsonElement Body, string)>> read)
    {
        for (var i = 0; i < 400; i++)
        {
            var (_, job, _) = await read();
            if (job.GetProperty("state").GetString() is GenerationJobStates.Succeeded or GenerationJobStates.Failed)
            {
                return;
            }

            await Task.Delay(25);
        }

        Assert.Fail("The job never finished.");
    }

    private static List<string> Ids(JsonElement inbox) =>
        [.. inbox.GetProperty("data").EnumerateArray().Select(i => i.GetProperty("id").GetString()!)];

    private static string Code(JsonElement body) => body.GetProperty("error").GetProperty("code").GetString()!;

    [Fact]
    public async Task EachCallerSeesOnlyItsOwnJobs()
    {
        var a = await PairWithTokenAsync("Phone A");
        var b = await PairWithTokenAsync("Phone B");
        var pcToken = await _host.GetTokenAsync(AppId); // the same app id on this PC
        var jobA = await CreateAsync(a);
        var jobB = await CreateAsync(b);
        var jobPc = await CreateLocalAsync(pcToken);

        var (status, inboxA, _) = await CallAsync(a, HttpMethod.Get, Routes.Inbox);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([jobA], Ids(inboxA));

        var (_, inboxB, _) = await CallAsync(b, HttpMethod.Get, Routes.Inbox);
        Assert.Equal([jobB], Ids(inboxB));

        using var pcResponse = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.Inbox, pcToken));
        Assert.Equal(HttpStatusCode.OK, pcResponse.StatusCode);
        Assert.Equal([jobPc], Ids(JsonDocument.Parse(await pcResponse.Content.ReadAsStringAsync()).RootElement));

        // Another caller's id is no cursor: refused like any unknown id, nothing of that job is returned.
        var (refused, body, text) = await CallAsync(a, HttpMethod.Get, $"{Routes.Inbox}?before={jobB}");
        Assert.Equal(HttpStatusCode.BadRequest, refused);
        Assert.Equal(ErrorCodes.InvalidRequest, Code(body));
        Assert.DoesNotContain(jobB, text.Replace($"?before={jobB}", ""), StringComparison.Ordinal);

        // Device A cannot read device B's job by id either (the existing per-owner rule).
        var (other, _, _) = await CallAsync(a, HttpMethod.Get, $"{Routes.ImageJobs}/{jobB}");
        Assert.Equal(HttpStatusCode.NotFound, other);
    }

    [Fact]
    public async Task TheInboxCarriesTitlesOnlyAndNoPromptPathOrSeed()
    {
        var a = await PairWithTokenAsync("Phone A");
        var job = await CreateAsync(a);

        var (status, inbox, text) = await CallAsync(a, HttpMethod.Get, Routes.Inbox);
        Assert.Equal(HttpStatusCode.OK, status);
        foreach (var leak in new[]
        {
            Prompt, "zebra", Negative, "quokka", Seed.ToString(System.Globalization.CultureInfo.InvariantCulture), "seed",
            "prompt", "model", _host.RootPath, _host.RootPath.Replace("\\", "\\\\"), ":\\\\", ".png", ".safetensors", "file_name",
        })
        {
            Assert.DoesNotContain(leak, text, StringComparison.OrdinalIgnoreCase);
        }

        var item = Assert.Single(inbox.GetProperty("data").EnumerateArray());
        Assert.Equal(
            ["created_at", "finished_at", "id", "kind", "result_url", "status", "title"],
            item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(job, item.GetProperty("id").GetString());
        Assert.Equal(InboxKinds.Image, item.GetProperty("kind").GetString());
        Assert.Equal("Picture", item.GetProperty("title").GetString());
        Assert.Equal(GenerationJobStates.Succeeded, item.GetProperty("status").GetString());
        Assert.Equal($"{Routes.ImageJobs}/{job}/result", item.GetProperty("result_url").GetString());
        Assert.Equal(JsonValueKind.Null, inbox.TryGetProperty("next_before", out var next) ? next.ValueKind : JsonValueKind.Null);

        // The result link works for the owner.
        var (result, _, _) = await CallAsync(a.Client, HttpMethod.Get, $"{Routes.ImageJobs}/{job}/result", token: a.Token);
        Assert.Equal(HttpStatusCode.OK, result);
    }

    [Fact]
    public async Task ResultUrlIsLeftOutOnceTheFileIsGone()
    {
        var a = await PairWithTokenAsync("Phone A");
        var job = await CreateAsync(a);

        // Test data only: the result file under this test's own temporary root.
        var (_, record, _) = await CallAsync(a, HttpMethod.Get, $"{Routes.ImageJobs}/{job}");
        var name = record.GetProperty("result").GetProperty("file_name").GetString()!;
        var file = Directory.EnumerateFiles(Path.Combine(_host.RootPath, "generated"), name, SearchOption.AllDirectories).Single();
        File.Delete(file);

        var (_, inbox, _) = await CallAsync(a, HttpMethod.Get, Routes.Inbox);
        var item = Assert.Single(inbox.GetProperty("data").EnumerateArray());
        Assert.Equal(job, item.GetProperty("id").GetString());
        Assert.False(item.TryGetProperty("result_url", out _));
    }

    [Fact]
    public async Task PagesComeNewestFirstWithACursor()
    {
        var a = await PairWithTokenAsync("Phone A");
        var first = await CreateAsync(a);
        var second = await CreateAsync(a);
        var third = await CreateAsync(a);

        var (_, page1, _) = await CallAsync(a, HttpMethod.Get, $"{Routes.Inbox}?limit=2");
        Assert.Equal([third, second], Ids(page1));
        var cursor = page1.GetProperty("next_before").GetString()!;
        Assert.Equal(second, cursor);

        var (_, page2, _) = await CallAsync(a, HttpMethod.Get, $"{Routes.Inbox}?limit=2&before={cursor}");
        Assert.Equal([first], Ids(page2));
        Assert.False(page2.TryGetProperty("next_before", out _));

        foreach (var bad in new[] { "0", "101", "x", "-1" })
        {
            var (status, body, _) = await CallAsync(a, HttpMethod.Get, $"{Routes.Inbox}?limit={bad}");
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(ErrorCodes.InvalidRequest, Code(body));
        }
    }

    [Fact]
    public async Task AKindTheDeviceMayNotUseIsNotListed()
    {
        var a = await PairWithTokenAsync("Phone A");
        var image = await CreateAsync(a);
        var video = await CreateAsync(a, ModelKinds.Video);

        Assert.True(_remote.SetDeviceCapability(a.Id, DeviceCapabilities.Images, allowed: false));
        var (_, inbox, _) = await CallAsync(a, HttpMethod.Get, Routes.Inbox);
        Assert.Equal([video], Ids(inbox));

        Assert.True(_remote.SetDeviceCapability(a.Id, DeviceCapabilities.Video, allowed: false));
        (_, inbox, _) = await CallAsync(a, HttpMethod.Get, Routes.Inbox);
        Assert.Empty(Ids(inbox));

        Assert.True(_remote.SetDeviceCapability(a.Id, DeviceCapabilities.Images, allowed: true));
        (_, inbox, _) = await CallAsync(a, HttpMethod.Get, Routes.Inbox);
        Assert.Equal([image], Ids(inbox));
    }

    public static TheoryData<string, string, string, string?> RefusedRoutes => new()
    {
        { DeviceCapabilities.Chat, "POST", Routes.ChatCompletions, """{ "messages": [ { "role": "user", "content": "hi" } ] }""" },
        { DeviceCapabilities.Embeddings, "POST", Routes.Embeddings, """{ "input": "hi" }""" },
        { DeviceCapabilities.Images, "POST", Routes.ImageJobs, ImageBody },
        { DeviceCapabilities.Video, "POST", Routes.VideoJobs, VideoBody },
        { DeviceCapabilities.Voice, "POST", Routes.SpeechJobs, """{ "text": "hi" }""" },
    };

    [Theory]
    [MemberData(nameof(RefusedRoutes))]
    public async Task ASwitchedOffCapabilityIsRefusedWithItsName(string capability, string method, string path, string? body)
    {
        var a = await PairWithTokenAsync("Phone A");
        var b = await PairWithTokenAsync("Phone B");
        Assert.True(_remote.SetDeviceCapability(a.Id, capability, allowed: false));

        var (status, error, _) = await CallAsync(a, new HttpMethod(method), path, body);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(ErrorCodes.CapabilityNotAllowed, Code(error));
        Assert.Equal(capability, error.GetProperty("error").GetProperty("details").GetProperty("capability").GetString());
        Assert.Empty(_engine.Launches);

        // Another device and the apps on this PC are not affected.
        var (other, otherBody, _) = await CallAsync(b, new HttpMethod(method), path, body);
        Assert.False(other == HttpStatusCode.Forbidden && Code(otherBody) == ErrorCodes.CapabilityNotAllowed);
        var pcToken = await _host.GetTokenAsync(AppId);
        using var local = await _host.Http.SendAsync(_host.Authed(new HttpMethod(method), path, pcToken, body));
        Assert.DoesNotContain(ErrorCodes.CapabilityNotAllowed, await local.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Switched on again: the next call passes the capability check.
        Assert.True(_remote.SetDeviceCapability(a.Id, capability, allowed: true));
        var (again, againBody, _) = await CallAsync(a, new HttpMethod(method), path, body);
        Assert.False(again == HttpStatusCode.Forbidden && Code(againBody) == ErrorCodes.CapabilityNotAllowed);
    }

    [Fact]
    public async Task AnUnlistedRouteIsRefusedForADeviceEvenWhenSigned()
    {
        var a = await PairWithTokenAsync("Phone A");
        foreach (var (method, path) in new[] { ("GET", "/host/not-a-route"), ("POST", "/v1/not-a-route"), ("PUT", Routes.Status) })
        {
            var (status, body, _) = await CallAsync(a, new HttpMethod(method), path, method == "GET" ? null : "{}");
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.Equal(ErrorCodes.NotFound, Code(body));
        }
    }

    [Fact]
    public async Task TheCapabilitiesListTheInboxAndTheSummaryCarriesTheDeniedSet()
    {
        var a = await PairWithTokenAsync("Phone A");
        var (_, caps, _) = await CallAsync(a, HttpMethod.Get, Routes.Capabilities);
        Assert.Contains(EndpointNames.Inbox, caps.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()));

        Assert.Empty(_remote.Snapshot().Devices.Single().DeniedCapabilities);
        Assert.True(_remote.SetDeviceCapability(a.Id, DeviceCapabilities.Voice, allowed: false));
        Assert.True(_remote.SetDeviceCapability(a.Id, DeviceCapabilities.Chat, allowed: false));
        Assert.True(_remote.SetDeviceCapability(a.Id, DeviceCapabilities.Chat, allowed: false)); // twice: no duplicate
        Assert.Equal([DeviceCapabilities.Chat, DeviceCapabilities.Voice], _remote.Snapshot().Devices.Single().DeniedCapabilities);
        Assert.False(_remote.SetDeviceCapability("dev_unknown", DeviceCapabilities.Chat, allowed: false));
        Assert.Throws<ArgumentException>(() => _remote.SetDeviceCapability(a.Id, "music", allowed: false));

        // Saved with the atomic device file: a fresh store reads the same set.
        Assert.Equal([DeviceCapabilities.Chat, DeviceCapabilities.Voice], new DeviceStore(_host.RootPath).Find(a.Id)!.DeniedCapabilities);
    }
}
