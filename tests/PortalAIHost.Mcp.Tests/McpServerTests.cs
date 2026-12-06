using System.Text;
using System.Text.Json;
using Portal.AiHost.FakeEngine;
using PortalAIHost.Mcp;

namespace PortalAIHost.Mcp.Tests;

/// <summary>The MCP server driven through in-memory streams, against a fake Host on 127.0.0.1.</summary>
public sealed class McpServerTests
{
    private const string Token = "pah_test_token_0123456789";

    private sealed class Rig : IAsyncDisposable
    {
        private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });

        public FakeOpenAiServer Host { get; private set; } = null!;

        public static Rig Start(Action<FakeOpenAiServer>? configure = null)
        {
            var rig = new Rig();
            rig.Host = FakeOpenAiServer.Start(s =>
            {
                s.HostPing = true;
                s.RequiredKey = Token;
                configure?.Invoke(s);
            });
            return rig;
        }

        public McpServer Server(string? url = null) =>
            new(new Tools(new HostApi(_http, new HostLocator(_http, url ?? Host.Address), Token)));

        public async Task<List<JsonElement>> RunAsync(params string[] lines) => await RunBytesAsync(Server(), Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));

        public static async Task<List<JsonElement>> RunBytesAsync(McpServer server, byte[] input)
        {
            using var output = new MemoryStream();
            await server.RunAsync(new MemoryStream(input), output, CancellationToken.None);
            return Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();
        }

        public async ValueTask DisposeAsync()
        {
            _http.Dispose();
            await Host.DisposeAsync();
        }
    }

    private static string Call(int id, string tool, string arguments) =>
        $$"""{ "jsonrpc": "2.0", "id": {{id}}, "method": "tools/call", "params": { "name": "{{tool}}", "arguments": {{arguments}} } }""";

    private static string ResultText(JsonElement reply) => reply.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;

    private static bool IsError(JsonElement reply) => reply.GetProperty("result").GetProperty("isError").GetBoolean();

    [Fact]
    public async Task InitializeAnswersWithTheToolsCapabilityAndNothingForNotifications()
    {
        await using var rig = Rig.Start();
        var replies = await rig.RunAsync(
            """{ "jsonrpc": "2.0", "id": 1, "method": "initialize", "params": { "protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": { "name": "t", "version": "1" } } }""",
            """{ "jsonrpc": "2.0", "method": "notifications/initialized" }""",
            """{ "jsonrpc": "2.0", "id": "p-1", "method": "ping" }""");
        Assert.Equal(2, replies.Count);
        var result = replies[0].GetProperty("result");
        Assert.Equal("2025-06-18", result.GetProperty("protocolVersion").GetString());
        Assert.True(result.GetProperty("capabilities").TryGetProperty("tools", out _));
        Assert.Equal("portal-ai-host-mcp", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Equal("p-1", replies[1].GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Object, replies[1].GetProperty("result").ValueKind);
        Assert.Empty(rig.Host.Requests);
    }

    [Fact]
    public async Task ToolsListNamesTheThreeTools()
    {
        await using var rig = Rig.Start();
        var replies = await rig.RunAsync("""{ "jsonrpc": "2.0", "id": 2, "method": "tools/list" }""");
        var tools = replies[0].GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal(["list_models", "chat", "embed"], tools.Select(t => t.GetProperty("name").GetString()));
        Assert.All(tools, t => Assert.Equal("object", t.GetProperty("inputSchema").GetProperty("type").GetString()));
    }

    [Fact]
    public async Task ListModelsReturnsIdKindAndFit()
    {
        await using var rig = Rig.Start();
        var replies = await rig.RunAsync(Call(3, "list_models", "{}"));
        Assert.False(IsError(replies[0]));
        var models = JsonDocument.Parse(ResultText(replies[0])).RootElement;
        Assert.Equal(2, models.GetArrayLength());
        Assert.Equal("llama3.2:3b", models[0].GetProperty("id").GetString());
        Assert.Equal("chat", models[0].GetProperty("kind").GetString());
        Assert.Equal("unknown", models[0].GetProperty("fits_this_pc").GetString());
        var request = rig.Host.RequestsTo("/v1/models").Single();
        Assert.Equal("Bearer " + Token, request.Headers["Authorization"]);
        Assert.StartsWith("mcp/", request.Headers["User-Agent"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatReturnsTheAnswerAndCapsMaxTokens()
    {
        await using var rig = Rig.Start();
        var replies = await rig.RunAsync(
            Call(4, "chat", """{ "model": "llama3.2:3b", "prompt": "Hi", "max_tokens": 999999, "temperature": 0.5 }"""),
            Call(5, "chat", """{ "messages": [ { "role": "system", "content": "Be brief" }, { "role": "user", "content": "Hi" } ] }"""));
        Assert.Equal("Hello", ResultText(replies[0]));
        Assert.False(IsError(replies[0]));
        var sent = JsonDocument.Parse(rig.Host.RequestsTo("/v1/chat/completions").First().Body).RootElement;
        Assert.Equal(8192, sent.GetProperty("max_tokens").GetInt32());
        Assert.False(sent.TryGetProperty("tools", out _));
        Assert.Equal(2, JsonDocument.Parse(rig.Host.RequestsTo("/v1/chat/completions").Last().Body).RootElement.GetProperty("messages").GetArrayLength());
        Assert.Equal("Hello", ResultText(replies[1]));
    }

    [Fact]
    public async Task ChatReturnsToolCallsAsTextAndNeverRunsThem()
    {
        const string reply = """{ "id": "x", "object": "chat.completion", "created": 1, "model": "m", "choices": [ { "index": 0, "message": { "role": "assistant", "content": null, "tool_calls": [ { "id": "call_1", "type": "function", "function": { "name": "run", "arguments": "{\"cmd\":\"del *\"}" } } ] }, "finish_reason": "tool_calls" } ] }""";
        await using var rig = Rig.Start(s => s.ChatJson = reply);
        var replies = await rig.RunAsync(Call(6, "chat", """{ "prompt": "Do it" }"""));
        Assert.False(IsError(replies[0]));
        var calls = JsonDocument.Parse(ResultText(replies[0])).RootElement.GetProperty("tool_calls");
        Assert.Equal("call_1", calls[0].GetProperty("id").GetString());
        Assert.Equal("run", calls[0].GetProperty("name").GetString());
        Assert.Equal("""{"cmd":"del *"}""", calls[0].GetProperty("arguments").GetString());
        Assert.Single(rig.Host.RequestsTo("/v1/chat/completions"));
    }

    [Fact]
    public async Task EmbedReportsDimensionsAndOnlyReturnsVectorsWhenAsked()
    {
        await using var rig = Rig.Start();
        var replies = await rig.RunAsync(
            Call(7, "embed", """{ "model": "nomic-embed-text", "input": ["a", "b"] }"""),
            Call(8, "embed", """{ "model": "nomic-embed-text", "input": "a", "include_vectors": true }"""),
            Call(9, "embed", $$"""{ "model": "nomic-embed-text", "input": [ {{string.Join(",", Enumerable.Repeat("\"x\"", 9))}} ], "include_vectors": true }"""));
        var plain = ResultText(replies[0]);
        Assert.StartsWith("2 embedding(s), 3 dimensions each", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("0.25", plain, StringComparison.Ordinal);
        Assert.Contains("[[0.25,0.5,0.75]]", ResultText(replies[1]), StringComparison.Ordinal);
        Assert.True(IsError(replies[2]));
        Assert.Contains("at most 8", ResultText(replies[2]), StringComparison.Ordinal);
        Assert.Equal(2, rig.Host.RequestsTo("/v1/embeddings").Count());
    }

    [Fact]
    public async Task HostErrorsBecomeToolErrorsWithTheHostsCodeAndNoStackTrace()
    {
        await using var rig = Rig.Start(s =>
        {
            s.FailStatus = 400;
            s.FailCode = "model_not_found";
            s.FailText = "No such model.";
        });
        var replies = await rig.RunAsync(Call(10, "chat", """{ "model": "nope", "prompt": "Hi" }"""));
        Assert.True(IsError(replies[0]));
        var text = ResultText(replies[0]);
        Assert.Contains("model_not_found", text, StringComparison.Ordinal);
        Assert.Contains("No such model.", text, StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABadArgumentIsAToolErrorAndAnUnknownToolIsAProtocolError()
    {
        await using var rig = Rig.Start();
        var replies = await rig.RunAsync(
            Call(11, "chat", "{}"),
            Call(12, "embed", """{ "input": "a" }"""),
            Call(13, "chat", """{ "messages": [ { "role": "tool", "content": "x" } ] }"""),
            Call(14, "shell", "{}"));
        Assert.True(IsError(replies[0]));
        Assert.True(IsError(replies[1]));
        Assert.True(IsError(replies[2]));
        Assert.Equal(-32602, replies[3].GetProperty("error").GetProperty("code").GetInt32());
        Assert.DoesNotContain(rig.Host.Requests, r => r.Path != "/host/ping");
    }

    [Fact]
    public async Task ReplyTextIsCappedAt256Kb()
    {
        var big = new string('a', 400 * 1024);
        var reply = $$"""{ "id": "x", "object": "chat.completion", "created": 1, "model": "m", "choices": [ { "index": 0, "message": { "role": "assistant", "content": "{{big}}" }, "finish_reason": "stop" } ] }""";
        await using var rig = Rig.Start(s => s.ChatJson = reply);
        var replies = await rig.RunAsync(Call(15, "chat", """{ "prompt": "Hi" }"""));
        var text = ResultText(replies[0]);
        Assert.True(Encoding.UTF8.GetByteCount(text) <= 256 * 1024);
        Assert.Contains("truncated", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHostThatIsNotRunningGivesAClearToolError()
    {
        await using var rig = Rig.Start();
        var replies = await Rig.RunBytesAsync(rig.Server("http://127.0.0.1:1"), Encoding.UTF8.GetBytes(Call(16, "list_models", "{}") + "\n"));
        Assert.True(IsError(replies[0]));
        Assert.Contains("not running", ResultText(replies[0]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AddressesOutsideThisPcAreNeverUsed()
    {
        await using var rig = Rig.Start();
        var replies = await Rig.RunBytesAsync(rig.Server("http://example.com:41870"), Encoding.UTF8.GetBytes(Call(17, "list_models", "{}") + "\n"));
        Assert.True(IsError(replies[0]));
        Assert.Empty(rig.Host.Requests);
    }

    [Fact]
    public async Task UnknownMethodsAndBrokenJsonGetStandardErrors()
    {
        await using var rig = Rig.Start();
        var replies = await rig.RunAsync(
            """{ "jsonrpc": "2.0", "id": 20, "method": "resources/list" }""",
            "{ not json",
            "[1, 2]");
        Assert.Equal(-32601, replies[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(20, replies[0].GetProperty("id").GetInt32());
        Assert.Equal(-32700, replies[1].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, replies[1].GetProperty("id").ValueKind);
        Assert.Equal(-32600, replies[2].GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task AnOversizedLineIsRefusedAndTheNextRequestStillWorks()
    {
        await using var rig = Rig.Start();
        var huge = new string('x', McpServer.MaxLineBytes + 10);
        var input = Encoding.UTF8.GetBytes($$"""{ "jsonrpc": "2.0", "id": 1, "method": "ping", "params": { "pad": "{{huge}}" } }""" +
            "\n" + """{ "jsonrpc": "2.0", "id": 2, "method": "ping" }""" + "\n");
        var replies = await Rig.RunBytesAsync(rig.Server(), input);
        Assert.Equal(2, replies.Count);
        Assert.Equal(-32600, replies[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(2, replies[1].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task TheLocatorFindsTheHostFromTheDiscoveryFile()
    {
        await using var rig = Rig.Start();
        var root = Path.Combine(Path.GetTempPath(), "mcp-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = Path.Combine(root, "MindThaApp.PortalAIHost_PLACEHOLDER", "LocalState", "discovery");
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, "host.json"),
                $$"""{ "schema": 1, "service": "portal-ai-host", "api_version": "1", "base_url": "{{rig.Host.Address}}/", "port": {{rig.Host.Port}}, "pid": 1, "instance_id": "fake", "host_version": "1" }""");
            using var http = new HttpClient();
            var found = await new HostLocator(http, null, root).FindAsync(CancellationToken.None);
            Assert.Equal(rig.Host.Address + "/", found?.ToString());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task AnIdThatIsNotAStringOrNumberIsAnInvalidRequestNotANotification()
    {
        await using var rig = Rig.Start();
        var replies = await rig.RunAsync(
            """{ "jsonrpc": "2.0", "id": {}, "method": "ping" }""",
            """{ "jsonrpc": "2.0", "id": [1], "method": "ping" }""",
            """{ "jsonrpc": "2.0", "id": true, "method": "ping" }""",
            """{ "jsonrpc": "2.0", "id": null, "method": "ping" }""",
            """{ "jsonrpc": "2.0", "method": "ping" }""");
        Assert.Equal(4, replies.Count);
        Assert.All(replies, r =>
        {
            Assert.Equal(-32600, r.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(JsonValueKind.Null, r.GetProperty("id").ValueKind);
        });
    }
}
