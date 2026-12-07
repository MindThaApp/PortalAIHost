using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;

namespace PortalAIHost.Mcp;

/// <summary>The result of one tool call: text for the model, and whether it is an error.</summary>
internal sealed record ToolResult(string Text, bool IsError)
{
    public static ToolResult Error(string text) => new(text, true);
}

/// <summary>The three tools. Nothing here runs a tool a model asks for: tool calls are only returned as text.</summary>
internal sealed class Tools(HostApi host)
{
    public const int MaxMessages = 64;
    public const int MaxOutputTokens = 8192;
    public const int MaxEmbedInputs = 64;
    public const int MaxVectorInputs = 8;
    public const int MaxResultBytes = 256 * 1024;

    public static readonly string[] Names = ["list_models", "chat", "embed"];

    public async Task<ToolResult> CallAsync(string name, JsonElement arguments, CancellationToken ct)
    {
        try
        {
            var result = name switch
            {
                "list_models" => await ListModelsAsync(ct).ConfigureAwait(false),
                "chat" => await ChatAsync(arguments, ct).ConfigureAwait(false),
                _ => await EmbedAsync(arguments, ct).ConfigureAwait(false),
            };
            return result with { Text = Cap(result.Text) };
        }
        catch (HostCallException ex)
        {
            return ToolResult.Error(ex.Message);
        }
    }

    // ---- list_models ---------------------------------------------------------------------------------------------

    private async Task<ToolResult> ListModelsAsync(CancellationToken ct)
    {
        var reply = await host.SendAsync(HttpMethod.Get, "v1/models", null, ct).ConfigureAwait(false);
        if (reply.Status != 200)
        {
            return ToolResult.Error(HostApi.DescribeError(reply));
        }

        var list = Parse(reply, AiHostJsonContext.Default.ModelList);
        if (list is null)
        {
            return ToolResult.Error(Unexpected);
        }

        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartArray();
            foreach (var model in list.Data.Take(500))
            {
                w.WriteStartObject();
                w.WriteString("id", HostApi.Shorten(model.Id, 200));
                w.WriteString("kind", HostApi.Shorten(model.Kind, 32));
                w.WriteString("fits_this_pc", HostApi.Shorten(model.FitsThisPc ?? "unknown", 32));
                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        return new ToolResult(Encoding.UTF8.GetString(stream.ToArray()), false);
    }

    // ---- chat ----------------------------------------------------------------------------------------------------

    private async Task<ToolResult> ChatAsync(JsonElement args, CancellationToken ct)
    {
        var messages = new List<ChatMessage>();
        if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("messages", out var list) && list.ValueKind != JsonValueKind.Null)
        {
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            {
                return ToolResult.Error("messages must be a non-empty array of { role, content }.");
            }

            if (list.GetArrayLength() > MaxMessages)
            {
                return ToolResult.Error($"messages allows at most {MaxMessages} entries.");
            }

            foreach (var item in list.EnumerateArray())
            {
                var role = item.ValueKind == JsonValueKind.Object ? Text(item, "role") : null;
                var content = item.ValueKind == JsonValueKind.Object ? Text(item, "content") : null;
                if (role is not ("system" or "user" or "assistant") || content is null)
                {
                    return ToolResult.Error("Each message needs a role (system, user or assistant) and a text content.");
                }

                messages.Add(new ChatMessage { Role = role, Content = content });
            }
        }
        else if (Text(args, "prompt") is { Length: > 0 } prompt)
        {
            messages.Add(new ChatMessage { Role = ChatRoles.User, Content = prompt });
        }
        else
        {
            return ToolResult.Error("Give either messages or a prompt.");
        }

        var maxTokens = Number(args, "max_tokens");
        var temperature = Number(args, "temperature");
        if (maxTokens is < 1 || temperature is < 0 or > 2)
        {
            return ToolResult.Error("max_tokens must be at least 1 and temperature between 0 and 2.");
        }

        var request = new ChatCompletionRequest
        {
            Model = Text(args, "model") is { Length: > 0 } m ? m : null,
            Messages = messages,
            Stream = false,
            MaxTokens = (int)Math.Min(maxTokens ?? 1024, MaxOutputTokens),
            Temperature = temperature,
        };
        var reply = await host.SendAsync(HttpMethod.Post, "v1/chat/completions",
            AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.ChatCompletionRequest), ct).ConfigureAwait(false);
        if (reply.Status != 200)
        {
            return ToolResult.Error(HostApi.DescribeError(reply));
        }

        var answer = Parse(reply, AiHostJsonContext.Default.ChatCompletionResponse);
        if (answer is null || answer.Choices.Count == 0)
        {
            return ToolResult.Error(Unexpected);
        }

