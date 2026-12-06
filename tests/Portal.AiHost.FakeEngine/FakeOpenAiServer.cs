using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Portal.AiHost.FakeEngine;

/// <summary>Which local app the fake answers like.</summary>
public enum FakeOpenAiFlavor
{
    Generic,
    Ollama,
    LmStudio,
    LlamaCpp,
    KoboldCpp,
    Gpt4All,
    TextGenWebUi,
    LocalAi,
    Vllm,
}

/// <summary>One request the fake received.</summary>
public sealed record FakeHttpRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>
/// A small OpenAI-compatible server for tests, on 127.0.0.1 and an ephemeral port only (never every interface, never
/// the host's 41890-41899). One request per connection, answered with "Connection: close". Every behaviour the
/// external-backend tests need is a switch: flavours, keys, errors, slowness, oversized replies, redirects, hostile ids.
/// </summary>
public sealed class FakeOpenAiServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private int _disposed;

    private FakeOpenAiServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = AcceptLoopAsync();
    }

    public static FakeOpenAiServer Start(Action<FakeOpenAiServer>? configure = null)
    {
        var server = new FakeOpenAiServer();
        configure?.Invoke(server);
        return server;
    }

    public int Port { get; }

    public string Address => "http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture);

    public ConcurrentQueue<FakeHttpRequest> Requests { get; } = new();

    public FakeOpenAiFlavor Flavor { get; set; } = FakeOpenAiFlavor.Generic;

    /// <summary>Model ids /v1/models lists.</summary>
    public List<string> Models { get; set; } = ["llama3.2:3b", "nomic-embed-text"];

    /// <summary>Ollama flavour: the capabilities /api/show reports per model (default: completion only).</summary>
    public Dictionary<string, string[]> OllamaCapabilities { get; } = new(StringComparer.Ordinal)
    {
        ["nomic-embed-text"] = ["embedding"],
    };

    /// <summary>LM Studio flavour: the type /api/v0/models reports per model (default: llm).</summary>
    public Dictionary<string, string> LmStudioTypes { get; } = new(StringComparer.Ordinal);

    /// <summary>When set, every request without "Authorization: Bearer &lt;key&gt;" gets 401.</summary>
    public string? RequiredKey { get; set; }

    /// <summary>When set, chat and embeddings answer this status with an error body.</summary>
    public int? FailStatus { get; set; }

    /// <summary>Text the error body carries (tests check it never reaches an app).</summary>
    public string FailText { get; set; } = "internal detail C:\\secret\\path";

    /// <summary>Wait before answering every request.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>When set, chat answers a JSON body this many bytes long.</summary>
    public int? OversizedBytes { get; set; }

    /// <summary>When set, every request is answered with 302 to this location.</summary>
    public string? RedirectTo { get; set; }

    /// <summary>The field name the reasoning text is sent under ("reasoning" like Ollama, or "reasoning_content").</summary>
    public string ReasoningField { get; set; } = "reasoning";

    /// <summary>Embedding vector length.</summary>
    public int Dimensions { get; set; } = 3;

    /// <summary>When true, GET /host/ping answers like the Host does (for clients that look for it).</summary>
    public bool HostPing { get; set; }

    /// <summary>When set, a failing chat or embeddings answer carries this error code.</summary>
    public string? FailCode { get; set; }

    /// <summary>When set, a non-streaming chat answers this JSON text (200) instead of the canned answer.</summary>
    public string? ChatJson { get; set; }

    /// <summary>When set, a streaming chat sends these data payloads as events, then [DONE].</summary>
    public List<string>? ChatEvents { get; set; }

    public IEnumerable<FakeHttpRequest> RequestsTo(string path) => Requests.Where(r => r.Path == path);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _loop;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }

        _stop.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var request = await ReadRequestAsync(stream);
                if (request is null)
                {
                    return;
                }

                Requests.Enqueue(request);
                if (Delay > TimeSpan.Zero)
                {
                    await Task.Delay(Delay, _stop.Token);
                }

                await AnswerAsync(stream, request);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
            }
        }
    }

    private static async Task<FakeHttpRequest?> ReadRequestAsync(NetworkStream stream)
    {
        var buffer = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            if (await stream.ReadAsync(one) == 0)
            {
                return null;
            }

            buffer.Add(one[0]);
            if (buffer.Count >= 4 && buffer[^1] == '\n' && buffer[^2] == '\r' && buffer[^3] == '\n' && buffer[^4] == '\r')
            {
                break;
            }

            if (buffer.Count > 64 * 1024)
            {
                return null;
            }
        }

        var lines = Encoding.ASCII.GetString(buffer.ToArray()).Split("\r\n");
        var first = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1).Where(l => l.Contains(':')))
        {
            var colon = line.IndexOf(':');
            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        var body = "";
        if (headers.TryGetValue("Content-Length", out var lengthText) && int.TryParse(lengthText, out var length) && length > 0)
        {
            var data = new byte[length];
            var read = 0;
            while (read < length)
            {
                var n = await stream.ReadAsync(data.AsMemory(read));
                if (n == 0)
                {
                    break;
                }

                read += n;
            }

            body = Encoding.UTF8.GetString(data, 0, read);
        }

        return new FakeHttpRequest(first[0], first.Length > 1 ? first[1] : "/", headers, body);
    }

    private async Task AnswerAsync(NetworkStream stream, FakeHttpRequest request)
    {
        if (RedirectTo is { } location)
        {
            await WriteAsync(stream, 302, "text/plain", "moved", ("Location", location));
            return;
        }

        if (HostPing && request is { Method: "GET", Path: "/host/ping" })
        {
            await WriteAsync(stream, 200, "application/json", """{"service":"portal-ai-host","api_version":"1","host_version":"1.0","instance_id":"fake"}""");
            return;
        }

        if (RequiredKey is { } key && (!request.Headers.TryGetValue("Authorization", out var auth) || auth != "Bearer " + key))
        {
            await WriteAsync(stream, 401, "application/json", """{"error":{"message":"missing key"}}""");
            return;
        }

        switch (request.Method, request.Path)
        {
            case ("GET", "/") when Flavor == FakeOpenAiFlavor.Ollama:
                await WriteAsync(stream, 200, "text/plain", "Ollama is running");
                return;
            case ("GET", "/api/version") when Flavor == FakeOpenAiFlavor.Ollama:
                await WriteAsync(stream, 200, "application/json", """{"version":"0.9.1"}""");
                return;
            case ("POST", "/api/show") when Flavor == FakeOpenAiFlavor.Ollama:
                await WriteAsync(stream, 200, "application/json", OllamaShow(request.Body));
                return;
            case ("GET", "/api/v0/models") when Flavor == FakeOpenAiFlavor.LmStudio:
                await WriteAsync(stream, 200, "application/json", LmStudioModels());
                return;
            case ("GET", "/props") when Flavor == FakeOpenAiFlavor.LlamaCpp:
                await WriteAsync(stream, 200, "application/json",
                    """{"default_generation_settings":{"n_ctx":4096},"total_slots":1,"model_path":"models/m.gguf","chat_template":"","build_info":"b7000-abc1234"}""");
                return;
            case ("GET", "/props") when Flavor == FakeOpenAiFlavor.KoboldCpp:
                // KoboldCpp's look-alike /props: no build_info.
                await WriteAsync(stream, 200, "application/json",
                    """{"chat_template":"","id":0,"total_slots":1,"model_path":"m","n_ctx":4096,"default_generation_settings":{"n_ctx":4096}}""");
                return;
            case ("GET", "/api/extra/version") when Flavor == FakeOpenAiFlavor.KoboldCpp:
                await WriteAsync(stream, 200, "application/json", """{"result": "KoboldCpp", "version": "1.99", "protected": false}""");
                return;
            case ("GET", "/v1/internal/model/info") when Flavor == FakeOpenAiFlavor.TextGenWebUi:
                await WriteAsync(stream, 200, "application/json", """{"model_name":"m","lora_names":[]}""");
                return;
            case ("GET", "/.well-known/localai.json") when Flavor == FakeOpenAiFlavor.LocalAi:
                await WriteAsync(stream, 200, "application/json",
                    """{"version":"v5.2.0","endpoints":{"models":"/v1/models","chat_completions":"/v1/chat/completions"}}""");
                return;
            case ("GET", "/version") when Flavor == FakeOpenAiFlavor.LocalAi:
                await WriteAsync(stream, 200, "application/json", """{"version":"v5.2.0"}""");
                return;
            case ("GET", "/v1/models"):
            case ("GET", "/api/models"):
                await WriteAsync(stream, 200, "application/json", ModelList());
                return;
            case ("POST", "/v1/chat/completions"):
            case ("POST", "/api/chat/completions"):
                await ChatAsync(stream, request);
                return;
            case ("POST", "/v1/embeddings"):
                await EmbeddingsAsync(stream, request);
                return;
            default:
                await WriteAsync(stream, 404, "application/json", """{"error":{"message":"not found"}}""");
                return;
        }
    }

    private string OwnedBy => Flavor switch
    {
        FakeOpenAiFlavor.Gpt4All => "humanity",
        FakeOpenAiFlavor.LlamaCpp => "llamacpp",
        FakeOpenAiFlavor.KoboldCpp => "koboldcpp",
        FakeOpenAiFlavor.Vllm => "vllm",
        _ => "library",
    };

    private string ModelList()
    {
        var data = new JsonArray();
        foreach (var id in Models)
        {
            data.Add(new JsonObject { ["id"] = id, ["object"] = "model", ["owned_by"] = OwnedBy });
        }

        return new JsonObject { ["object"] = "list", ["data"] = data }.ToJsonString();
    }

    private string OllamaShow(string body)
    {
        var name = JsonNode.Parse(body)?["model"]?.GetValue<string>() ?? "";
        var caps = OllamaCapabilities.TryGetValue(name, out var c) ? c : ["completion"];
        var array = new JsonArray();
        foreach (var cap in caps)
        {
            array.Add(cap);
        }

        return new JsonObject
        {
            ["capabilities"] = array,
            ["model_info"] = new JsonObject { ["general.architecture"] = "llama", ["llama.context_length"] = 8192 },
        }.ToJsonString();
    }

    private string LmStudioModels()
    {
        var data = new JsonArray();
        foreach (var id in Models)
        {
            var type = LmStudioTypes.TryGetValue(id, out var t) ? t : "llm";
            data.Add(new JsonObject
            {
                ["id"] = id, ["object"] = "model", ["type"] = type, ["state"] = id == Models[0] ? "loaded" : "not-loaded",
                ["max_context_length"] = 32768,
            });
        }

        return new JsonObject { ["object"] = "list", ["data"] = data }.ToJsonString();
    }

    private async Task ChatAsync(NetworkStream stream, FakeHttpRequest request)
    {
        if (FailStatus is { } status)
        {
            await WriteAsync(stream, status, "application/json", new JsonObject { ["error"] = new JsonObject { ["message"] = FailText, ["code"] = FailCode } }.ToJsonString());
            return;
        }

        if (OversizedBytes is { } size)
        {
            await WriteAsync(stream, 200, "application/json", "{\"pad\":\"" + new string('x', size) + "\"}");
            return;
        }

        var body = JsonNode.Parse(request.Body)!.AsObject();
        var model = body["model"]?.GetValue<string>() ?? "";
        if (body["stream"]?.GetValue<bool>() == true && ChatEvents is { } scripted)
        {
            var text = new StringBuilder();
            foreach (var e in scripted)
            {
                text.Append("data: ").Append(e).Append("\n\n");
            }

            text.Append("data: [DONE]\n\n");
            await WriteRawAsync(stream, 200, "text/event-stream", text.ToString());
            return;
        }

        if (body["stream"]?.GetValue<bool>() != true && ChatJson is { } scriptedJson)
        {
            await WriteAsync(stream, 200, "application/json", scriptedJson);
            return;
        }

        if (body["stream"]?.GetValue<bool>() == true)
        {
            var events = new StringBuilder();
            void Event(JsonObject delta, string? finish = null)
            {
                var chunk = new JsonObject
                {
                    ["id"] = "fake-1", ["object"] = "chat.completion.chunk", ["created"] = 1, ["model"] = model,
                    ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = delta, ["finish_reason"] = finish }),
                };
                events.Append("data: ").Append(chunk.ToJsonString()).Append("\n\n");
            }

            events.Append(": keep-alive\n\n");
            Event(new JsonObject { ["role"] = "assistant" });
            Event(new JsonObject { [ReasoningField] = "thinking" });
            Event(new JsonObject { ["content"] = "Hel" });
            Event(new JsonObject { ["content"] = "lo" });
            Event(new JsonObject(), "stop");
            events.Append("data: [DONE]\n\n");
            await WriteRawAsync(stream, 200, "text/event-stream", events.ToString());
            return;
        }

        var answer = new JsonObject
        {
            ["id"] = "fake-1", ["object"] = "chat.completion", ["created"] = 1, ["model"] = model,
            ["choices"] = new JsonArray(new JsonObject
            {
                ["index"] = 0,
                ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "Hello", [ReasoningField] = "thinking" },
                ["finish_reason"] = "stop",
            }),
            ["usage"] = new JsonObject { ["prompt_tokens"] = 3, ["completion_tokens"] = 2, ["total_tokens"] = 5 },
            ["system_fingerprint"] = "extra field",
        };
        await WriteAsync(stream, 200, "application/json", answer.ToJsonString());
    }

    private async Task EmbeddingsAsync(NetworkStream stream, FakeHttpRequest request)
    {
        if (FailStatus is { } status)
        {
            await WriteAsync(stream, status, "application/json", """{"error":{"message":"failed"}}""");
            return;
        }

        var body = JsonNode.Parse(request.Body)!.AsObject();
        var input = body["input"];
        var count = input is JsonArray a ? a.Count : 1;
        var data = new JsonArray();
        for (var i = 0; i < count; i++)
        {
            var vector = new JsonArray();
            for (var d = 0; d < Dimensions; d++)
            {
                vector.Add(0.25 * (d + 1));
            }

            data.Add(new JsonObject { ["object"] = "embedding", ["index"] = i, ["embedding"] = vector });
        }

        await WriteAsync(stream, 200, "application/json", new JsonObject
        {
            ["object"] = "list", ["data"] = data, ["model"] = body["model"]?.GetValue<string>(),
            ["usage"] = new JsonObject { ["prompt_tokens"] = 2, ["total_tokens"] = 2 },
        }.ToJsonString());
    }

    private static async Task WriteAsync(NetworkStream stream, int status, string contentType, string body,
        params (string Name, string Value)[] extra)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(status.ToString(CultureInfo.InvariantCulture)).Append(" X\r\n");
        head.Append("Content-Type: ").Append(contentType).Append("\r\n");
        head.Append("Content-Length: ").Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        foreach (var (name, value) in extra)
        {
            head.Append(name).Append(": ").Append(value).Append("\r\n");
        }

        head.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }

    /// <summary>A body without Content-Length, ended by closing the connection (how a stream ends here).</summary>
    private static async Task WriteRawAsync(NetworkStream stream, int status, string contentType, string body)
    {
        var head = "HTTP/1.1 " + status.ToString(CultureInfo.InvariantCulture) + " X\r\nContent-Type: " + contentType +
            "\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(Encoding.UTF8.GetBytes(body));
        await stream.FlushAsync();
    }
}
