using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Platform.Linux;

/// <summary>
/// Hardware facts from <c>/proc</c> and <c>/sys</c>, with no helper programs: RAM, CPU cores, GPUs
/// (amdgpu, i915/xe and nvidia expose what is needed under <c>/sys/class/drm</c>), drives and battery state. The roots
/// are parameters so the parsing is tested against fixture trees.
/// </summary>
public sealed class LinuxHardwareProbe : IHardwareProbe
{
    /// <summary>Set to 1 to treat every GPU as sharing system memory (for a box the heuristic cannot tell apart).</summary>
    public const string UnifiedMemoryVariable = "PORTALAIHOST_GPU_UNIFIED";

    private readonly string _proc;
    private readonly string _sys;
    private readonly Func<string, string?> _env;
    private readonly IReadOnlyList<string> _driveRoots;

    public LinuxHardwareProbe(IEnumerable<string>? driveRoots = null, string proc = "/proc", string sys = "/sys",
        Func<string, string?>? env = null)
    {
        _proc = proc;
        _sys = sys;
        _env = env ?? Environment.GetEnvironmentVariable;
        _driveRoots = [.. driveRoots ?? ["/"]];
    }

    public bool IsOnBattery => ReadBattery(_sys);

    public Task<HardwareProfile> ProbeAsync(CancellationToken ct)
    {
        var (total, _) = ReadMemInfo(_proc);
        var cores = Environment.ProcessorCount;
        var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        var forceUnified = _env(UnifiedMemoryVariable) == "1";
        var gpus = ReadGpus(_sys, forceUnified);
        var drives = new List<DriveProfile>();
        foreach (var root in _driveRoots)
        {
            try
            {
                var d = new DriveInfo(root);
                drives.Add(new DriveProfile(root, d.DriveFormat, d.AvailableFreeSpace));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
            }
        }

        return Task.FromResult(new HardwareProfile("linux", arch, cores, total, gpus, drives, Fingerprint(total, cores, arch, gpus)));
    }

    public MemorySnapshot GetMemory()
    {
        var (total, available) = ReadMemInfo(_proc);
        var free = ReadGpus(_sys, _env(UnifiedMemoryVariable) == "1")
            .Select(g => Math.Max(0, g.VramBudgetBytes)).ToArray();
        return new MemorySnapshot(total, available, free);
    }

