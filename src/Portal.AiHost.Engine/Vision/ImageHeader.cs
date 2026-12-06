using System.Buffers.Binary;

namespace Portal.AiHost.Engine.Vision;

/// <summary>Stored size of a picture file and its EXIF orientation (1 when it has none).</summary>
public readonly record struct ImageHeaderInfo(string Format, int Width, int Height, int Orientation)
{
    /// <summary>The size after the orientation is applied.</summary>
    public (int Width, int Height) Oriented => Orientation >= 5 ? (Height, Width) : (Width, Height);
}

/// <summary>A picture file of a kind ffmpeg could decode but this host does not take (for example lossless or arithmetic JPEG).</summary>
public sealed class UnsupportedImageException(string message) : Exception(message);

/// <summary>
/// Reads the size and the EXIF orientation of a JPEG, PNG or WebP file from its header, without decoding it. Reads at
/// most a few hundred kilobytes (it seeks past large segments) and never writes.
/// </summary>
public static class ImageHeader
{
    private const int MaxSegments = 512;

    /// <summary>Null when the file is not a JPEG, PNG or WebP picture this reader understands; throws <see cref="UnsupportedImageException"/> for a JPEG that is not baseline or progressive.</summary>
    public static ImageHeaderInfo? Read(Stream s)
    {
        ArgumentNullException.ThrowIfNull(s);
        try
        {
            Span<byte> head = stackalloc byte[16];
            if (s.ReadAtLeast(head, 16, throwOnEndOfStream: false) < 12)
            {
                return null;
            }

            if (head[0] == 0xFF && head[1] == 0xD8)
            {
                return Jpeg(s);
            }

            if (head[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            {
                return Png(s);
            }

            if (head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8))
            {
                return WebP(s);
            }
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or ArgumentException or OverflowException)
        {
        }

        return null;
    }

    private static ImageHeaderInfo? Jpeg(Stream s)
    {
        s.Position = 2;
        var orientation = 1;
        var b = new byte[4];
        for (var i = 0; i < MaxSegments; i++)
        {
            s.ReadExactly(b.AsSpan(0, 2));
            if (b[0] != 0xFF)
            {
                return null;
            }

            var marker = b[1];
            while (marker == 0xFF)
            {
                s.ReadExactly(b.AsSpan(1, 1));
                marker = b[1];
            }

            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                continue; // No length.
            }

            if (marker is 0xD9 or 0xDA)
            {
                return null; // End or scan before a frame header.
            }

            s.ReadExactly(b.AsSpan(0, 2));
            var len = BinaryPrimitives.ReadUInt16BigEndian(b) - 2;
            if (len < 0)
            {
                return null;
            }

            if (marker is 0xC3 or (>= 0xC5 and <= 0xC7) or (>= 0xC9 and <= 0xCB) or (>= 0xCD and <= 0xCF))
            {
                // Lossless, hierarchical or arithmetic frames: the size cannot be trusted to match what a decoder allocates.
                throw new UnsupportedImageException("Only baseline and progressive JPEG pictures are supported.");
            }

            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                var sof = new byte[5];
                s.ReadExactly(sof);
                var h = BinaryPrimitives.ReadUInt16BigEndian(sof.AsSpan(1));
                var w = BinaryPrimitives.ReadUInt16BigEndian(sof.AsSpan(3));
                return w > 0 && h > 0 ? new ImageHeaderInfo("jpeg", w, h, orientation) : null;
            }

            if (marker == 0xE1 && len >= 14 && orientation == 1)
            {
                var app = new byte[Math.Min(len, 64 * 1024)];
                s.ReadExactly(app);
                if (app.AsSpan(0, 6).SequenceEqual("Exif\0\0"u8))
                {
                    orientation = TiffOrientation(app.AsSpan(6));
                }

                s.Seek(len - app.Length, SeekOrigin.Current);
            }
            else
            {
                s.Seek(len, SeekOrigin.Current);
            }
        }

