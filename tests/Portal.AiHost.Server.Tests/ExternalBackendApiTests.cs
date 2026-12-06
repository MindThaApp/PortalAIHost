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
}
