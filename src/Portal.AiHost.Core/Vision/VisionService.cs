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

    /// <summary>Null: no caption model (POST /host/vision/caption answers model_not_installed).</summary>
    public ICaptionWorker? Captioner { get; init; }

    /// <summary>Null: no OCR model (POST /host/vision/ocr answers model_not_installed).</summary>
    public IOcrWorker? Ocr { get; init; }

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

    private ICaptionWorker Captioner => _o.Captioner ?? UnavailableCaptionWorker.Instance;
    private IOcrWorker Ocr => _o.Ocr ?? UnavailableOcrWorker.Instance;

    /// <summary>True when captions can be made now (for the capabilities list).</summary>
    public bool CaptionAvailable => Captioner.Detail == VisionDetailStates.Ready && _o.Uploads is not null;

    /// <summary>True when text can be read from pictures now (for the capabilities list).</summary>
    public bool OcrAvailable => Ocr.Detail == VisionDetailStates.Ready && _o.Uploads is not null;

    /// <summary>The <c>vision</c> object of GET /host/capabilities.</summary>
    public VisionCapabilities Capabilities() => new()
    {
        Caption = new VisionCapability
        {
            Available = CaptionAvailable,
            Detail = CaptionAvailable ? VisionDetailStates.Ready : VisionDetailStates.NoModel,
            Models = [.. Captioner.ListModels()],
        },
        Ocr = new VisionCapability
        {
            Available = OcrAvailable,
            Detail = OcrAvailable ? VisionDetailStates.Ready : VisionDetailStates.NoModel,
            Models = [.. Ocr.ListModels()],
        },
    };

    /// <summary>Most languages in an OCR request.</summary>
    public const int MaxOcrLanguages = 8;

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

            foreach (var m in Captioner.ListModels().Concat(Ocr.ListModels()))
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
        pipeline.Map("POST", Routes.VisionCaption, async c =>
        {
            var owner = LocalOnly(c);
            var req = c.ReadJson(json.CaptionRequest);
            var result = await CaptionAsync(owner, req, c.Aborted).ConfigureAwait(false);
            await c.WriteJsonAsync(200, result, json.CaptionResponse).ConfigureAwait(false);
        });
        pipeline.Map("POST", Routes.VisionOcr, async c =>
        {
            var owner = LocalOnly(c);
            var req = c.ReadJson(json.OcrRequest);
            var result = await RecogniseAsync(owner, req, c.Aborted).ConfigureAwait(false);
            await c.WriteJsonAsync(200, result, json.OcrResponse).ConfigureAwait(false);
        });
        pipeline.Map("POST", Routes.FacesAnalyse, async c =>
        {
            var owner = LocalOnly(c);
            var req = c.ReadJson(json.FaceAnalyseRequest);
            var result = await AnalyseAsync(owner, req, c.Aborted).ConfigureAwait(false);
            await c.WriteJsonAsync(200, result, json.FaceAnalyseResponse).ConfigureAwait(false);
        });
        pipeline.Map("POST", Routes.FacesEmbed, async c =>
        {
            var owner = LocalOnly(c);
            var req = c.ReadJson(json.FaceEmbedRequest);
            var result = await EmbedFaceAsync(owner, req, c.Aborted).ConfigureAwait(false);
            await c.WriteJsonAsync(200, result, json.FaceEmbedResponse).ConfigureAwait(false);
        });
    }

    private static (string AppId, string DeviceId) LocalOnly(ApiContext c)
    {
        var p = c.Principal ?? throw new ApiException(ErrorCodes.AuthRequired, "Authorization: Bearer <token> is required.");
        return p.DeviceId == ClientPrincipal.LocalDevice
            ? (p.AppId, p.DeviceId)
            : throw new ApiException(ErrorCodes.FeatureDisabled, "Face analysis and embedding work only for apps on this PC.");
    }

    /// <summary>Smallest overlap (intersection over union) of a detected face with the chosen box.</summary>
    internal const double FaceBoxMinIou = 0.5;

    /// <summary>Largest side of a chosen box, in pixels (the picture limit is 150 megapixels).</summary>
    private const double MaxBoxSide = 100_000;

    /// <summary>
    /// Embeds the one face the caller chose: validates the box, runs the same detect-and-embed pass as analysis in the same
    /// queue, then keeps the detected face with the best overlap (IoU 0.5 or more). No overlap is face_not_found, never
    /// another face.
    /// </summary>
    public async Task<FaceEmbedResponse> EmbedFaceAsync((string AppId, string DeviceId) owner, FaceEmbedRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var box = ValidateBox(request.Box);
        var analysed = await AnalyseAsync(owner, new FaceAnalyseRequest { UploadId = request.UploadId, Model = request.Model }, ct)
            .ConfigureAwait(false);

        // The box must lie in the picture, with a small tolerance for boxes drawn slightly over the edge.
        var tolerance = Math.Max(2.0, 0.01 * Math.Max(analysed.Width, analysed.Height));
        if (box[0] < -tolerance || box[1] < -tolerance || box[0] + box[2] > analysed.Width + tolerance || box[1] + box[3] > analysed.Height + tolerance)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "box must lie inside the picture (pixels of the upright picture).", "box");
        }

        FaceInfo? best = null;
        var bestIou = 0.0;
        foreach (var face in analysed.Faces)
        {
            if (face.Box is not { Length: 4 })
            {
                continue;
            }

            var iou = Iou(box, face.Box);
            if (iou >= FaceBoxMinIou && iou > bestIou)
            {
                best = face;
                bestIou = iou;
            }
        }

        return best is null
            ? throw new ApiException(ErrorCodes.FaceNotFound, "No face of the picture lies at that box.", "box")
            : new FaceEmbedResponse { Model = analysed.Model, Face = best, Width = analysed.Width, Height = analysed.Height };
    }

    private static double[] ValidateBox(double[]? box)
    {
        if (box is not { Length: 4 } || box.Any(v => !double.IsFinite(v)))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "box is four numbers: x, y, width, height.", "box");
        }

        if (box[2] <= 0 || box[3] <= 0 || box[2] > MaxBoxSide || box[3] > MaxBoxSide || Math.Abs(box[0]) > MaxBoxSide || Math.Abs(box[1]) > MaxBoxSide)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "box needs a width and height above 0 and inside the picture.", "box");
        }

        return box;
    }

    private static double Iou(double[] a, float[] b)
    {
        double ax2 = a[0] + a[2], ay2 = a[1] + a[3], bx2 = (double)b[0] + b[2], by2 = (double)b[1] + b[3];
        var w = Math.Min(ax2, bx2) - Math.Max(a[0], b[0]);
        var h = Math.Min(ay2, by2) - Math.Max(a[1], b[1]);
        if (w <= 0 || h <= 0)
        {
            return 0;
        }

        var inter = w * h;
        var union = a[2] * a[3] + (double)b[2] * b[3] - inter;
        return union > 0 ? inter / union : 0;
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

    /// <summary>Describes one picture upload in words. Checks first, then waits in the shared line.</summary>
    public async Task<CaptionResponse> CaptionAsync((string AppId, string DeviceId) owner, CaptionRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var style = request.Style ?? CaptionStyles.Short;
        if (style is not (CaptionStyles.Short or CaptionStyles.Detailed))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "style is short or detailed.", "style");
        }

        if (request.Language is { } lang && !IsLanguageTag(lang))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "language is a language tag such as en or de-DE.", "language");
        }

        CheckModelId(request.Model);
        var path = ResolvePicture(owner, request.UploadId, "Captioning");
        var worker = Captioner;
        var work = new CaptionWork(path, style, request.Language, request.Model);
        var answer = await RunQueuedAsync("Captioning", ct, () => worker.CaptionAsync(work, ct)).ConfigureAwait(false);
        var text = VisionText.Clean(answer.Text, VisionText.MaxCaptionChars, keepLineFeeds: false);
        if (text.Length == 0)
        {
            throw new ApiException(ErrorCodes.EngineError, "The caption model gave no text.");
        }

        return new CaptionResponse { Model = CleanModel(answer.Model), Text = text };
    }

    /// <summary>Reads the text of one picture upload. Checks first, then waits in the shared line.</summary>
    public async Task<OcrResponse> RecogniseAsync((string AppId, string DeviceId) owner, OcrRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var languages = new List<string>();
        if (request.Languages is { } given)
        {
            if (given.Count > MaxOcrLanguages)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "languages holds at most 8 language tags.", "languages");
            }

            for (var i = 0; i < given.Count; i++)
            {
                if (!IsLanguageTag(given[i]))
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "A language is a language tag such as en or de-DE.", FormattableString.Invariant($"languages[{i}]"));
                }

                languages.Add(given[i]);
            }
        }

        CheckModelId(request.Model);
        var path = ResolvePicture(owner, request.UploadId, "Reading text");
        var worker = Ocr;
        var work = new OcrWork(path, languages, request.Model);
        var answer = await RunQueuedAsync("Reading text", ct, () => worker.RecogniseAsync(work, ct)).ConfigureAwait(false);

        List<OcrLine>? lines = null;
        if (answer.Lines is { } raw)
        {
            lines = [];
            foreach (var l in raw.Take(VisionText.MaxLines))
            {
                var t = VisionText.Clean(l?.Text, VisionText.MaxLineChars, keepLineFeeds: false);
                if (t.Length == 0 || l!.Box is not { Length: 4 } b || b.Any(v => !float.IsFinite(v)) || b[2] < 0 || b[3] < 0)
                {
                    continue;
                }

                lines.Add(new OcrLine { Text = t, Box = [b[0], b[1], b[2], b[3]] });
            }
        }

        return new OcrResponse
        {
            Model = CleanModel(answer.Model),
            Text = VisionText.Clean(answer.Text, VisionText.MaxOcrChars, keepLineFeeds: true),
            Lines = lines,
        };
    }

    /// <summary>Resolves a picture upload of this app to the host's own copy; anything else is a typed error.</summary>
    private string ResolvePicture((string AppId, string DeviceId) owner, string? uploadId, string what)
    {
        var id = uploadId?.Trim();
        if (string.IsNullOrEmpty(id) || !UploadService.IsUploadId(id))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "upload_id is the id of one of this app's picture uploads.", "upload_id");
        }

        var path = _o.Uploads?.ResolveImage(owner, id);
        if (path is not null)
        {
            return path;
        }

        if (_o.Uploads?.ResolveVideo(owner, id) is not null)
        {
            throw new ApiException(ErrorCodes.UnsupportedMedia, what + " takes a picture upload (PNG, JPEG or WebP).", "upload_id");
        }

        throw new ApiException(ErrorCodes.NotFound, "No picture upload with that id.", "upload_id");
    }

    private static void CheckModelId(string? model)
    {
        if (model is { } m && (m.Length is 0 or > VisionText.MaxIdChars))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "model is a model id from GET /host/vision/models.", "model");
        }
    }

    /// <summary>A language tag: letters and digits in groups of 1 to 8 joined by dashes, at most 35 characters.</summary>
    private static bool IsLanguageTag(string? tag)
    {
        if (string.IsNullOrEmpty(tag) || tag.Length > 35 || tag[0] == '-' || tag[^1] == '-')
        {
            return false;
        }

        var run = 0;
        foreach (var ch in tag)
        {
            if (ch == '-')
            {
                if (run == 0)
                {
                    return false;
                }

                run = 0;
            }
            else if (char.IsAsciiLetterOrDigit(ch) && ++run <= 8)
            {
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static VisionModelRef CleanModel(VisionModelRef? m) => new()
    {
        Id = VisionText.Clean(m?.Id, VisionText.MaxIdChars, false),
        Version = VisionText.Clean(m?.Version, VisionText.MaxIdChars, false),
    };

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
