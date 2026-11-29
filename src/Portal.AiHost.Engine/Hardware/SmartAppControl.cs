using Microsoft.Win32;

namespace Portal.AiHost.Engine.Hardware;

/// <summary>Windows Smart App Control state (docs/hardware-backends-and-upscaling.md 2.5).</summary>
public enum SmartAppControlState
{
    /// <summary>Not readable: not Windows, an older Windows, or the key is missing. Treated as "not blocking".</summary>
    Unknown,
    Off,

    /// <summary>Learning mode: Windows watches but does not block yet.</summary>
    Evaluation,

    /// <summary>On: unsigned downloaded programs and DLLs may be blocked.</summary>
    On,
}

/// <summary>Reads Smart App Control and recognises the load failures it causes. Never throws.</summary>
public static class SmartAppControl
{
    private const string PolicyKey = @"SYSTEM\CurrentControlSet\Control\CI\Policy";
    private const string ValueName = "VerifiedAndReputablePolicyState";

    /// <summary>Win32 ERROR_ACCESS_DISABLED_BY_POLICY, as returned when a blocked program or DLL is loaded.</summary>
    public const int ErrorAccessDisabledByPolicy = 1260;

    /// <summary>HRESULT form of the same error (0x800704EC); the code-integrity block (0xC0E90002) is below.</summary>
    public const int HResultAccessDisabledByPolicy = unchecked((int)0x800704EC);

    public const int NtStatusCodeIntegrityBlock = unchecked((int)0xC0E90002);

    public static SmartAppControlState Parse(object? registryValue) => registryValue switch
    {
        int v => FromNumber(v),
        long v when v is >= int.MinValue and <= int.MaxValue => FromNumber((int)v),
        _ => SmartAppControlState.Unknown,
    };

    private static SmartAppControlState FromNumber(int v) => v switch
    {
        0 => SmartAppControlState.Off,
        1 => SmartAppControlState.On,
        2 => SmartAppControlState.Evaluation,
        _ => SmartAppControlState.Unknown,
    };

    /// <summary>Reads the live state. <paramref name="read"/> is for tests; the default reads the registry.</summary>
    public static SmartAppControlState Read(Func<object?>? read = null)
    {
        try
        {
            return Parse(read != null ? read() : ReadRegistry());
        }
        catch (Exception)
        {
            return SmartAppControlState.Unknown;
        }
    }

    private static object? ReadRegistry()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Registry.LocalMachine.OpenSubKey(PolicyKey, writable: false);
        return key?.GetValue(ValueName);
    }

    /// <summary>True when a process exit code or error number is the "blocked by policy" family.</summary>
    public static bool IsBlockedCode(int code) =>
        code is ErrorAccessDisabledByPolicy or HResultAccessDisabledByPolicy or NtStatusCodeIntegrityBlock;

    /// <summary>True when an engine's error output reads like Windows refusing to load unsigned code.</summary>
    public static bool LooksBlocked(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return text.Contains("blocked by", StringComparison.OrdinalIgnoreCase) && text.Contains("policy", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Smart App Control", StringComparison.OrdinalIgnoreCase)
            || text.Contains("application control policy", StringComparison.OrdinalIgnoreCase)
            || text.Contains("0xC0E90002", StringComparison.OrdinalIgnoreCase)
            || text.Contains("0x800704EC", StringComparison.OrdinalIgnoreCase);
    }
}
