using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Backends.ComfyUi;

namespace Portal.AiHost.Core.Cloud;

/// <summary>A provider call failed. <see cref="Reason"/> is one of <see cref="CloudFailureReasons"/>; the message never holds the key.</summary>
public sealed class CloudProviderException(string reason, string message) : Exception(message)
{
    public string Reason { get; } = reason;

    /// <summary>True when the provider clearly refused the request (a 4xx answer): no job exists on its side.</summary>
    public bool NotAccepted { get; init; }
}

/// <summary>
/// RunPod Serverless with a ComfyUI worker. Sends the workflow the Host built for local ComfyUI to
/// <c>POST /v2/{endpoint}/run</c>, polls <c>/status/{id}</c> and cancels with <c>/cancel/{id}</c>.
/// </summary>
public sealed class RunPodServerlessProvider : ICloudRenderProvider
{
    public const string ApiHost = "api.runpod.ai";
    public const int MaxOutputBytes = 256 * 1024 * 1024;
    private const int MaxResponseBytes = 64 * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Func<string?> _key;
    private readonly string _endpointId;
    private readonly TimeSpan _requestTimeout;

    public RunPodServerlessProvider(HttpClient http, Func<string?> key, string endpointId, double? pricePerGpuSecondUsd,
        TimeSpan? requestTimeout = null)
    {
        _http = http;
        _key = key;
        _endpointId = endpointId;
        PricePerGpuSecondUsd = pricePerGpuSecondUsd;
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(60);
    }

    public string Id => CloudBackendIds.RunPod;

    public string DisplayName => "RunPod";

    public double? PricePerGpuSecondUsd { get; }

