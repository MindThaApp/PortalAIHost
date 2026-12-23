using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Platform.Windows.Power;

namespace Portal.AiHost.Platform.Windows.Hardware;

/// <summary>One Vulkan device heap entry from <c>llama-server --list-devices</c> (<c>VK_EXT_memory_budget</c>).</summary>
public sealed record VulkanDeviceProbe(string Name, long TotalBytes, long FreeBytes);

/// <summary>
/// Windows hardware check: RAM (GlobalMemoryStatusEx), GPUs with per-heap VRAM and live budget (Vulkan
/// <c>VK_EXT_memory_budget</c> + DXGI), CPU cores, fixed drives with free space and file system, and battery/AC.
/// Read-only. Never uses WMI AdapterRAM.
/// </summary>
public sealed partial class WindowsHardwareProbe : IHardwareProbe
{
    private readonly Func<CancellationToken, Task<IReadOnlyList<VulkanDeviceProbe>>>? _probeVulkan;
    private readonly Func<CancellationToken, Task<IReadOnlyList<VulkanPhysicalDeviceMemory>>>? _probeVulkanHeaps;
    private volatile IReadOnlyList<VulkanDeviceProbe> _lastVulkan = [];
    private volatile IReadOnlyList<VulkanPhysicalDeviceMemory> _lastVulkanHeaps = [];

    public WindowsHardwareProbe(
        Func<CancellationToken, Task<IReadOnlyList<VulkanDeviceProbe>>>? probeVulkan = null,
        Func<CancellationToken, Task<IReadOnlyList<VulkanPhysicalDeviceMemory>>>? probeVulkanHeaps = null)
    {
        _probeVulkan = probeVulkan;
        _probeVulkanHeaps = probeVulkanHeaps;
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

    /// <summary>
    /// Reads the fast OS/RAM/DXGI hardware stamp without invoking Vulkan or enumerating drives, so a remembered
    /// hardware cache can be validated on startup in ~1–2 ms and invalidated on any GPU, driver, or RAM change.
    /// </summary>
    public static HardwareEnvironmentStamp? ReadEnvironmentStamp()
    {
        try
        {
            var (total, _) = ReadRam();
            if (total <= 0)
            {
                return null;
            }

            var adapters = ReadGpus();
            var cores = Environment.ProcessorCount;
            var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
            return BuildEnvironmentStamp(total, cores, arch, adapters);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    internal static HardwareEnvironmentStamp BuildEnvironmentStamp(
        long ramBytes,
        int cores,
        string arch,
        IReadOnlyList<DxgiAdapter> adapters)
    {
        var gpus = adapters
            .Select(a => new GpuCacheStamp(a.Name, Dxgi.VendorName(a.VendorId), a.DedicatedVideoMemory, a.Driver, a.SharedSystemMemory))
            .OrderBy(g => g.Name, StringComparer.Ordinal)
            .ThenBy(g => g.Vendor, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.VramBytes)
            .ThenBy(g => g.Driver, StringComparer.Ordinal)
            .ThenBy(g => g.SharedMemoryBytes)
            .ToList();
        return new HardwareEnvironmentStamp("windows", arch, cores, ramBytes, gpus);
    }

    public async Task<HardwareProfile> ProbeAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<VulkanPhysicalDeviceMemory> vulkanHeaps = [];
        try
        {
            vulkanHeaps = _probeVulkanHeaps is not null
                ? await _probeVulkanHeaps(ct).ConfigureAwait(false)
                : await Task.Run(VulkanMemoryReader.Probe, ct).ConfigureAwait(false);
            _lastVulkanHeaps = vulkanHeaps;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            vulkanHeaps = _lastVulkanHeaps;
        }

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
            var gpus = BuildGpuProfiles(adapters, vulkan, vulkanHeaps);
            var drives = ReadDrives();
            var cores = Environment.ProcessorCount;
            var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
            return new HardwareProfile("windows", arch, cores, total, gpus, drives, Fingerprint(total, cores, arch, gpus));
        }, ct).ConfigureAwait(false);
    }

