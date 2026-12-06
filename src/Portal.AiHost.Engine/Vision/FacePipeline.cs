using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Vision;

/// <summary>
/// Detection, alignment, embedding and quality for one picture, over an <see cref="ITensorRunner"/>. The detector runs
/// on the picture fitted into its fixed input; each face found is aligned from the decoded picture and embedded on its
/// own. Coordinates come back in pixels of the full upright picture. Not thread-safe: one picture at a time.
/// </summary>
public sealed class FacePipeline
{
    public const string DetectSlot = "detect";
    public const string FaceSlot = "face";
    public const int DefaultDetectSize = 640;

    private readonly ITensorRunner _runner;
    private string? _detectPath;
    private string? _facePath;
    private VisionModelIo? _detectIo;
    private VisionModelIo? _faceIo;

    public FacePipeline(ITensorRunner runner) => _runner = runner ?? throw new ArgumentNullException(nameof(runner));

    public float ScoreThreshold { get; init; } = 0.7f;
    public float NmsThreshold { get; init; } = 0.3f;

    /// <summary>At most this many faces (the best scores) are embedded per picture.</summary>
    public int MaxFaces { get; init; } = 64;

    /// <summary>Forget what is loaded (after the helper was stopped the next call loads again).</summary>
    public void Reset()
    {
        _detectPath = _facePath = null;
        _detectIo = _faceIo = null;
    }

    public async Task<List<FaceInfo>> RunAsync(DecodedPicture picture, VisionModel detector, VisionModel face, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(detector);
        ArgumentNullException.ThrowIfNull(face);
        if (_detectPath != detector.Path || _detectIo is null)
        {
            _detectIo = await _runner.LoadAsync(DetectSlot, detector.Path, ct).ConfigureAwait(false);
            _detectPath = detector.Path;
        }

        if (_facePath != face.Path || _faceIo is null)
        {
            var io = await _runner.LoadAsync(FaceSlot, face.Path, ct).ConfigureAwait(false);
            CheckFaceModel(io);
            _faceIo = io;
            _facePath = face.Path;
        }

        var img = picture.Image;
        var (inW, inH) = DetectSize(_detectIo);
        var input = YuNet.Prepare(img, inW, inH, out var scale);
        var outputs = await _runner.RunAsync(DetectSlot, [new VisionTensor(_detectIo.Inputs[0].Name, [1, 3, inH, inW], input)], ct)
            .ConfigureAwait(false);
        List<DetectedFace> found;
        try
        {
            found = YuNet.Decode(outputs.ToDictionary(o => o.Name, o => o.Data, StringComparer.Ordinal), inW, inH, ScoreThreshold, NmsThreshold);
        }
        catch (InvalidDataException e)
        {
            throw new EngineException(ErrorCodes.EngineError, "The face detector gave an unexpected answer.", e);
        }

        var fx = (float)picture.SourceWidth / img.Width;
        var fy = (float)picture.SourceHeight / img.Height;
        var faces = new List<FaceInfo>();
        foreach (var d in found.Take(MaxFaces))
        {
            ct.ThrowIfCancellationRequested();
            var f = d.Scaled(1 / scale); // Decoded-picture pixels.
            var crop = FaceAlign.Crop(img, f.Landmarks);
            var res = await _runner.RunAsync(FaceSlot, [new VisionTensor(_faceIo.Inputs[0].Name, [1, 3, FaceAlign.Size, FaceAlign.Size], FaceAlign.ToSFaceInput(crop))], ct)
                .ConfigureAwait(false);
            var vec = res.Count > 0 ? res[0].Data : [];
            if (vec.Length != face.Dim)
            {
                throw new EngineException(ErrorCodes.EngineError, "The face model gave an embedding of an unexpected size.");
            }

            var x = Math.Clamp(f.X * fx, 0, picture.SourceWidth);
            var y = Math.Clamp(f.Y * fy, 0, picture.SourceHeight);
            var w = Math.Clamp((f.X + f.W) * fx, 0, picture.SourceWidth) - x;
            var h = Math.Clamp((f.Y + f.H) * fy, 0, picture.SourceHeight) - y;
            var lm = new float[5][];
            for (var n = 0; n < 5; n++)
            {
                lm[n] = [R(f.Landmarks[2 * n] * fx), R(f.Landmarks[2 * n + 1] * fy)];
            }

            faces.Add(new FaceInfo
            {
                Box = [R(x), R(y), R(w), R(h)],
                Score = MathF.Round(d.Score, 4),
                Landmarks = lm,
                Quality = FaceQuality.Score(d.Score, Math.Min(f.W * fx, f.H * fy), crop, f.Landmarks),
                Embedding = FaceVectors.ToBase64(FaceVectors.L2Normalise(vec)),
            });
        }

        return faces;
    }

    private static float R(float v) => MathF.Round(v, 1);

    /// <summary>The detector's input size: its fixed width and height, or the default for an open size.</summary>
    public static (int Width, int Height) DetectSize(VisionModelIo io)
    {
        ArgumentNullException.ThrowIfNull(io);
        var shape = io.Inputs.Count > 0 ? io.Inputs[0].Shape : [];
        if (shape.Length != 4)
        {
            throw new EngineException(ErrorCodes.EngineError, "The face detector does not take a picture input.");
        }

        var h = shape[2] > 0 ? shape[2] : DefaultDetectSize;
        var w = shape[3] > 0 ? shape[3] : DefaultDetectSize;
        return w % 32 == 0 && h % 32 == 0 ? (w, h) : throw new EngineException(ErrorCodes.EngineError, "The face detector's input size is not a multiple of 32.");
    }

    private static void CheckFaceModel(VisionModelIo io)
    {
        var shape = io.Inputs.Count == 1 ? io.Inputs[0].Shape : [];
        static bool Fits(int d, int want) => d == want || d < 0;
        var ok = shape.Length == 4 && Fits(shape[1], 3) && Fits(shape[2], FaceAlign.Size) && Fits(shape[3], FaceAlign.Size) && io.Outputs.Count >= 1;
        if (!ok)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter,
                "That face model does not take one aligned 112 x 112 colour face as input.", "model");
        }
    }
}
