using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Platform.Windows.Power;

namespace Portal.AiHost.Platform.Windows.Hardware;

/// <summary>
/// Windows hardware check: RAM (GlobalMemoryStatusEx), GPUs with VRAM and live budget (DXGI), CPU cores,
/// fixed drives with free space and file system, and battery/AC. Read-only.
/// </summary>
public sealed partial class WindowsHardwareProbe : IHardwareProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    public bool IsOnBattery => PowerStatus.IsOnBattery();

    public Task<HardwareProfile> ProbeAsync(CancellationToken ct) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        var (total, _) = ReadRam();
        var gpus = ReadGpus().Select(a =>
        {
            var vendor = Dxgi.VendorName(a.VendorId);
            var integrated = IsIntegratedAdapter(a.Name, vendor, a.DedicatedVideoMemory, a.SharedSystemMemory);
            return new GpuProfile(
                a.Name, vendor, $"0x{a.Luid:x16}", a.Driver, a.DedicatedVideoMemory, a.BudgetBytes, a.SharedSystemMemory, integrated);
        }).ToList();
        var drives = ReadDrives();
        var cores = Environment.ProcessorCount;
        var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        return new HardwareProfile("windows", arch, cores, total, gpus, drives, Fingerprint(total, cores, arch, gpus));
    }, ct);

    public MemorySnapshot GetMemory()
    {
        var (total, available) = ReadRam();
        // 0 means unknown (the planner then assumes a conservative share). DXGI CurrentUsage only covers this
        // process, so the planner also subtracts what the host's own engines hold (CommittedMemory).
        var free = ReadGpus().Select(a => a.BudgetBytes > 0 ? Math.Max(1, a.BudgetBytes - a.CurrentUsageBytes) : 0).ToArray();
        return new MemorySnapshot(total, available, free);
    }

    /// <summary>
    /// Stable across restarts, changes when RAM, the GPU set, VRAM or the driver change. RAM is rounded to whole
    /// GB so small firmware reservations do not flip it.
    /// </summary>
    public static string Fingerprint(long ramBytes, int cores, string arch, IEnumerable<GpuProfile> gpus)
    {
        var sb = new StringBuilder();
        sb.Append(Math.Round(ramBytes / (double)(1L << 30))).Append('|').Append(cores).Append('|').Append(arch);
        foreach (var g in gpus.OrderBy(g => g.Name, StringComparer.Ordinal).ThenBy(g => g.VramBytes))
        {
            sb.Append('|').Append(g.Name).Append(';').Append(g.Vendor).Append(';').Append(g.VramBytes >> 20).Append(';').Append(g.Driver);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    private static (long Total, long Available) ReadRam()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? ((long)status.TotalPhys, (long)status.AvailPhys) : (0, 0);
    }

    /// <summary>
    /// Identifies integrated / unified-memory GPUs on Windows (e.g. AMD Ryzen AI Max Radeon 8060S, Radeon 780M/890M,
    /// Intel Iris/UHD/Arc integrated graphics, Qualcomm Adreno, or any adapter with small dedicated VRAM and large
    /// shared system memory).
    /// </summary>
    internal static bool IsIntegratedAdapter(string name, string vendor, long dedicatedBytes, long sharedBytes)
    {
        if (vendor.Equals("apple", StringComparison.OrdinalIgnoreCase)
            || vendor.Equals("qualcomm", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (sharedBytes >= 4L << 30 && dedicatedBytes <= 2L << 30)
        {
            return true;
        }

        if (vendor.Equals("amd", StringComparison.OrdinalIgnoreCase))
        {
            if (name.Contains("8060S", StringComparison.OrdinalIgnoreCase)
                || name.Contains("8050S", StringComparison.OrdinalIgnoreCase)
                || name.Contains("8040S", StringComparison.OrdinalIgnoreCase)
                || name.Contains("890M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("880M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("780M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("760M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("740M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("680M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("660M", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase)
                || name.Equals("AMD Radeon Graphics", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (vendor.Equals("intel", StringComparison.OrdinalIgnoreCase))
        {
            if (name.Contains("UHD", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Iris", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Arc(TM) Graphics", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Arc Graphics", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // Hardware adapters with real dedicated memory first; the same order is used by ProbeAsync and GetMemory.
    private static List<DxgiAdapter> ReadGpus() =>
        Dxgi.EnumerateHardwareAdapters()
            .Where(a => a.VendorId != 0x1414)
            .GroupBy(a => a.Luid)
            .Select(g => g.First())
            .OrderByDescending(a => a.DedicatedVideoMemory)
            .ThenBy(a => a.Luid)
            .ToList();

    private static List<DriveProfile> ReadDrives()
    {
        var list = new List<DriveProfile>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable)
                {
                    list.Add(new DriveProfile(d.RootDirectory.FullName, d.DriveFormat, d.AvailableFreeSpace));
                }
            }
            catch (IOException)
            {
                // Drive went away while listing.
            }
            catch (UnauthorizedAccessException)
            {
                // Not readable by this user; skip.
            }
        }

        return list;
    }
}
