using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PortalAIHost.Flyout.Tests;

/// <summary>
/// Decides from facts only: window tests run in the test account, outside the console session. No file or variable can override it.
/// </summary>
internal static class WindowTestSessionGuard
{
    public const string SkipReason = "opens windows: run in the isolated test session";
    public const string TestAccountName = "SpTest";

    public static string? SkipReasonIfBlocked(
        int currentSessionId,
        uint activeConsoleSessionId,
        string? currentUserName)
    {
        var inConsoleSession = currentSessionId >= 0 && (uint)currentSessionId == activeConsoleSessionId;
        var isTestAccount = string.Equals(
            StripDomain(currentUserName),
            TestAccountName,
            StringComparison.OrdinalIgnoreCase);

        return inConsoleSession || !isTestAccount ? SkipReason : null;
    }

    public static string? EvaluateCurrentProcess()
    {
        var currentSessionId = Process.GetCurrentProcess().SessionId;
        var activeConsoleSessionId = OperatingSystem.IsWindows() ? WTSGetActiveConsoleSessionId() : uint.MaxValue;
        var currentUserName = GetCurrentUserName();
        return SkipReasonIfBlocked(currentSessionId, activeConsoleSessionId, currentUserName);
    }

    public static void SkipIfBlocked()
    {
        if (EvaluateCurrentProcess() is { } reason)
        {
            Xunit.Assert.Skip(reason);
        }
    }

    internal static string StripDomain(string? account)
    {
        if (string.IsNullOrWhiteSpace(account))
        {
            return string.Empty;
        }

        var idx = account.LastIndexOf('\\');
        return idx >= 0 ? account[(idx + 1)..].Trim() : account.Trim();
    }

    private static string GetCurrentUserName()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Environment.UserName;
        }

        var buffer = new char[256];
        var length = (uint)buffer.Length;
        if (GetUserNameW(buffer, ref length) && length > 1)
        {
            return new string(buffer, 0, (int)length - 1);
        }

        return string.Empty;
    }

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserNameW([Out] char[] lpBuffer, ref uint pcbBuffer);
}
