using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>The "Works with" API: external models over the host's own routes, against a fake app on 127.0.0.1.</summary>
public sealed class ExternalBackendApiTests
{
    private const string AppId = "com.mindthaapp.voiceportal";
    private const string Hi = """[ { "role": "user", "content": "Hi" } ]""";

    /// <summary>A host with one saved backend (main switch on) and an approved app token.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        private readonly TestRoot _root = new();

        public FakeOpenAiServer Upstream { get; private set; } = null!;
        public ExternalBackendHub Hub { get; private set; } = null!;
        public TestHost Host { get; private set; } = null!;
        public string Token { get; private set; } = "";
        public string BackendId { get; private set; } = "";
        public string StoreFile => Path.Combine(_root.Path, BackendStore.FileName);

        public static async Task<Rig> StartAsync(Action<FakeOpenAiServer>? upstream = null, string profile = BuiltInProfiles.GenericId,
            bool grant = true, string? key = null)
        {
            var rig = new Rig();
            rig.Upstream = FakeOpenAiServer.Start(upstream);
            rig.Hub = new ExternalBackendHub(new BackendStore(rig._root.Path, new XorSecretProtector()), new ExternalBackendHubOptions
            {
                ProbePortsFor = _ => [],
            });
            var listing = await rig.Hub.AddAsync(new BackendAddCommand
            {
                ProfileId = profile, Address = rig.Upstream.Address, Name = profile == BuiltInProfiles.GenericId ? "srv" : null, Key = key,
            }, CancellationToken.None);
            rig.BackendId = listing.Backends[0].Id;
            await rig.Hub.SetEnabledAsync(new BackendEnableCommand { Enabled = true }, CancellationToken.None);
            rig.Host = await TestHost.StartAsync(external: rig.Hub);
            rig.Token = await rig.Host.GetTokenAsync(AppId);
            if (grant)
            {
                await rig.Host.Registry.SetUseExternalModelsAsync(AppId, true, CancellationToken.None);
            }

            return rig;
        }

        public string Model(string raw) => BackendId + "/" + raw;

