using System.Collections.Frozen;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Backends.ComfyUi;

namespace Portal.AiHost.Core.Cloud;

/// <summary>
/// Replicate Predictions API adapter. Sends structured video generation inputs to
/// <c>POST /v1/predictions</c> (or <c>POST /v1/models/{owner}/{name}/predictions</c>), polls
/// <c>GET /v1/predictions/{id}</c>, cancels with <c>POST /v1/predictions/{id}/cancel</c>,
/// and downloads video outputs only from Replicate's delivery hosts.
/// </summary>
public sealed class ReplicateProvider : ICloudRenderProvider
{
    public const string ApiHost = "api.replicate.com";
    public const string DeliveryHost = "replicate.delivery";
    public const int MaxOutputBytes = 256 * 1024 * 1024;
    private const int MaxResponseBytes = 64 * 1024 * 1024;

    private readonly record struct InputFieldNames(string Frames, string Fps, string Steps);

    // Documented default input keys for bare version ids and unmapped owner/name slugs.
    private static readonly InputFieldNames DefaultInputFields = new("num_frames", "fps", "num_inference_steps");

    private static readonly FrozenDictionary<string, InputFieldNames> ModelInputFields =
        new Dictionary<string, InputFieldNames>(StringComparer.OrdinalIgnoreCase)
        {
            ["wavespeedai/wan-2.1-t2v-480p"] = new("num_frames", "frames_per_second", "sample_steps"),
            ["wavespeedai/wan-2.1-i2v-480p"] = new("num_frames", "frames_per_second", "sample_steps"),
            ["wan-video/wan-2.2-5b-fast"] = new("num_frames", "frames_per_second", "num_inference_steps"),
            ["wan-video/wan-2.2-t2v-fast"] = new("num_frames", "frames_per_second", "num_inference_steps"),
            ["wan-video/wan-2.2-i2v-fast"] = new("num_frames", "frames_per_second", "num_inference_steps"),
            ["lightricks/ltx-video"] = new("length", "fps", "steps"),
            ["cuuupid/cogvideox-5b"] = new("num_frames", "fps", "steps"),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly HttpClient _http;
    private readonly Func<string?> _key;
    private readonly string _modelOrVersion;
    private readonly string _apiAddress;
    private readonly TimeSpan _requestTimeout;

    public ReplicateProvider(
        HttpClient http,
        Func<string?> key,
        string modelOrVersion,
        double? pricePerGpuSecondUsd = null,
        string? apiAddress = null,
        TimeSpan? requestTimeout = null)
    {
        _http = http;
        _key = key;
        _modelOrVersion = modelOrVersion;
        PricePerGpuSecondUsd = pricePerGpuSecondUsd is { } p && double.IsFinite(p) && p >= 0 ? p : null;
        _apiAddress = apiAddress ?? $"https://{ApiHost}";
        _requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(60);
    }

    public string Id => CloudBackendIds.Replicate;

    public string DisplayName => "Replicate";

    public double? PricePerGpuSecondUsd { get; }

    /// <summary>Accepts either a model (<c>owner/name</c>), <c>owner/name:version</c>, or a version id.</summary>
    public static bool IsValidModelOrVersion(string? value) => TryParseModelOrVersion(value, out _, out _, out _);

    public static bool IsValidPredictionId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 128 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>True only for Replicate's output CDN (<c>replicate.delivery</c> / subdomains) and the API host.</summary>
    public static bool IsAllowedDownloadHost(string? host) =>
        !string.IsNullOrEmpty(host) &&
        (string.Equals(host, DeliveryHost, StringComparison.OrdinalIgnoreCase) ||
         host.EndsWith("." + DeliveryHost, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(host, ApiHost, StringComparison.OrdinalIgnoreCase));

    public async Task<string> SubmitAsync(CloudRenderRequest request, CancellationToken ct)
    {
        if (!TryParseModelOrVersion(_modelOrVersion, out var ownerModelPath, out var version, out var modelSlug))
        {
            throw new CloudProviderException(CloudFailureReasons.NoEndpoint, "The Replicate model or version is not valid.")
            {
                NotAccepted = true,
            };
        }

        var fields = ResolveInputFields(modelSlug);
        var input = new JsonObject
        {
            ["prompt"] = request.Prompt,
            ["width"] = request.Width,
            ["height"] = request.Height,
            [fields.Frames] = request.Frames,
            [fields.Fps] = request.Fps,
            [fields.Steps] = request.Steps,
        };
        if (request.Images.Count > 0)
        {
            var first = request.Images[0];
            var mime = ImageMimeType(first.Name, first.Bytes);
            input["image"] = $"data:{mime};base64,{Convert.ToBase64String(first.Bytes)}";
        }

        string path;
        JsonObject body;
        if (ownerModelPath is not null)
        {
            path = $"v1/models/{ownerModelPath}/predictions";
            body = new JsonObject { ["input"] = input };
        }
        else
        {
            path = "v1/predictions";
            body = new JsonObject { ["version"] = version, ["input"] = input };
        }

        using var doc = await SendAsync(HttpMethod.Post, path, body.ToJsonString(), ct).ConfigureAwait(false);
        if (doc.RootElement.ValueKind == JsonValueKind.Object &&
            doc.RootElement.TryGetProperty("id", out var id) &&
            id.ValueKind == JsonValueKind.String &&
            id.GetString() is { } remote &&
            IsValidPredictionId(remote))
        {
            return remote;
        }

        throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider did not return a prediction id.");
    }

    public async Task<CloudRenderStatus> GetStatusAsync(string remoteId, CancellationToken ct)
    {
        if (!IsValidPredictionId(remoteId))
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The prediction id is not valid.")
            {
                NotAccepted = true,
            };
        }

        using var doc = await SendAsync(HttpMethod.Get, "v1/predictions/" + Uri.EscapeDataString(remoteId), null, ct)
            .ConfigureAwait(false);
        var root = doc.RootElement;
        var raw = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String
            ? s.GetString() ?? ""
            : "";

        double? seconds = null;
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("metrics", out var metrics) &&
            metrics.ValueKind == JsonValueKind.Object &&
            metrics.TryGetProperty("predict_time", out var pt) &&
            pt.ValueKind == JsonValueKind.Number &&
            pt.TryGetDouble(out var sec) &&
            double.IsFinite(sec) &&
            sec >= 0)
        {
            seconds = sec;
        }

        var normalized = raw.ToLowerInvariant();
        var state = normalized switch
        {
            "starting" => CloudJobState.Queued,
            "processing" => CloudJobState.Running,
            "succeeded" => CloudJobState.Completed,
            "failed" => CloudJobState.Failed,
            "canceled" or "cancelled" => CloudJobState.Cancelled,
            "aborted" => CloudJobState.Failed,
            _ => CloudJobState.Running, // an unknown state is never read as "finished": the job may still run and bill
        };

        string? error = null;
        if (state == CloudJobState.Failed)
        {
            error = normalized == "aborted"
                ? "The provider aborted the render."
                : "The provider reported that the render failed.";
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
        if (!IsValidPredictionId(remoteId))
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The prediction id is not valid.")
            {
                NotAccepted = true,
            };
        }

        using var _ = await SendAsync(HttpMethod.Post, $"v1/predictions/{Uri.EscapeDataString(remoteId)}/cancel", null, ct)
            .ConfigureAwait(false);
    }

