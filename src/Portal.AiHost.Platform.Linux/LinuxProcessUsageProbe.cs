using System.Globalization;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Platform.Linux;

/// <summary>RAM and CPU time of a child process from <c>/proc/&lt;pid&gt;/statm</c> and <c>stat</c>. VRAM is not read (0).</summary>
public sealed class LinuxProcessUsageProbe : IProcessUsageProbe
{
    private readonly string _proc;
    private readonly long _pageSize;
    private readonly double _ticksPerSecond;

    public LinuxProcessUsageProbe(string proc = "/proc", long pageSize = 4096, double ticksPerSecond = 100)
    {
        _proc = proc;
        _pageSize = pageSize;
        _ticksPerSecond = ticksPerSecond;
    }

    public ProcessUsage? Read(int processId)
    {
        try
        {
            var dir = Path.Combine(_proc, processId.ToString(CultureInfo.InvariantCulture));
            var statm = File.ReadAllText(Path.Combine(dir, "statm")).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var stat = File.ReadAllText(Path.Combine(dir, "stat"));
            var cpu = ParseCpuTicks(stat);
            if (statm.Length < 2 || cpu is null ||
                !long.TryParse(statm[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var residentPages))
            {
                return null;
            }

            return new ProcessUsage(residentPages * _pageSize, 0, TimeSpan.FromSeconds(cpu.Value / _ticksPerSecond));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>utime + stime in clock ticks; the command name in field 2 may hold spaces and parentheses.</summary>
    internal static long? ParseCpuTicks(string stat)
    {
        var close = stat.LastIndexOf(')');
        if (close < 0)
        {
            return null;
        }

        var f = stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // After the name: state is field 3, utime field 14, stime field 15 -> indexes 0, 11, 12 here.
        if (f.Length < 13 || !long.TryParse(f[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out var u) ||
            !long.TryParse(f[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
        {
            return null;
        }

        return u + s;
    }
}