    internal static List<GpuProfile> BuildGpuProfiles(
        IReadOnlyList<DxgiAdapter> adapters,
        IReadOnlyList<VulkanDeviceProbe> vulkan) =>
        BuildGpuProfiles(adapters, vulkan, []);

    internal static List<GpuProfile> BuildGpuProfiles(
        IReadOnlyList<DxgiAdapter> adapters,
        IReadOnlyList<VulkanDeviceProbe> legacyListDevices,
        IReadOnlyList<VulkanPhysicalDeviceMemory> vulkanHeaps)
    {
        var gpus = new List<GpuProfile>(adapters.Count);
        foreach (var a in adapters)
        {
            var vendor = Dxgi.VendorName(a.VendorId);
            var vkHeap = MatchVulkanHeap(a, adapters.Count, vulkanHeaps);
            var integrated = IsIntegratedAdapter(a.Name, vendor, a.DedicatedVideoMemory, a.SharedSystemMemory)
                || vkHeap?.IsIntegrated == true;

            var dxgiDedicated = a.DedicatedVideoMemory;
            var dxgiDedicatedFree = a.BudgetBytes > 0 ? Math.Max(0, a.BudgetBytes - a.CurrentUsageBytes) : 0;
            var dxgiShared = a.SharedSystemMemory;
            var dxgiSharedFree = a.SharedBudgetBytes > 0 ? Math.Max(0, a.SharedBudgetBytes - a.SharedCurrentUsageBytes) : 0;

            long dedicated;
            long budget;
            long shared;
            long sharedBudget;
            long vulkanTotal;
            long vulkanFree;

            if (vkHeap is not null)
            {
                var vkLocalTotal = vkHeap.DeviceLocalTotalBytes;
                var vkLocalFree = vkHeap.HasMemoryBudgetExtension ? vkHeap.DeviceLocalFreeBytes : 0;
                var vkSharedTotal = integrated ? vkHeap.SharedTotalBytes : 0;
                var vkSharedFree = integrated && vkHeap.HasMemoryBudgetExtension ? vkHeap.SharedFreeBytes : 0;

                // A discrete card has one real amount of memory: DXGI DedicatedVideoMemory. Some Vulkan drivers (AMD with
                // resizable BAR) also flag a large system-memory heap as DEVICE_LOCAL, so summing the heaps made an 8 GiB
                // RX 6600 look like 31.8 GiB. Cap the Vulkan figure by DXGI whenever DXGI reports a full-size value.
                var dxgiIsReliable = !integrated && dxgiDedicated > 0;
                dedicated = dxgiIsReliable
                    ? (vkLocalTotal > 0 ? Math.Min(vkLocalTotal, dxgiDedicated) : dxgiDedicated)
                    : (vkLocalTotal > 0 ? vkLocalTotal : dxgiDedicated);
                // A small integrated GPU (a desktop CPU's 2 GiB graphics) has its own small carve-out; Windows Vulkan lists half
                // the system RAM as device-local on top of it. Only a DXGI value at the old 4 GiB cap means "really bigger".
                if (integrated && dxgiDedicated > 0 && dxgiDedicated < (3L << 30) + (512L << 20))
                {
                    dedicated = dxgiDedicated;
                    vkLocalTotal = dedicated;
                    vkLocalFree = Math.Min(vkLocalFree, dedicated);
                }

                if (dxgiIsReliable && vkLocalTotal > dxgiDedicated)
                if (dxgiIsReliable && vkLocalTotal > dxgiDedicated)
                {
                    vkLocalFree = Math.Min(vkLocalFree, dedicated);
                    vkLocalTotal = dedicated;
                }

                budget = vkLocalFree > 0
                    ? Math.Min(vkLocalFree, dedicated)
                    : (dxgiDedicatedFree > 0 ? dxgiDedicatedFree : dedicated);
                shared = integrated ? (vkSharedTotal > 0 ? vkSharedTotal : dxgiShared) : 0;
                sharedBudget = integrated
                    ? (vkSharedFree > 0 ? vkSharedFree : (dxgiSharedFree > 0 ? dxgiSharedFree : shared))
                    : 0;
                vulkanTotal = vkLocalTotal;
                vulkanFree = vkLocalFree > 0 ? vkLocalFree : budget;
            }
            else
            {
                var match = MatchVulkanDevice(a.Name, adapters.Count, legacyListDevices);
                var legacyTotal = match?.TotalBytes ?? 0;
                var legacyFree = match?.FreeBytes ?? 0;
                // llama-server --list-devices returns a combined sum (DEVICE_LOCAL + shared). Never allow it to
                // override real DXGI dedicated/budget values (> 4 GiB); only bypass legacy 4 GiB DXGI caps.
                var allowLegacyCapBypass = dxgiDedicated <= (4L << 30) && integrated && legacyTotal > (4L << 30);

                dedicated = dxgiDedicated > 0 ? dxgiDedicated : (allowLegacyCapBypass ? legacyTotal : 0);
                budget = allowLegacyCapBypass
                    ? (legacyFree > 0 ? legacyFree : legacyTotal)
                    : (dxgiDedicatedFree > 0 ? dxgiDedicatedFree : (dxgiDedicated > 0 ? dxgiDedicated : legacyFree));
                shared = integrated ? dxgiShared : 0;
                sharedBudget = integrated ? (dxgiSharedFree > 0 ? dxgiSharedFree : shared) : 0;
                vulkanTotal = dxgiDedicated > (4L << 30) ? 0 : legacyTotal;
                vulkanFree = dxgiDedicated > (4L << 30) ? 0 : legacyFree;
            }

            gpus.Add(new GpuProfile(
                a.Name, vendor, $"0x{a.Luid:x16}", a.Driver, dedicated, budget, shared, integrated,
                vulkanTotal, vulkanFree, sharedBudget));
        }

        return gpus;
    }

