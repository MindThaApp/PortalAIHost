using System.Globalization;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Api;

/// <summary>Header parsing and body validation for api-v1 requests. Errors are ApiExceptions with param set.</summary>
public static class RequestValidator
{
    public const int MaxStopSequences = 4;
    public const int MaxTools = 64;
    public const int MaxToolDefinitionBytes = 32 * 1024;
    public const int MaxRouteValueLength = 64;

    private static readonly string[] ReasoningEfforts = ["none", "low", "medium", "high"];
    private static readonly string[] Roles = [ChatRoles.System, ChatRoles.User, ChatRoles.Assistant, ChatRoles.Tool];

    /// <summary>Parses X-Portal-Priority, X-Portal-Deadline-Ms, X-Portal-Load and X-Portal-Client-Request-Id.</summary>
    public static PortalRequestOptions ParseOptions(IReadOnlyDictionary<string, string> headers, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var priority = RequestPriority.Interactive;
        if (headers.TryGetValue(HeaderNames.Priority, out var p))
        {
            priority = p.Trim() switch
            {
                PriorityValues.Interactive => RequestPriority.Interactive,
                PriorityValues.Batch => RequestPriority.Batch,
                _ => throw new ApiException(ErrorCodes.InvalidRequest,
                    "X-Portal-Priority must be interactive or batch.", HeaderNames.Priority),
            };
        }

        var deadlineMs = priority == RequestPriority.Batch
            ? ApiLimits.DefaultBatchDeadlineMs
            : ApiLimits.DefaultInteractiveDeadlineMs;
        if (headers.TryGetValue(HeaderNames.DeadlineMs, out var d))
        {
            if (!int.TryParse(d.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out deadlineMs) ||
                deadlineMs < ApiLimits.MinDeadlineMs || deadlineMs > ApiLimits.MaxDeadlineMs)
            {
                throw new ApiException(ErrorCodes.InvalidRequest,
                    $"X-Portal-Deadline-Ms must be a whole number from {ApiLimits.MinDeadlineMs} to {ApiLimits.MaxDeadlineMs}.",
                    HeaderNames.DeadlineMs);
            }
        }

        var failIfLoading = false;
        if (headers.TryGetValue(HeaderNames.Load, out var l))
        {
            failIfLoading = l.Trim() switch
            {
                LoadBehaviorValues.Wait => false,
                LoadBehaviorValues.Fail => true,
                _ => throw new ApiException(ErrorCodes.InvalidRequest, "X-Portal-Load must be wait or fail.",
                    HeaderNames.Load),
            };
        }

        // X-Portal-Context-Tokens is a hint: a value that is not a whole number is ignored, never an error.
        int? contextTokens = null;
        if (headers.TryGetValue(HeaderNames.ContextTokens, out var c) &&
            long.TryParse(c.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var asked))
        {
            contextTokens = (int)Math.Min(asked, int.MaxValue);
        }

        headers.TryGetValue(HeaderNames.ClientRequestId, out var clientId);
        return new PortalRequestOptions(priority, deadlineMs, now.AddMilliseconds(deadlineMs), failIfLoading,
            clientId is not null && IsValidClientRequestId(clientId) ? clientId : null, contextTokens);
    }

