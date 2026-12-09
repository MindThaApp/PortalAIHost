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

    [GeneratedRegex(
        @"(?:invalid\s+argument|unknown\s+argument|unrecognized\s+(?:option|argument)|unknown\s+option)\s*:\s*([^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InvalidArgumentRegex();

    [GeneratedRegex(
        @"^\s*(?:error|fatal)\s*:\s*(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ErrorPrefixRegex();

    [GeneratedRegex(
        @"\x1B\[[0-9;]*[A-Za-z]",
        RegexOptions.CultureInvariant)]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(
        @"[A-Za-z]:\\(?:[^\\/:*?""<>|\r\n]+\\)+([^\\/:*?""<>|\r\n]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPathRegex();

    [GeneratedRegex(
        @"Device memory allocation of size (\d+) failed",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FailedAllocationSizeRegex();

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
            if (IsOutOfMemoryLine(line))
            {
                return new ClassifiedError(
                    ErrorCodes.InsufficientMemory,
                    "Not enough GPU or system memory to load this model.");
            }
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

        var invalidArg = FindInvalidArgument(lines);
        if (!string.IsNullOrWhiteSpace(invalidArg))
        {
            return new ClassifiedError(ErrorCodes.EngineError, $"Invalid engine argument: {invalidArg}");
        }

        var reason = FindActionableErrorLine(lines);
        if (!string.IsNullOrWhiteSpace(reason))
        {
            return new ClassifiedError(ErrorCodes.EngineError, $"Engine error: {reason}");
        }

        return new ClassifiedError(ErrorCodes.EngineError, $"Engine exited during load (code {exitCode}).");
    }

    private static string? FindInvalidArgument(IReadOnlyList<string> lines)
    {
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var clean = SanitizeLine(lines[i]);
            if (string.IsNullOrEmpty(clean))
            {
                continue;
            }

            var match = InvalidArgumentRegex().Match(clean);
            if (match.Success)
            {
                return TrimDiagnostic(match.Groups[1].Value);
            }
        }

        return null;
    }

    private static string? FindActionableErrorLine(IReadOnlyList<string> lines)
    {
        // Pass 1: explicit "error: ..." or "fatal: ..." lines (most specific, e.g. llama-server CLI/init failures).
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var clean = SanitizeLine(lines[i]);
            if (string.IsNullOrEmpty(clean))
            {
                continue;
            }

            var m = ErrorPrefixRegex().Match(clean);
            if (m.Success)
            {
                var detail = TrimDiagnostic(m.Groups[1].Value);
                if (!string.IsNullOrEmpty(detail))
                {
                    return detail;
                }
            }
        }

        // Pass 2: llama.cpp / ggml / vulkan / cuda failure lines.
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var clean = SanitizeLine(lines[i]);
            if (string.IsNullOrEmpty(clean))
            {
                continue;
            }

            if (clean.Contains("llama_model_load", StringComparison.OrdinalIgnoreCase)
                || clean.Contains("gguf_init_from_file", StringComparison.OrdinalIgnoreCase)
                || clean.Contains("failed to load model", StringComparison.OrdinalIgnoreCase)
                || clean.Contains("failed to initialize", StringComparison.OrdinalIgnoreCase)
                || clean.Contains("ggml_vulkan", StringComparison.OrdinalIgnoreCase)
                || clean.Contains("cuda error", StringComparison.OrdinalIgnoreCase)
                || clean.Contains(" error", StringComparison.OrdinalIgnoreCase))
            {
                if (clean.Contains("error", StringComparison.OrdinalIgnoreCase)
                    || clean.Contains("failed", StringComparison.OrdinalIgnoreCase)
                    || clean.Contains("invalid", StringComparison.OrdinalIgnoreCase)
                    || clean.Contains("cannot", StringComparison.OrdinalIgnoreCase)
                    || clean.Contains("unsupported", StringComparison.OrdinalIgnoreCase))
                {
                    return TrimDiagnostic(clean);
                }
            }
        }

        return null;
    }

    private static string SanitizeLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return "";
        }

        var noAnsi = AnsiEscapeRegex().Replace(line, "");
        var noPaths = WindowsPathRegex().Replace(noAnsi, m => m.Groups[1].Value);
        return noPaths.Trim();
    }

    private static string TrimDiagnostic(string text)
    {
        var collapsed = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return collapsed.Length <= 180 ? collapsed : collapsed[..177] + "...";
    }

    public static bool IsOutOfMemoryLine(string line) =>
        line.Contains("out of memory", StringComparison.OrdinalIgnoreCase)
        || line.Contains("failed to allocate", StringComparison.OrdinalIgnoreCase)
        || line.Contains("ErrorOutOfDeviceMemory", StringComparison.OrdinalIgnoreCase)
        || line.Contains("VK_ERROR_OUT_OF_DEVICE_MEMORY", StringComparison.OrdinalIgnoreCase)
        || line.Contains("ErrorOutOfHostMemory", StringComparison.OrdinalIgnoreCase)
        || line.Contains("VK_ERROR_OUT_OF_HOST_MEMORY", StringComparison.OrdinalIgnoreCase)
        || line.Contains("unable to allocate", StringComparison.OrdinalIgnoreCase)
        || line.Contains("not enough memory", StringComparison.OrdinalIgnoreCase)
        || (line.Contains("vk::Device::allocateMemory", StringComparison.OrdinalIgnoreCase)
            && (line.Contains("Error", StringComparison.OrdinalIgnoreCase)
                || line.Contains("fail", StringComparison.OrdinalIgnoreCase)))
        || (line.Contains("Device memory allocation", StringComparison.OrdinalIgnoreCase)
            && line.Contains("fail", StringComparison.OrdinalIgnoreCase))
        || (line.Contains("ggml_vulkan", StringComparison.OrdinalIgnoreCase)
            && line.Contains("alloc", StringComparison.OrdinalIgnoreCase)
            && line.Contains("fail", StringComparison.OrdinalIgnoreCase));

    /// <summary>Extracts the largest failed device allocation size in bytes reported in engine stderr, if any.</summary>
    public static long? TryExtractFailedAllocationBytes(IReadOnlyList<string> lines)
    {
        long? max = null;
        foreach (var line in lines)
        {
            var match = FailedAllocationSizeRegex().Match(line);
            if (match.Success && long.TryParse(match.Groups[1].Value, out var bytes) && bytes > 0)
            {
                max = max is { } prev ? Math.Max(prev, bytes) : bytes;
            }
        }

        return max;
    }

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
