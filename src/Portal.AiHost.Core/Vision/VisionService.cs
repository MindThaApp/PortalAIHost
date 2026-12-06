using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Generation;

namespace Portal.AiHost.Core.Vision;

public sealed class VisionServiceOptions
{
    /// <summary>Null: the routes answer engine_missing and the model list is empty.</summary>
    public IFaceAnalyser? Faces { get; init; }

    /// <summary>Null: POST /host/vision/embed answers engine_missing.</summary>
    public IVisionEmbedder? Embedder { get; init; }

    /// <summary>Where upload ids are resolved. Null: every upload id is not_found.</summary>
    public UploadService? Uploads { get; init; }

    /// <summary>Requests that may wait behind the running one; more answer queue_full (429) with a retry time.</summary>
    public int MaxQueued { get; init; } = 2;

    public int RetryAfterMs { get; init; } = 2000;
}

/// <summary>
/// The vision routes (docs/api-v1.md, "Faces" and "Embeddings of pictures and texts"): GET /host/vision/models,
/// POST /host/faces/analyse and POST /host/vision/embed. Apps on this PC only. A picture input is always one of the
/// caller's own picture uploads, never a path. One request runs at a time (faces and embeddings share the line) and a few
/// wait; the rest are told to come back. Nothing about a face, a text or a vector is logged or stored here.
/// </summary>
public sealed class VisionService
{
    private readonly VisionServiceOptions _o;
    private readonly SemaphoreSlim _running = new(1, 1);
    private int _admitted;

    public VisionService(VisionServiceOptions options) => _o = options ?? throw new ArgumentNullException(nameof(options));

    /// <summary>Requests running or waiting now.</summary>
    public int Admitted => Volatile.Read(ref _admitted);

    /// <summary>True when face analysis can run now (for the capabilities list).</summary>
    public bool FacesAvailable => _o.Faces is { Blocker: null } && _o.Uploads is not null;

    /// <summary>True when picture and text embedding can run now (for the capabilities list).</summary>
    public bool EmbedAvailable => _o.Embedder is { Blocker: null } && _o.Uploads is not null;

    /// <summary>Most items in one embed request.</summary>
    public const int MaxEmbedItems = 32;

    /// <summary>Longest text of an embed item, in characters (the model reads 64 tokens; more is cut).</summary>
    public const int MaxEmbedTextChars = 2000;

    public void MapRoutes(ApiPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var json = AiHostJsonContext.Default;
        pipeline.Map("GET", Routes.VisionModels, c =>
        {
            LocalOnly(c);
            List<VisionModelInfo> list = [.. _o.Faces?.ListModels() ?? []];
            foreach (var m in _o.Embedder?.ListModels() ?? [])
            {
                if (list.All(x => x.Id != m.Id))
                {
                    list.Add(m);
                }
            }

            return c.WriteJsonAsync(200, list, json.ListVisionModelInfo);
        });
        pipeline.Map("POST", Routes.VisionEmbed, async c =>
        {
            var owner = LocalOnly(c);
            var req = c.ReadJson(json.EmbedRequest);
            var result = await EmbedAsync(owner, req, c.Aborted).ConfigureAwait(false);
            await c.WriteJsonAsync(200, result, json.EmbedResponse).ConfigureAwait(false);
        });
        pipeline.Map("POST", Routes.FacesAnalyse, async c =>
        {
            var owner = LocalOnly(c);
            var req = c.ReadJson(json.FaceAnalyseRequest);
            var result = await AnalyseAsync(owner, req, c.Aborted).ConfigureAwait(false);
            await c.WriteJsonAsync(200, result, json.FaceAnalyseResponse).ConfigureAwait(false);
        });
    }

    private static (string AppId, string DeviceId) LocalOnly(ApiContext c)
    {
        var p = c.Principal ?? throw new ApiException(ErrorCodes.AuthRequired, "Authorization: Bearer <token> is required.");
        return p.DeviceId == ClientPrincipal.LocalDevice
            ? (p.AppId, p.DeviceId)
            : throw new ApiException(ErrorCodes.FeatureDisabled, "Face analysis and embedding work only for apps on this PC.");
    }

