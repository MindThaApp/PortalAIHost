using System.Globalization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Vision;

public sealed class VisionEmbedderOptions
{
    public required VisionModelRegistry Models { get; init; }
    public required IPictureDecoder Decoder { get; init; }

    /// <summary>The tensor runner (normally a <see cref="VisionHelper"/>).</summary>
    public required ITensorRunner Runner { get; init; }

    /// <summary>True while the helper can start (its exe is installed).</summary>
    public Func<bool> RunnerPresent { get; init; } = () => true;

    /// <summary>Frees the models (and the tokenizer) after this long without work. Zero: never.</summary>
    public TimeSpan IdleUnload { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>Longer side of the decoded picture the model's resize starts from (bigger pictures are shrunk by ffmpeg first).</summary>
    public int DecodeEdge { get; init; } = 1024;

    /// <summary>Pictures decoded at the same time (ffmpeg processes), so decoding keeps up with the model.</summary>
    public int DecodeParallelism { get; init; } = 3;

    /// <summary>Pictures per model run (a model with a fixed batch size overrides it).</summary>
    public int ImageBatch { get; init; } = 8;

    /// <summary>Texts per model run (a model with a fixed batch size overrides it).</summary>
    public int TextBatch { get; init; } = 16;

    /// <summary>Plain status lines only: never a text, path or vector.</summary>
    public Action<string>? Log { get; init; }

    /// <summary>For tests: read the tokenizer from here instead of the model's tokenizer file.</summary>
    public Func<string, GemmaBpeTokenizer>? LoadTokenizer { get; init; }
}

/// <summary>
/// <see cref="IVisionEmbedder"/> on this PC with SigLIP 2: the picture tower and the text tower run in the vision helper,
/// ffmpeg decodes the pictures, and this class does the rest (the resize and normalisation of the pictures, the BPE
/// tokenizer, the unit length, the base64). Both towers give vectors of one space, so a text can be compared with a
/// picture by their dot product. Pictures are decoded one at a time and run in small batches, so memory stays bounded.
/// One request at a time; models are freed after a few idle minutes. Nothing is logged, stored or sent.
/// </summary>
public sealed class VisionEmbedder : IVisionEmbedder, IDisposable
{
    public const string ImageSlot = "embed-image";
    public const string TextSlot = "embed-text";

    /// <summary>Token ids per text (the model's training length); longer texts are cut.</summary>
    public const int TextLength = 64;

    private readonly VisionEmbedderOptions _o;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Timer _idle;
    private (string Path, int Batch, string Input, string Output)? _image;
    private (string Path, int Batch, string Input, string Output, string? Mask)? _text;
    private (string Path, GemmaBpeTokenizer Tokenizer)? _tokenizer;

