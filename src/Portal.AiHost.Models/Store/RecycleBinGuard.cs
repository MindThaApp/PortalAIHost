using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Portal.AiHost.Core.Store;

/// <summary>Why a file may not go to the Recycle Bin. <see cref="None"/> means it may.</summary>
public enum RecycleBinRefusal
{
    None,

    /// <summary>The file's real volume has no Recycle Bin (network, removable or card drive, or the bin cannot be queried).</summary>
    NoRecycleBin,

    /// <summary>The drive letter is a <c>subst</c> of a folder; the shell would delete at once.</summary>
    SubstDrive,

    /// <summary>The file is on a volume mounted into a folder, which has no Recycle Bin of its own.</summary>
    MountedVolume,

    /// <summary>A folder on the way is a link or junction to another drive.</summary>
    LinkedElsewhere,

    /// <summary>The Recycle Bin of the volume is set to remove files at once, by the user or by a policy.</summary>
    DeletesAtOnce,

    /// <summary>The file is larger than the Recycle Bin of its volume can hold.</summary>
    TooLargeForBin,

    /// <summary>The Recycle Bin has less free room than the files need; Windows would purge older items for good.</summary>
    NotEnoughRoom,

    /// <summary>The volume or its Recycle Bin settings could not be read.</summary>
    Unreadable,

    /// <summary>The shell would not put the file in the Recycle Bin (it was stopped before it could destroy it).</summary>
    ShellRefused,

    /// <summary>Another program has the file open (sharing or lock violation).</summary>
    InUse,

    /// <summary>Windows denied access to the file.</summary>
    AccessDenied,
}

/// <summary>The Recycle Bin of one volume: a refusal, or its size limit and how much it holds now (null when not known).</summary>
public sealed record RecycleBinProbe(RecycleBinRefusal Refusal, long? MaxBytes = null, long? UsedBytes = null, string? VolumeRoot = null)
{
    /// <summary>The refusal for adding <paramref name="bytes"/> (largest file <paramref name="largestFileBytes"/>) to this bin.</summary>
    public RecycleBinRefusal RefusalFor(long bytes, long largestFileBytes)
    {
        if (Refusal != RecycleBinRefusal.None)
        {
            return Refusal;
        }

        if (MaxBytes is not { } max)
        {
            return RecycleBinRefusal.None;
        }

        if (max <= 0 || largestFileBytes >= max)
        {
            return RecycleBinRefusal.TooLargeForBin;
        }

        return bytes > max - Math.Max(0L, UsedBytes ?? 0L) ? RecycleBinRefusal.NotEnoughRoom : RecycleBinRefusal.None;
    }

    /// <summary>Free room left in the bin, or null when unknown.</summary>
    public long? RoomBytes => MaxBytes is { } max ? Math.Max(0L, max - Math.Max(0L, UsedBytes ?? 0L)) : null;
}

/// <summary>One Recycle Bin settings set. Null fields were not found.</summary>
public sealed record BinSettings(bool? NukeOnDelete, long? MaxCapacityMegabytes);

/// <summary>Reads the Recycle Bin settings. Tests use a stub so they never depend on this PC's settings.</summary>
public interface IRecycleBinSettings
{
    /// <summary>The settings of one volume (its <c>{guid}</c>), or null when the volume has none saved.</summary>
    BinSettings? ReadVolume(string volumeGuid);

    /// <summary>The default settings for all volumes, or null when there are none.</summary>
    BinSettings? ReadGlobal();

    /// <summary>True when a policy turns the Recycle Bin off (files are always deleted at once).</summary>
    bool TurnedOffByPolicy();

    /// <summary>The policy's maximum bin size in percent of the volume, or null when no such policy is set.</summary>
    int? SizePercentByPolicy();
}

