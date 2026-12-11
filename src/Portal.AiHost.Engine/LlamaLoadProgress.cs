using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Portal.AiHost.Engine;

/// <summary>
/// Reads Windows process I/O transfer counters (<c>GetProcessIoCounters</c>) to track model file read bytes
/// during engine startup without touching or locking any model files.
/// </summary>
internal static partial class ProcessIoCounters
{
    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS lpIoCounters);

    public static long? TryReadBytes(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            if (process.HasExited)
            {
                return null;
            }

            return GetProcessIoCounters(process.Handle, out var counters)
                ? checked((long)counters.ReadTransferCount)
                : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or OverflowException)
        {
            return null;
        }
    }
}

/// <summary>Parses load-progress indicators (layers offloaded, percent, or bytes) from llama-server stderr lines.</summary>
public static partial class LlamaLoadProgressParser
{
    [GeneratedRegex(@"offloaded\s+(?<done>\d+)\s*/\s*(?<total>\d+)\s+layers", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OffloadedLayersRegex();

    [GeneratedRegex(@"progress\s*[:=]?\s*(?<pct>\d{1,3}(?:\.\d+)?)\s*%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PercentProgressRegex();

    [GeneratedRegex(@"(?<done>\d+(?:\.\d+)?)\s*/\s*(?<total>\d+(?:\.\d+)?)\s*(?<unit>GiB|GB|MiB|MB)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BytesRatioRegex();

    public static bool TryParseProgress(string? line, long totalBytes, out double fraction, out long parsedBytesRead)
    {
        fraction = 0;
        parsedBytesRead = 0;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var byteMatch = BytesRatioRegex().Match(line);
        if (byteMatch.Success
            && double.TryParse(byteMatch.Groups["done"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var doneVal)
            && double.TryParse(byteMatch.Groups["total"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var totalVal)
            && totalVal > 0)
        {
            var scale = byteMatch.Groups["unit"].Value.ToUpperInvariant() switch
            {
                "GIB" => 1024d * 1024 * 1024,
                "GB" => 1_000_000_000d,
                "MIB" => 1024d * 1024,
                _ => 1_000_000d,
            };
            fraction = Math.Clamp(doneVal / totalVal, 0, 0.99);
            parsedBytesRead = totalBytes > 0
                ? Math.Clamp((long)(fraction * totalBytes), 0, totalBytes)
                : (long)(doneVal * scale);
            return true;
        }

        var layersMatch = OffloadedLayersRegex().Match(line);
        if (layersMatch.Success
            && int.TryParse(layersMatch.Groups["done"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var doneLayers)
            && int.TryParse(layersMatch.Groups["total"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var totalLayers)
            && totalLayers > 0)
        {
            fraction = Math.Clamp((double)doneLayers / totalLayers, 0, 0.99);
            parsedBytesRead = totalBytes > 0 ? Math.Clamp((long)(fraction * totalBytes), 0, totalBytes) : 0;
            return true;
        }

        var pctMatch = PercentProgressRegex().Match(line);
        if (pctMatch.Success
            && double.TryParse(pctMatch.Groups["pct"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
        {
            fraction = Math.Clamp(pct / 100.0, 0, 0.99);
            parsedBytesRead = totalBytes > 0 ? Math.Clamp((long)(fraction * totalBytes), 0, totalBytes) : 0;
            return true;
        }

        return false;
    }
}