    public VisionEmbedder(VisionEmbedderOptions options)
    {
        _o = options ?? throw new ArgumentNullException(nameof(options));
        _idle = new Timer(_ => IdleStop(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public string? Blocker
    {
        get
        {
            if (!_o.RunnerPresent() || !_o.Decoder.Available)
            {
                return ErrorCodes.EngineMissing;
            }

            return _o.Models.List().Any(IsUsable) ? null : ErrorCodes.ModelNotInstalled;
        }
    }

    public IReadOnlyList<VisionModelInfo> ListModels() => [.. _o.Models.List().Select(m => m.ToInfo())];

    private static bool IsUsable(VisionModel m) =>
        m.Task == VisionTasks.Embed && m.PartPath(VisionModelRegistry.TextTowerRole) is not null && m.PartPath(VisionModelRegistry.TokenizerRole) is not null;

    public async Task<EmbedResponse> EmbedAsync(IReadOnlyList<EmbedInput> items, string? modelId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (!_o.RunnerPresent())
        {
            throw new ApiException(ErrorCodes.EngineMissing, "The vision helper is not installed on this PC.");
        }

        var id = string.IsNullOrWhiteSpace(modelId) ? VisionModelRegistry.DefaultEmbedId : modelId.Trim();
        var model = _o.Models.List().FirstOrDefault(m => m.Id == id && m.Task == VisionTasks.Embed)
            ?? throw new ApiException(ErrorCodes.ModelNotInstalled, "No embedding model with that id is installed on this PC.", "model");
        if (!IsUsable(model))
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter, "That embedding model has no text tower and tokenizer this host can run.", "model");
        }

        if (items.Any(i => (i.ImagePath is null) == (i.Text is null)))
        {
            throw new ArgumentException("Each item is exactly one of a picture path and a text.", nameof(items));
        }

        var needImages = items.Any(i => i.ImagePath is not null);
        if (needImages && !_o.Decoder.Available)
        {
            throw new ApiException(ErrorCodes.EngineMissing, "Reading pictures needs ffmpeg, which is not installed on this PC.");
        }

        await _one.WaitAsync(ct).ConfigureAwait(false);
        _idle.Change(Timeout.Infinite, Timeout.Infinite);
        try
        {
            try
            {
                await Task.Run(() => _o.Models.Verify(model), ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                _o.Log?.Invoke("A vision model file failed its check; fetch it again.");
                throw new ApiException(ErrorCodes.ModelNotInstalled, "The embedding model files on this PC are damaged. Fetch them again.");
            }

            try
            {
                return await RunAsync(items, model, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not ApiException and not OperationCanceledException)
            {
                Forget(); // The helper may have restarted: look at the models again next time.
                throw;
            }
            catch (OperationCanceledException)
            {
                Forget();
                throw;
            }
        }
        finally
        {
            if (_o.IdleUnload > TimeSpan.Zero)
            {
                _idle.Change(_o.IdleUnload, Timeout.InfiniteTimeSpan);
            }

            _one.Release();
        }
    }

    private async Task<EmbedResponse> RunAsync(IReadOnlyList<EmbedInput> items, VisionModel model, CancellationToken ct)
    {
        var dim = model.Dim ?? 0;
        var vectors = new string?[items.Count];

        // Pictures: decode and preprocess all first (a damaged picture fails the request before any model work), a few at a
        // time, then run. The first failing item in request order is the one reported.
        var imageIdx = new List<int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].ImagePath is not null)
            {
                imageIdx.Add(i);
            }
        }

        var pixels = await PrepareImagesAsync(items, imageIdx, ct).ConfigureAwait(false);

        if (pixels.Count > 0)
        {
            var io = await EnsureImageModelAsync(model, dim, ct).ConfigureAwait(false);
            var plane = 3 * SigLipPreprocess.Size224 * SigLipPreprocess.Size224;
            for (var at = 0; at < pixels.Count; at += io.Batch)
            {
                var n = Math.Min(io.Batch, pixels.Count - at);
                var data = new float[n * plane];
                for (var k = 0; k < n; k++)
                {
                    Array.Copy(pixels[at + k], 0, data, k * plane, plane);
                    pixels[at + k] = []; // Memory: this picture's input is no longer needed.
                }

                var res = await _o.Runner.RunAsync(ImageSlot,
                    [new VisionTensor(io.Input, [n, 3, SigLipPreprocess.Size224, SigLipPreprocess.Size224], data)], ct).ConfigureAwait(false);
                Collect(res, io.Output, n, dim, at, imageIdx, vectors);
            }
        }

        // Texts.
        var textIdx = new List<int>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Text is not null)
            {
                textIdx.Add(i);
            }
        }

        if (textIdx.Count > 0)
        {
            var (io, tokenizer) = await EnsureTextModelAsync(model, dim, ct).ConfigureAwait(false);
            for (var at = 0; at < textIdx.Count; at += io.Batch)
            {
                var n = Math.Min(io.Batch, textIdx.Count - at);
                var ids = new long[n * TextLength];
                for (var k = 0; k < n; k++)
                {
                    var tokens = tokenizer.Encode(PrepareText(items[textIdx[at + k]].Text!), TextLength);
                    for (var t = 0; t < TextLength; t++)
                    {
                        ids[k * TextLength + t] = tokens[t];
                    }
                }

                var inputs = new List<VisionTensor> { VisionTensor.OfInt64(io.Input, [n, TextLength], ids) };
                if (io.Mask is { } maskName)
                {
                    var mask = new long[ids.Length];
                    for (var j = 0; j < mask.Length; j++)
                    {
                        mask[j] = ids[j] == tokenizer.PadId ? 0 : 1;
                    }

                    inputs.Add(VisionTensor.OfInt64(maskName, [n, TextLength], mask));
                }

                var res = await _o.Runner.RunAsync(TextSlot, inputs, ct).ConfigureAwait(false);
                Collect(res, io.Output, n, dim, at, textIdx, vectors);
            }
        }