    public static bool IsValidClientRequestId(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > ApiLimits.MaxClientRequestIdLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>One path segment for a {placeholder}: [A-Za-z0-9_-], 1 to 64 characters.</summary>
    public static bool IsRouteValue(string segment)
    {
        if (segment.Length is 0 or > MaxRouteValueLength)
        {
            return false;
        }

        foreach (var c in segment)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>application/json, optionally with parameters such as charset=utf-8.</summary>
    public static bool IsJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var media = contentType.Split(';', 2)[0].Trim();
        return string.Equals(media, "application/json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Checks a chat request against what v1 supports (api-v1 "POST /v1/chat/completions").</summary>
    public static void ValidateChat(ChatCompletionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Messages is not { Count: > 0 })
        {
            throw Invalid("messages must contain at least one message.", "messages");
        }

        var images = 0;
        for (var i = 0; i < request.Messages.Count; i++)
        {
            var m = request.Messages[i] ?? throw Invalid("A message is null.", $"messages[{i}]");
            if (Array.IndexOf(Roles, m.Role) < 0)
            {
                throw Invalid("role must be system, user, assistant or tool.", $"messages[{i}].role");
            }

            if (m.Content?.Parts is { } parts)
            {
                for (var j = 0; j < parts.Count; j++)
                {
                    var part = parts[j];
                    if (part is not null && string.Equals(part.Type, ContentPart.ImageType, StringComparison.Ordinal))
                    {
                        if (!string.Equals(m.Role, "user", StringComparison.Ordinal))
                        {
                            throw Unsupported("Pictures are only accepted in user messages.", $"messages[{i}].content[{j}]");
                        }

                        images++;
                        if (images > ApiLimits.MaxImagesPerRequest)
                        {
                            throw new ApiException(ErrorCodes.RequestTooLarge,
                                $"A request may carry at most {ApiLimits.MaxImagesPerRequest} pictures.", $"messages[{i}].content[{j}]");
                        }

                        ValidateImage(part.ImageUrl, $"messages[{i}].content[{j}].image_url");
                        continue;
                    }

                    if (part is null || !string.Equals(part.Type, ContentPart.TextType, StringComparison.Ordinal))
                    {
                        throw Unsupported("Only text and image_url content parts are supported.", $"messages[{i}].content[{j}]");
                    }
                }
            }
        }

        if (request.N is { } n)
        {
            if (n < 1)
            {
                throw Invalid("n must be 1.", "n");
            }

            if (n > 1)
            {
                throw Unsupported("n > 1 is not supported.", "n");
            }
        }

        if (request.Logprobs is { } lp && lp.ValueKind is not (JsonValueKind.Null or JsonValueKind.False))
        {
            throw Unsupported("logprobs is not supported.", "logprobs");
        }

        Positive(request.MaxTokens, "max_tokens");
        Positive(request.MaxCompletionTokens, "max_completion_tokens");
        Range(request.Temperature, 0, 2, "temperature");
        Range(request.TopP, 0, 1, "top_p");
        Range(request.PresencePenalty, -2, 2, "presence_penalty");
        Range(request.FrequencyPenalty, -2, 2, "frequency_penalty");

        if (request.Stop is { Values.Count: > MaxStopSequences })
        {
            throw Invalid($"stop allows at most {MaxStopSequences} sequences.", "stop");
        }

        if (request.ResponseFormat is { } rf)
        {
            switch (rf.Type)
            {
                case "text":
                case "json_object":
                    break;
                case "json_schema":
                    if (rf.JsonSchema?.Schema is not { ValueKind: JsonValueKind.Object })
                    {
                        throw Invalid("json_schema.schema must be a JSON object.", "response_format.json_schema");
                    }

                    break;
                default:
                    throw Invalid("response_format.type must be text, json_object or json_schema.",
                        "response_format.type");
            }
        }

        if (request.Grammar is { } grammar)
        {
            if (string.IsNullOrWhiteSpace(grammar))
            {
                throw Invalid("grammar must not be empty.", "grammar");
            }

            if (System.Text.Encoding.UTF8.GetByteCount(grammar) > 128 * 1024)
            {
                throw Invalid("grammar must be at most 128 KB.", "grammar");
            }
        }

        ValidateTools(request.Tools);

        if (request.ReasoningEffort is { } effort && Array.IndexOf(ReasoningEfforts, effort) < 0)
        {
            throw Invalid("reasoning_effort must be none, low, medium or high.", "reasoning_effort");
        }
    }

    private static bool IsToolName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 64)
        {
            return false;
        }

        foreach (var c in name)
        {
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Caps the number of tools and the size of each definition; the definitions themselves are never changed.</summary>
    private static void ValidateTools(List<ToolDefinition>? tools)
    {
        if (tools is null)
        {
            return;
        }

        if (tools.Count > MaxTools)
        {
            throw Invalid($"tools allows at most {MaxTools} definitions.", "tools");
        }

        for (var i = 0; i < tools.Count; i++)
        {
            var tool = tools[i] ?? throw Invalid("A tool definition is null.", $"tools[{i}]");
            var function = tool.Function ?? throw Invalid("A tool definition is null.", $"tools[{i}]");
            if (!string.Equals(tool.Type, "function", StringComparison.Ordinal))
            {
                throw Invalid("A tool's type must be function.", $"tools[{i}].type");
            }

            if (!IsToolName(function.Name))
            {
                throw Invalid("A tool's function name must be 1 to 64 characters: letters, digits, _, - or .", $"tools[{i}].function.name");
            }

            var size = (long)System.Text.Encoding.UTF8.GetByteCount(function.Name) +
                (function.Description is null ? 0 : System.Text.Encoding.UTF8.GetByteCount(function.Description)) +
                (function.Parameters is { } p ? System.Text.Encoding.UTF8.GetByteCount(p.GetRawText()) : 0);
            if (size > MaxToolDefinitionBytes)
            {
                throw Invalid($"A tool definition may be at most {MaxToolDefinitionBytes / 1024} KB.", $"tools[{i}]");
            }
        }
    }

    /// <summary>Checks an embeddings request (input count, empty items, encoding format).</summary>
    public static void ValidateEmbeddings(EmbeddingsRequest request, int maxBatchInputs)
    {
        ArgumentNullException.ThrowIfNull(request);
        var inputs = request.Input?.Values;
        if (inputs is not { Count: > 0 })
        {
            throw Invalid("input must be a string or a non-empty array of strings.", "input");
        }

        if (inputs.Count > maxBatchInputs)
        {
            throw Invalid($"input allows at most {maxBatchInputs} items.", "input");
        }

        for (var i = 0; i < inputs.Count; i++)
        {
            if (string.IsNullOrEmpty(inputs[i]))
            {
                throw Invalid("input items must not be empty.", $"input[{i}]");
            }
        }

        if (request.EncodingFormat is { } f && f is not ("float" or "base64"))
        {
            throw Invalid("encoding_format must be float or base64.", "encoding_format");
        }
    }

    /// <summary>Checks a rerank request (query, documents count, empty items, top_n).</summary>
    public static void ValidateRerank(RerankRequest request, int maxBatchInputs)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            throw Invalid("query must not be empty.", "query");
        }

        if (request.Documents is not { Count: > 0 })
        {
            throw Invalid("documents must contain at least one document.", "documents");
        }

        if (request.Documents.Count > maxBatchInputs)
        {
            throw Invalid($"documents allows at most {maxBatchInputs} items.", "documents");
        }

        for (var i = 0; i < request.Documents.Count; i++)
        {
            if (string.IsNullOrEmpty(request.Documents[i]))
            {
                throw Invalid("documents items must not be empty.", $"documents[{i}]");
            }
        }

        Positive(request.TopN, "top_n");
    }