    /// <summary>Endpoint ids are short letters and digits; anything else never reaches a URL.</summary>
    public static bool IsValidEndpointId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public async Task<string> SubmitAsync(CloudRenderRequest request, CancellationToken ct)
    {
        var input = new JsonObject { ["workflow"] = request.Workflow?.DeepClone() ?? new JsonObject() };
        if (request.Images.Count > 0)
        {
            var images = new JsonArray();
            foreach (var image in request.Images)
            {
                JsonNode item = new JsonObject { ["name"] = image.Name, ["image"] = Convert.ToBase64String(image.Bytes) };
                images.Add(item);
            }

            input["images"] = images;
        }

        // RunPod itself ends a job that nobody is watching any more (a lost answer, a crash): one hour of work, two hours in all.
        var body = new JsonObject { ["input"] = input, ["policy"] = new JsonObject { ["executionTimeout"] = 3_600_000, ["ttl"] = 7_200_000 } };
        using var doc = await SendAsync(HttpMethod.Post, "run", body.ToJsonString(), ct).ConfigureAwait(false);
        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("id", out var id) &&
            id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 and <= 128 } remote &&
            remote.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return remote;
        }

        throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider did not return a job id.");
    }

    public async Task<CloudRenderStatus> GetStatusAsync(string remoteId, CancellationToken ct)
    {
        using var doc = await SendAsync(HttpMethod.Get, "status/" + Uri.EscapeDataString(remoteId), null, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        var raw = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String
            ? s.GetString() ?? "" : "";
        double? seconds = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("executionTime", out var et) &&
                          et.ValueKind == JsonValueKind.Number && et.TryGetDouble(out var ms) && ms >= 0 ? ms / 1000.0 : null;
        var state = raw.ToUpperInvariant() switch
        {
            "IN_QUEUE" => CloudJobState.Queued,
            "IN_PROGRESS" => CloudJobState.Running,
            "COMPLETED" => CloudJobState.Completed,
            "CANCELLED" => CloudJobState.Cancelled,
            "TIMED_OUT" => CloudJobState.TimedOut,
            "FAILED" => CloudJobState.Failed,
            _ => CloudJobState.Running, // an unknown state is never read as "finished": the job may still run and bill
        };
        string? error = null;
        if (state == CloudJobState.Failed)
        {
            error = raw.ToUpperInvariant() == "FAILED" ? "The provider reported that the render failed." : "The provider sent a state the Host does not know.";
        }

        CloudOutput? output = null;
        if (state == CloudJobState.Completed)
        {
            output = FindOutput(root);
            if (output is null)
            {
                state = CloudJobState.Failed;
                error = "The provider finished but sent no video.";
            }
        }

        return new CloudRenderStatus(state, raw, seconds, output, error);
    }

    public async Task CancelAsync(string remoteId, CancellationToken ct)
    {
        using var _ = await SendAsync(HttpMethod.Post, "cancel/" + Uri.EscapeDataString(remoteId), "{}", ct).ConfigureAwait(false);
    }

    public async Task<ComfyUiOutputFile> FetchOutputAsync(CloudOutput output, CancellationToken ct)
    {
        if (output.Bytes is { } inline)
        {
            return new ComfyUiOutputFile(inline, output.Extension, ContentTypeOf(output.Extension));
        }

        var uri = CloudGuard.ParseDownload(output.Url, out var error)
            ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed, error ?? "The result address is not valid.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(10));
        using var resp = await _http.SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), HttpCompletionOption.ResponseHeadersRead,
            cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, $"The result could not be downloaded (HTTP {(int)resp.StatusCode}).");
        }

        if (resp.Content.Headers.ContentLength is > MaxOutputBytes)
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result is too large.");
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > MaxOutputBytes)
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result is too large.");
            }

            ms.Write(buffer, 0, read);
        }

        return new ComfyUiOutputFile(ms.ToArray(), output.Extension, ContentTypeOf(output.Extension));
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, string? json, CancellationToken ct)
    {
        var key = _key();
        if (string.IsNullOrEmpty(key))
        {
            throw new CloudProviderException(CloudFailureReasons.NoKey, "No provider key is saved.") { NotAccepted = true };
        }

        if (!IsValidEndpointId(_endpointId))
        {
            throw new CloudProviderException(CloudFailureReasons.NoEndpoint, "The endpoint id is not valid.") { NotAccepted = true };
        }

        var uri = CloudGuard.ParseApi($"https://{ApiHost}/v2/{_endpointId}/{path}", ApiHost, out var error)
            ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed, error ?? "The address is not valid.") { NotAccepted = true };
        using var req = new HttpRequestMessage(method, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (json is not null)
        {
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_requestTimeout);
        HttpResponseMessage resp;
        try
        {
            resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // Only a failure before any request was sent proves that no job exists on the provider's side.
            var neverSent = ex is HttpRequestException h &&
                (h.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError ||
                 (h.HttpRequestError == HttpRequestError.ConnectionError && h.InnerException is System.Net.Sockets.SocketException
                  { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused or System.Net.Sockets.SocketError.NetworkUnreachable or System.Net.Sockets.SocketError.HostUnreachable }));
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider did not answer.") { NotAccepted = neverSent };
        }

        using (resp)
        {
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new CloudProviderException(CloudFailureReasons.NoKey, "The provider refused the key.") { NotAccepted = true };
            }

            if (!resp.IsSuccessStatusCode)
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, $"The provider answered HTTP {(int)resp.StatusCode}.")
                {
                    NotAccepted = (int)resp.StatusCode is >= 400 and < 500 and not 408 and not 429,
                };
            }

            if (resp.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider's answer is too large.");
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            if (bytes.Length > MaxResponseBytes)
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider's answer is too large.");
            }

            try
            {
                return JsonDocument.Parse(bytes);
            }
            catch (JsonException)
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider sent an answer the Host cannot read.");
            }
        }
    }

    /// <summary>
    /// The worker's output: <c>output.images[]</c> items with <c>data</c> (base64 or an address), or <c>output.message</c>.
    /// A video file is preferred over a picture.
    /// </summary>
    internal static CloudOutput? FindOutput(JsonElement root)
    {
        if (!root.TryGetProperty("output", out var output))
        {
            return null;
        }

        var found = new List<CloudOutput>();
        void Visit(JsonElement e, string? nameHint, string? typeHint)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.String:
                    if (e.GetString() is { Length: > 0 } text && ToOutput(text, nameHint, typeHint) is { } o)
                    {
                        found.Add(o);
                    }

                    break;
                case JsonValueKind.Array:
                    foreach (var item in e.EnumerateArray())
                    {
                        Visit(item, nameHint, typeHint);
                    }

                    break;
                case JsonValueKind.Object:
                    var name = e.TryGetProperty("filename", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : nameHint;
                    var type = e.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : typeHint;
                    foreach (var key in new[] { "data", "url", "video", "message" })
                    {
                        if (e.TryGetProperty(key, out var v))
                        {
                            Visit(v, name, type);
                        }
                    }

                    foreach (var key in new[] { "videos", "images", "gifs", "outputs" })
                    {
                        if (e.TryGetProperty(key, out var v))
                        {
                            Visit(v, name, type);
                        }
                    }

                    break;
            }
        }

        Visit(output, null, null);
        return found.OrderBy(o => RankOf(o.Extension)).FirstOrDefault();
    }

    private static int RankOf(string ext) => ext switch { ".mp4" => 0, ".webm" => 1, ".gif" => 2, ".webp" => 3, _ => 4 };

    private static CloudOutput? ToOutput(string text, string? name, string? type)
    {
        var ext = ExtensionOf(name);
        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return new CloudOutput(null, text, ext ?? ExtensionOf(text.Split('?')[0]) ?? ".mp4");
        }

        if (type is not null && type.Contains("url", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var payload = text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && text.IndexOf(',') is var c and > 0 ? text[(c + 1)..] : text;
        if (payload.Length < 16)
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(payload);
            return new CloudOutput(bytes, null, ext ?? SniffExtension(bytes));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? ExtensionOf(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var ext = Path.GetExtension(name).ToLowerInvariant();
        return ext is ".mp4" or ".webm" or ".gif" or ".webp" or ".png" or ".jpg" or ".jpeg" ? ext : null;
    }

    private static string SniffExtension(byte[] b)
    {
        if (b.Length > 12 && b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p')
        {
            return ".mp4";
        }

        if (b.Length > 4 && b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3)
        {
            return ".webm";
        }

        if (b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F')
        {
            return ".gif";
        }

        if (b.Length > 8 && b[0] == 0x89 && b[1] == 'P')
        {
            return ".png";
        }

        return ".mp4";
    }

    private static string ContentTypeOf(string ext) => ext switch
    {
        ".webm" => "video/webm",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "video/mp4",
    };
}