        var list = new List<EmbedVector>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            list.Add(new EmbedVector { Index = i, Embedding = vectors[i] ?? throw new EngineException(ErrorCodes.EngineError, "An item got no vector.") });
        }

        return new EmbedResponse { Model = new EmbedModelRef { Id = model.Id, Version = model.Version, Dim = dim }, Vectors = list };
    }

    private async Task<List<float[]>> PrepareImagesAsync(IReadOnlyList<EmbedInput> items, List<int> imageIdx, CancellationToken ct)
    {
        var result = new List<float[]>(imageIdx.Count);
        if (imageIdx.Count == 0)
        {
            return result;
        }

        using var gate = new SemaphoreSlim(Math.Max(1, _o.DecodeParallelism));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        async Task<float[]> One(int i)
        {
            await gate.WaitAsync(stop.Token).ConfigureAwait(false);
            try
            {
                var pic = await _o.Decoder.DecodeAsync(items[i].ImagePath!, _o.DecodeEdge, stop.Token).ConfigureAwait(false);
                return SigLipPreprocess.ToInput(pic.Image);
            }
            catch (ApiException e) when (e.Code is ErrorCodes.DecodeFailed or ErrorCodes.RequestTooLarge or ErrorCodes.UnsupportedMedia)
            {
                throw new ApiException(e.Code, e.Message, FormattableString.Invariant($"items[{i}].upload_id"));
            }
            finally
            {
                gate.Release();
            }
        }

        var tasks = imageIdx.Select(One).ToList();
        try
        {
            foreach (var t in tasks)
            {
                result.Add(await t.ConfigureAwait(false));
            }
        }
        catch
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(tasks.Select(t => t.ContinueWith(static _ => { }, TaskScheduler.Default))).ConfigureAwait(false);
            throw;
        }

        return result;
    }

    /// <summary>What goes to the tokenizer: SigLIP 2 was trained on lower-case text; the ends are trimmed.</summary>
    public static string PrepareText(string text) => text.Trim().ToLowerInvariant();

    private static void Collect(IReadOnlyList<VisionTensor> res, string output, int n, int dim, int offset, List<int> itemIndexes, string?[] vectors)
    {
        var t = res.FirstOrDefault(x => x.Name == output)
            ?? throw new EngineException(ErrorCodes.EngineError, "The embedding model gave no vectors.");
        if (t.Data.Length != n * dim)
        {
            throw new EngineException(ErrorCodes.EngineError, "The embedding model gave vectors of an unexpected size.");
        }

        for (var k = 0; k < n; k++)
        {
            var v = new float[dim];
            Array.Copy(t.Data, k * dim, v, 0, dim);
            vectors[itemIndexes[offset + k]] = FaceVectors.ToBase64(FaceVectors.L2Normalise(v));
        }
    }

    private async Task<(int Batch, string Input, string Output)> EnsureImageModelAsync(VisionModel model, int dim, CancellationToken ct)
    {
        if (_image is { } have && have.Path == model.Path)
        {
            return (have.Batch, have.Input, have.Output);
        }

        var io = await _o.Runner.LoadAsync(ImageSlot, model.Path, ct).ConfigureAwait(false);
        var size = SigLipPreprocess.Size224;
        var shape = io.Inputs.Count == 1 ? io.Inputs[0].Shape : [];
        static bool Fits(int d, int want) => d == want || d < 0;
        if (shape.Length != 4 || !Fits(shape[1], 3) || !Fits(shape[2], size) || !Fits(shape[3], size) || io.Inputs[0].Dtype != "float32")
        {
            throw new EngineException(ErrorCodes.EngineError, "The picture tower does not take 3 x 224 x 224 pictures.");
        }

        var output = PickOutput(io, dim);
        var batch = shape[0] > 0 ? shape[0] : Math.Max(1, _o.ImageBatch);
        _image = (model.Path, batch, io.Inputs[0].Name, output);
        return (batch, io.Inputs[0].Name, output);
    }

    private async Task<((int Batch, string Input, string Output, string? Mask) Io, GemmaBpeTokenizer Tokenizer)> EnsureTextModelAsync(
        VisionModel model, int dim, CancellationToken ct)
    {
        var textPath = model.PartPath(VisionModelRegistry.TextTowerRole)!;
        var tokPath = model.PartPath(VisionModelRegistry.TokenizerRole)!;
        if (_tokenizer is not { } tok || tok.Path != tokPath)
        {
            var loader = _o.LoadTokenizer ?? GemmaBpeTokenizer.Load;
            GemmaBpeTokenizer loaded;
            try
            {
                loaded = await Task.Run(() => loader(tokPath), ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                _o.Log?.Invoke("The tokenizer file could not be read.");
                throw new ApiException(ErrorCodes.ModelNotInstalled, "The tokenizer file of the embedding model on this PC is damaged. Fetch it again.");
            }

            _tokenizer = tok = (tokPath, loaded);
        }

        if (_text is { } have && have.Path == textPath)
        {
            return ((have.Batch, have.Input, have.Output, have.Mask), tok.Tokenizer);
        }

        var io = await _o.Runner.LoadAsync(TextSlot, textPath, ct).ConfigureAwait(false);
        var ids = io.Inputs.FirstOrDefault(i => i.Name.Contains("input_ids", StringComparison.OrdinalIgnoreCase) && i.Dtype == "int64")
            ?? (io.Inputs.Count == 1 && io.Inputs[0].Dtype == "int64" ? io.Inputs[0] : null)
            ?? throw new EngineException(ErrorCodes.EngineError, "The text tower does not take token ids.");
        var mask = io.Inputs.FirstOrDefault(i => i.Name.Contains("attention_mask", StringComparison.OrdinalIgnoreCase) && i.Dtype == "int64")?.Name;
        if (io.Inputs.Count != (mask is null ? 1 : 2) || ids.Shape.Length != 2 || (ids.Shape[1] != TextLength && ids.Shape[1] >= 0))
        {
            throw new EngineException(ErrorCodes.EngineError, "The text tower does not take 64 token ids per text.");
        }

        var output = PickOutput(io, dim);
        var batch = ids.Shape[0] > 0 ? ids.Shape[0] : Math.Max(1, _o.TextBatch);
        _text = (textPath, batch, ids.Name, output, mask);
        return ((batch, ids.Name, output, mask), tok.Tokenizer);
    }

    /// <summary>The output that holds one vector of <paramref name="dim"/> values per item: <c>pooler_output</c>, else the only fitting one.</summary>
    private static string PickOutput(VisionModelIo io, int dim)
    {
        static bool Fits(VisionTensorMeta m, int dim) => m.Shape.Length == 2 && (m.Shape[1] == dim || m.Shape[1] < 0);
        var named = io.Outputs.FirstOrDefault(o => o.Name == "pooler_output" && Fits(o, dim));
        if (named is not null)
        {
            return named.Name;
        }

        var fitting = io.Outputs.Where(o => Fits(o, dim)).ToList();
        return fitting.Count == 1
            ? fitting[0].Name
            : throw new EngineException(ErrorCodes.EngineError, string.Create(CultureInfo.InvariantCulture, $"The embedding model has no output of {dim} values per item."));
    }

    private void Forget()
    {
        _image = null;
        _text = null;
    }

    private void IdleStop()
    {
        if (!_one.Wait(0))
        {
            return; // Busy: the timer is set again when the work ends.
        }

        try
        {
            var had = _image is not null || _text is not null || _tokenizer is not null;
            _image = null;
            _text = null;
            _tokenizer = null;
            if (had)
            {
                _o.Runner.UnloadAsync(ImageSlot, CancellationToken.None).GetAwaiter().GetResult();
                _o.Runner.UnloadAsync(TextSlot, CancellationToken.None).GetAwaiter().GetResult();
                _o.Log?.Invoke("Embedding models freed after being idle.");
            }
        }
        catch (Exception e) when (e is EngineException or IOException or ObjectDisposedException)
        {
            // The helper is gone already; nothing is held.
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose()
    {
        _idle.Dispose();
    }
}
