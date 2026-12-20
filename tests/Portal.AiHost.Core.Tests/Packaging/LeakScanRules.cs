using System;

namespace Portal.AiHost.Core.Tests.Packaging;

/// <summary>
/// Matching rules shared by the package leak scan.
/// Rule: cloud provider ids are product features. The app offers a cloud provider whose id is a fixed
/// lowercase literal (and whose constant is the same word in Pascal case), so those two exact tokens may
/// appear in the shipped binaries. They are accepted only when the token stands alone: the characters on
/// both sides must be non-printable (string-heap or user-string-heap delimiters, or the start/end of the data).
/// Anything else that contains the word is still a leak: paths, comments, text or JSON values, build
/// metadata, assembly attributes and symbol-file path fragments all put printable characters next to it.
/// No other word is allow-listed.
/// </summary>
internal static class LeakScanRules
{
    // Built from fragments so this file carries no banned literal itself.
    internal static readonly string ProviderIdNeedle = "anthr" + "opic";

    private static readonly string[] AllowedStandaloneTokens = [ProviderIdNeedle, "Anthr" + "opic"];

    internal static bool ContainsLeak(string haystack, string needle)
    {
        if (string.IsNullOrEmpty(needle))
        {
            return false;
        }

        if (!needle.Equals(ProviderIdNeedle, StringComparison.OrdinalIgnoreCase))
        {
            return haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
        }

        var start = 0;
        while (true)
        {
            var i = haystack.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
            if (i < 0)
            {
                return false;
            }

            if (!IsAllowedStandaloneToken(haystack, i, needle.Length))
            {
                return true;
            }

            start = i + needle.Length;
        }
    }

    private static bool IsAllowedStandaloneToken(string s, int index, int length)
    {
        var token = s.Substring(index, length);
        var exact = false;
        foreach (var allowed in AllowedStandaloneTokens)
        {
            if (string.Equals(token, allowed, StringComparison.Ordinal))
            {
                exact = true;
                break;
            }
        }

        return exact && !IsPrintableAscii(s, index - 1) && !IsPrintableAscii(s, index + length);
    }

    private static bool IsPrintableAscii(string s, int i) =>
        i >= 0 && i < s.Length && s[i] >= 0x20 && s[i] <= 0x7E;
}
