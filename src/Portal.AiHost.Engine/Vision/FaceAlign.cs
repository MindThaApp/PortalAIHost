namespace Portal.AiHost.Engine.Vision;

/// <summary>A 2x3 affine matrix: x' = A x + B y + C, y' = D x + E y + F.</summary>
public readonly record struct Affine(double A, double B, double C, double D, double E, double F)
{
    public (double X, double Y) Apply(double x, double y) => (A * x + B * y + C, D * x + E * y + F);

    public Affine Invert()
    {
        var det = A * E - B * D;
        if (Math.Abs(det) < 1e-12)
        {
            throw new InvalidOperationException("The transform cannot be inverted.");
        }

        var ia = E / det;
        var ib = -B / det;
        var id = -D / det;
        var ie = A / det;
        return new Affine(ia, ib, -(ia * C + ib * F), id, ie, -(id * C + ie * F));
    }
}

/// <summary>
/// Face alignment for SFace (opencv_zoo face_recognition_sface_2021dec), as OpenCV's FaceRecognizerSF.alignCrop: a
/// similarity transform (rotation, one scale, shift; no reflection) fitted by least squares from the five detector
/// landmarks to the 112 x 112 template below, then a bilinear warp with a black border.
/// </summary>
public static class FaceAlign
{
    public const int Size = 112;

    /// <summary>Template points: right eye, left eye, nose tip, right and left mouth corners (picture left to right).</summary>
    public static readonly double[] Template =
    [
        38.2946, 51.6963,
        73.5318, 51.5014,
        56.0252, 71.7366,
        41.5493, 92.3655,
        70.7299, 92.2041,
    ];

    /// <summary>
    /// The least-squares similarity transform taking <paramref name="src"/> (x, y pairs) onto <paramref name="dst"/>.
    /// Closed form of Umeyama's method in two dimensions: with both point sets centred, a = sum(p.q) / sum(|p|^2) and
    /// b = sum(p x q) / sum(|p|^2) give the matrix [[a, -b], [b, a]].
    /// </summary>
    public static Affine Similarity(ReadOnlySpan<float> src, ReadOnlySpan<double> dst)
    {
        var n = src.Length / 2;
        if (n < 2 || dst.Length != src.Length)
        {
            throw new ArgumentException("Two matching point lists of at least two points are needed.");
        }

        double sx = 0, sy = 0, dx = 0, dy = 0;
        for (var i = 0; i < n; i++)
        {
            sx += src[2 * i];
            sy += src[2 * i + 1];
            dx += dst[2 * i];
            dy += dst[2 * i + 1];
        }

        sx /= n;
        sy /= n;
        dx /= n;
        dy /= n;
        double dot = 0, cross = 0, norm = 0;
        for (var i = 0; i < n; i++)
        {
            var px = src[2 * i] - sx;
            var py = src[2 * i + 1] - sy;
            var qx = dst[2 * i] - dx;
            var qy = dst[2 * i + 1] - dy;
            dot += px * qx + py * qy;
            cross += px * qy - py * qx;
            norm += px * px + py * py;
        }

        if (norm < 1e-9)
        {
            throw new InvalidOperationException("The landmarks are all in one place.");
        }

        var a = dot / norm;
        var b = cross / norm;
        return new Affine(a, -b, dx - (a * sx - b * sy), b, a, dy - (b * sx + a * sy));
    }

    /// <summary>The 112 x 112 aligned crop of the face with these landmarks (picture pixels), packed RGB.</summary>
    public static RgbImage Crop(RgbImage img, ReadOnlySpan<float> landmarks)
    {
        ArgumentNullException.ThrowIfNull(img);
        var inv = Similarity(landmarks, Template).Invert();
        var o = RgbImage.Create(Size, Size);
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var (u, v) = inv.Apply(x, y);
                var d = (y * Size + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    o.Rgb[d + c] = (byte)Math.Clamp(MathF.Round(img.Sample((float)u, (float)v, c)), 0, 255);
                }
            }
        }

        return o;
    }

    /// <summary>SFace input: NCHW float in 0-255, channels R, G, B (OpenCV builds it with swapRB from its BGR crop).</summary>
    public static float[] ToSFaceInput(RgbImage crop)
    {
        ArgumentNullException.ThrowIfNull(crop);
        var plane = crop.Width * crop.Height;
        var t = new float[3 * plane];
        for (var i = 0; i < plane; i++)
        {
            t[i] = crop.Rgb[i * 3];
            t[plane + i] = crop.Rgb[i * 3 + 1];
            t[2 * plane + i] = crop.Rgb[i * 3 + 2];
        }

        return t;
    }
}
