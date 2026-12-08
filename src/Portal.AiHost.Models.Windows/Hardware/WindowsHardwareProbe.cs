using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Platform.Windows.Power;

namespace Portal.AiHost.Platform.Windows.Hardware;

/// <summary>One Vulkan device heap entry from <c>llama-server --list-devices</c> (<c>VK_EXT_memory_budget</c>).</summary>
public sealed record VulkanDeviceProbe(string Name, long TotalBytes, long FreeBytes);

/// <summary>
/// Windows hardware check: RAM (GlobalMemoryStatusEx), GPUs with VRAM and live budget (DXGI + optional Vulkan probe),
/// CPU cores, fixed drives with free space and file system, and battery/AC. Read-only. Never uses WMI AdapterRAM.
/// </summary>
public sealed partial class WindowsHardwareProbe : IHardwareProbe
{
    private readonly Func<CancellationToken, Task<IReadOnlyList<VulkanDeviceProbe>>>? _probeVulkan;
    private volatile IReadOnlyList<VulkanDeviceProbe> _lastVulkan = [];

    public WindowsHardwareProbe(Func<CancellationToken, Task<IReadOnlyList<VulkanDeviceProbe>>>? probeVulkan = null)
    {
        _probeVulkan = probeVulkan;
    }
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

    public async Task<HardwareProfile> ProbeAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<VulkanDeviceProbe> vulkan = [];
        if (_probeVulkan is not null)
        {
            try
            {
                vulkan = await _probeVulkan(ct).ConfigureAwait(false);
                _lastVulkan = vulkan;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                vulkan = _lastVulkan;
            }
        }

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var (total, _) = ReadRam();
            var adapters = ReadGpus();
            var gpus = BuildGpuProfiles(adapters, vulkan);
            var drives = ReadDrives();
            var cores = Environment.ProcessorCount;
            var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
            return new HardwareProfile("windows", arch, cores, total, gpus, drives, Fingerprint(total, cores, arch, gpus));
        }, ct).ConfigureAwait(false);
    }

    internal static List<GpuProfile> BuildGpuProfiles(IReadOnlyList<DxgiAdapter> adapters, IReadOnlyList<VulkanDeviceProbe> vulkan)
    {
        var gpus = new List<GpuProfile>(adapters.Count);
        foreach (var a in adapters)
        {
            var vendor = Dxgi.VendorName(a.VendorId);
            var integrated = IsIntegratedAdapter(a.Name, vendor, a.DedicatedVideoMemory, a.SharedSystemMemory);
            var match = MatchVulkanDevice(a.Name, adapters.Count, vulkan);
            var vulkanTotal = match?.TotalBytes ?? 0;
            var vulkanFree = match?.FreeBytes ?? 0;
            var dedicated = a.DedicatedVideoMemory;
            // If DXGI reported an unusually small dedicated size (<= 4 GiB) while Vulkan reports a much larger
            // device-local/UMA heap, keep the real DXGI dedicated figure in VramBytes unless DXGI was 0, and
            // surface the Vulkan heap in VulkanVramBytes / VulkanFreeBytes and VramBudgetBytes.
            if (dedicated <= 0 && vulkanTotal > 0)
            {
                dedicated = vulkanTotal;
            }

            var budget = a.BudgetBytes > 0 ? a.BudgetBytes : vulkanFree;
            if (integrated && vulkanFree > budget)
            {
                budget = vulkanFree;
            }

            gpus.Add(new GpuProfile(
                a.Name, vendor, $"0x{a.Luid:x16}", a.Driver, dedicated, budget, a.SharedSystemMemory, integrated,
                vulkanTotal, vulkanFree));
        }

        return gpus;
    }

    private static VulkanDeviceProbe? MatchVulkanDevice(string dxgiName, int adapterCount, IReadOnlyList<VulkanDeviceProbe> vulkan)
    {
        if (vulkan.Count == 0)
        {
            return null;
        }

        var exact = vulkan.FirstOrDefault(v => string.Equals(v.Name.Trim(), dxgiName.Trim(), StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        var contains = vulkan.FirstOrDefault(v =>
            v.Name.Contains(dxgiName, StringComparison.OrdinalIgnoreCase)
            || dxgiName.Contains(v.Name, StringComparison.OrdinalIgnoreCase));
        if (contains is not null)
        {
            return contains;
        }

        return adapterCount == 1 && vulkan.Count == 1 ? vulkan[0] : null;
    }

    public MemorySnapshot GetMemory()
    {
        var (total, available) = ReadRam();
        var adapters = ReadGpus();
        var vulkan = _lastVulkan;
        // 0 means unknown (the planner then assumes a conservative share). DXGI CurrentUsage only covers this
        // process, so the planner also subtracts what the host's own engines hold (CommittedMemory).
        var free = adapters.Select(a =>
        {
            var dxgiFree = a.BudgetBytes > 0 ? Math.Max(1, a.BudgetBytes - a.CurrentUsageBytes) : 0;
            var vk = MatchVulkanDevice(a.Name, adapters.Count, vulkan);
            var vkFree = vk is { FreeBytes: > 0 } ? vk.FreeBytes : 0;
            return Math.Max(dxgiFree, vkFree);
        }).ToArray();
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
