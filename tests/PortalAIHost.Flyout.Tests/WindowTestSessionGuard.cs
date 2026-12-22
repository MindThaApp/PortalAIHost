using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace PortalAIHost.Flyout.Tests;

internal static class WindowTestSessionGuard
{
    public const string SkipReason = "opens windows: run in the isolated test session";
    public const string TestAccountName = "SpTest";
    public const string OwnerAwayFlagFileName = "owner-away.flag";

    public static string? SkipReasonIfBlocked(
        int currentSessionId,
        uint activeConsoleSessionId,
        string? currentUserName,
        bool ownerAwayFlagExists)
    {
        if (ownerAwayFlagExists)
        {
            return null;
        }

        var inConsoleSession = currentSessionId >= 0 && (uint)currentSessionId == activeConsoleSessionId;
        var isTestAccount = string.Equals(
            StripDomain(currentUserName),
            TestAccountName,
            StringComparison.OrdinalIgnoreCase);

        return inConsoleSession || !isTestAccount ? SkipReason : null;
    }

    public static string? EvaluateCurrentProcess(string? baseDirectory = null)
    {
        var currentSessionId = Process.GetCurrentProcess().SessionId;
        var activeConsoleSessionId = OperatingSystem.IsWindows() ? WTSGetActiveConsoleSessionId() : uint.MaxValue;
        var currentUserName = GetCurrentUserName();
        var ownerAwayFlagExists = OwnerAwayFlagExists(baseDirectory ?? AppContext.BaseDirectory);
        return SkipReasonIfBlocked(currentSessionId, activeConsoleSessionId, currentUserName, ownerAwayFlagExists);
    }

    public static void SkipIfBlocked()
    {
        if (EvaluateCurrentProcess() is { } reason)
        {
            Xunit.Assert.Skip(reason);
        }
    }

    public static bool OwnerAwayFlagExists(string startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory))
        {
            return false;
        }

        var dir = new DirectoryInfo(startDirectory);
        while (dir is not null)
        {
            var docs = Path.Combine(dir.FullName, "docs");
            if (Directory.Exists(docs))
            {
                try
                {
                    if (Directory.EnumerateFiles(docs, OwnerAwayFlagFileName, SearchOption.AllDirectories).Any())
                    {
                        return true;
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            dir = dir.Parent;
        }

        return false;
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
