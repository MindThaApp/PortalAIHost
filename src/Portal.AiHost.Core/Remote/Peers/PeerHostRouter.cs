using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Remote.Peers;

/// <summary>
/// Routes ALL job types (chat/embeddings, image, video, speech) to a paired Portal AI Host over its E2E
/// <see cref="RemoteHostLink"/>. Enforces explicit paired-trust verification before dispatch, rejects unpaired
/// targets cleanly, and obeys the shared "Fall back to this PC" vs fail-fast offline rule.
/// </summary>
public sealed class PeerHostRouter(PeerHostHub hub, TimeProvider? time = null)
{
    private const int MaxRememberedJobs = 1024;
    private static readonly string[] ForwardedHeaders =
    [
        HeaderNames.Priority, HeaderNames.Load, HeaderNames.ContextTokens, HeaderNames.ClientRequestId,
    ];
    private static readonly string[] ReturnedHeaders =
    [
        HeaderNames.RequestId, HeaderNames.QueueMs, HeaderNames.Model, HeaderNames.RetryAfter,
    ];

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, string> _jobPeers = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _jobOrder = new();

    /// <summary>
    /// Attempts to handle an authenticated local-app request via a paired peer host.
    /// Returns true if the peer handled the request (including relaying peer HTTP errors),
    /// false if no peer is configured or the peer is offline with "Fall back to this PC" enabled.
    /// Throws <see cref="ApiException"/> on unpaired target rejection, local-only conflict, or fail-fast offline.
    /// </summary>
    public async Task<bool> TryHandleAsync(ApiContext context, string? requestedModel = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Principal is { IsRemote: true })
        {
            // Never bounce an incoming LAN device request onto another peer host.
            return false;
        }

        var path = context.Request.Path;
        var method = context.Request.Method;
        if (!IsPeerForwardable(method, path))
        {
            return false;
        }

        context.Request.Headers.TryGetValue(HeaderNames.PeerHost, out var explicitPeerHeader);

        // Job status / cancel / binary fetch by id must go back to the exact peer that owns that job id.
        var jobId = TryGetTrackedJobId(path, context.RouteValues);
        string peerId;
        string? strippedModel = requestedModel;
        string peerName;

        if (jobId is not null && _jobPeers.TryGetValue(jobId, out var ownerPeerId))
        {
            peerId = ownerPeerId;
            if (!string.IsNullOrWhiteSpace(explicitPeerHeader) &&
                !string.Equals(explicitPeerHeader.Trim(), peerId, StringComparison.Ordinal))
            {
                _ = hub.VerifyPairedPeer(explicitPeerHeader.Trim());
            }

            _ = hub.VerifyPairedPeer(peerId);
            peerName = peerId;
        }
        else
        {
            var resolved = hub.ResolveTarget(explicitPeerHeader, requestedModel);
            if (resolved is null)
            {
                return false;
            }

            (peerId, strippedModel, var stored) = resolved.Value;
            peerName = stored.Name;
        }

        // Security gate: verify paired trust explicitly before any dispatch decision.
        var link = hub.VerifyPairedPeer(peerId);

        // Honour X-Portal-Local-Only: 1 (never leave this PC).
        if (context.Request.Headers.TryGetValue(HeaderNames.LocalOnly, out var localOnly) &&
            string.Equals(localOnly.Trim(), "1", StringComparison.Ordinal))
        {
            if (hub.FallbackToLocal)
            {
                return false;
            }

            throw new ApiException(ErrorCodes.RemoteRouteRefused,
                "This request may only run on this PC, and a paired peer host backend is active.");
        }

        // Known offline: fail fast or fall back to local PC (never queue silently).
        if (hub.IsKnownOffline(peerId))
        {
            if (hub.FallbackToLocal)
            {
                return false;
            }

            throw OfflineError(peerId, peerName, hub.RetryAfterMs);
        }