/// <summary>
/// The Recycle Bin settings under <c>Explorer\BitBucket</c> and the Explorer policies, read only. Machine-wide values count
/// too: a delete-at-once set for the machine refuses even when the user's own value says otherwise.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RegistryRecycleBinSettings : IRecycleBinSettings
{
    private const string BitBucket = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket";
    private const string Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    public BinSettings? ReadVolume(string volumeGuid) => Read(Microsoft.Win32.Registry.CurrentUser, BitBucket + @"\Volume\" + volumeGuid);

    public BinSettings? ReadGlobal()
    {
        var user = Read(Microsoft.Win32.Registry.CurrentUser, BitBucket);
        var machine = Read(Microsoft.Win32.Registry.LocalMachine, BitBucket);
        if (user is null && machine is null)
        {
            return null;
        }

        bool? nuke = user?.NukeOnDelete == true || machine?.NukeOnDelete == true ? true : user?.NukeOnDelete ?? machine?.NukeOnDelete;
        return new BinSettings(nuke, user?.MaxCapacityMegabytes ?? machine?.MaxCapacityMegabytes);
    }

    public bool TurnedOffByPolicy() => PolicyNumber("NoRecycleFiles") is { } v && v != 0;

    public int? SizePercentByPolicy() => PolicyNumber("RecycleBinSize") is >= 0 and <= 100 and var p ? p : null;

    private static BinSettings? Read(Microsoft.Win32.RegistryKey hive, string path)
    {
        using var key = hive.OpenSubKey(path, writable: false);
        if (key is null)
        {
            return null;
        }

        bool? nuke = key.GetValue("NukeOnDelete") is int n ? n != 0 : null;
        long? max = key.GetValue("MaxCapacity") is int m ? (uint)m : null;
        return new BinSettings(nuke, max);
    }

    /// <summary>A Recycle Bin policy number; the machine policy wins over the user's.</summary>
    private static int? PolicyNumber(string name)
    {
        foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(Policies, writable: false);
            if (key?.GetValue(name) is int value)
            {
                return value;
            }
        }

        return null;
    }
}

/// <summary>
/// What the file system says about the volume that really holds a path.
/// </summary>
/// <param name="IsSubst">The drive letter is a <c>subst</c> of a folder (nothing else was read).</param>
/// <param name="FinalPath">The path after every link and junction is followed, or null when it could not be opened.</param>
/// <param name="VolumeRoot">The mount point of the volume holding <paramref name="FinalPath"/> (for example <c>D:\</c> or a folder).</param>
/// <param name="VolumeGuid">The volume's <c>{guid}</c>, or null when it has none.</param>
/// <param name="IsFixed">A local fixed volume.</param>
/// <param name="VolumeBytes">The volume's size.</param>
/// <param name="BinUsedBytes">How much its Recycle Bin holds now, or null when the bin could not be queried.</param>
public sealed record VolumeFacts(bool IsSubst, string? FinalPath, string? VolumeRoot, string? VolumeGuid, bool IsFixed, long VolumeBytes, long? BinUsedBytes);

/// <summary>Reads <see cref="VolumeFacts"/>. Faked in tests, so no test depends on this PC's drives.</summary>
public interface IVolumeInspector
{
    /// <summary>The facts for <paramref name="fullPath"/> (a fully qualified <c>X:\</c> path), or null when they could not be read.</summary>
    VolumeFacts? Inspect(string fullPath);
}

/// <summary>Judges whether the Recycle Bin a file would really go to keeps it.</summary>
public interface IRecycleBinGuard
{
    RecycleBinProbe Probe(string fullPath);
}

/// <summary>
/// Judges the Recycle Bin a file would really go to, before anything is touched. The path is followed to its final form and
/// the volume that really holds it is judged, never only the drive letter: a subst drive, a volume mounted into a folder and
/// a folder linked to another drive are refused, and so is a bin that deletes at once or has no room.
/// </summary>
public sealed class RecycleBinGuard(IVolumeInspector volumes, IRecycleBinSettings settings) : IRecycleBinGuard
{
    private const long MegaByte = 1024L * 1024L;

    public RecycleBinProbe Probe(string fullPath)
    {
        string full;
        string drive;
        try
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !Path.IsPathFullyQualified(fullPath))
            {
                return new(RecycleBinRefusal.NoRecycleBin);
            }