    public async Task<ComfyUiOutputFile> FetchOutputAsync(CloudOutput output, CancellationToken ct)
    {
        byte[] bytes;
        if (output.Bytes is { } inline)
        {
            bytes = inline;
        }
        else
        {
            var uri = CloudGuard.ParseDownload(output.Url, out var error)
                ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed, error ?? "The result address is not valid.");
            if (!IsAllowedDownloadHost(uri.IdnHost))
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result host is not allowed.");
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(10));
            using var resp = await _http.SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), HttpCompletionOption.ResponseHeadersRead,
                cts.Token).ConfigureAwait(false);

            if (resp.RequestMessage?.RequestUri is { } finalUri &&
                (CloudGuard.ParseDownload(finalUri.AbsoluteUri, out _) is null || !IsAllowedDownloadHost(finalUri.IdnHost)))
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result host is not allowed.");
            }

            if (!resp.IsSuccessStatusCode)
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed,
                    $"The result could not be downloaded (HTTP {(int)resp.StatusCode}).");
            }

            if (resp.Content.Headers.ContentType?.MediaType is { Length: > 0 } mediaType &&
                !IsAllowedVideoContentType(mediaType))
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result is not a video file.");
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

            bytes = ms.ToArray();
        }

        var sniffed = SniffVideoExtension(bytes)
            ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result is not a video file.");
        var ext = sniffed == ".mp4" && string.Equals(output.Extension, ".mov", StringComparison.OrdinalIgnoreCase)
            ? ".mov"
            : sniffed;
        return new ComfyUiOutputFile(bytes, ext, ContentTypeOf(ext));
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, string? json, CancellationToken ct)
    {
        var baseUri = CloudGuard.ParseApi(_apiAddress, ApiHost, out var baseError)
            ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed, baseError ?? "The address is not valid.")
            {
                NotAccepted = true,
            };
        if (baseUri.AbsolutePath is not ("/" or "") || !string.IsNullOrEmpty(baseUri.Query) || !string.IsNullOrEmpty(baseUri.Fragment))
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The address is not valid.")
            {
                NotAccepted = true,
            };
        }

        var uri = CloudGuard.ParseApi($"{baseUri.GetLeftPart(UriPartial.Authority)}/{path}", ApiHost, out var error)
            ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed, error ?? "The address is not valid.")
            {
                NotAccepted = true,
            };

        var key = _key();
        if (string.IsNullOrEmpty(key))
        {
            throw new CloudProviderException(CloudFailureReasons.NoKey, "No provider key is saved.") { NotAccepted = true };
        }

        using var req = new HttpRequestMessage(method, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (json is not null)
        {
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_requestTimeout);
        byte[] bytes;
        var headersReceived = false;
        try
        {
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            headersReceived = true;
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

            bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            // Only a failure before any request was sent proves that no job exists on the provider's side.
            var neverSent = !headersReceived && ex is HttpRequestException h &&
                (h.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError ||
                 (h.HttpRequestError == HttpRequestError.ConnectionError && h.InnerException is System.Net.Sockets.SocketException
                  {
                      SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused or
                          System.Net.Sockets.SocketError.NetworkUnreachable or
                          System.Net.Sockets.SocketError.HostUnreachable,
                  }));
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider did not answer.") { NotAccepted = neverSent };
        }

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

    internal static CloudOutput? FindOutput(JsonElement root)
    {
        if (!root.TryGetProperty("output", out var output))
        {
            return null;
        }

        var found = new List<CloudOutput>();
        void Visit(JsonElement e, string? nameHint)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.String:
                    if (e.GetString() is { Length: > 0 } text && ToOutput(text, nameHint) is { } o)
                    {
                        found.Add(o);
                    }

                    break;
                case JsonValueKind.Array:
                    foreach (var item in e.EnumerateArray())
                    {
                        Visit(item, nameHint);
                    }

                    break;
                case JsonValueKind.Object:
                    var name = e.TryGetProperty("filename", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : nameHint;
                    foreach (var key in new[] { "video", "url", "data" })
                    {
                        if (e.TryGetProperty(key, out var v))
                        {
                            Visit(v, name);
                        }
                    }

                    foreach (var key in new[] { "videos", "outputs" })
                    {
                        if (e.TryGetProperty(key, out var v))
                        {
                            Visit(v, name);
                        }
                    }

                    break;
            }
        }

        Visit(output, null);
        return found.OrderBy(o => RankOf(o.Extension)).FirstOrDefault();
    }

    private static int RankOf(string ext) => ext switch { ".mp4" => 0, ".webm" => 1, ".mov" => 2, ".avi" => 3, _ => 4 };

    private static CloudOutput? ToOutput(string text, string? name)
    {
        var ext = ExtensionOf(name);
        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return new CloudOutput(null, text, ext ?? ExtensionOf(text.Split('?')[0]) ?? ".mp4");
        }

        var payload = text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && text.IndexOf(',') is var c and > 0 ? text[(c + 1)..] : text;
        if (payload.Length < 16)
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(payload);
            var sniffed = SniffVideoExtension(bytes);
            return sniffed is null ? null : new CloudOutput(bytes, null, ext ?? sniffed);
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
        return ext is ".mp4" or ".webm" or ".mov" or ".avi" ? ext : null;
    }

    private static bool IsAllowedVideoContentType(string mediaType) =>
        mediaType.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mediaType, "binary/octet-stream", StringComparison.OrdinalIgnoreCase);

    internal static string? SniffVideoExtension(byte[] b)
    {
        if (b.Length >= 12 && b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p')
        {
            return ".mp4";
        }

        if (b.Length >= 4 && b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3)
        {
            return ".webm";
        }

        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' &&
            b[8] == 'A' && b[9] == 'V' && b[10] == 'I' && b[11] == ' ')
        {
            return ".avi";
        }

        return null;
    }

    private static string ContentTypeOf(string ext) => ext switch
    {
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".avi" => "video/x-msvideo",
        _ => "video/mp4",
    };

    private static string ImageMimeType(string name, byte[] bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G')
        {
            return "image/png";
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (bytes.Length >= 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' &&
            bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
        {
            return "image/webp";
        }

        return Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => "image/png",
        };
    }

    private static InputFieldNames ResolveInputFields(string? modelSlug) =>
        !string.IsNullOrEmpty(modelSlug) && ModelInputFields.TryGetValue(modelSlug, out var mapped)
            ? mapped
            : DefaultInputFields;

    private static bool TryParseModelOrVersion(
        string? value,
        out string? ownerModelPath,
        out string? version,
        out string? modelSlug)
    {
        ownerModelPath = null;
        version = null;
        modelSlug = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var colon = value.IndexOf(':');
        if (colon >= 0)
        {
            if (value.IndexOf(':', colon + 1) >= 0)
            {
                return false;
            }

            var modelPart = value[..colon];
            var versionPart = value[(colon + 1)..];
            if (!TryParseOwnerModel(modelPart, out var normalizedModel) || !IsValidIdSegment(versionPart))
            {
                return false;
            }

            modelSlug = normalizedModel;
            version = versionPart;
            return true;
        }

        if (value.Contains('/'))
        {
            if (!TryParseOwnerModel(value, out var normalized))
            {
                return false;
            }

            ownerModelPath = normalized;
            modelSlug = normalized;
            return true;
        }

        if (!IsValidIdSegment(value))
        {
            return false;
        }

        version = value;
        return true;
    }

    private static bool TryParseOwnerModel(string value, out string? normalized)
    {
        normalized = null;
        var parts = value.Split('/');
        if (parts.Length != 2 || !IsValidModelSegment(parts[0]) || !IsValidModelSegment(parts[1]))
        {
            return false;
        }

        normalized = $"{parts[0]}/{parts[1]}";
        return true;
    }

    private static bool IsValidModelSegment(string s) =>
        s.Length is > 0 and <= 128 &&
        s is not ("." or "..") &&
        s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static bool IsValidIdSegment(string s) =>
        s.Length is > 0 and <= 128 &&
        s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
