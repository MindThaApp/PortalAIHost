namespace Portal.AiHost.Engine.Vision;

/// <summary>
/// The picture side of SigLIP: the whole picture is squashed (no crop, no padding) to the model's square input with the
/// bilinear filter of the Pillow library (the one the model's reference preprocessing uses: it widens its filter when
/// shrinking, so it averages instead of skipping pixels), then scaled to 0-1 and normalised with mean 0.5 and standard
/// deviation 0.5, which makes the values run from -1 to 1. The result is planar (red plane, green plane, blue plane).
/// </summary>
public static class SigLipPreprocess
{
    /// <summary>Side of the picture the SigLIP 2 base patch-16 model reads.</summary>
    public const int Size224 = 224;

    private const int PrecisionBits = 22; // Pillow: 32 - 8 - 2.

    /// <summary>The planar float input of one picture: 3 x <paramref name="size"/> x <paramref name="size"/> values in -1..1.</summary>
    public static float[] ToInput(RgbImage picture, int size = Size224)
    {
        ArgumentNullException.ThrowIfNull(picture);
        var square = ResizeBilinear(picture, size, size);
        var plane = size * size;
        var o = new float[3 * plane];
        var rgb = square.Rgb;
        for (var i = 0; i < plane; i++)
        {
            o[i] = Normalise(rgb[i * 3]);
            o[plane + i] = Normalise(rgb[i * 3 + 1]);
            o[2 * plane + i] = Normalise(rgb[i * 3 + 2]);
        }

        return o;
    }

    /// <summary>(value / 255 - 0.5) / 0.5.</summary>
    public static float Normalise(byte v) => v / 127.5f - 1f;

    /// <summary>
    /// Pillow's <c>Image.resize(size, BILINEAR)</c> for an 8-bit RGB picture: a horizontal pass, then a vertical pass, each
    /// with 22-bit fixed-point weights and the result rounded to 8 bits in between. Equal sizes return the picture itself.
    /// </summary>
    public static RgbImage ResizeBilinear(RgbImage src, int outW, int outH)
    {
        ArgumentNullException.ThrowIfNull(src);
        if (outW <= 0 || outH <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(outW));
        }

        var needH = outW != src.Width;
        var needV = outH != src.Height;
        if (!needH && !needV)
        {
            return src;
        }

        var mid = src;
        if (needH)
        {
            var (bounds, kk, ksize) = Coefficients(src.Width, outW);
            var o = new byte[checked(outW * src.Height * 3)];
            var rgb = src.Rgb;
            for (var y = 0; y < src.Height; y++)
            {
                var row = y * src.Width * 3;
                var dst = y * outW * 3;
                for (var x = 0; x < outW; x++)
                {
                    var n = bounds[2 * x + 1];
                    var p = row + bounds[2 * x] * 3;
                    var k = x * ksize;
                    int s0 = 1 << (PrecisionBits - 1), s1 = s0, s2 = s0;
                    for (var i = 0; i < n; i++, p += 3)
                    {
                        var w = kk[k + i];
                        s0 += rgb[p] * w;
                        s1 += rgb[p + 1] * w;
                        s2 += rgb[p + 2] * w;
                    }

                    var d = dst + x * 3;
                    o[d] = Clip8(s0);
                    o[d + 1] = Clip8(s1);
                    o[d + 2] = Clip8(s2);
                }
            }

            mid = new RgbImage(o, outW, src.Height);
        }

        if (needV)
        {
            var (bounds, kk, ksize) = Coefficients(mid.Height, outH);
            var stride = mid.Width * 3;
            var o = new byte[checked(stride * outH)];
            var acc = new int[stride];
            for (var y = 0; y < outH; y++)
            {
                Array.Fill(acc, 1 << (PrecisionBits - 1));
                var ymin = bounds[2 * y];
                var n = bounds[2 * y + 1];
                for (var i = 0; i < n; i++)
                {
                    var w = kk[y * ksize + i];
                    var src8 = mid.Rgb.AsSpan((ymin + i) * stride, stride);
                    for (var j = 0; j < acc.Length; j++)
                    {
                        acc[j] += src8[j] * w;
                    }
                }

                var dst = y * stride;
                for (var j = 0; j < acc.Length; j++)
                {
                    o[dst + j] = Clip8(acc[j]);
                }
            }

            mid = new RgbImage(o, mid.Width, outH);
        }

        return mid;
    }

    private static byte Clip8(int v)
    {
        var r = v >> PrecisionBits; // Arithmetic shift: below zero stays below zero.
        return (byte)(r < 0 ? 0 : r > 255 ? 255 : r);
    }

    /// <summary>Per output pixel: first input index and count (bounds), and the fixed-point weights (ksize per output pixel).</summary>
    internal static (int[] Bounds, int[] Weights, int KSize) Coefficients(int inSize, int outSize)
    {
        var scale = (double)inSize / outSize;
        var filterScale = Math.Max(scale, 1.0);
        var support = 1.0 * filterScale; // The bilinear (triangle) filter has support 1.
        var ksize = (int)Math.Ceiling(support) * 2 + 1;
        var bounds = new int[outSize * 2];
        var kk = new int[outSize * ksize];
        var w = new double[ksize];
        for (var xx = 0; xx < outSize; xx++)
        {
            var center = (xx + 0.5) * scale;
            var ss = 1.0 / filterScale;
            var xmin = (int)(center - support + 0.5);
            if (xmin < 0)
            {
                xmin = 0;
            }

            var xmax = (int)(center + support + 0.5);
            if (xmax > inSize)
            {
                xmax = inSize;
            }

            xmax -= xmin;
            double total = 0;
            for (var x = 0; x < xmax; x++)
            {
                var v = Triangle((x + xmin - center + 0.5) * ss);
                w[x] = v;
                total += v;
            }

            for (var x = 0; x < xmax; x++)
            {
                var v = total != 0.0 ? w[x] / total : w[x];
                kk[xx * ksize + x] = (int)(v < 0 ? v * (1 << PrecisionBits) - 0.5 : v * (1 << PrecisionBits) + 0.5);
            }

            bounds[xx * 2] = xmin;
            bounds[xx * 2 + 1] = xmax;
        }

        return (bounds, kk, ksize);
    }

    private static double Triangle(double x)
    {
        x = Math.Abs(x);
        return x < 1.0 ? 1.0 - x : 0.0;
    }
}
