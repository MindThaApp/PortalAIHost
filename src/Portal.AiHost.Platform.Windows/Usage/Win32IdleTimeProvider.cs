using System.Runtime.InteropServices;
using Portal.AiHost.Core.Overnight;

namespace Portal.AiHost.Platform.Windows.Usage;

/// <summary>
/// Time since the last keyboard or mouse input in this session (GetLastInputInfo). A read-only query: it never sends or
/// simulates input.
/// </summary>
public sealed partial class Win32IdleTimeProvider : IIdleTimeProvider
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint CbSize;
        public uint DwTime;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInputInfo info);

    public TimeSpan GetIdleTime()
    {
        var info = new LastInputInfo { CbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero; // no reading: never count the user as away
        }

        return TimeSpan.FromMilliseconds(IdleMilliseconds((uint)Environment.TickCount, info.DwTime));
    }

    /// <summary>Milliseconds between two 32-bit tick counts, correct across the 49.7-day wraparound.</summary>
    internal static uint IdleMilliseconds(uint nowTicks, uint lastInputTicks) => unchecked(nowTicks - lastInputTicks);
}