            full = Path.GetFullPath(fullPath);
            drive = Path.GetPathRoot(full) ?? "";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new(RecycleBinRefusal.NoRecycleBin);
        }

        if (full.StartsWith(@"\\", StringComparison.Ordinal) || drive.Length != 3 || drive[1] != ':')
        {
            return new(RecycleBinRefusal.NoRecycleBin); // network and device paths have no bin
        }

        try
        {
            return ProbeVolume(full, drive);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return new(RecycleBinRefusal.Unreadable); // settings or volume that cannot be read: refuse, never guess
        }
    }

    private RecycleBinProbe ProbeVolume(string full, string drive)
    {
        var facts = volumes.Inspect(full);
        if (facts is null)
        {
            return new(RecycleBinRefusal.Unreadable);
        }

        if (facts.IsSubst)
        {
            return new(RecycleBinRefusal.SubstDrive);
        }

        if (facts.FinalPath is null)
        {
            return new(RecycleBinRefusal.Unreadable);
        }

        if (!SameRoot(Path.GetPathRoot(facts.FinalPath), drive))
        {
            return new(RecycleBinRefusal.LinkedElsewhere);
        }

        if (string.IsNullOrEmpty(facts.VolumeRoot))
        {
            return new(RecycleBinRefusal.Unreadable);
        }

        if (!SameRoot(facts.VolumeRoot, drive))
        {
            return new(RecycleBinRefusal.MountedVolume);
        }

        if (!facts.IsFixed || facts.VolumeGuid is null || facts.BinUsedBytes is not { } used)
        {
            return new(RecycleBinRefusal.NoRecycleBin);
        }

        return Judge(settings, facts.VolumeGuid, facts.VolumeBytes, used, facts.VolumeRoot);
    }

    /// <summary>
    /// Judges the settings of one volume. A policy that turns the bin off, or delete at once (the volume's value, or the
    /// default when the volume has none) refuse. The bin size is the volume's saved size, capped by a size policy; when no
    /// size is saved, five percent of the volume, the smallest size Windows gives a bin.
    /// </summary>
    public static RecycleBinProbe Judge(IRecycleBinSettings settings, string volumeGuid, long volumeBytes, long usedBytes, string? volumeRoot = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.TurnedOffByPolicy())
        {
            return new RecycleBinProbe(RecycleBinRefusal.DeletesAtOnce, VolumeRoot: volumeRoot);
        }

        var volume = settings.ReadVolume(volumeGuid);
        var global = settings.ReadGlobal();
        // A delete-at-once anywhere refuses, even when the volume's own value says otherwise. Whether the shell lets a
        // volume's value override the default is not documented, so this fails closed: a refused file stays put.
        if (global?.NukeOnDelete == true || (volume?.NukeOnDelete ?? false))
        {
            return new RecycleBinProbe(RecycleBinRefusal.DeletesAtOnce, VolumeRoot: volumeRoot);
        }

        var max = volume?.MaxCapacityMegabytes is { } mb ? mb * MegaByte : volumeBytes / 20;
        if (settings.SizePercentByPolicy() is { } percent)
        {
            max = Math.Min(max, volumeBytes / 100 * percent);
        }

        if (max <= 0)
        {
            return new RecycleBinProbe(RecycleBinRefusal.TooLargeForBin, 0, usedBytes, volumeRoot);
        }

        return new RecycleBinProbe(RecycleBinRefusal.None, max, Math.Max(0L, usedBytes), volumeRoot);
    }

    private static bool SameRoot(string? a, string b) =>
        a is not null && string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads the real volume facts through the Windows volume and shell APIs, read only.</summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsVolumeInspector : IVolumeInspector
{
    public VolumeFacts? Inspect(string fullPath)
    {
        try
        {
            var drive = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(drive) || drive.Length != 3)
            {
                return null;
            }

            switch (IsSubst(drive))
            {
                case null:
                    return null;
                case true:
                    return new VolumeFacts(true, null, null, null, false, 0, null);
            }

            var finalPath = FinalPathOf(fullPath);
            if (finalPath is null)
            {
                return new VolumeFacts(false, null, null, null, false, 0, null);
            }

            var volumeRoot = VolumeRootOf(finalPath);
            if (volumeRoot is null)
            {
                return new VolumeFacts(false, finalPath, null, null, false, 0, null);
            }

            var volumeGuid = VolumeGuidOf(volumeRoot);
            var isFixed = GetDriveTypeW(volumeRoot) == DriveFixed;
            if (!GetDiskFreeSpaceExW(volumeRoot, out _, out var volumeBytes, out _))
            {
                return null;
            }

            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            long? used = isFixed && SHQueryRecycleBinW(volumeRoot, ref info) == 0 ? info.i64Size : null;
            return new VolumeFacts(false, finalPath, volumeRoot, volumeGuid, isFixed, (long)Math.Min(volumeBytes, (ulong)long.MaxValue), used);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or COMException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// True when a drive letter's device target names a folder (a <c>subst</c>, starting with <c>\??\</c>); null when the
    /// target could not be read, which the guard refuses as unreadable.
    /// </summary>
    internal static bool? SubstFromDosDevice(string? target) =>
        string.IsNullOrEmpty(target) ? null : target.StartsWith(@"\??\", StringComparison.Ordinal);

    private static unsafe bool? IsSubst(string driveRoot)
    {
        var target = new char[1024];
        fixed (char* p = target)
        {
            var length = QueryDosDeviceW(driveRoot[..2], p, target.Length);
            return SubstFromDosDevice(length == 0 ? null : new string(target, 0, (int)Math.Min(length, (uint)target.Length)).TrimEnd('\0'));
        }
    }

    /// <summary>The path the file system really resolves to, or null when it cannot be opened or is on a network share.</summary>
    private static unsafe string? FinalPathOf(string full)
    {
        using var handle = CreateFileW(full, 0, FileShareRead | FileShareWrite | FileShareDelete, 0, OpenExisting, FileFlagBackupSemantics, 0);
        if (handle.IsInvalid)
        {
            return null;
        }

        var buffer = new char[4096];
        uint length;
        fixed (char* p = buffer)
        {
            length = GetFinalPathNameByHandleW(handle, p, (uint)buffer.Length, 0);
        }

        if (length == 0 || length >= buffer.Length)
        {
            return null;
        }

        var path = new string(buffer, 0, (int)length);
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? path[4..] : null;
    }

    private static unsafe string? VolumeRootOf(string finalPath)
    {
        var buffer = new char[1024];
        fixed (char* p = buffer)
        {
            return GetVolumePathNameW(finalPath, p, buffer.Length) ? new string(p).TrimEnd('\0') : null;
        }
    }

    private static unsafe string? VolumeGuidOf(string volumeRoot)
    {
        var buffer = new char[128];
        string name;
        fixed (char* p = buffer)
        {
            if (!GetVolumeNameForVolumeMountPointW(volumeRoot, p, buffer.Length))
            {
                return null;
            }

            name = new string(p);
        }

        var open = name.IndexOf('{', StringComparison.Ordinal);
        var close = name.IndexOf('}', StringComparison.Ordinal);
        return open < 0 || close < open ? null : name[open..(close + 1)];
    }

    private const uint DriveFixed = 3;
    private const uint FileShareRead = 1, FileShareWrite = 2, FileShareDelete = 4, OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;

    // Natural alignment on 64-bit Windows (shellapi.h packs this struct to 1 only for 32-bit builds).
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBinW(string rootPath, ref SHQUERYRBINFO info);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static unsafe partial uint GetFinalPathNameByHandleW(SafeFileHandle file, char* filePath, uint length, uint flags);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetVolumePathNameW(string fileName, char* volumePathName, int length);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetVolumeNameForVolumeMountPointW(string mountPoint, char* volumeName, int length);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetDriveTypeW(string rootPathName);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceExW(string directoryName, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static unsafe partial uint QueryDosDeviceW(string deviceName, char* targetPath, int max);
}
