using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Platform.Linux;

/// <summary>
/// The headless host has no screen in front of it, so "full screen" is always false. GPU busy is not measured
/// (no portable counter), so it is false too; the battery state is read from sysfs.
/// </summary>
public sealed class LinuxEaseOffSensors : IEaseOffSensors
{
    private readonly string _sys;

    public LinuxEaseOffSensors(string sys = "/sys") => _sys = sys;

    public bool IsFullscreen() => false;

    public bool IsGpuBusy() => false;

    public bool IsOnBattery() => LinuxHardwareProbe.ReadBattery(_sys);
}
