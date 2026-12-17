using System.Text.Json;

namespace Portal.AiHost.Core.Backends;

/// <summary>Parsed 413 <c>request_too_large</c> error body from the local LLM router.</summary>
public sealed record RouterRequestTooLarge413(
    string Model,
    int EstimatedTokens,
    int LimitTokens,
    string Message)
{
    public string HonestStatusLine => $"Request too long for {Model}: about {EstimatedTokens} tokens, limit {LimitTokens}.";

    public static RouterRequestTooLarge413? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("error", out var err) || err.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!err.TryGetProperty("type", out var t) || !string.Equals(t.GetString(), "request_too_large", StringComparison.Ordinal))
            {
                return null;
            }

            var model = err.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? "model" : "model";
            var est = err.TryGetProperty("estimated_tokens", out var e) && e.TryGetInt32(out var ev) ? ev : 0;
            var lim = err.TryGetProperty("limit_tokens", out var l) && l.TryGetInt32(out var lv) ? lv : 0;
            var msg = err.TryGetProperty("message", out var mg) && mg.ValueKind == JsonValueKind.String ? mg.GetString() ?? string.Empty : string.Empty;
            return new RouterRequestTooLarge413(model, est, lim, msg);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Pre-send request token estimator matching the router's <c>ceil(chars/3) + max_tokens</c> rule.</summary>
public static class RouterRequestEstimator
{
    public const int DefaultMaxTokens = 1024;

    public static int EstimateTokens(int promptChars, int? maxTokens = null)
    {
        var chars = Math.Max(0, promptChars);
        var maxTok = maxTokens is > 0 ? maxTokens.Value : DefaultMaxTokens;
        return (int)Math.Ceiling(chars / 3.0) + maxTok;
    }

    public static bool ExceedsLimit(int promptChars, int? maxTokens, int? modelMaxRequestTokens, out int estimatedTokens)
    {
        estimatedTokens = EstimateTokens(promptChars, maxTokens);
        return modelMaxRequestTokens is > 0 && estimatedTokens > modelMaxRequestTokens.Value;
    }
}

/// <summary>Routing metadata carried on every chat response via <c>X-Portal-Route*</c> headers.</summary>
public sealed record RouterResponseMetadata(
    string? RoutedModel,
    string? RouteReason,
    string? RulesVersion)
{
    public const string RouteHeader = "X-Portal-Route";
    public const string RouteReasonHeader = "X-Portal-Route-Reason";
    public const string RulesVersionHeader = "X-Portal-Rules-Version";

    public string? FormatStatusDetail()
    {
        if (string.IsNullOrWhiteSpace(RoutedModel)) return null;
        return string.IsNullOrWhiteSpace(RouteReason)
            ? $"Routed to {RoutedModel}"
            : $"Routed to {RoutedModel} ({RouteReason})";
    }

    public static RouterResponseMetadata FromHeaders(IReadOnlyDictionary<string, string> headers)
    {
        string? Get(string name)
        {
            foreach (var (k, v) in headers)
            {
                if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) return v;
            }

            return null;
        }

        return new RouterResponseMetadata(Get(RouteHeader), Get(RouteReasonHeader), Get(RulesVersionHeader));
    }
}

/// <summary>Per-model footprint and request-limit metadata from <c>GET /aimax/models</c>.</summary>
public sealed record RouterModelSpec(
    string Id,
    double SizeGb,
    double KvGb,
    double FootprintGb,
    int MaxRequestTokens)
{
    public static IReadOnlyList<RouterModelSpec> TryParseList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var arr = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement
                : doc.RootElement.TryGetProperty("models", out var m) && m.ValueKind == JsonValueKind.Array ? m
                : doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d
                : default;

            if (arr.ValueKind != JsonValueKind.Array) return [];
            var list = new List<RouterModelSpec>();
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var id = item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(id)) continue;
                double D(string k) => item.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : 0;
                int I(string k) => item.TryGetProperty(k, out var el) && el.TryGetInt32(out var iv) ? iv : 0;
                list.Add(new RouterModelSpec(id, D("size_gb"), D("kv_gb"), D("footprint_gb"), I("max_request_tokens")));
            }

            return list;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>Parsed 409 memory-conflict body with detailed GB breakdown for the "not enough memory" state.</summary>
public sealed record RouterMemoryConflict409(
    double MemGb,
    double NeedGb,
    double QwenGb,
    double ModelGb,
    double FileGb,
    double RuntimeGb)
{
    public string HonestStatusLine =>
        $"Not enough memory: {MemGb:0.0} GB available, need {NeedGb:0.0} GB (model {ModelGb:0.0} GB, weights {FileGb:0.0} GB, runtime {RuntimeGb:0.0} GB, default {QwenGb:0.0} GB).";

    public static RouterMemoryConflict409? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object
                ? err
                : doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("need_gb", out _))
            {
                return null;
            }

            double D(string k) => root.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : 0;
            return new RouterMemoryConflict409(D("mem_gb"), D("need_gb"), D("qwen_gb"), D("model_gb"), D("file_gb"), D("runtime_gb"));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Strict Server-Sent Events line parser: accepts only <c>data:</c>, <c>event:</c>, <c>id:</c>, <c>retry:</c>, or comments (<c>:</c>); ignores all stray lines.</summary>
public static class SseLineParser
{
    public static bool TryParseLine(string? rawLine, out string field, out string value)
    {
        field = string.Empty;
        value = string.Empty;
        if (string.IsNullOrEmpty(rawLine)) return false;
        var line = rawLine.TrimEnd('\r', '\n');
        if (line.Length == 0 || line[0] == ':')
        {
            return false; // blank or comment
        }

        var colon = line.IndexOf(':');
        if (colon <= 0)
        {
            return false; // stray line (e.g. hex chunk size)
        }

        var name = line[..colon];
        if (name is not ("data" or "event" or "id" or "retry"))
        {
            return false;
        }

        var rest = line[(colon + 1)..];
        if (rest.StartsWith(' '))
        {
            rest = rest[1..];
        }

        field = name;
        value = rest;
        return true;
    }
}
