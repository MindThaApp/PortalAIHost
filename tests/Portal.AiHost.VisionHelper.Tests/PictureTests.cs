using System.Buffers.Binary;
using System.IO.Compression;
using Portal.AiHost.Engine.Vision;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>Header reading (size and EXIF orientation), orientation and decode sizing.</summary>
public sealed class PictureTests
{
    /// <summary>A TIFF block (Exif payload) with one Orientation entry.</summary>
    internal static byte[] Tiff(int orientation, bool little)
    {
        var t = new byte[26];
        t[0] = t[1] = (byte)(little ? 'I' : 'M');
        void U16(int at, int v)
        {
            if (little)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(at), (ushort)v);
            }
            else
            {
                BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(at), (ushort)v);
            }
        }

        U16(2, 42);
        if (little)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(t.AsSpan(4), 8);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(4), 8);
        }

        U16(8, 1); // One entry.
        U16(10, 0x0112);
        U16(12, 3); // SHORT
        if (little)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(t.AsSpan(14), 1);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(14), 1);
        }

        U16(18, orientation);
        return t;
    }

    /// <summary>The header part of a JPEG: SOI, an APP0, an Exif APP1, a DQT-like filler and a SOF0 of the given size.</summary>
    internal static byte[] JpegHeader(int w, int h, int orientation)
    {
        var s = new MemoryStream();
        s.Write([0xFF, 0xD8]);
        void Seg(byte marker, byte[] body)
        {
            s.Write([0xFF, marker, (byte)((body.Length + 2) >> 8), (byte)((body.Length + 2) & 0xFF)]);
            s.Write(body);
        }

        Seg(0xE0, [0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        if (orientation > 0)
        {
            Seg(0xE1, [.. "Exif\0\0"u8.ToArray(), .. Tiff(orientation, little: false)]);
        }

        Seg(0xDB, new byte[67]);
        Seg(0xC0, [8, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1]);
        s.Write([0xFF, 0xDA, 0, 2]);
        return s.ToArray();
    }

    /// <summary>A real, decodable PNG (8-bit RGB) of the given pixels.</summary>
    internal static byte[] Png(RgbImage img, byte[]? exif = null)
    {
        var s = new MemoryStream();
        s.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
            s.Write(len);
            var td = new byte[4 + data.Length];
            System.Text.Encoding.ASCII.GetBytes(type).CopyTo(td, 0);
            data.CopyTo(td, 4);
            s.Write(td);
            var crc = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(td));
            s.Write(crc);
        }

        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)img.Width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)img.Height);
        ihdr[8] = 8;
        ihdr[9] = 2;
        Chunk("IHDR", ihdr);
        if (exif is not null)
        {
            Chunk("eXIf", exif);
        }

        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < img.Height; y++)
            {
                z.WriteByte(0);
                z.Write(img.Rgb, y * img.Width * 3, img.Width * 3);
            }
        }

        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", []);
        return s.ToArray();
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(6, 6)]
    [InlineData(8, 8)]
    [InlineData(3, 3)]
    public void Jpeg_size_and_orientation_come_from_the_header(int written, int expected)
    {
        var info = ImageHeader.Read(new MemoryStream(JpegHeader(4000, 3000, written)));
        Assert.NotNull(info);
        Assert.Equal(("jpeg", 4000, 3000, expected), (info.Value.Format, info.Value.Width, info.Value.Height, info.Value.Orientation));
        Assert.Equal(expected >= 5 ? (3000, 4000) : (4000, 3000), info.Value.Oriented);
    }

    [Fact]
    public void Png_and_webp_headers_are_read()
    {
        var png = ImageHeader.Read(new MemoryStream(Png(RgbImage.Create(7, 5), Tiff(6, little: true))));
        Assert.Equal(("png", 7, 5, 6), (png!.Value.Format, png.Value.Width, png.Value.Height, png.Value.Orientation));

        // A lossless WebP header: RIFF, WEBP, VP8L chunk with a 14-bit width-1 and height-1.
        var webp = new MemoryStream();
        webp.Write("RIFF"u8);
        webp.Write(new byte[4]);
        webp.Write("WEBPVP8L"u8);
        webp.Write([5, 0, 0, 0, 0x2F]);
        var bits = (uint)(300 - 1) | ((uint)(200 - 1) << 14);
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, bits);
        webp.Write(b);
        webp.Write([0]);
        var w = ImageHeader.Read(new MemoryStream(webp.ToArray()));
        Assert.Equal(("webp", 300, 200, 1), (w!.Value.Format, w.Value.Width, w.Value.Height, w.Value.Orientation));
    }

    [Fact]
    public void Garbage_and_truncated_files_have_no_header()
    {
        Assert.Null(ImageHeader.Read(new MemoryStream(new byte[100])));
        Assert.Null(ImageHeader.Read(new MemoryStream(JpegHeader(10, 10, 6)[..30])));
        Assert.Null(ImageHeader.Read(new MemoryStream([0xFF, 0xD8, 0xFF])));
    }

    [Theory]
    [InlineData(1, 3, 2, new byte[] { 1, 2, 3, 4, 5, 6 })]
    [InlineData(2, 3, 2, new byte[] { 3, 2, 1, 6, 5, 4 })]
    [InlineData(3, 3, 2, new byte[] { 6, 5, 4, 3, 2, 1 })]
    [InlineData(4, 3, 2, new byte[] { 4, 5, 6, 1, 2, 3 })]
    [InlineData(5, 2, 3, new byte[] { 1, 4, 2, 5, 3, 6 })]
    [InlineData(6, 2, 3, new byte[] { 4, 1, 5, 2, 6, 3 })]
    [InlineData(7, 2, 3, new byte[] { 6, 3, 5, 2, 4, 1 })]
    [InlineData(8, 2, 3, new byte[] { 3, 6, 2, 5, 1, 4 })]
    public void Orientation_stands_the_picture_upright(int orientation, int w, int h, byte[] expected)
    {
        // Stored 3 x 2:  1 2 3 / 4 5 6 (one value per pixel, in the red channel).
        var img = RgbImage.Create(3, 2);
        for (var i = 0; i < 6; i++)
        {
            img.Rgb[i * 3] = (byte)(i + 1);
        }

        var o = img.Orient(orientation);
        Assert.Equal((w, h), (o.Width, o.Height));
        Assert.Equal(expected, Enumerable.Range(0, 6).Select(i => o.Rgb[i * 3]));
    }

    [Fact]
    public void Decode_size_caps_the_longer_side_and_never_enlarges()
    {
        Assert.Equal((1280, 960), FfmpegPictureDecoder.TargetSize(4000, 3000, 1280));
        Assert.Equal((960, 1280), FfmpegPictureDecoder.TargetSize(3000, 4000, 1280));
        Assert.Equal((640, 480), FfmpegPictureDecoder.TargetSize(640, 480, 1280));
        Assert.Equal((1280, 1), FfmpegPictureDecoder.TargetSize(20000, 10, 1280));
    }
}
