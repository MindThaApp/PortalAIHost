using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;

namespace Portal.AiHost.Core.Tests.Generation;

public sealed class ImageInputTests
{
    private static byte[] Png(int w, int h) =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52,
        (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, 6, 0, 0, 0,
    ];

    private static byte[] Jpeg(int w, int h) =>
    [
        0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0, // APP0 with two payload bytes
        0xFF, 0xC0, 0, 11, 8, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 3, 1, 0x22, 0,
    ];

    [Fact]
    public void PngAndJpegSizesAreReadFromTheirHeaders()
    {
        var png = ImageInput.FromBytes(Png(640, 480), "init_image");
        Assert.Equal((".png", 640, 480), (png.Extension, png.Width, png.Height));
        var jpg = ImageInput.FromBytes(Jpeg(1024, 768), "init_image");
        Assert.Equal((".jpg", 1024, 768), (jpg.Extension, jpg.Width, jpg.Height));
    }

    [Fact]
    public void DataUrlsAreAccepted() =>
        Assert.Equal(256, ImageInput.FromBase64("data:image/png;base64," + Convert.ToBase64String(Png(256, 256)), "init_image").Width);

    [Theory]
    [InlineData(32, 512)]
    [InlineData(512, 5000)]
    [InlineData(4096, 4096)]
    public void SizesOutsideTheLimitsAreRefused(int w, int h) =>
        Assert.Equal("init_image", Assert.Throws<ApiException>(() => ImageInput.FromBytes(Png(w, h), "init_image")).Param);

    [Fact]
    public void OtherFormatsAndTruncatedFilesAreRefused()
    {
        foreach (var bytes in new[] { "GIF89a"u8.ToArray(), "RIFF....WEBP"u8.ToArray(), Png(512, 512)[..12], [0xFF, 0xD8, 0xFF], Array.Empty<byte>() })
        {
            Assert.Throws<ApiException>(() => ImageInput.FromBytes(bytes, "init_image"));
        }

        Assert.Throws<ApiException>(() => ImageInput.FromBase64("not base64 !!", "init_image"));
    }

    [Fact]
    public void AFileOverTheByteLimitIsRefused()
    {
        var big = new byte[GenerationLimits.MaxInputImageBytes + 1];
        Png(512, 512).CopyTo(big, 0);
        Assert.Throws<ApiException>(() => ImageInput.FromBytes(big, "init_image"));
    }
}
