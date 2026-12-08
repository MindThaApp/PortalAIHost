using System.Text;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Engine;

/// <summary>
/// Maps llama-server load stderr lines into actionable user errors and collects diagnostic detail blocks.
/// </summary>
public static partial class LlamaLoadErrorParser
{
    public sealed record ClassifiedError(string ErrorCode, string UserMessage);

    [GeneratedRegex(
        @"unknown (?:model )?architecture[:\s'""]*([A-Za-z0-9_.\-]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnknownArchRegex();

    [GeneratedRegex(
        @"([A-Za-z0-9_.\-\\/]+-(\d{5})-of-(\d{5})\.gguf)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SplitPartRegex();

    /// <summary>Classifies an engine exit into an API error code and a clear human message.</summary>
    public static ClassifiedError Classify(IReadOnlyList<string> lines, int exitCode)
    {
        var unknownArch = FindUnknownArchitecture(lines);
        if (unknownArch is not null)
        {
            var msg = string.IsNullOrWhiteSpace(unknownArch)
                ? "This engine version doesn't support this model architecture yet, update the engine."
                : $"This engine version doesn't support {unknownArch} yet, update the engine.";
            return new ClassifiedError(ErrorCodes.EngineError, msg);
        }

        foreach (var line in lines)
        {
            if ((line.Contains("no such file", StringComparison.OrdinalIgnoreCase)
                 || line.Contains("failed to open", StringComparison.OrdinalIgnoreCase)
                 || line.Contains("cannot open", StringComparison.OrdinalIgnoreCase)
                 || line.Contains("failed to load model", StringComparison.OrdinalIgnoreCase)
                 || line.Contains("missing", StringComparison.OrdinalIgnoreCase))
                && SplitPartRegex().Match(line) is { Success: true } splitMatch)
            {
                var part = int.TryParse(splitMatch.Groups[2].Value, out var p) ? p : 0;
                var total = int.TryParse(splitMatch.Groups[3].Value, out var t) ? t : 0;
                var msg = part > 0 && total > 0
                    ? $"Split model file is missing (part {part} of {total}: {Path.GetFileName(splitMatch.Groups[1].Value)})."
                    : $"Split model file is missing ({Path.GetFileName(splitMatch.Groups[1].Value)}).";
                return new ClassifiedError(ErrorCodes.ModelNotInstalled, msg);
            }
        }

        foreach (var line in lines)
        {
            if (IsOutOfMemoryLine(line))
            {
                return new ClassifiedError(
                    ErrorCodes.InsufficientMemory,
                    "Not enough GPU or system memory to load this model.");
            }
        }

        return new ClassifiedError(ErrorCodes.EngineError, $"Engine exited during load (code {exitCode}).");
    }

    public static bool IsOutOfMemoryLine(string line) =>
        line.Contains("out of memory", StringComparison.OrdinalIgnoreCase)
        || line.Contains("failed to allocate", StringComparison.OrdinalIgnoreCase)
        || line.Contains("ErrorOutOfDeviceMemory", StringComparison.OrdinalIgnoreCase)
        || line.Contains("VK_ERROR_OUT_OF_DEVICE_MEMORY", StringComparison.OrdinalIgnoreCase)
        || line.Contains("unable to allocate", StringComparison.OrdinalIgnoreCase)
        || line.Contains("not enough memory", StringComparison.OrdinalIgnoreCase)
        || (line.Contains("ggml_vulkan", StringComparison.OrdinalIgnoreCase)
            && line.Contains("alloc", StringComparison.OrdinalIgnoreCase)
            && line.Contains("fail", StringComparison.OrdinalIgnoreCase));

    /// <summary>Builds a sanitized diagnostic text block suitable for Copy details.</summary>
    public static string BuildDetails(
        string modelId,
        string flavour,
        string executable,
        IReadOnlyList<string> args,
        IReadOnlyList<string> recentLines,
        int? exitCode,
        string message,
        string? logPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Error: {message}");
        sb.AppendLine($"Model: {modelId}");
        sb.AppendLine($"Backend: {flavour}");
        if (exitCode is { } code)
        {
            sb.AppendLine($"Exit code: {code}");
        }

        if (!string.IsNullOrWhiteSpace(logPath))
        {
            sb.AppendLine($"Log: {logPath}");
        }

        if (!string.IsNullOrWhiteSpace(executable))
        {
            sb.Append("Command: ").Append(executable);
            var redactNext = false;
            foreach (var arg in args)
            {
                sb.Append(' ');
                if (redactNext)
                {
                    sb.Append("<redacted>");
                    redactNext = false;
                    continue;
                }

                if (string.Equals(arg, "--api-key", StringComparison.OrdinalIgnoreCase))
                {
                    redactNext = true;
                }

                sb.Append(arg);
            }

            sb.AppendLine();
        }

        if (recentLines.Count > 0)
        {
            sb.AppendLine("Recent engine output:");
            foreach (var line in recentLines.TakeLast(25))
            {
                sb.AppendLine("  " + line);
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static string? FindUnknownArchitecture(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            var match = UnknownArchRegex().Match(line);
            if (match.Success)
            {
                return match.Groups[1].Value;
            }

            if (line.Contains("error loading model architecture", StringComparison.OrdinalIgnoreCase)
                || line.Contains("unknown architecture", StringComparison.OrdinalIgnoreCase))
            {
                return "";
            }
        }

        return null;
    }
}
