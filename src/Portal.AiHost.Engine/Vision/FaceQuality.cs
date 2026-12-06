using System.Runtime.InteropServices;

namespace Portal.AiHost.Engine.Vision;

/// <summary>
/// A 0-1 guess of how useful a face is for matching. Four parts, each 0-1:
/// <list type="bullet">
/// <item>detector: (score - 0.6) / 0.4, clamped;</item>
/// <item>size: (shorter box side in source pixels - 24) / (96 - 24), clamped: a face of 96 pixels or more has enough
/// detail for the 112-pixel recognition crop, one under 24 has almost none (absolute pixels, not the share of the
/// picture: a small face in a large photo can still match well);</item>
/// <item>sharpness: v / (v + 100), where v is the variance of the 4-neighbour Laplacian of the grey aligned crop;</item>
/// <item>frontal: 1 - max(yaw, pitch) from the landmarks: yaw = |nose offset from the eye midpoint along the eye line|
/// / (eye distance x 0.5), pitch = |nose depth below the eye line / mouth depth below it - 0.49| / 0.35 (0.49 is the
/// template's ratio), clamped.</item>
/// </list>
/// quality = detector^0.2 x size^0.3 x sharpness^0.25 x frontal^0.25 (a weighted geometric mean, so one bad part pulls
/// the whole score down), rounded to three places.
/// </summary>
public static class FaceQuality
{
    public static float Score(float detectorScore, float shortSideSourcePx, RgbImage alignedCrop, ReadOnlySpan<float> landmarks)
    {
        var det = Clamp01((detectorScore - 0.6f) / 0.4f);
        var size = Clamp01((shortSideSourcePx - 24f) / (96f - 24f));
        var v = LaplacianVariance(alignedCrop);
        var sharp = (float)(v / (v + 100));
        var frontal = Frontal(landmarks);
        var q = MathF.Pow(det, 0.2f) * MathF.Pow(size, 0.3f) * MathF.Pow(sharp, 0.25f) * MathF.Pow(frontal, 0.25f);
        return MathF.Round(Clamp01(q), 3);
    }

    /// <summary>Variance of the 4-neighbour Laplacian over the inner pixels of the grey picture.</summary>
    public static double LaplacianVariance(RgbImage img)
    {
        ArgumentNullException.ThrowIfNull(img);
        int w = img.Width, h = img.Height;
        if (w < 3 || h < 3)
        {
            return 0;
        }

        var g = new float[w * h];
        for (var i = 0; i < g.Length; i++)
        {
            g[i] = 0.299f * img.Rgb[i * 3] + 0.587f * img.Rgb[i * 3 + 1] + 0.114f * img.Rgb[i * 3 + 2];
        }

        double sum = 0, sq = 0;
        var n = 0;
        for (var y = 1; y < h - 1; y++)
        {
            for (var x = 1; x < w - 1; x++)
            {
                var i = y * w + x;
                double l = g[i - 1] + g[i + 1] + g[i - w] + g[i + w] - 4 * g[i];
                sum += l;
                sq += l * l;
                n++;
            }
        }

        var mean = sum / n;
        return Math.Max(0, sq / n - mean * mean);
    }

    /// <summary>1 for a face looking straight at the camera, falling to 0 as it turns or tips away.</summary>
    public static float Frontal(ReadOnlySpan<float> lm)
    {
        if (lm.Length < 10)
        {
            return 0;
        }

        float rex = lm[0], rey = lm[1], lex = lm[2], ley = lm[3], nx = lm[4], ny = lm[5];
        var mx = (lm[6] + lm[8]) / 2;
        var my = (lm[7] + lm[9]) / 2;
        var ex = lex - rex;
        var ey = ley - rey;
        var eyeDist = MathF.Sqrt(ex * ex + ey * ey);
        if (eyeDist < 1e-3f)
        {
            return 0;
        }

        // Unit vectors along the eye line and down from it.
        var ux = ex / eyeDist;
        var uy = ey / eyeDist;
        var vx = -uy;
        var vy = ux;
        var cx = (rex + lex) / 2;
        var cy = (rey + ley) / 2;
        var noseAlong = (nx - cx) * ux + (ny - cy) * uy;
        var noseDown = (nx - cx) * vx + (ny - cy) * vy;
        var mouthDown = (mx - cx) * vx + (my - cy) * vy;
        var yaw = MathF.Abs(noseAlong) / (eyeDist * 0.5f);
        var pitch = mouthDown > 1e-3f ? MathF.Abs(noseDown / mouthDown - 0.49f) / 0.35f : 1f;
        return Clamp01(1 - Math.Max(yaw, pitch));
    }

    private static float Clamp01(float v) => float.IsNaN(v) ? 0 : Math.Clamp(v, 0f, 1f);
}

/// <summary>Embedding helpers: L2 normalisation and the base64 float32 wire form.</summary>
public static class FaceVectors
{
    /// <summary>Scales the vector to length 1 in place (a zero vector stays zero).</summary>
    public static float[] L2Normalise(float[] v)
    {
        ArgumentNullException.ThrowIfNull(v);
        double s = 0;
        foreach (var x in v)
        {
            s += (double)x * x;
        }

        if (s > 0)
        {
            var inv = (float)(1 / Math.Sqrt(s));
            for (var i = 0; i < v.Length; i++)
            {
                v[i] *= inv;
            }
        }

        return v;
    }

    /// <summary>Base64 of the values as little-endian float32.</summary>
    public static string ToBase64(float[] v)
    {
        ArgumentNullException.ThrowIfNull(v);
        if (!BitConverter.IsLittleEndian)
        {
            throw new PlatformNotSupportedException("Big-endian hosts are not supported.");
        }

        return Convert.ToBase64String(MemoryMarshal.AsBytes(v.AsSpan()));
    }

    public static float[] FromBase64(string text)
    {
        var bytes = Convert.FromBase64String(text);
        if (bytes.Length % 4 != 0)
        {
            throw new FormatException("The embedding is not a whole number of float32 values.");
        }

        return MemoryMarshal.Cast<byte, float>(bytes).ToArray();
    }
}
