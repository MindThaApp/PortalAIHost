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

    /// <summary>Where upload ids are resolved. Null: every upload id is not_found.</summary>
    public UploadService? Uploads { get; init; }

    /// <summary>Requests that may wait behind the running one; more answer queue_full (429) with a retry time.</summary>
    public int MaxQueued { get; init; } = 2;

    public int RetryAfterMs { get; init; } = 2000;
}

/// <summary>
/// The vision routes (docs/api-v1.md, "Faces"): GET /host/vision/models and POST /host/faces/analyse. Apps on this PC
/// only. The input is always one of the caller's own picture uploads, never a path. One analysis runs at a time and a
/// few wait; the rest are told to come back. Nothing about a face is logged or stored here.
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

    public void MapRoutes(ApiPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var json = AiHostJsonContext.Default;
        pipeline.Map("GET", Routes.VisionModels, c =>
        {
            LocalOnly(c);
            List<VisionModelInfo> list = [.. _o.Faces?.ListModels() ?? []];
            return c.WriteJsonAsync(200, list, json.ListVisionModelInfo);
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
            : throw new ApiException(ErrorCodes.FeatureDisabled, "Face analysis works only for apps on this PC.");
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
        if (Interlocked.Increment(ref _admitted) > 1 + Math.Max(0, _o.MaxQueued))
        {
            Interlocked.Decrement(ref _admitted);
            throw new ApiException(ErrorCodes.QueueFull, "Face analysis is busy. Try again shortly.", retryAfterMs: _o.RetryAfterMs);
        }

        try
        {
            await _running.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await faces.AnalyseAsync(path, request.Model, ct).ConfigureAwait(false);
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
