namespace PortalAIHost.Models;

public enum PortalErrorCode
{
    FileNotFound,
    FileInUse,
    AccessDenied,
    DiskFull,
    SettingsCorrupted,
    GpuFallback,
    HostPortInUse,
    HostVramExceeded,
}
