using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Vision;

/// <summary>A decoded picture, upright, at most the decode size, and the size of the full picture (upright too).</summary>
public sealed record DecodedPicture(RgbImage Image, int SourceWidth, int SourceHeight);

/// <summary>Turns a picture file into upright packed RGB.</summary>
public interface IPictureDecoder
{
    bool Available { get; }

    /// <summary>Opens the file read-only. Throws <see cref="ApiException"/>: not_found, request_too_large, unsupported_media, decode_failed or engine_missing.</summary>
    Task<DecodedPicture> DecodeAsync(string path, int maxEdge, CancellationToken ct);
}

/// <summary>
/// Decodes JPEG, PNG and WebP with ffmpeg. The size and EXIF orientation come from the file header (read here, so a
/// huge picture is refused before ffmpeg starts); ffmpeg decodes and shrinks the stored picture so its longer side is
/// at most the decode size; the orientation is then applied here.
/// </summary>
public sealed class FfmpegPictureDecoder : IPictureDecoder
{
    private readonly FfmpegRunner _ffmpeg;

    public FfmpegPictureDecoder(FfmpegRunner ffmpeg, long maxFileBytes = 256L * 1024 * 1024, long maxPixels = 150_000_000)
    {
        _ffmpeg = ffmpeg ?? throw new ArgumentNullException(nameof(ffmpeg));
        MaxFileBytes = maxFileBytes;
        MaxPixels = maxPixels;
    }

    public long MaxFileBytes { get; }
    public long MaxPixels { get; }

    public bool Available => _ffmpeg.Available;

    /// <summary>The decode size for a stored picture: the longer side at most <paramref name="maxEdge"/>, never enlarged.</summary>
    public static (int Width, int Height) TargetSize(int width, int height, int maxEdge)
    {
        var s = Math.Min(1.0, (double)maxEdge / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * s)), Math.Max(1, (int)Math.Round(height * s)));
    }

    public async Task<DecodedPicture> DecodeAsync(string path, int maxEdge, CancellationToken ct)
    {
        if (!Available)
        {
            throw new ApiException(ErrorCodes.EngineMissing, "Reading pictures needs ffmpeg, which is not installed on this PC.");
        }

        ImageHeaderInfo header;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.Length > MaxFileBytes)
            {
                throw new ApiException(ErrorCodes.RequestTooLarge, "The picture file is larger than face analysis takes.");
            }

            header = ImageHeader.Read(fs) ?? throw new ApiException(ErrorCodes.DecodeFailed, "The picture could not be read.");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // Deleted or expired between the lookup and now.
            throw new ApiException(ErrorCodes.NotFound, "The picture is no longer there.");
        }
        catch (UnsupportedImageException)
        {
            throw new ApiException(ErrorCodes.UnsupportedMedia, "That kind of picture file is not supported.");
        }

        if ((long)header.Width * header.Height > MaxPixels)
        {
            throw new ApiException(ErrorCodes.RequestTooLarge, "The picture has more pixels than face analysis takes.");
        }

        var (tw, th) = TargetSize(header.Width, header.Height, maxEdge);
        var need = tw * th * 3;
        // An ffmpeg that cannot start surfaces as engine_error (retryable), not as a bad picture.
        var (code, rgb) = await _ffmpeg.RunCaptureAsync(FfmpegArgs.DecodeImageRgb(path, tw, th, (int)Math.Min(MaxPixels, int.MaxValue)), need, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);

        if (code != 0 || rgb.Length != need)
        {
            throw new ApiException(ErrorCodes.DecodeFailed, "The picture could not be read.");
        }

        var (sw, sh) = header.Oriented;
        return new DecodedPicture(new RgbImage(rgb, tw, th).Orient(header.Orientation), sw, sh);
    }
}