    public async Task<FaceAnalyseResponse> AnalyseAsync((string AppId, string DeviceId) owner, FaceAnalyseRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = request.UploadId?.Trim();
        if (string.IsNullOrEmpty(id) || !UploadService.IsUploadId(id))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "upload_id is the id of one of this app's picture uploads.", "upload_id");
        }

        if (request.Model is { } m && (m.Length is 0 or > 64))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "model is a model id from GET /host/vision/models.", "model");
        }

        var path = _o.Uploads?.ResolveImage(owner, id);
        if (path is null)
        {
            // A video upload of this app is the wrong kind; anything else (another app's, unknown, expired) is not_found.
            if (_o.Uploads?.ResolveVideo(owner, id) is not null)
            {
                throw new ApiException(ErrorCodes.UnsupportedMedia, "Face analysis takes a picture upload (PNG, JPEG or WebP).", "upload_id");
            }

            throw new ApiException(ErrorCodes.NotFound, "No picture upload with that id.", "upload_id");
        }

        var faces = _o.Faces ?? throw new ApiException(ErrorCodes.EngineMissing, "Face analysis is not installed on this PC.");
        return await RunQueuedAsync("Face analysis", ct, () => faces.AnalyseAsync(path, request.Model, ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Embeds up to 32 picture uploads and texts. Every item is checked (and every upload resolved to the host's own copy
    /// of the file) before any work starts, so a bad item fails the request at once and names itself in <c>param</c>.
    /// </summary>
    public async Task<EmbedResponse> EmbedAsync((string AppId, string DeviceId) owner, EmbedRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Items is not { Count: > 0 } items)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "items is a list of 1 to 32 items.", "items");
        }

        if (items.Count > MaxEmbedItems)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "At most 32 items fit in one request.", "items");
        }

        if (request.Model is { } m && (m.Length is 0 or > 64))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "model is a model id from GET /host/vision/models.", "model");
        }

        var inputs = new List<EmbedInput>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i] ?? throw new ApiException(ErrorCodes.InvalidRequest, "An item is empty.", Item(i));
            var hasUpload = !string.IsNullOrWhiteSpace(item.UploadId);
            if (hasUpload == (item.Text is not null))
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "Each item has exactly one of upload_id and text.", Item(i));
            }

            if (item.Text is { } text)
            {
                if (text.Trim().Length == 0 || text.Length > MaxEmbedTextChars)
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "text is 1 to 2000 characters.", Item(i) + ".text");
                }

                inputs.Add(new EmbedInput(null, text));
                continue;
            }

            var id = item.UploadId!.Trim();
            if (!UploadService.IsUploadId(id))
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "upload_id is the id of one of this app's picture uploads.", Item(i) + ".upload_id");
            }

            var path = _o.Uploads?.ResolveImage(owner, id);
            if (path is null)
            {
                if (_o.Uploads?.ResolveVideo(owner, id) is not null)
                {
                    throw new ApiException(ErrorCodes.UnsupportedMedia, "Embedding takes a picture upload (PNG, JPEG or WebP).", Item(i) + ".upload_id");
                }

                throw new ApiException(ErrorCodes.NotFound, "No picture upload with that id.", Item(i) + ".upload_id");
            }

            inputs.Add(new EmbedInput(path, null));
        }

        var embedder = _o.Embedder ?? throw new ApiException(ErrorCodes.EngineMissing, "Embedding is not installed on this PC.");
        return await RunQueuedAsync("Embedding", ct, () => embedder.EmbedAsync(inputs, request.Model, ct)).ConfigureAwait(false);
    }

    private static string Item(int i) => FormattableString.Invariant($"items[{i}]");

    private async Task<T> RunQueuedAsync<T>(string what, CancellationToken ct, Func<Task<T>> work)
    {
        if (Interlocked.Increment(ref _admitted) > 1 + Math.Max(0, _o.MaxQueued))
        {
            Interlocked.Decrement(ref _admitted);
            throw new ApiException(ErrorCodes.QueueFull, what + " is busy. Try again shortly.", retryAfterMs: _o.RetryAfterMs);
        }

        try
        {
            await _running.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await work().ConfigureAwait(false);
            }
            finally
            {
                _running.Release();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _admitted);
        }
    }
}
