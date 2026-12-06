using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine;

/// <summary>Reads the last stderr lines of a failed ffmpeg run to tell a known cause from a plain failure (pure).</summary>
public static class FfmpegFailure
{
    /// <summary>
    /// True when the lines show that the Windows AAC encoder (<c>aac_mf</c>) could not be opened, which is what a
    /// Windows N edition without the Media Feature Pack does. The host never falls back to another AAC encoder.
    /// </summary>
    public static bool IsAacEncoderMissing(IEnumerable<string> stderrLines)
    {
        foreach (var line in stderrLines)
        {
            if (!line.Contains(FfmpegArgs.AudioEncoder, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.Contains("MFT", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Error", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Unknown encoder", StringComparison.OrdinalIgnoreCase)
                || line.Contains("could not", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Cannot", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The exception for a failed run: the stable code when the cause is known, else a plain engine error.</summary>
    public static EngineException ToException(IEnumerable<string> stderrLines, string plainMessage)
        => IsAacEncoderMissing(stderrLines)
            ? new EngineException(ErrorCodes.AudioEncoderMissing,
                "MP4 audio needs the Windows Media Feature Pack (Settings > System > Optional features).")
            : new EngineException(ErrorCodes.EngineError, plainMessage);
}
