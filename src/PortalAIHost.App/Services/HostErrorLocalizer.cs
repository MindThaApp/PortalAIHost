using System.Text.RegularExpressions;

namespace PortalAIHost.App.Services;

/// <summary>
/// Translates structured engine failure strings from the service into localized UI strings
/// while preserving extracted stderr diagnostics (for example rejected CLI arguments).
/// </summary>
public static partial class HostErrorLocalizer
{
    private const string InvalidArgPrefix = "Invalid engine argument:";
    private const string EngineErrorPrefix = "Engine error:";

    [GeneratedRegex(@"^Engine exited during load \(code (?<code>-?\d+)\)\.?$", RegexOptions.CultureInvariant)]
    private static partial Regex ExitedDuringLoadRegex();

    public static string FormatEngineReason(IStrings s, string rawError)
    {
        var trimmed = rawError.Trim();
        if (trimmed.StartsWith(InvalidArgPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var arg = trimmed[InvalidArgPrefix.Length..].Trim();
            return string.IsNullOrEmpty(arg) ? rawError : s.Format("Vm_EngineInvalidArgument", arg);
        }

        if (trimmed.StartsWith(EngineErrorPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var reason = trimmed[EngineErrorPrefix.Length..].Trim();
            return string.IsNullOrEmpty(reason) ? rawError : s.Format("Vm_EngineErrorReason", reason);
        }

        var exitMatch = ExitedDuringLoadRegex().Match(trimmed);
        if (exitMatch.Success)
        {
            return s.Format("Vm_EngineExitedCode", exitMatch.Groups["code"].Value);
        }

        return rawError;
    }

    public static string FormatLoadFailure(IStrings s, string? rawError, string formatKey = "Vm_HomeFailed")
    {
        if (string.IsNullOrWhiteSpace(rawError))
        {
            return s.Get("Vm_StateError");
        }

        return s.Format(formatKey, FormatEngineReason(s, rawError));
    }
}