    private static VulkanPhysicalDeviceMemory? MatchVulkanHeap(
        DxgiAdapter adapter,
        int adapterCount,
        IReadOnlyList<VulkanPhysicalDeviceMemory> vulkanHeaps)
    {
        if (vulkanHeaps.Count == 0)
        {
            return null;
        }

        if (adapter.Luid != 0)
        {
            var byLuid = vulkanHeaps.FirstOrDefault(v => v.Luid == adapter.Luid);
            if (byLuid is not null)
            {
                return byLuid;
            }
        }

        var exact = vulkanHeaps.FirstOrDefault(v => string.Equals(v.Name.Trim(), adapter.Name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        var contains = vulkanHeaps.FirstOrDefault(v =>
            v.Name.Contains(adapter.Name, StringComparison.OrdinalIgnoreCase)
            || adapter.Name.Contains(v.Name, StringComparison.OrdinalIgnoreCase));
        if (contains is not null)
        {
            return contains;
        }

        return adapterCount == 1 && vulkanHeaps.Count == 1 ? vulkanHeaps[0] : null;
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
        var vulkanHeaps = _probeVulkanHeaps is null ? VulkanMemoryReader.Probe() : _lastVulkanHeaps;
        if (vulkanHeaps.Count > 0)
        {
            _lastVulkanHeaps = vulkanHeaps;
        }

        var vulkan = _lastVulkan;
        // 0 means unknown (the planner then assumes a conservative share). Per-heap Vulkan (DEVICE_LOCAL) budget
        // takes precedence over DXGI; legacy --list-devices combined MiB sums never override real DXGI budgets.
        var free = adapters.Select(a =>
        {
            var vkHeap = MatchVulkanHeap(a, adapters.Count, vulkanHeaps);
            if (vkHeap is { HasMemoryBudgetExtension: true, DeviceLocalFreeBytes: > 0 })
            {
                // Same cap as the profile: never report more free memory than the card has (see BuildGpuProfiles).
                return a.DedicatedVideoMemory > 0 && !vkHeap.IsIntegrated
                    ? Math.Min(vkHeap.DeviceLocalFreeBytes, a.DedicatedVideoMemory)
                    : vkHeap.DeviceLocalFreeBytes;
            }

            var dxgiFree = a.BudgetBytes > 0 ? Math.Max(1, a.BudgetBytes - a.CurrentUsageBytes) : 0;
            if (a.DedicatedVideoMemory > (4L << 30) || dxgiFree > 0)
            {
                return dxgiFree;
            }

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
