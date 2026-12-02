using System.ComponentModel;

namespace Portal.AiHost.Core.Abstractions;

/// <summary>Windows Smart App Control policy state (HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy\VerifiedAndReputablePolicyState).</summary>
public enum SmartAppControlState
{
    /// <summary>The policy key or value could not be read, or held an unrecognised value.</summary>
    Unknown = 0,

    /// <summary>Smart App Control is turned off (registry value 0).</summary>
    Off = 1,

    /// <summary>Smart App Control is on and enforcing (registry value 1): unsigned downloaded binaries may be blocked.</summary>
    Enforced = 2,

    /// <summary>Smart App Control is in evaluation mode (registry value 2).</summary>
    Evaluation = 3,
}

/// <summary>Reads the Windows Smart App Control policy state. Injectable so tests can simulate every state.</summary>
public interface ISmartAppControlProbe
{
    SmartAppControlState GetState();
}

/// <summary>
/// Pure classification and recovery guidance for Windows Smart App Control blocks on downloaded unsigned engines and helpers.
/// </summary>
public static class SmartAppControlPolicy
{
    public const string RegistryKeyPath = @"SYSTEM\CurrentControlSet\Control\CI\Policy";
    public const string RegistryValueName = "VerifiedAndReputablePolicyState";

    /// <summary>ERROR_ACCESS_DISABLED_BY_POLICY (0x4EC): Windows policy or Smart App Control blocked the executable.</summary>
    public const int ErrorAccessDisabledByPolicy = 1260;

    /// <summary>ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION (0x11C7): Application Control policy blocked the file.</summary>
    public const int ErrorSystemIntegrityPolicyViolation = 4551;

    /// <summary>ERROR_INVALID_IMAGE_HASH (0x241): Windows could not verify the digital signature for the file.</summary>
    public const int ErrorInvalidImageHash = 577;

    /// <summary>ERROR_ACCESS_DENIED (0x5): Returned in some configurations when Smart App Control denies execution.</summary>
    public const int ErrorAccessDenied = 5;

    /// <summary>STATUS_INVALID_IMAGE_HASH (0xC0000428): Process exited because a required unsigned DLL was blocked.</summary>
    public const int StatusInvalidImageHash = unchecked((int)0xC0000428);

    /// <summary>STATUS_SYSTEM_INTEGRITY_POLICY_VIOLATION (0xC0E90002): Application Control policy blocked a loaded image.</summary>
    public const int StatusSystemIntegrityPolicyViolation = unchecked((int)0xC0E90002);

    /// <summary>Short status reason for tooltips and skipped-backend explanations.</summary>
    public const string ShortBlockedReason = "Blocked by Windows Smart App Control.";

    /// <summary>Maps a raw registry value from <c>VerifiedAndReputablePolicyState</c> to a <see cref="SmartAppControlState"/>.</summary>
    public static SmartAppControlState ParseRegistryValue(object? rawValue)
    {
        if (rawValue is null)
        {
            return SmartAppControlState.Unknown;
        }

        long numeric;
        try
        {
            numeric = rawValue switch
            {
                int i => i,
                uint u => u,
                long l => l,
                byte b => b,
                short s => s,
                _ => -1,
            };
        }
        catch (OverflowException)
        {
            return SmartAppControlState.Unknown;
        }

        return numeric switch
        {
            0 => SmartAppControlState.Off,
            1 => SmartAppControlState.Enforced,
            2 => SmartAppControlState.Evaluation,
            _ => SmartAppControlState.Unknown,
        };
    }

    /// <summary>True when <paramref name="exception"/> (or an inner exception) carries a Windows Application Control / Smart App Control error code.</summary>
    public static bool IsBlockedByPolicyError(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is Win32Exception w32 && IsPolicyNativeError(w32.NativeErrorCode))
            {
                return true;
            }

            var lowWord = current.HResult & 0xFFFF;
            if ((current.HResult & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) && IsPolicyNativeError(lowWord))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when a child process exit code indicates Windows Application Control / Smart App Control blocked an image or DLL.</summary>
    public static bool IsBlockedByPolicyExitCode(int exitCode) =>
        exitCode is StatusInvalidImageHash or StatusSystemIntegrityPolicyViolation
            or ErrorSystemIntegrityPolicyViolation or ErrorAccessDisabledByPolicy;

    /// <summary>
    /// Decides whether a launch failure or early exit was caused by Windows Smart App Control.
    /// Explicit policy error/exit codes always match; generic Access Denied matches only when Smart App Control is enforced.
    /// </summary>
    public static bool IsBlockedByWindows(Exception? exception, int? exitCode, SmartAppControlState policyState)
    {
        if (IsBlockedByPolicyError(exception))
        {
            return true;
        }

        if (exitCode is { } code && IsBlockedByPolicyExitCode(code))
        {
            return true;
        }

        if (policyState == SmartAppControlState.Enforced && HasAccessDenied(exception))
        {
            return true;
        }

        return false;
    }

    /// <summary>Plain-language recovery guidance for a blocked engine or helper.</summary>
    public static string BlockedByWindowsGuidance(string engineOrHelperName, bool hasFallback)
    {
        var name = string.IsNullOrWhiteSpace(engineOrHelperName) ? "The engine" : engineOrHelperName;
        return hasFallback
            ? $"{name} was blocked by Windows Smart App Control. Downloaded unsigned engine files cannot run while Smart App Control is on, so Portal AI Host will use the built-in signed engine instead. You can keep using the built-in engine, or review Smart App Control in Windows Security."
            : $"{name} was blocked by Windows Smart App Control. Reinstall Portal AI Host from the Microsoft Store to restore signed engine files, or check Windows Security > App & browser control > Smart App Control.";
    }

    private static bool IsPolicyNativeError(int code) =>
        code is ErrorAccessDisabledByPolicy or ErrorSystemIntegrityPolicyViolation or ErrorInvalidImageHash;

    private static bool HasAccessDenied(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is Win32Exception { NativeErrorCode: ErrorAccessDenied })
            {
                return true;
            }
        }

        return false;
    }
}