        return null;
    }

    private static ImageHeaderInfo? Png(Stream s)
    {
        s.Position = 8;
        var b = new byte[8];
        int w = 0, h = 0, orientation = 1;
        for (var i = 0; i < MaxSegments; i++)
        {
            s.ReadExactly(b);
            var len = (int)BinaryPrimitives.ReadUInt32BigEndian(b);
            var type = b.AsSpan(4, 4);
            if (len < 0)
            {
                return null;
            }

            if (type.SequenceEqual("IHDR"u8))
            {
                var ihdr = new byte[8];
                s.ReadExactly(ihdr);
                w = (int)BinaryPrimitives.ReadUInt32BigEndian(ihdr);
                h = (int)BinaryPrimitives.ReadUInt32BigEndian(ihdr.AsSpan(4));
                s.Seek(len - 8 + 4, SeekOrigin.Current);
            }
            else if (type.SequenceEqual("eXIf"u8) && len <= 64 * 1024)
            {
                var exif = new byte[len];
                s.ReadExactly(exif);
                orientation = TiffOrientation(exif);
                s.Seek(4, SeekOrigin.Current);
            }
            else if (type.SequenceEqual("IDAT"u8) || type.SequenceEqual("IEND"u8))
            {
                break;
            }
            else
            {
                s.Seek((long)len + 4, SeekOrigin.Current);
            }
        }

        return w > 0 && h > 0 ? new ImageHeaderInfo("png", w, h, orientation) : null;
    }

    private static ImageHeaderInfo? WebP(Stream s)
    {
        s.Position = 12;
        var b = new byte[8];
        int cw = 0, ch = 0, bw = 0, bh = 0, orientation = 1;
        for (var i = 0; i < MaxSegments && s.Position + 8 <= s.Length; i++)
        {
            s.ReadExactly(b);
            var len = (long)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4));
            var padded = len + (len & 1);
            var type = b.AsSpan(0, 4);
            var start = s.Position;
            if (type.SequenceEqual("VP8X"u8) && len >= 10)
            {
                var x = new byte[10];
                s.ReadExactly(x);
                cw = 1 + (x[4] | (x[5] << 8) | (x[6] << 16));
                ch = 1 + (x[7] | (x[8] << 8) | (x[9] << 16));
            }
            else if (type.SequenceEqual("VP8 "u8) && len >= 10 && bw == 0)
            {
                var x = new byte[10];
                s.ReadExactly(x);
                if (x[3] != 0x9D || x[4] != 0x01 || x[5] != 0x2A)
                {
                    return null;
                }

                bw = BinaryPrimitives.ReadUInt16LittleEndian(x.AsSpan(6)) & 0x3FFF;
                bh = BinaryPrimitives.ReadUInt16LittleEndian(x.AsSpan(8)) & 0x3FFF;
            }
            else if (type.SequenceEqual("VP8L"u8) && len >= 5 && bw == 0)
            {
                var x = new byte[5];
                s.ReadExactly(x);
                if (x[0] != 0x2F)
                {
                    return null;
                }

                var bits = BinaryPrimitives.ReadUInt32LittleEndian(x.AsSpan(1));
                bw = (int)(bits & 0x3FFF) + 1;
                bh = (int)((bits >> 14) & 0x3FFF) + 1;
            }
            else if (type.SequenceEqual("EXIF"u8) && len <= 64 * 1024)
            {
                var exif = new byte[len];
                s.ReadExactly(exif);
                var span = exif.AsSpan();
                orientation = TiffOrientation(span.StartsWith("Exif\0\0"u8) ? span[6..] : span);
            }

            s.Position = start + padded;
        }

        // The canvas (VP8X) and the bitstream may disagree; the larger of each side bounds what a decoder allocates.
        var w = Math.Max(cw, bw);
        var h = Math.Max(ch, bh);
        return w > 0 && h > 0 ? new ImageHeaderInfo("webp", w, h, orientation) : null;
    }

    /// <summary>The Orientation tag (0x0112) of the first IFD of a TIFF block, or 1.</summary>
    public static int TiffOrientation(ReadOnlySpan<byte> t)
    {
        if (t.Length < 8)
        {
            return 1;
        }

        bool little;
        if (t[0] == 'I' && t[1] == 'I')
        {
            little = true;
        }
        else if (t[0] == 'M' && t[1] == 'M')
        {
            little = false;
        }
        else
        {
            return 1;
        }

        ushort U16(ReadOnlySpan<byte> x, int at) => little ? BinaryPrimitives.ReadUInt16LittleEndian(x[at..]) : BinaryPrimitives.ReadUInt16BigEndian(x[at..]);
        uint U32(ReadOnlySpan<byte> x, int at) => little ? BinaryPrimitives.ReadUInt32LittleEndian(x[at..]) : BinaryPrimitives.ReadUInt32BigEndian(x[at..]);

        var ifd = U32(t, 4);
        if (ifd + 2 > (uint)t.Length)
        {
            return 1;
        }

        var count = U16(t, (int)ifd);
        for (var i = 0; i < count; i++)
        {
            var e = (int)ifd + 2 + i * 12;
            if (e + 12 > t.Length)
            {
                break;
            }

            if (U16(t, e) == 0x0112 && U16(t, e + 2) == 3)
            {
                var v = U16(t, e + 8);
                return v is >= 1 and <= 8 ? v : 1;
            }
        }

        return 1;
    }
}
