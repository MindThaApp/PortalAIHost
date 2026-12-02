using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Platform.Windows.Security;

/// <summary>
/// Reads the Windows Smart App Control policy state from
/// <c>HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy\VerifiedAndReputablePolicyState</c>.
/// Accepts an optional registry reader delegate so unit tests can simulate every state without touching the system registry.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSmartAppControlProbe : ISmartAppControlProbe
{
    private readonly Func<string, string, object?> _readValue;

    public WindowsSmartAppControlProbe()
        : this(ReadLocalMachineValue)
    {
    }

    public WindowsSmartAppControlProbe(Func<string, string, object?> readRegistryValue)
    {
        _readValue = readRegistryValue ?? throw new ArgumentNullException(nameof(readRegistryValue));
    }

    public SmartAppControlState GetState()
    {
        try
        {
            var raw = _readValue(SmartAppControlPolicy.RegistryKeyPath, SmartAppControlPolicy.RegistryValueName);
            return SmartAppControlPolicy.ParseRegistryValue(raw);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return SmartAppControlState.Unknown;
        }
    }

    private static object? ReadLocalMachineValue(string subKeyPath, string valueName)
    {
        using var key = Registry.LocalMachine.OpenSubKey(subKeyPath, writable: false);
        return key?.GetValue(valueName);
    }
}
