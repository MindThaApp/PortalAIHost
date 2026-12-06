namespace Portal.AiHost.Engine.Vision;

/// <summary>A picture as packed 8-bit RGB, row by row.</summary>
public sealed record RgbImage(byte[] Rgb, int Width, int Height)
{
    public static RgbImage Create(int width, int height) =>
        width > 0 && height > 0 ? new RgbImage(new byte[checked(width * height * 3)], width, height) : throw new ArgumentOutOfRangeException(nameof(width));

    /// <summary>Applies an EXIF orientation (1-8) so the picture stands as the camera meant it. Other values change nothing.</summary>
    public RgbImage Orient(int orientation)
    {
        if (orientation is < 2 or > 8)
        {
            return this;
        }

        var swap = orientation >= 5;
        var ow = swap ? Height : Width;
        var oh = swap ? Width : Height;
        var o = new byte[Rgb.Length];
        int w = Width, h = Height;
        for (var y = 0; y < oh; y++)
        {
            for (var x = 0; x < ow; x++)
            {
                var (sx, sy) = orientation switch
                {
                    2 => (w - 1 - x, y),
                    3 => (w - 1 - x, h - 1 - y),
                    4 => (x, h - 1 - y),
                    5 => (y, x),
                    6 => (y, h - 1 - x),
                    7 => (w - 1 - y, h - 1 - x),
                    _ => (w - 1 - y, x), // 8
                };
                Buffer.BlockCopy(Rgb, (sy * w + sx) * 3, o, (y * ow + x) * 3, 3);
            }
        }

        return new RgbImage(o, ow, oh);
    }

    /// <summary>Bilinear sample of channel <paramref name="c"/> at (x, y); outside the picture reads 0.</summary>
    public float Sample(float x, float y, int c)
    {
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = x - x0;
        var fy = y - y0;
        return (1 - fy) * ((1 - fx) * At(x0, y0, c) + fx * At(x0 + 1, y0, c)) + fy * ((1 - fx) * At(x0, y0 + 1, c) + fx * At(x0 + 1, y0 + 1, c));
    }

    /// <summary>Like <see cref="Sample"/> but clamps to the edge (for resizing, where the border must not darken).</summary>
    public float SampleClamped(float x, float y, int c)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        var x0 = Math.Min((int)x, Width - 1);
        var y0 = Math.Min((int)y, Height - 1);
        var x1 = Math.Min(x0 + 1, Width - 1);
        var y1 = Math.Min(y0 + 1, Height - 1);
        var fx = x - x0;
        var fy = y - y0;
        return (1 - fy) * ((1 - fx) * Rgb[(y0 * Width + x0) * 3 + c] + fx * Rgb[(y0 * Width + x1) * 3 + c])
            + fy * ((1 - fx) * Rgb[(y1 * Width + x0) * 3 + c] + fx * Rgb[(y1 * Width + x1) * 3 + c]);
    }

    private float At(int x, int y, int c) =>
        (uint)x < (uint)Width && (uint)y < (uint)Height ? Rgb[(y * Width + x) * 3 + c] : 0f;
}