    private static void Positive(int? value, string param)
    {
        if (value is < 1)
        {
            throw Invalid($"{param} must be at least 1.", param);
        }
    }

    private static void Range(double? value, double min, double max, string param)
    {
        if (value is { } v && (double.IsNaN(v) || v < min || v > max))
        {
            throw Invalid(
                string.Create(CultureInfo.InvariantCulture, $"{param} must be between {min} and {max}."), param);
        }
    }

    private static readonly string[] ImageMimeTypes = ["image/png", "image/jpeg", "image/webp", "image/gif"];

    /// <summary>
    /// A picture must be a base64 data URL of a PNG, JPEG, WebP or GIF, at most <see cref="ApiLimits.MaxImageBytes"/> decoded.
    /// Web addresses and file paths are refused so the engine never fetches or opens anything on the caller's behalf.
    /// </summary>
    public static void ValidateImage(string? url, string param)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("A picture must be a base64 data URL (data:image/png;base64,...). Web addresses are not fetched.", param);
        }

        var comma = url.IndexOf(',');
        if (comma < 0 || comma > 64)
        {
            throw Invalid("The picture data URL is malformed.", param);
        }

        var header = url.AsSpan(5, comma - 5);
        var semi = header.IndexOf(';');
        var mime = (semi < 0 ? header : header[..semi]).ToString().Trim().ToLowerInvariant();
        if (Array.IndexOf(ImageMimeTypes, mime) < 0 || semi < 0 ||
            !header[(semi + 1)..].Trim().Equals("base64", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("Pictures must be base64 PNG, JPEG, WebP or GIF data URLs.", param);
        }

        var data = url.AsSpan(comma + 1);
        var padding = data.EndsWith("==") ? 2 : data.EndsWith("=") ? 1 : 0;
        var decoded = (long)data.Length / 4 * 3 - padding;
        if (data.Length < 16 || data.Length % 4 != 0 || decoded <= 0)
        {
            throw Invalid("The picture is not valid base64.", param);
        }

        if (decoded > ApiLimits.MaxImageBytes)
        {
            throw new ApiException(ErrorCodes.RequestTooLarge,
                $"A picture may be at most {ApiLimits.MaxImageBytes} bytes.", param);
        }

        // The first bytes must match the type the caller claims, so garbage never reaches the engine.
        Span<byte> head = stackalloc byte[12];
        if (!Convert.TryFromBase64Chars(data[..16], head, out var n) || n < 12 || !MatchesSignature(mime, head))
        {
            throw Invalid("The picture data does not match its type.", param);
        }
    }

    private static bool MatchesSignature(string mime, ReadOnlySpan<byte> h) => mime switch
    {
        "image/png" => h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47,
        "image/jpeg" => h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF,
        "image/gif" => h[0] == 0x47 && h[1] == 0x49 && h[2] == 0x46 && h[3] == 0x38,
        "image/webp" => h[0] == 0x52 && h[1] == 0x49 && h[2] == 0x46 && h[3] == 0x46 &&
            h[8] == 0x57 && h[9] == 0x45 && h[10] == 0x42 && h[11] == 0x50,
        _ => false,
    };

    private static ApiException Invalid(string message, string param) =>
        new(ErrorCodes.InvalidRequest, message, param);

    private static ApiException Unsupported(string message, string param) =>
        new(ErrorCodes.UnsupportedParameter, message, param);
}
