using System.Text;
using System.Text.Json;

namespace PortalAIHost.Mcp;

/// <summary>
/// MCP (JSON-RPC 2.0, one message per line) over a pair of streams. Only the tools capability is offered. stdout carries
/// nothing but JSON-RPC; problems are reported as JSON-RPC errors or tool results, never as stack traces.
/// </summary>
internal sealed class McpServer(Tools tools, TextWriter? log = null)
{
    public const string ProtocolVersion = "2025-06-18";
    public const string ServerName = "portal-ai-host-mcp";
    public const string ServerVersion = "1.0.0";
    public const int MaxLineBytes = 1024 * 1024;

    private const byte Lf = 10;
    private const byte Cr = 13;

    private const int ParseError = -32700;
    private const int InvalidRequest = -32600;
    private const int MethodNotFound = -32601;
    private const int InvalidParams = -32602;

    public async Task RunAsync(Stream input, Stream output, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var (line, tooLong) = await ReadLineAsync(input, ct).ConfigureAwait(false);
            if (line is null)
            {
                return;
            }

            byte[]? reply;
            if (tooLong)
            {
                reply = Error(null, InvalidRequest, $"The request was longer than {MaxLineBytes / 1024} KB.");
            }
            else if (line.Length == 0)
            {
                continue;
            }
            else
            {
                reply = await HandleAsync(line, ct).ConfigureAwait(false);
            }

            if (reply is not null)
            {
                await output.WriteAsync(reply, ct).ConfigureAwait(false);
                await output.WriteAsync("\n"u8.ToArray(), ct).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>One line, up to the cap. A longer line is skipped to its end and reported as too long. Null at end of input.</summary>
    internal static async Task<(byte[]? Line, bool TooLong)> ReadLineAsync(Stream input, CancellationToken ct)
    {
        var line = new MemoryStream();
        var one = new byte[1];
        var tooLong = false;
        var any = false;
        while (true)
        {
            if (await input.ReadAsync(one, ct).ConfigureAwait(false) == 0)
            {
                return any ? (tooLong ? [] : Trim(line), tooLong) : (null, false);
            }

            any = true;
            if (one[0] == Lf)
            {
                return (tooLong ? [] : Trim(line), tooLong);
            }

            if (tooLong)
            {
                continue;
            }

            if (line.Length >= MaxLineBytes)
            {
                tooLong = true;
                line.SetLength(0);
                continue;
            }

            line.WriteByte(one[0]);
        }
    }

    private static byte[] Trim(MemoryStream line)
    {
        var bytes = line.ToArray();
        return bytes.Length > 0 && bytes[^1] == Cr ? bytes[..^1] : bytes;
    }

    private async Task<byte[]?> HandleAsync(byte[] line, CancellationToken ct)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException)
        {
            return Error(null, ParseError, "The request was not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Error(null, InvalidRequest, "A request must be a JSON object.");
            }

            var hasId = root.TryGetProperty("id", out var idElement);
            if (hasId && idElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
            {
                return Error(null, InvalidRequest, "id must be a string or a number.");
            }

            JsonElement? id = hasId ? idElement.Clone() : null;
            if (!root.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
            {
                return id is null ? null : Error(id, InvalidRequest, "A request needs a method.");
            }

            var method = methodElement.GetString()!;
            if (id is null)
            {
                // A notification (for example notifications/initialized): nothing is answered.
                return null;
            }

            var parameters = root.TryGetProperty("params", out var p) ? p : default;
            switch (method)
            {
                case "initialize":
                    return Result(id, w =>
                    {
                        w.WriteString("protocolVersion", ProtocolVersion);
                        w.WriteStartObject("capabilities");
                        w.WriteStartObject("tools");
                        w.WriteEndObject();
                        w.WriteEndObject();
                        w.WriteStartObject("serverInfo");
                        w.WriteString("name", ServerName);
                        w.WriteString("version", ServerVersion);
                        w.WriteEndObject();
                    });
                case "ping":
                    return Result(id, _ => { });
                case "tools/list":
                    return Result(id, WriteToolList);
                case "tools/call":
                    return await CallToolAsync(id, parameters, ct).ConfigureAwait(false);
                default:
                    return Error(id, MethodNotFound, "Unknown method.");
            }
        }
    }

    private async Task<byte[]> CallToolAsync(JsonElement? id, JsonElement parameters, CancellationToken ct)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("name", out var nameElement) ||
            nameElement.ValueKind != JsonValueKind.String || Array.IndexOf(Tools.Names, nameElement.GetString()) < 0)
        {
            return Error(id, InvalidParams, "Unknown tool.");
        }

        var arguments = parameters.TryGetProperty("arguments", out var a) ? a : default;
        ToolResult result;
        try
        {
            result = await tools.CallAsync(nameElement.GetString()!, arguments, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log?.WriteLine("tool failed: " + ex.GetType().Name);
            result = ToolResult.Error("The tool failed unexpectedly.");
        }

        return Result(id, w =>
        {
            w.WriteStartArray("content");
            w.WriteStartObject();
            w.WriteString("type", "text");
            w.WriteString("text", result.Text);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteBoolean("isError", result.IsError);
        });
    }

    private static void WriteToolList(Utf8JsonWriter w)
    {
        w.WriteStartArray("tools");
        Tool(w, "list_models", "List the models Portal AI Host can use, with their kind (chat, embedding...) and whether each fits this PC.",
            _ => { });
        Tool(w, "chat", "Ask a model on this PC a question. Give a prompt, or messages. Returns the answer as text. Tool calls a model asks for are returned as JSON text and are never run.",
            props =>
            {
                Prop(props, "model", "string", "Model id from list_models. Optional: the Host's default model is used when left out.");
                Prop(props, "prompt", "string", "A single user message. Use this or messages.");
                props.WriteStartObject("messages");
                props.WriteString("type", "array");
                props.WriteString("description", "Conversation so far, at most 64 messages.");
                props.WriteStartObject("items");
                props.WriteString("type", "object");
                props.WriteStartObject("properties");
                Prop(props, "role", "string", "system, user or assistant");
                Prop(props, "content", "string", "The message text.");
                props.WriteEndObject();
                props.WriteEndObject();
                props.WriteEndObject();
                Prop(props, "max_tokens", "integer", "Longest answer, in tokens (at most 8192).");
                Prop(props, "temperature", "number", "0 to 2.");
            });
        Tool(w, "embed", "Turn text into embedding vectors with an embedding model. Returns the number of dimensions; vectors only when asked.",
            props =>
            {
                Prop(props, "model", "string", "Embedding model id from list_models.");
                Prop(props, "input", "string", "Text to embed, or an array of texts (at most 64).");
                Prop(props, "include_vectors", "boolean", "Also return the vectors (at most 8 inputs).");
            }, "model", "input");
        w.WriteEndArray();
    }

    private static void Tool(Utf8JsonWriter w, string name, string description, Action<Utf8JsonWriter> properties, params string[] required)
    {
        w.WriteStartObject();
        w.WriteString("name", name);
        w.WriteString("description", description);
        w.WriteStartObject("inputSchema");
        w.WriteString("type", "object");
        w.WriteStartObject("properties");
        properties(w);
        w.WriteEndObject();
        if (required.Length > 0)
        {
            w.WriteStartArray("required");
            foreach (var r in required)
            {
                w.WriteStringValue(r);
            }

            w.WriteEndArray();
        }

        w.WriteEndObject();
        w.WriteEndObject();
    }

    private static void Prop(Utf8JsonWriter w, string name, string type, string description)
    {
        w.WriteStartObject(name);
        w.WriteString("type", type);
        w.WriteString("description", description);
        w.WriteEndObject();
    }

    private static byte[] Result(JsonElement? id, Action<Utf8JsonWriter> result) => Build(id, w =>
    {
        w.WriteStartObject("result");
        result(w);
        w.WriteEndObject();
    });

    private static byte[] Error(JsonElement? id, int code, string message) => Build(id, w =>
    {
        w.WriteStartObject("error");
        w.WriteNumber("code", code);
        w.WriteString("message", message);
        w.WriteEndObject();
    });

    private static byte[] Build(JsonElement? id, Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            if (id is { } value)
            {
                w.WritePropertyName("id");
                value.WriteTo(w);
            }
            else
            {
                w.WriteNull("id");
            }

            body(w);
            w.WriteEndObject();
        }

        return stream.ToArray();
    }
}