        // Chat, embeddings, tokenize -> reuse RemoteBackend streaming/SSE relay over the verified RemoteHostLink.
        if (TryInferenceRoute(method, path, out var inferenceRoute))
        {
            var fallbackTriggered = false;
            var remoteBackend = new RemoteBackend(link, new RemoteBackendOptions
            {
                ModelFor = strippedModel is not null && strippedModel != requestedModel ? _ => strippedModel : null,
                OnUnreachable = async (_, _, error) =>
                {
                    hub.MarkOffline(peerId, error.Code);
                    if (hub.FallbackToLocal)
                    {
                        fallbackTriggered = true;
                        return true;
                    }

                    throw OfflineError(peerId, peerName, error.RetryAfterMs ?? hub.RetryAfterMs);
                },
            }, _time);

            await remoteBackend.HandleAsync(inferenceRoute, context).ConfigureAwait(false);
            return !fallbackTriggered;
        }

        return await ForwardRouteAsync(peerId, peerName, link, strippedModel, context).ConfigureAwait(false);
    }

    private async Task<bool> ForwardRouteAsync(string peerId, string peerName, RemoteHostLink link,
        string? strippedModel, ApiContext context)
    {
        var method = context.Request.Method;
        var target = BuildTarget(context.Request.Path, context.Request.Query);
        var headers = BuildForwardedHeaders(context);
        var contentType = context.Request.Headers.TryGetValue("Content-Type", out var ctHeader) && !string.IsNullOrWhiteSpace(ctHeader)
            ? ctHeader
            : "application/json";

        byte[]? body = null;
        if (method is "POST" or "PUT" or "PATCH")
        {
            body = context.Request.Body.ToArray();
            if (strippedModel is not null && contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
            {
                body = RemoteBackend.WithModel(body, strippedModel);
            }
        }

        var request = new RemoteRequest(method, target, headers, body, contentType);
        var isBinaryStream = IsBinaryDownload(method, context.Request.Path);

        try
        {
            if (isBinaryStream)
            {
                using var streamReply = await link.OpenStreamAsync(request, context.Aborted).ConfigureAwait(false);
                if (streamReply.Status >= 400)
                {
                    return await RelayStreamErrorAsync(peerId, peerName, streamReply, context).ConfigureAwait(false);
                }

                CopyReturnedHeaders(streamReply.Headers, context);
                if (streamReply.Header("Content-Length") is { Length: > 0 } len)
                {
                    context.ResponseHeaders["Content-Length"] = len;
                }

                if (streamReply.Header("Content-Disposition") is { Length: > 0 } disp)
                {
                    context.ResponseHeaders["Content-Disposition"] = disp;
                }

                var replyType = streamReply.Header("Content-Type") ?? "application/octet-stream";
                await context.StartRawAsync(streamReply.Status, replyType, context.ResponseHeaders).ConfigureAwait(false);
                var buf = new byte[16 * 1024];
                int n;
                while ((n = await streamReply.Body.ReadAsync(buf, context.Aborted).ConfigureAwait(false)) > 0)
                {
                    await context.WriteRawAsync(buf.AsMemory(0, n)).ConfigureAwait(false);
                }

                await context.CompleteAsync().ConfigureAwait(false);
                return true;
            }

            var reply = await link.SendAsync(request, context.Aborted).ConfigureAwait(false);
            if (reply.Status >= 400 && IsPeerRefusedBusy(reply.Body) && !context.ResponseStarted)
            {
                if (hub.FallbackToLocal)
                {
                    return false;
                }

                throw OfflineError(peerId, peerName, hub.RetryAfterMs);
            }

            if (reply.Headers is { } replyHeaders)
            {
                CopyReturnedHeaders(replyHeaders, context);
            }

            if (method == "POST" && reply.Status is >= 200 and < 300 && IsJobCreationPath(context.Request.Path))
            {
                TrackCreatedJob(reply.Body, peerId);
            }

            var replyContentType = HeaderValue(reply.Headers, "Content-Type") ?? "application/json; charset=utf-8";
            await context.StartRawAsync(reply.Status, replyContentType, context.ResponseHeaders).ConfigureAwait(false);
            if (reply.Body.Length > 0)
            {
                await context.WriteRawAsync(Encoding.UTF8.GetBytes(reply.Body)).ConfigureAwait(false);
            }

            await context.CompleteAsync().ConfigureAwait(false);
            return true;
        }
        catch (RemoteUnreachableException ex)
        {
            hub.MarkOffline(peerId, ex.Reason);
            if (!context.ResponseStarted && hub.FallbackToLocal)
            {
                return false;
            }

            throw OfflineError(peerId, peerName, ex.RetryAfterMs ?? hub.RetryAfterMs);
        }
    }

    private async Task<bool> RelayStreamErrorAsync(string peerId, string peerName, RemoteStreamReply reply, ApiContext context)
    {
        using var ms = new MemoryStream();
        await reply.Body.CopyToAsync(ms, context.Aborted).ConfigureAwait(false);
        var bytes = ms.ToArray();
        var text = Encoding.UTF8.GetString(bytes);
        if (IsPeerRefusedBusy(text) && !context.ResponseStarted)
        {
            if (hub.FallbackToLocal)
            {
                return false;
            }

            throw OfflineError(peerId, peerName, hub.RetryAfterMs);
        }

        CopyReturnedHeaders(reply.Headers, context);
        var ct = reply.Header("Content-Type") ?? "application/json; charset=utf-8";
        await context.StartRawAsync(reply.Status, ct, context.ResponseHeaders).ConfigureAwait(false);
        if (bytes.Length > 0)
        {
            await context.WriteRawAsync(bytes).ConfigureAwait(false);
        }

        await context.CompleteAsync().ConfigureAwait(false);
        return true;
    }

    private void TrackCreatedJob(string jsonBody, string peerId)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonBody);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("id", out var idEl) &&
                idEl.ValueKind == JsonValueKind.String &&
                idEl.GetString() is { Length: > 0 } jobId)
            {
                _jobPeers[jobId] = peerId;
                _jobOrder.Enqueue(jobId);
                while (_jobOrder.Count > MaxRememberedJobs && _jobOrder.TryDequeue(out var old))
                {
                    _jobPeers.TryRemove(old, out _);
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    private List<KeyValuePair<string, string>> BuildForwardedHeaders(ApiContext context)
    {
        var headers = new List<KeyValuePair<string, string>>();
        foreach (var name in ForwardedHeaders)
        {
            if (context.Request.Headers.TryGetValue(name, out var value) && !string.IsNullOrEmpty(value))
            {
                headers.Add(new(name, value));
            }
        }

        var left = (long)(context.Options.Deadline - _time.GetUtcNow() - TimeSpan.FromSeconds(1)).TotalMilliseconds;
        headers.Add(new(HeaderNames.DeadlineMs,
            Math.Clamp(left, ApiLimits.MinDeadlineMs, ApiLimits.MaxDeadlineMs).ToString(CultureInfo.InvariantCulture)));
        headers.Add(new(RemoteBackend.ClientAppHeader, RemoteBackend.SanitizeAppName(context.Principal?.AppId)));
        return headers;
    }

    private static void CopyReturnedHeaders(IReadOnlyList<KeyValuePair<string, string>> headers, ApiContext context)
    {
        foreach (var name in ReturnedHeaders)
        {
            if (HeaderValue(headers, name) is { Length: > 0 } val)
            {
                context.ResponseHeaders[name] = val;
            }
        }
    }

    private static string? HeaderValue(IReadOnlyList<KeyValuePair<string, string>>? headers, string name) =>
        headers?.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static string BuildTarget(string path, IReadOnlyDictionary<string, string> query)
    {
        if (query.Count == 0)
        {
            return path;
        }

        var sb = new StringBuilder(path).Append('?');
        var first = true;
        foreach (var (k, v) in query)
        {
            if (!first) sb.Append('&');
            first = false;
            sb.Append(Uri.EscapeDataString(k)).Append('=').Append(Uri.EscapeDataString(v));
        }

        return sb.ToString();
    }

    private static bool IsPeerRefusedBusy(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e) &&
                e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String)
            {
                return c.GetString() is ErrorCodes.DevicePaused or ErrorCodes.DeviceQuietHours
                    or ErrorCodes.HostBusyGaming or ErrorCodes.DeviceLimitReached;
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }

    private static ApiException OfflineError(string peerId, string peerName, int retryAfterMs) =>
        new(ErrorCodes.BackendUnavailable, $"{peerName} is offline or unreachable. Turn it on, or enable \"Fall back to this PC\".", retryAfterMs: retryAfterMs)
        {
            Details = new()
            {
                ["reason"] = JsonSerializer.SerializeToElement(RemoteLinkReasons.Offline, AiHostJsonContext.Default.String),
                ["backend"] = JsonSerializer.SerializeToElement(peerId, AiHostJsonContext.Default.String),
            },
        };

    private static bool TryInferenceRoute(string method, string path, out InferenceRoute route)
    {
        switch (method, path)
        {
            case ("POST", Routes.ChatCompletions):
                route = InferenceRoute.ChatCompletions;
                return true;
            case ("POST", Routes.Embeddings):
                route = InferenceRoute.Embeddings;
                return true;
            case ("POST", Routes.Tokenize):
                route = InferenceRoute.Tokenize;
                return true;
            default:
                route = default;
                return false;
        }
    }

    internal static bool IsPeerForwardable(string method, string path)
    {
        if (path is Routes.ChatCompletions or Routes.Embeddings or Routes.Tokenize or Routes.AudioTranscriptions)
        {
            return true;
        }

        if (path.StartsWith(Routes.ImageJobs, StringComparison.Ordinal) ||
            path.StartsWith(Routes.VideoJobs, StringComparison.Ordinal) ||
            path.StartsWith(Routes.VideoJoins, StringComparison.Ordinal) ||
            path.StartsWith(Routes.ImageUpscales, StringComparison.Ordinal) ||
            path.StartsWith(Routes.VideoUpscales, StringComparison.Ordinal) ||
            path.StartsWith(Routes.SpeechJobs, StringComparison.Ordinal) ||
            path.StartsWith(Routes.Voices, StringComparison.Ordinal) ||
            path is "/host/image/models" or "/host/video/models" or Routes.MediaEncoders)
        {
            return true;
        }

        return false;
    }

    private static bool IsJobCreationPath(string path) =>
        path is Routes.ImageJobs or Routes.VideoJobs or Routes.VideoJoins
            or Routes.ImageUpscales or Routes.VideoUpscales or Routes.SpeechJobs;

    private static bool IsBinaryDownload(string method, string path) =>
        string.Equals(method, "GET", StringComparison.Ordinal) &&
        (path.EndsWith("/result", StringComparison.Ordinal) ||
         path.EndsWith("/preview", StringComparison.Ordinal) ||
         path.EndsWith("/last-frame", StringComparison.Ordinal) ||
         path.EndsWith("/audio", StringComparison.Ordinal));

    private static string? TryGetTrackedJobId(string path, IReadOnlyDictionary<string, string> routeValues)
    {
        if (routeValues.TryGetValue("id", out var id) &&
            (path.StartsWith(Routes.ImageJobs + "/", StringComparison.Ordinal) ||
             path.StartsWith(Routes.VideoJobs + "/", StringComparison.Ordinal) ||
             path.StartsWith(Routes.VideoJoins + "/", StringComparison.Ordinal) ||
             path.StartsWith(Routes.ImageUpscales + "/", StringComparison.Ordinal) ||
             path.StartsWith(Routes.VideoUpscales + "/", StringComparison.Ordinal) ||
             path.StartsWith(Routes.SpeechJobs + "/", StringComparison.Ordinal)))
        {
            return id;
        }

        return null;
    }
}
