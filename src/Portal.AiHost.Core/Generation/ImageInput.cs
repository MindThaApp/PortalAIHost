using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Generation;

/// <summary>
/// A start picture or mask that came with an image job: checked by its first bytes and its header (never decoded
/// by the host), PNG or JPEG only, within the size limits. The host copies the bytes into the job's own work folder.
/// </summary>
public sealed record ImageInput(byte[] Bytes, string Extension, int Width, int Height)
{
    public bool IsPng => Extension == ".png";

    /// <summary>
    /// Reads the base64 text (a <c>data:image/...;base64,</c> prefix is accepted) and checks it. Every refusal is a
    /// <c>400 invalid_request</c> naming <paramref name="param"/>.
    /// </summary>
    public static ImageInput FromBase64(string text, string param)
    {
        var comma = text.StartsWith("data:", StringComparison.Ordinal) ? text.IndexOf(',', StringComparison.Ordinal) : -1;
        var b64 = comma >= 0 ? text[(comma + 1)..] : text;
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            throw Bad(param, $"{param} must be base64 PNG or JPEG.");
        }

        return FromBytes(bytes, param);
    }

    /// <summary>Reads a picture the host holds already (a picture upload of this app) and checks it like a pasted one.</summary>
    public static ImageInput FromFile(string path, string param)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > GenerationLimits.MaxInputImageBytes)
            {
                throw Bad(param, $"{param} may be at most {GenerationLimits.MaxInputImageBytes / (1024 * 1024)} MiB.");
            }

            return FromBytes(File.ReadAllBytes(path), param);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw Bad(param, $"{param} could not be read.");
        }
    }

    public static ImageInput FromBytes(byte[] bytes, string param)
    {
        if (bytes.Length > GenerationLimits.MaxInputImageBytes)
        {
            throw Bad(param, $"{param} may be at most {GenerationLimits.MaxInputImageBytes / (1024 * 1024)} MiB.");
        }

        string ext;
        int w;
        int h;
        if (TryReadPng(bytes, out w, out h))
        {
            ext = ".png";
        }
        else if (TryReadJpeg(bytes, out w, out h))
        {
            ext = ".jpg";
        }
        else
        {
            throw Bad(param, $"{param} must be a PNG or JPEG picture.");
        }

        if (w < GenerationLimits.MinSide || h < GenerationLimits.MinSide ||
            w > GenerationLimits.MaxInputSide || h > GenerationLimits.MaxInputSide)
        {
            throw Bad(param, $"{param} must be {GenerationLimits.MinSide}-{GenerationLimits.MaxInputSide} pixels on each side.");
        }

        if ((long)w * h > GenerationLimits.MaxInputPixels)
        {
            throw Bad(param, $"{param} may have at most {GenerationLimits.MaxInputPixels / 1_000_000} megapixels.");
        }

        return new ImageInput(bytes, ext, w, h);
    }

    private static ApiException Bad(string param, string message) => new(ErrorCodes.InvalidRequest, message, param);

    private static bool TryReadPng(byte[] b, out int width, out int height)
    {
        width = height = 0;
        // Signature, then the IHDR chunk: length (4), "IHDR", width (4), height (4).
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (b.Length < 24 || !b.AsSpan(0, 8).SequenceEqual(sig) || b[12] != (byte)'I' || b[13] != (byte)'H' || b[14] != (byte)'D' || b[15] != (byte)'R')
        {
            return false;
        }

        width = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
        height = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
        return width > 0 && height > 0;
    }

    private static bool TryReadJpeg(byte[] b, out int width, out int height)
    {
        width = height = 0;
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8 || b[2] != 0xFF)
        {
            return false;
        }

        // Walk the marker segments up to the first start-of-frame marker, which holds the size.
        var i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF)
            {
                return false;
            }

            var marker = b[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }

            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                i += 2;
                continue;
            }

            var length = (b[i + 2] << 8) | b[i + 3];
            if (length < 2)
            {
                return false;
            }

            var isFrame = marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);
            if (isFrame)
            {
                if (i + 9 > b.Length)
                {
                    return false;
                }

                height = (b[i + 5] << 8) | b[i + 6];
                width = (b[i + 7] << 8) | b[i + 8];
                return width > 0 && height > 0;
            }

            i += 2 + length;
        }

        return false;
    }
}
