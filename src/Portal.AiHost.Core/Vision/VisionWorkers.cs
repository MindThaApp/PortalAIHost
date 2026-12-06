using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Vision;

/// <summary>What a caption worker is asked: a host-owned picture file (opened read-only), never a caller path.</summary>
public sealed record CaptionWork(string ImagePath, string Style, string? Language, string? ModelId);

/// <summary>What an OCR worker is asked: a host-owned picture file (opened read-only), never a caller path.</summary>
public sealed record OcrWork(string ImagePath, IReadOnlyList<string> Languages, string? ModelId);

/// <summary>
/// Describes a picture in words, on this PC. Implementations never log picture paths or the text they produce. The host
/// cleans and caps whatever they return, so a model cannot put control characters or a wall of text on the wire.
/// </summary>
public interface ICaptionWorker
{
    /// <summary><see cref="VisionDetailStates.Ready"/>, or <see cref="VisionDetailStates.NoModel"/> while no caption model is installed.</summary>
    string Detail { get; }

    /// <summary>The caption models installed on this PC (task <c>caption</c>, each with its <c>licence_class</c>).</summary>
    IReadOnlyList<VisionModelInfo> ListModels();

    /// <summary>
    /// Throws <see cref="ApiException"/> with model_not_installed, request_too_large, unsupported_media, decode_failed or
    /// engine_missing.
    /// </summary>
    Task<CaptionResponse> CaptionAsync(CaptionWork work, CancellationToken ct);
}

/// <summary>Reads the text of a picture, on this PC. Same rules as <see cref="ICaptionWorker"/>.</summary>
public interface IOcrWorker
{
    string Detail { get; }
    IReadOnlyList<VisionModelInfo> ListModels();

    /// <summary>Throws <see cref="ApiException"/> with the same codes as <see cref="ICaptionWorker.CaptionAsync"/>.</summary>
    Task<OcrResponse> RecogniseAsync(OcrWork work, CancellationToken ct);
}

/// <summary>The caption worker of a host that has no caption model: lists nothing and answers model_not_installed.</summary>
public sealed class UnavailableCaptionWorker : ICaptionWorker
{
    public static UnavailableCaptionWorker Instance { get; } = new();

    public string Detail => VisionDetailStates.NoModel;

    public IReadOnlyList<VisionModelInfo> ListModels() => [];

    public Task<CaptionResponse> CaptionAsync(CaptionWork work, CancellationToken ct) =>
        throw new ApiException(ErrorCodes.ModelNotInstalled, "No caption model is installed on this PC.", "model");
}

/// <summary>The OCR worker of a host that has no OCR model: lists nothing and answers model_not_installed.</summary>
public sealed class UnavailableOcrWorker : IOcrWorker
{
    public static UnavailableOcrWorker Instance { get; } = new();

    public string Detail => VisionDetailStates.NoModel;

    public IReadOnlyList<VisionModelInfo> ListModels() => [];

    public Task<OcrResponse> RecogniseAsync(OcrWork work, CancellationToken ct) =>
        throw new ApiException(ErrorCodes.ModelNotInstalled, "No OCR model is installed on this PC.", "model");
}

/// <summary>Cleans and caps the text a worker returns before it goes on the wire.</summary>
public static class VisionText
{
    public const int MaxCaptionChars = 4000;
    public const int MaxOcrChars = 100_000;
    public const int MaxLines = 2000;
    public const int MaxLineChars = 2000;
    public const int MaxIdChars = 64;

    /// <summary>
    /// Keeps letters, digits, punctuation and symbols. Control characters (and carriage returns), invisible direction
    /// overrides, zero-width marks and broken surrogates are dropped or replaced; tabs become a space. Line feeds stay
    /// only when <paramref name="keepLineFeeds"/> is set, otherwise they become a space. The result is trimmed and at
    /// most <paramref name="maxChars"/> characters (never cut inside a surrogate pair).
    /// </summary>
    public static string Clean(string? text, int maxChars, bool keepLineFeeds)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var sb = new StringBuilder(Math.Min(text.Length, maxChars + 2));
        foreach (var rune in EnumerateRunes(text))
        {
            if (sb.Length >= maxChars)
            {
                break;
            }

            var v = rune.Value;
            if (v == '\n' || v == '\t' || (rune.IsBmp && char.IsWhiteSpace((char)v) && !Rune.IsControl(rune)))
            {
                if (sb.Length > 0) // No leading blanks: the length cap counts what is kept.
                {
                    sb.Append(v == '\n' && keepLineFeeds ? '\n' : ' ');
                }
            }
            else if (v == '\r' || Rune.IsControl(rune) || IsInvisibleFormat(v))
            {
                continue;
            }
            else if (rune == Rune.ReplacementChar || rune.IsBmp)
            {
                sb.Append((char)v);
            }
            else if (sb.Length + 2 <= maxChars)
            {
                sb.Append(rune.ToString());
            }
            else
            {
                break;
            }
        }

        return sb.ToString().Trim();
    }

    private static IEnumerable<Rune> EnumerateRunes(string s)
    {
        for (var i = 0; i < s.Length;)
        {
            if (Rune.DecodeFromUtf16(s.AsSpan(i), out var rune, out var used) != System.Buffers.OperationStatus.Done)
            {
                yield return Rune.ReplacementChar;
                i++;
                continue;
            }

            yield return rune;
            i += used;
        }
    }

    private static bool IsInvisibleFormat(int v) =>
        v is >= 0x200B and <= 0x200F or >= 0x202A and <= 0x202E or >= 0x2060 and <= 0x2069 or 0xFEFF or 0x00AD;
}
