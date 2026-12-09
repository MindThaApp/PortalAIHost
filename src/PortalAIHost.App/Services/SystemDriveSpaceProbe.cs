namespace PortalAIHost.App.Services;

/// <summary>Snapshot of the Windows system drive's available free space.</summary>
public sealed record SystemDriveSpaceInfo(string DriveRoot, long AvailableFreeBytes);

/// <summary>Probes available free space on the Windows system drive (injectable for tests).</summary>
public interface ISystemDriveSpaceProbe
{
    SystemDriveSpaceInfo? TryGetSystemDriveFreeBytes();
}

/// <summary>Reads <see cref="DriveInfo.AvailableFreeBytes"/> for <c>Path.GetPathRoot(Environment.SystemDirectory)</c>.</summary>
public sealed class WindowsSystemDriveSpaceProbe : ISystemDriveSpaceProbe
{
    public SystemDriveSpaceInfo? TryGetSystemDriveFreeBytes()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            var drive = new DriveInfo(root);
            if (!drive.IsReady)
            {
                return null;
            }

            return new SystemDriveSpaceInfo(root, drive.AvailableFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>Evaluates whether loading a large Vulkan UMA model risks Windows pagefile commit expansion on a low-space system drive.</summary>
public static class SystemDrivePagefileWarningPolicy
{
    /// <summary>20 GiB minimum recommended free space on the system drive before loading a large Vulkan UMA model.</summary>
    public const long MinimumSystemDriveFreeBytes = 20L * 1024 * 1024 * 1024;

    public static bool ShouldWarn(
        bool isUnifiedMemory,
        bool isCpuOnly,
        long osRamBytes,
        long modelSizeBytes,
        SystemDriveSpaceInfo? systemDrive)
    {
        if (!isUnifiedMemory || isCpuOnly || osRamBytes <= 0 || modelSizeBytes <= 0 || systemDrive is null)
        {
            return false;
        }

        // Large Vulkan UMA loads charge DEVICE_LOCAL allocations to process commit; when model size exceeds OS RAM,
        // Windows expands the pagefile on the system drive.
        return modelSizeBytes > osRamBytes && systemDrive.AvailableFreeBytes < MinimumSystemDriveFreeBytes;
    }
}