    /// <summary>Total and available RAM from <c>meminfo</c> (kB values); (0, 0) when unreadable.</summary>
    public static (long Total, long Available) ReadMemInfo(string proc)
    {
        long total = 0, available = 0, free = 0;
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(proc, "meminfo")))
            {
                if (TryKb(line, "MemTotal:", out var t))
                {
                    total = t;
                }
                else if (TryKb(line, "MemAvailable:", out var a))
                {
                    available = a;
                }
                else if (TryKb(line, "MemFree:", out var f))
                {
                    free = f;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, 0);
        }

        return (total, available > 0 ? available : free);
    }

    private static bool TryKb(string line, string key, out long bytes)
    {
        bytes = 0;
        if (!line.StartsWith(key, StringComparison.Ordinal))
        {
            return false;
        }

        var f = line[key.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (f.Length == 0 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb))
        {
            return false;
        }

        bytes = kb * 1024;
        return true;
    }

    public static IReadOnlyList<GpuProfile> ReadGpus(string sys, bool forceUnified)
    {
        var result = new List<GpuProfile>();
        var drm = Path.Combine(sys, "class", "drm");
        if (!Directory.Exists(drm))
        {
            return result;
        }

        foreach (var card in Directory.EnumerateDirectories(drm, "card*").OrderBy(d => d, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(card);
            if (name.Contains('-', StringComparison.Ordinal))
            {
                continue; // card0-HDMI-A-1 and similar are connectors, not devices.
            }

            var dev = Path.Combine(card, "device");
            var vendorId = ReadHex(Path.Combine(dev, "vendor"));
            if (vendorId == 0)
            {
                continue;
            }

            var vendor = VendorName(vendorId);
            var deviceId = ReadHex(Path.Combine(dev, "device"));
            var vramTotal = ReadLong(Path.Combine(dev, "mem_info_vram_total"));
            var vramUsed = ReadLong(Path.Combine(dev, "mem_info_vram_used"));
            var gttTotal = ReadLong(Path.Combine(dev, "mem_info_gtt_total"));
            var gttUsed = ReadLong(Path.Combine(dev, "mem_info_gtt_used"));
            var integrated = forceUnified || IsIntegrated(vendor, dev, vramTotal);
            var driver = ReadDriver(dev);
            var label = ReadText(Path.Combine(dev, "product_name")) ?? $"{vendor} GPU {deviceId:x4}";
            var free = vramTotal > 0 ? Math.Max(0, vramTotal - vramUsed) : 0;
            var sharedFree = gttTotal > 0 ? Math.Max(0, gttTotal - gttUsed) : 0;
            result.Add(new GpuProfile(label, vendor, $"pci:{ReadPciSlot(dev)}", driver, vramTotal, free,
                SharedMemoryBytes: integrated ? gttTotal : 0, IsIntegrated: integrated, SharedBudgetBytes: integrated ? sharedFree : 0));
        }

        return result;
    }

    /// <summary>
    /// A GPU that shares system memory: forced by the variable, an AMD card without a dedicated-memory vendor entry (APUs
    /// such as the Ryzen AI Max line), or an Intel card without local memory. Needs a check on real hardware.
    /// </summary>
    internal static bool IsIntegrated(string vendor, string deviceDir, long vramTotal)
    {
        if (vendor == "amd")
        {
            var memVendor = ReadText(Path.Combine(deviceDir, "mem_info_vram_vendor"));
            return memVendor is null || memVendor.Equals("unknown", StringComparison.OrdinalIgnoreCase);
        }

        return vendor == "intel" && vramTotal == 0;
    }

    public static string VendorName(uint vendorId) => vendorId switch
    {
        0x1002 or 0x1022 => "amd",
        0x10DE => "nvidia",
        0x8086 => "intel",
        0x5143 => "qualcomm",
        _ => $"0x{vendorId:x4}",
    };

    /// <summary>True when every battery reports "Discharging" and no mains supply is online.</summary>
    public static bool ReadBattery(string sys)
    {
        var supply = Path.Combine(sys, "class", "power_supply");
        if (!Directory.Exists(supply))
        {
            return false;
        }

        var discharging = false;
        foreach (var dir in Directory.EnumerateDirectories(supply))
        {
            var type = ReadText(Path.Combine(dir, "type"));
            if (string.Equals(type, "Mains", StringComparison.OrdinalIgnoreCase) && ReadText(Path.Combine(dir, "online")) == "1")
            {
                return false;
            }

            if (string.Equals(type, "Battery", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(ReadText(Path.Combine(dir, "status")), "Discharging", StringComparison.OrdinalIgnoreCase))
            {
                discharging = true;
            }
        }

        return discharging;
    }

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

    private static string ReadDriver(string deviceDir)
    {
        try
        {
            var link = new FileInfo(Path.Combine(deviceDir, "driver")).LinkTarget;
            return link is null ? "unknown" : Path.GetFileName(link.TrimEnd('/'));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "unknown";
        }
    }

    private static string ReadPciSlot(string deviceDir)
    {
        var uevent = Path.Combine(deviceDir, "uevent");
        try
        {
            foreach (var line in File.ReadLines(uevent))
            {
                if (line.StartsWith("PCI_SLOT_NAME=", StringComparison.Ordinal))
                {
                    return line["PCI_SLOT_NAME=".Length..].Trim();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return Path.GetFileName(Path.GetDirectoryName(deviceDir + "/") ?? "") ?? "0";
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long ReadLong(string path) =>
        long.TryParse(ReadText(path), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static uint ReadHex(string path)
    {
        var t = ReadText(path);
        if (t is null)
        {
            return 0;
        }

        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            t = t[2..];
        }

        return uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }
}