        public async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> SendAsync(HttpMethod method, string path,
            string? json = null, string? token = null)
        {
            using var request = Host.Authed(method, path, token ?? Token, json);
            var response = await Host.Http.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(), response);
        }

        public Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> ChatAsync(string model, string extra = "",
            string? token = null) =>
            SendAsync(HttpMethod.Post, Routes.ChatCompletions, $$"""{ "model": "{{model}}", "messages": {{Hi}} {{extra}} }""", token);

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            Hub.Dispose();
            await Upstream.DisposeAsync();
            _root.Dispose();
        }
    }

    private static string Code(string body) => JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("code").GetString()!;

    private static JsonElement Root(string body) => JsonDocument.Parse(body).RootElement;

    [Fact]
    public async Task ChatGoesToTheOtherAppWithOnlyDocumentedFields()
    {
        await using var rig = await Rig.StartAsync();
        var (status, body, response) = await rig.ChatAsync(rig.Model("llama3.2:3b"), """, "user": "u-1", "max_tokens": 999999, "temperature": 0.2""");
        Assert.Equal(HttpStatusCode.OK, status);
        var root = Root(body);
        Assert.Equal("srv/llama3.2:3b", root.GetProperty("model").GetString());
        Assert.StartsWith("chatcmpl-", root.GetProperty("id").GetString(), StringComparison.Ordinal);
        var message = root.GetProperty("choices")[0].GetProperty("message");
        Assert.Equal("Hello", message.GetProperty("content").GetString());
        Assert.Equal("thinking", message.GetProperty("reasoning_content").GetString());
        Assert.False(message.TryGetProperty("reasoning", out _));
        Assert.Equal("srv/llama3.2:3b", response.Headers.GetValues(HeaderNames.Model).Single());

        var sent = Root(rig.Upstream.RequestsTo(Routes.ChatCompletions).Single().Body);
        Assert.Equal("llama3.2:3b", sent.GetProperty("model").GetString());
        Assert.False(sent.TryGetProperty("user", out _));
        Assert.True(sent.GetProperty("max_tokens").GetInt32() <= 8192);
        Assert.Equal(0.2, sent.GetProperty("temperature").GetDouble(), 3);
        response.Dispose();
    }

    [Fact]
    public async Task StreamsAreRelayedInTheHostsShape()
    {
        await using var rig = await Rig.StartAsync();
        var (status, body, response) = await rig.ChatAsync(rig.Model("llama3.2:3b"), """, "stream": true""");
        response.Dispose();
        Assert.Equal(HttpStatusCode.OK, status);
        var chunks = body.Split('\n').Where(l => l.StartsWith("data: {", StringComparison.Ordinal))
            .Select(l => Root(l["data: ".Length..])).ToList();
        Assert.Contains("data: [DONE]", body, StringComparison.Ordinal);
        Assert.All(chunks.Where(c => c.TryGetProperty("model", out _)), c => Assert.Equal("srv/llama3.2:3b", c.GetProperty("model").GetString()));
        var text = string.Concat(chunks.Where(c => c.TryGetProperty("choices", out _)).SelectMany(c => c.GetProperty("choices").EnumerateArray())
            .Select(c => c.GetProperty("delta").TryGetProperty("content", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : ""));
        Assert.Equal("Hello", text);
        Assert.Contains("\"reasoning_content\":\"thinking\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("fake-1", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmbeddingsNeedAModelTheAppReportsAsEmbedding()
    {
        await using var rig = await Rig.StartAsync(s => s.Flavor = FakeOpenAiFlavor.Ollama, profile: "ollama");
        var (status, body, r1) = await rig.SendAsync(HttpMethod.Post, Routes.Embeddings,
            $$"""{ "model": "{{rig.Model("nomic-embed-text")}}", "input": ["a", "b"] }""");
        r1.Dispose();
        Assert.Equal(HttpStatusCode.OK, status);
        var data = Root(body).GetProperty("data");
        Assert.Equal(2, data.GetArrayLength());
        Assert.Equal(3, data[0].GetProperty("embedding").GetArrayLength());
        Assert.Equal("ollama/nomic-embed-text", Root(body).GetProperty("model").GetString());

        var (chatStatus, chatBody, r2) = await rig.ChatAsync(rig.Model("nomic-embed-text"));
        r2.Dispose();
        Assert.Equal(HttpStatusCode.BadRequest, chatStatus);
        Assert.Equal(ErrorCodes.FeatureNotSupported, Code(chatBody));

        var (chatModelStatus, chatModelBody, r3) = await rig.SendAsync(HttpMethod.Post, Routes.Embeddings,
            $$"""{ "model": "{{rig.Model("llama3.2:3b")}}", "input": "a" }""");
        r3.Dispose();
        Assert.Equal(HttpStatusCode.BadRequest, chatModelStatus);
        Assert.Equal(ErrorCodes.FeatureNotSupported, Code(chatModelBody));
    }

    [Fact]
    public async Task UnknownFeaturesAreRefusedNotPassedOn()
    {
        await using var rig = await Rig.StartAsync();
        var tools = """, "tools": [ { "type": "function", "function": { "name": "f", "parameters": { "type": "object" } } } ]""";
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), tools);
        r.Dispose();
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(ErrorCodes.FeatureNotSupported, Code(body));
        Assert.Equal("tools", Root(body).GetProperty("error").GetProperty("param").GetString());

        var (embStatus, embBody, r2) = await rig.SendAsync(HttpMethod.Post, Routes.Embeddings,
            $$"""{ "model": "{{rig.Model("nomic-embed-text")}}", "input": "a" }""");
        r2.Dispose();
        Assert.Equal(HttpStatusCode.BadRequest, embStatus);
        Assert.Equal(ErrorCodes.FeatureNotSupported, Code(embBody));
        Assert.Empty(rig.Upstream.RequestsTo(Routes.ChatCompletions));
        Assert.Empty(rig.Upstream.RequestsTo(Routes.Embeddings));

        // The user ticks tools for this model: the request now goes through.
        rig.Hub.SetModelFlags(new BackendModelFlagsCommand { Id = rig.BackendId, Model = "llama3.2:3b", Tools = true });
        var (okStatus, _, r3) = await rig.ChatAsync(rig.Model("llama3.2:3b"), tools);
        r3.Dispose();
        Assert.Equal(HttpStatusCode.OK, okStatus);
        Assert.True(Root(rig.Upstream.RequestsTo(Routes.ChatCompletions).Single().Body).TryGetProperty("tools", out _));
    }

    [Fact]
    public async Task WithoutTheGrantAppsGet403AndSeeNoExternalModels()
    {
        await using var rig = await Rig.StartAsync(grant: false);
        Assert.False(rig.Host.Registry.Get(AppId).UseExternalModels);

        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"));
        r.Dispose();
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(ErrorCodes.ExternalModelsNotAllowed, Code(body));

        var (_, models, r2) = await rig.SendAsync(HttpMethod.Get, Routes.Models);
        r2.Dispose();
        Assert.DoesNotContain("srv/", models, StringComparison.Ordinal);
        var (_, caps, r3) = await rig.SendAsync(HttpMethod.Get, Routes.Capabilities);
        r3.Dispose();
        Assert.False(Root(caps).GetProperty("chat").TryGetProperty("external_models", out _));
        Assert.Empty(rig.Upstream.RequestsTo(Routes.ChatCompletions));
    }

    [Fact]
    public async Task ToolTokensNeverGetExternalModels()
    {
        await using var rig = await Rig.StartAsync();
        await rig.Host.Registry.SetToolAccessAsync(true, CancellationToken.None);
        var tool = await rig.Host.Registry.CreateToolTokenAsync(new ToolTokenCreate
        {
            Name = "Script", Scopes = [ToolScopes.Chat], RequestsPerMinute = 10, MaxConcurrent = 1,
        }, CancellationToken.None);

        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), token: tool.Token);
        r.Dispose();
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(ErrorCodes.ExternalModelsNotAllowed, Code(body));
    }

    [Fact]
    public async Task ModelsAndCapabilitiesListExternalModelsForAllowedApps()
    {
        await using var rig = await Rig.StartAsync();
        var (_, models, r) = await rig.SendAsync(HttpMethod.Get, Routes.Models);
        r.Dispose();
        var entries = Root(models).GetProperty("data").EnumerateArray().ToList();
        var external = entries.Single(e => e.GetProperty("id").GetString() == "srv/llama3.2:3b");
        Assert.Equal("external", external.GetProperty("source").GetString());
        Assert.Equal("srv", external.GetProperty("backend").GetString());
        Assert.Equal(ModelKinds.Chat, external.GetProperty("kind").GetString());
        Assert.Contains(entries, e => e.GetProperty("id").GetString() == "qwen3-30b-a3b-q4km" && !e.TryGetProperty("source", out _));

        var (_, caps, r2) = await rig.SendAsync(HttpMethod.Get, Routes.Capabilities);
        r2.Dispose();
        var list = Root(caps).GetProperty("chat").GetProperty("external_models").EnumerateArray().ToList();
        Assert.Equal(2, list.Count);
        Assert.All(list, m =>
        {
            Assert.Equal("srv", m.GetProperty("backend").GetString());
            foreach (var f in m.GetProperty("features").EnumerateObject().Where(f => f.Name != "streaming"))
            {
                Assert.NotEqual("yes", f.Value.GetString());
            }
        });
    }

    [Fact]
    public async Task TheCapabilitiesShapeForOldClientsIsUnchanged()
    {
        await using var plain = await TestHost.StartAsync();
        var plainToken = await plain.GetTokenAsync(AppId);
        using var plainRequest = plain.Authed(HttpMethod.Get, Routes.Capabilities, plainToken);
        using var plainResponse = await plain.Http.SendAsync(plainRequest);
        var before = Root(await plainResponse.Content.ReadAsStringAsync());

        await using var rig = await Rig.StartAsync(grant: false);
        var (_, caps, r) = await rig.SendAsync(HttpMethod.Get, Routes.Capabilities);
        r.Dispose();
        var after = Root(caps);

        Assert.Equal(Names(before), Names(after));
        Assert.Equal(Names(before.GetProperty("chat")), Names(after.GetProperty("chat")));
        static string[] Names(JsonElement e) => e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
    }

    [Fact]
    public async Task TheHostsOwnModelStaysLocal()
    {
        await using var rig = await Rig.StartAsync();
        using var request = rig.Host.Authed(HttpMethod.Post, Routes.ChatCompletions, rig.Token, $$"""{ "messages": {{Hi}} }""");
        using var response = await rig.Host.Http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(rig.Upstream.RequestsTo(Routes.ChatCompletions));
    }

    [Fact]
    public async Task AnUnknownModelIsNotFoundAndNeverReplacedByAnother()
    {
        await using var rig = await Rig.StartAsync();
        var (status, body, r) = await rig.ChatAsync(rig.Model("not-there"));
        r.Dispose();
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal(ErrorCodes.ModelNotFound, Code(body));
        Assert.Empty(rig.Upstream.RequestsTo(Routes.ChatCompletions));
    }

    [Fact]
    public async Task ADownAppAnswers503WithRetryAfterAndItsModelsVanish()
    {
        await using var rig = await Rig.StartAsync();
        await rig.Upstream.DisposeAsync();

        var (status, body, response) = await rig.ChatAsync(rig.Model("llama3.2:3b"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal(ErrorCodes.BackendUnavailable, Code(body));
        Assert.NotNull(response.Headers.RetryAfter);
        response.Dispose();

        var (_, models, r2) = await rig.SendAsync(HttpMethod.Get, Routes.Models);
        r2.Dispose();
        Assert.DoesNotContain("srv/", models, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OfflineRemoteBackendFailsFastUnlessFallbackToLocalIsEnabled()
    {
        var remoteServer = FakeOpenAiServer.Start(s => { s.Models.Clear(); s.Models.Add("qwen2.5:14b"); });
        var resolver = new StaticResolver("aimax.local", IPAddress.Loopback);
        var root = Path.Combine(Path.GetTempPath(), "pah-remote-api-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var hub = new ExternalBackendHub(new BackendStore(root, new XorSecretProtector()), new ExternalBackendHubOptions
            {
                Resolver = resolver,
                HealthCheckInterval = TimeSpan.Zero,
                ConnectTimeout = TimeSpan.FromMilliseconds(200),
                ListTimeout = TimeSpan.FromMilliseconds(500),
                DetailTimeout = TimeSpan.FromMilliseconds(200),
            });
            await hub.SetEnabledAsync(new BackendEnableCommand { Enabled = true }, CancellationToken.None);
            var added = await hub.AddAsync(new BackendAddCommand
            {
                ProfileId = BuiltInProfiles.Generic.Id,
                Name = "AI Max",
                Address = $"http://aimax.local:{remoteServer.Port}",
            }, CancellationToken.None);
            var backendId = added.Backends[0].Id;

            await using var host = await TestHost.StartAsync(external: hub);
            var token = await host.GetTokenAsync("com.portal.remote");
            await host.Registry.SetUseExternalModelsAsync("com.portal.remote", true, CancellationToken.None);

            // Take remote server down.
            await remoteServer.DisposeAsync();

            // 1. Default (FallbackToLocal = false): fails fast with 503 backend_unavailable.
            using (var req1 = host.Authed(HttpMethod.Post, Routes.ChatCompletions, token, $$"""{ "model": "{{backendId}}/qwen2.5:14b", "messages": {{Hi}} }"""))
            using (var res1 = await host.Http.SendAsync(req1))
            {
                var body1 = await res1.Content.ReadAsStringAsync();
                Assert.Equal(HttpStatusCode.ServiceUnavailable, res1.StatusCode);
                Assert.Equal(ErrorCodes.BackendUnavailable, Code(body1));
            }

            // 2. Enable "Fall back to this PC": falls back to the local engine and returns 200 OK.
            hub.SetFallbackToLocal(true);
            using (var req2 = host.Authed(HttpMethod.Post, Routes.ChatCompletions, token, $$"""{ "model": "{{backendId}}/qwen2.5:14b", "messages": {{Hi}} }"""))
            using (var res2 = await host.Http.SendAsync(req2))
            {
                Assert.Equal(HttpStatusCode.OK, res2.StatusCode);
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class StaticResolver(string hostName, IPAddress address) : IHostResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct) =>
            string.Equals(host, hostName, StringComparison.OrdinalIgnoreCase)
                ? Task.FromResult(new[] { address })
                : SystemHostResolver.Instance.ResolveAsync(host, ct);
    }

    [Fact]
    public async Task AppErrorsAreNeverEchoed()
    {
        await using var rig = await Rig.StartAsync();
        rig.Upstream.FailStatus = 500;
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"));
        r.Dispose();
        Assert.NotEqual(HttpStatusCode.OK, status);
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(rig.Upstream.FailText, body, StringComparison.Ordinal);

        rig.Upstream.FailStatus = null;
        rig.Upstream.OversizedBytes = 17 * 1024 * 1024;
        var (bigStatus, bigBody, r2) = await rig.ChatAsync(rig.Model("llama3.2:3b"));
        r2.Dispose();
        Assert.NotEqual(HttpStatusCode.OK, bigStatus);
        Assert.True(bigBody.Length < 4096);
    }

    [Fact]
    public async Task ARedirectIsNotFollowed()
    {
        await using var rig = await Rig.StartAsync();
        rig.Upstream.RedirectTo = "http://example.com/v1/chat/completions";
        var before = rig.Upstream.Requests.Count;
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"));
        r.Dispose();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal(ErrorCodes.BackendUnavailable, Code(body));
        Assert.Equal(before + 1, rig.Upstream.Requests.Count);
    }

    [Fact]
    public async Task TheSavedKeyReachesTheAppAndNowhereElse()
    {
        const string key = "sk-local-0123456789abcdef";
        await using var rig = await Rig.StartAsync(s => s.RequiredKey = key, key: key);
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"));
        r.Dispose();
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        Assert.All(rig.Upstream.Requests, q => Assert.Equal("Bearer " + key, q.Headers["Authorization"]));
        Assert.DoesNotContain(key, File.ReadAllText(rig.StoreFile), StringComparison.Ordinal);
    }

    // ---- tool calls ----------------------------------------------------------------------------------------------

    private const string OneTool =
        """, "tools": [ { "type": "function", "function": { "name": "get_weather", "parameters": { "type": "object" } } } ]""";

    private static async Task<Rig> ToolRigAsync(Action<FakeOpenAiServer>? upstream = null)
    {
        var rig = await Rig.StartAsync(upstream);
        rig.Hub.SetModelFlags(new BackendModelFlagsCommand { Id = rig.BackendId, Model = "llama3.2:3b", Tools = true });
        return rig;
    }

    private static string ToolCallsJson(int count, string arguments = """{\"city\":\"Paris\"}""") =>
        "[" + string.Join(",", Enumerable.Range(0, count).Select(i =>
            $$"""{ "id": "call_{{i}}", "type": "function", "function": { "name": "get_weather", "arguments": "{{arguments}}" } }""")) + "]";

    private static string ToolReply(string toolCalls) =>
        $$"""{ "id": "x", "object": "chat.completion", "created": 1, "model": "m", "choices": [ { "index": 0, "message": { "role": "assistant", "content": null, "tool_calls": {{toolCalls}} }, "finish_reason": "tool_calls" } ], "usage": { "prompt_tokens": 4, "completion_tokens": 6, "total_tokens": 10 } }""";

    [Fact]
    public async Task ToolCallsInAnAnswerReachTheAppUnchanged()
    {
        await using var rig = await ToolRigAsync(s => s.ChatJson = ToolReply(ToolCallsJson(2)));
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool);
        r.Dispose();
        Assert.Equal(HttpStatusCode.OK, status);
        var choice = Root(body).GetProperty("choices")[0];
        Assert.Equal("tool_calls", choice.GetProperty("finish_reason").GetString());
        var calls = choice.GetProperty("message").GetProperty("tool_calls");
        Assert.Equal(2, calls.GetArrayLength());
        Assert.Equal("call_1", calls[1].GetProperty("id").GetString());
        Assert.Equal("get_weather", calls[1].GetProperty("function").GetProperty("name").GetString());
        Assert.Equal("""{"city":"Paris"}""", calls[1].GetProperty("function").GetProperty("arguments").GetString());
        Assert.True(Root(rig.Upstream.RequestsTo(Routes.ChatCompletions).Single().Body).TryGetProperty("tools", out _));
    }

    [Fact]
    public async Task StreamedToolCallFragmentsArriveInOrderWithUsageAndDone()
    {
        string Chunk(string delta, string finish = "null") =>
            $$"""{ "id": "x", "object": "chat.completion.chunk", "created": 1, "model": "m", "choices": [ { "index": 0, "delta": {{delta}}, "finish_reason": {{finish}} } ] }""";
        await using var rig = await ToolRigAsync(s => s.ChatEvents =
        [
            Chunk("""{ "role": "assistant" }"""),
            Chunk("""{ "tool_calls": [ { "index": 0, "id": "call_a", "type": "function", "function": { "name": "get_weather", "arguments": "" } } ] }"""),
            Chunk("""{ "tool_calls": [ { "index": 0, "function": { "arguments": "{\"ci" } } ] }"""),
            Chunk("""{ "tool_calls": [ { "index": 0, "function": { "arguments": "ty\":\"Paris\"}" } } ] }"""),
            Chunk("""{ "tool_calls": [ { "index": 1, "id": "call_b", "type": "function", "function": { "name": "get_time", "arguments": "{}" } } ] }"""),
            Chunk("{}", "\"tool_calls\""),
            """{ "id": "x", "object": "chat.completion.chunk", "created": 1, "model": "m", "choices": [], "usage": { "prompt_tokens": 4, "completion_tokens": 6, "total_tokens": 10 } }""",
        ]);
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool + """, "stream": true, "stream_options": { "include_usage": true }""");
        r.Dispose();
        Assert.Equal(HttpStatusCode.OK, status);
        var chunks = body.Split('\n').Where(l => l.StartsWith("data: {", StringComparison.Ordinal)).Select(l => Root(l["data: ".Length..])).ToList();
        var fragments = chunks.Where(c => c.GetProperty("choices").GetArrayLength() > 0)
            .SelectMany(c => c.GetProperty("choices").EnumerateArray())
            .Where(c => c.GetProperty("delta").TryGetProperty("tool_calls", out _))
            .SelectMany(c => c.GetProperty("delta").GetProperty("tool_calls").EnumerateArray()).ToList();
        Assert.Equal(4, fragments.Count);
        Assert.Equal("call_a", fragments[0].GetProperty("id").GetString());
        Assert.Equal("""{"city":"Paris"}""", string.Concat(fragments.Where(f => f.GetProperty("index").GetInt32() == 0)
            .Select(f => f.GetProperty("function").GetProperty("arguments").GetString())));
        Assert.Equal("call_b", fragments[3].GetProperty("id").GetString());
        Assert.Equal(1, fragments[3].GetProperty("index").GetInt32());
        Assert.Contains(chunks, c => c.GetProperty("choices").GetArrayLength() > 0 &&
            c.GetProperty("choices")[0].GetProperty("finish_reason").ValueKind == JsonValueKind.String &&
            c.GetProperty("choices")[0].GetProperty("finish_reason").GetString() == "tool_calls");
        Assert.Contains(chunks, c => c.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object && u.GetProperty("total_tokens").GetInt32() == 10);
        Assert.EndsWith("data: [DONE]", body.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AToolResultFollowUpIsForwardedIntact()
    {
        await using var rig = await ToolRigAsync();
        var messages = """
            [ { "role": "user", "content": "Weather in Paris?" },
              { "role": "assistant", "content": null, "tool_calls": [ { "id": "call_7", "type": "function", "function": { "name": "get_weather", "arguments": "{\"city\":\"Paris\"}" } } ] },
              { "role": "tool", "tool_call_id": "call_7", "content": "18 C, clear" } ]
            """;
        var (status, _, r) = await rig.SendAsync(HttpMethod.Post, Routes.ChatCompletions,
            $$"""{ "model": "{{rig.Model("llama3.2:3b")}}", "messages": {{messages}} {{OneTool}} }""");
        r.Dispose();
        Assert.Equal(HttpStatusCode.OK, status);
        var sent = Root(rig.Upstream.RequestsTo(Routes.ChatCompletions).Single().Body).GetProperty("messages");
        Assert.Equal(3, sent.GetArrayLength());
        var call = sent[1].GetProperty("tool_calls")[0];
        Assert.Equal("call_7", call.GetProperty("id").GetString());
        Assert.Equal("""{"city":"Paris"}""", call.GetProperty("function").GetProperty("arguments").GetString());
        Assert.Equal("tool", sent[2].GetProperty("role").GetString());
        Assert.Equal("call_7", sent[2].GetProperty("tool_call_id").GetString());
        Assert.Equal("18 C, clear", sent[2].GetProperty("content").GetString());
    }

    [Fact]
    public async Task TooManyOrTooLargeToolDefinitionsAreRefused()
    {
        await using var rig = await ToolRigAsync();
        var many = string.Join(",", Enumerable.Range(0, 65).Select(i =>
            $$"""{ "type": "function", "function": { "name": "f{{i}}" } }"""));
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), $", \"tools\": [ {many} ]");
        r.Dispose();
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(ErrorCodes.InvalidRequest, Code(body));
        Assert.Equal("tools", Root(body).GetProperty("error").GetProperty("param").GetString());

        var big = new string('x', 33 * 1024);
        var (status2, body2, r2) = await rig.ChatAsync(rig.Model("llama3.2:3b"),
            $$""", "tools": [ { "type": "function", "function": { "name": "f", "description": "{{big}}" } } ]""");
        r2.Dispose();
        Assert.Equal(HttpStatusCode.BadRequest, status2);
        Assert.Equal(ErrorCodes.InvalidRequest, Code(body2));
        Assert.Contains("KB", Root(body2).GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(rig.Upstream.RequestsTo(Routes.ChatCompletions));
    }

    [Fact]
    public async Task ExcessiveOrMalformedToolCallsInAnAnswerFailAsAnAppError()
    {
        foreach (var reply in new[]
        {
            ToolReply(ToolCallsJson(65)),
            ToolReply(ToolCallsJson(1, new string('a', 64 * 1024 + 1))),
            ToolReply("\"not a list\""),
            ToolReply("[ 5 ]"),
        })
        {
            await using var rig = await ToolRigAsync(s => s.ChatJson = reply);
            var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool);
            r.Dispose();
            Assert.Equal(HttpStatusCode.InternalServerError, status);
            Assert.Equal(ErrorCodes.EngineError, Code(body));
        }

        // The same rule in a stream: too much argument text for one call ends the stream with an error.
        var big = new string('a', 40 * 1024);
        string Frag(string text) =>
            $$"""{ "id": "x", "object": "chat.completion.chunk", "created": 1, "model": "m", "choices": [ { "index": 0, "delta": { "tool_calls": [ { "index": 0, "function": { "arguments": "{{text}}" } } ] }, "finish_reason": null } ] }""";
        await using var streamRig = await ToolRigAsync(s => s.ChatEvents = [Frag(big), Frag(big)]);
        var (_, streamBody, sr) = await streamRig.ChatAsync(streamRig.Model("llama3.2:3b"), OneTool + """, "stream": true""");
        sr.Dispose();
        Assert.Contains("\"error\"", streamBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModelsWithoutReportedToolSupportStillRefuseTools()
    {
        await using var rig = await Rig.StartAsync();
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool);
        r.Dispose();
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(ErrorCodes.FeatureNotSupported, Code(body));
    }

    private static string Frag(string toolCall) =>
        $$"""{ "id": "x", "object": "chat.completion.chunk", "created": 1, "model": "m", "choices": [ { "index": 0, "delta": { "tool_calls": [ {{toolCall}} ] }, "finish_reason": null } ] }""";

    [Theory]
    [InlineData(2147483647)]
    [InlineData(-1)]
    [InlineData(64)]
    public async Task AStreamedToolCallIndexOutsideTheCapIsRefused(int index)
    {
        await using var rig = await ToolRigAsync(s => s.ChatEvents = [Frag($$"""{ "index": {{index}}, "function": { "arguments": "{}" } }""")]);
        var (_, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool + """, "stream": true""");
        r.Dispose();
        Assert.Contains("\"error\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolCallIdTypeAndNameAreCappedInUtf8BytesInBothShapes()
    {
        var wide = new string('\u00e9', 200); // 200 characters, 400 bytes
        foreach (var field in new[] { "id", "type", "name" })
        {
            var call = field switch
            {
                "id" => $$"""{ "id": "{{wide}}", "type": "function", "function": { "name": "f", "arguments": "{}" } }""",
                "type" => $$"""{ "id": "a", "type": "{{wide}}", "function": { "name": "f", "arguments": "{}" } }""",
                _ => $$"""{ "id": "a", "type": "function", "function": { "name": "{{wide}}", "arguments": "{}" } }""",
            };
            await using var rig = await ToolRigAsync(s => s.ChatJson = ToolReply("[" + call + "]"));
            var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool);
            r.Dispose();
            Assert.Equal(HttpStatusCode.InternalServerError, status);
            Assert.Equal(ErrorCodes.EngineError, Code(body));
        }

        // Fragments of one call add up: two names of 150 bytes each pass one at a time but not together.
        var half = new string('n', 150);
        await using var streamRig = await ToolRigAsync(s => s.ChatEvents =
            [Frag($$"""{ "index": 0, "function": { "name": "{{half}}" } }"""), Frag($$"""{ "index": 0, "function": { "name": "{{half}}" } }""")]);
        var (_, streamBody, sr) = await streamRig.ChatAsync(streamRig.Model("llama3.2:3b"), OneTool + """, "stream": true""");
        sr.Dispose();
        Assert.Contains("\"error\"", streamBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolCallArgumentsAreMeasuredInUtf8Bytes()
    {
        var args = new string('\u00e9', 33000); // 33,000 characters, 66,000 bytes
        await using var rig = await ToolRigAsync(s => s.ChatJson = ToolReply(ToolCallsJson(1, args)));
        var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool);
        r.Dispose();
        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal(ErrorCodes.EngineError, Code(body));
    }

    [Fact]
    public async Task NullChoicesMessagesAndDeltasAreAnAppErrorNotACrash()
    {
        foreach (var reply in new[]
        {
            """{ "id": "x", "choices": [ null ] }""",
            """{ "id": "x", "choices": [ { "index": 0, "message": null, "finish_reason": "stop" } ] }""",
        })
        {
            await using var rig = await ToolRigAsync(s => s.ChatJson = reply);
            var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool);
            r.Dispose();
            Assert.Equal(HttpStatusCode.InternalServerError, status);
            Assert.Equal(ErrorCodes.EngineError, Code(body));
        }

        foreach (var chunk in new[]
        {
            """{ "id": "x", "choices": [ null ] }""",
            """{ "id": "x", "choices": [ { "index": 0, "delta": null } ] }""",
        })
        {
            await using var rig = await ToolRigAsync(s => s.ChatEvents = [chunk]);
            var (_, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), OneTool + """, "stream": true""");
            r.Dispose();
            Assert.Contains("\"error\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("NullReference", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ToolDefinitionsNeedTheFunctionTypeAndAPlainName()
    {
        await using var rig = await ToolRigAsync();
        foreach (var tool in new[]
        {
            """{ "type": "retrieval", "function": { "name": "f" } }""",
            """{ "type": "function", "function": { "name": "" } }""",
            """{ "type": "function", "function": { "name": "bad name!" } }""",
            $$"""{ "type": "function", "function": { "name": "{{new string('a', 65)}}" } }""",
        })
        {
            var (status, body, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"), $", \"tools\": [ {tool} ]");
            r.Dispose();
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(ErrorCodes.InvalidRequest, Code(body));
        }

        // A definition of 20,000 characters that is 40,000 bytes is over the 32 KB cap.
        var wide = new string('\u00e9', 20000);
        var (status2, _, r2) = await rig.ChatAsync(rig.Model("llama3.2:3b"),
            $$""", "tools": [ { "type": "function", "function": { "name": "f", "description": "{{wide}}" } } ]""");
        r2.Dispose();
        Assert.Equal(HttpStatusCode.BadRequest, status2);
    }

    // ---- gateway apps and the read-only views --------------------------------------------------------------------

    private static async Task<(HttpStatusCode Status, string Body)> LocalOnlyChatAsync(Rig rig, string model)
    {
        using var request = rig.Host.Authed(HttpMethod.Post, Routes.ChatCompletions, rig.Token, $$"""{ "model": "{{model}}", "messages": {{Hi}} }""");
        request.Headers.Add(HeaderNames.LocalOnly, "1");
        using var response = await rig.Host.Http.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ExternalModelsSayWhereTheyRunAndGatewaysAreMarked()
    {
        await using var plain = await Rig.StartAsync();
        var (_, models, r) = await plain.SendAsync(HttpMethod.Get, Routes.Models);
        r.Dispose();
        var local = Root(models).GetProperty("data").EnumerateArray().Single(e => e.GetProperty("id").GetString() == "srv/llama3.2:3b");
        Assert.Equal("this_pc", local.GetProperty("serves_from").GetString());
        var (_, caps, r1) = await plain.SendAsync(HttpMethod.Get, Routes.Capabilities);
        r1.Dispose();
        Assert.All(Root(caps).GetProperty("chat").GetProperty("external_models").EnumerateArray(),
            m => Assert.Equal("this_pc", m.GetProperty("serves_from").GetString()));
        // The host's own models carry no per-model serves_from.
        Assert.DoesNotContain(Root(models).GetProperty("data").EnumerateArray().Where(e => !e.TryGetProperty("source", out _)),
            e => e.TryGetProperty("serves_from", out _));

        await using var gateway = await Rig.StartAsync(profile: "openwebui");
        var (_, gModels, r2) = await gateway.SendAsync(HttpMethod.Get, Routes.Models);
        r2.Dispose();
        Assert.Contains(Root(gModels).GetProperty("data").EnumerateArray(),
            e => e.TryGetProperty("source", out _) && e.GetProperty("serves_from").GetString() == "gateway");
    }

    [Fact]
    public async Task AGatewayRefusesRequestsThatMustStayOnThisPc()
    {
        await using var rig = await Rig.StartAsync(profile: "openwebui");
        var (status, body) = await LocalOnlyChatAsync(rig, rig.Model("llama3.2:3b"));
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(ErrorCodes.RemoteRouteRefused, Code(body));
        Assert.Empty(rig.Upstream.RequestsTo("/api/chat/completions"));

        var (okStatus, _, r) = await rig.ChatAsync(rig.Model("llama3.2:3b"));
        r.Dispose();
        Assert.Equal(HttpStatusCode.OK, okStatus);
        Assert.Single(rig.Upstream.RequestsTo("/api/chat/completions"));

        // A local app is not a gateway: the same header is fine.
        await using var local = await Rig.StartAsync();
        var (localStatus, _) = await LocalOnlyChatAsync(local, local.Model("llama3.2:3b"));
        Assert.Equal(HttpStatusCode.OK, localStatus);
    }

    [Fact]
    public async Task BackendsViewListsNamesStatusAndCountsWithoutAddressesOrKeys()
    {
        const string key = "sk-local-0123456789abcdef";
        await using var rig = await Rig.StartAsync(s => s.RequiredKey = key, profile: "openwebui", key: key);
        var (status, body, r) = await rig.SendAsync(HttpMethod.Get, Routes.Backends);
        r.Dispose();
        Assert.Equal(HttpStatusCode.OK, status);
        var view = Root(body);
        Assert.True(view.GetProperty("enabled").GetBoolean());
        var one = view.GetProperty("backends").EnumerateArray().Single();
        Assert.Equal("openwebui", one.GetProperty("profile").GetString());
        Assert.Equal("running", one.GetProperty("status").GetString());
        Assert.Equal(2, one.GetProperty("model_count").GetInt32());
        Assert.True(one.GetProperty("gateway").GetBoolean());
        Assert.Equal(rig.Upstream.Port, one.GetProperty("port").GetInt32());
        Assert.DoesNotContain("127.0.0.1", body, StringComparison.Ordinal);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);

        var (_, statusBody, r2) = await rig.SendAsync(HttpMethod.Get, Routes.Status);
        r2.Dispose();
        var works = Root(statusBody).GetProperty("works_with");
        Assert.Equal(1, works.GetProperty("configured").GetInt32());
        Assert.Equal(1, works.GetProperty("enabled_backends").GetInt32());
        Assert.Equal(1, works.GetProperty("running").GetInt32());
        Assert.True(works.GetProperty("gateway_present").GetBoolean());
        Assert.True(Root(statusBody).TryGetProperty("serves_from", out _));
    }

    [Fact]
    public async Task BackendsViewIsEmptyForAnAppWithoutTheGrant()
    {
        await using var rig = await Rig.StartAsync(grant: false);
        var (status, body, r) = await rig.SendAsync(HttpMethod.Get, Routes.Backends);
        r.Dispose();
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, Root(body).GetProperty("backends").GetArrayLength());
    }
}