        var message = answer.Choices[0].Message;
        if (message.ToolCalls is not { Count: > 0 } calls)
        {
            return new ToolResult(message.Content ?? "", false);
        }

        // The model asked for tools. They are shown, never run.
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            if (!string.IsNullOrEmpty(message.Content))
            {
                w.WriteString("content", message.Content);
            }

            w.WriteStartArray("tool_calls");
            foreach (var call in calls.Take(64))
            {
                w.WriteStartObject();
                w.WriteString("id", HostApi.Shorten(call.Id, 200));
                w.WriteString("name", HostApi.Shorten(call.Function?.Name, 200));
                w.WriteString("arguments", HostApi.Shorten(call.Function?.Arguments, 64 * 1024));
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return new ToolResult(Encoding.UTF8.GetString(stream.ToArray()), false);
    }

    // ---- embed ---------------------------------------------------------------------------------------------------

    private async Task<ToolResult> EmbedAsync(JsonElement args, CancellationToken ct)
    {
        var inputs = new List<string>();
        if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("input", out var input))
        {
            if (input.ValueKind == JsonValueKind.String)
            {
                inputs.Add(input.GetString() ?? "");
            }
            else if (input.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in input.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        return ToolResult.Error("input must be a string or an array of strings.");
                    }

                    inputs.Add(item.GetString() ?? "");
                }
            }
        }

        if (inputs.Count == 0 || inputs.Any(string.IsNullOrEmpty))
        {
            return ToolResult.Error("input must be a non-empty string or an array of non-empty strings.");
        }

        if (inputs.Count > MaxEmbedInputs)
        {
            return ToolResult.Error($"input allows at most {MaxEmbedInputs} items.");
        }

        if (Text(args, "model") is not { Length: > 0 } model)
        {
            return ToolResult.Error("model is required. list_models shows the ids.");
        }

        var wantVectors = args.TryGetProperty("include_vectors", out var iv) && iv.ValueKind == JsonValueKind.True;
        if (wantVectors && inputs.Count > MaxVectorInputs)
        {
            return ToolResult.Error($"include_vectors allows at most {MaxVectorInputs} inputs.");
        }

        var request = new EmbeddingsRequest { Model = model, Input = new StringOrList(inputs.ToArray()), EncodingFormat = "float" };
        var reply = await host.SendAsync(HttpMethod.Post, "v1/embeddings",
            AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.EmbeddingsRequest), ct).ConfigureAwait(false);
        if (reply.Status != 200)
        {
            return ToolResult.Error(HostApi.DescribeError(reply));
        }

        var answer = Parse(reply, AiHostJsonContext.Default.EmbeddingsResponse);
        if (answer is null || answer.Data.Count == 0 || answer.Data[0].Embedding.Values is not { } first)
        {
            return ToolResult.Error(Unexpected);
        }

        var text = new StringBuilder();
        text.Append(answer.Data.Count).Append(" embedding(s), ").Append(first.Length).Append(" dimensions each, model ")
            .Append(HostApi.Shorten(answer.Model, 200)).Append('.');
        if (!wantVectors)
        {
            text.Append(" Vectors are left out; pass include_vectors true (up to ").Append(MaxVectorInputs).Append(" inputs) to get them.");
            return new ToolResult(text.ToString(), false);
        }

        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartArray();
            foreach (var item in answer.Data.OrderBy(d => d.Index))
            {
                w.WriteStartArray();
                foreach (var value in item.Embedding.Values ?? [])
                {
                    w.WriteNumberValue(value);
                }

                w.WriteEndArray();
            }

            w.WriteEndArray();
        }

        text.Append(" Vectors: ").Append(Encoding.UTF8.GetString(stream.ToArray()));
        return new ToolResult(text.ToString(), false);
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private const string Unexpected = "Portal AI Host answered in a form this server does not understand.";

    private static T? Parse<T>(HostReply reply, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) where T : class
    {
        try
        {
            return AiHostJson.Deserialize(reply.Body, info);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Number(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    /// <summary>Keeps a result within 256 KB (UTF-8), cutting at a whole character.</summary>
    internal static string Cap(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) <= MaxResultBytes)
        {
            return text;
        }

        var bytes = Encoding.UTF8.GetBytes(text);
        var end = MaxResultBytes - 64;
        while (end > 0 && (bytes[end] & 0xC0) == 0x80)
        {
            end--;
        }

        return Encoding.UTF8.GetString(bytes, 0, end) + "\n[truncated: the result was longer than 256 KB]";
    }
}
