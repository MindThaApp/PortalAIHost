using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace PhotoFilter;

/// <summary>Folder checks that keep result files away from the photos and out of places they must not go.</summary>
internal static partial class PathGuard
{
    /// <summary>The developer root. Nothing may be created directly in it.</summary>
    public const string DevRoot = @"C:\Dev";

    /// <summary>What this PC is called on the network and which shares it offers. Tests replace it.</summary>
    public static LocalMachine Machine { get; set; } = LocalMachine.Detect();

    /// <summary>Asks Windows for the final path of an existing folder (null if it cannot). Tests replace it.</summary>
    public static Func<string, string?> FinalPathResolver { get; set; } = FinalPath;

    /// <summary>Full path with no trailing separator (a drive root keeps its backslash). Text only; links are not followed.</summary>
    public static string Normalise(string path)
    {
        var full = Path.GetFullPath(StripPrefix(path));
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd('\\', '/') : full;
    }

    /// <summary>
    /// The real location of a folder that may not exist yet: links (junctions, symbolic links), drives made with subst, 8.3
    /// short names, the <c>\\?\</c> form and shares of this PC (<c>\\localhost\C$</c>, <c>\\192.168.1.5\Photos</c>) are resolved
    /// through the final path of the folder or of its nearest existing parent. If that is not possible for a folder that
    /// exists, the folder is refused (it cannot be shown to be safe).
    /// </summary>
    public static string Real(string path) => Real(path, 0);

    private static string Real(string path, int depth)
    {
        var full = MapOwnShare(Normalise(path));
        if (!OperatingSystem.IsWindows())
        {
            return full;
        }

        var existing = full;
        var rest = new Stack<string>();
        while (!Directory.Exists(existing))
        {
            var parent = Path.GetDirectoryName(existing);
            if (parent is null)
            {
                return full;
            }

            rest.Push(Path.GetFileName(existing));
            existing = parent;
        }

        var final = FinalPathResolver(existing)
            ?? throw new UsageException(
                $"Photo Filter cannot work out where this folder really is, so it cannot show that it is a safe place: {existing}. Choose another folder.");
        var resolved = Normalise(StripPrefix(final));
        foreach (var segment in rest)
        {
            resolved = Path.Combine(resolved, segment);
        }

        var mapped = MapOwnShare(resolved);
        if (depth < 3 && !string.Equals(mapped, resolved, StringComparison.Ordinal))
        {
            return Real(mapped, depth + 1); // it was a share of this PC (for example a mapped drive): resolve the folder behind it too
        }

        return Normalise(mapped);
    }

    /// <summary>Removes <c>\\?\</c> and <c>\\.\</c> prefixes (<c>\\?\UNC\server\share</c> becomes <c>\\server\share</c>).</summary>
    public static string StripPrefix(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + path[8..];
        }

        return path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal) ? path[4..] : path;
    }

    /// <summary>
    /// A network path to a share of THIS PC (<c>\\localhost\C$\x</c>, <c>\\127.0.0.1\D$</c>, <c>\\THIS-PC\Photos\x</c>, the PC's own IP address or
    /// full name) becomes the local path behind the share. A path on another server is returned unchanged. A share of this PC
    /// that cannot be traced back to a folder is refused, because the folder behind it could be anywhere.
    /// </summary>
    public static string MapLocalShare(string path) => MapOwnShare(path);

    private static string MapOwnShare(string path)
    {
        var m = Unc().Match(path);
        if (!m.Success || !Machine.IsThisPc(m.Groups["host"].Value))
        {
            return path;
        }

        var share = m.Groups["share"].Value;
        var rest = m.Groups["rest"].Value;
        string? local;
        if (share.Length == 2 && char.IsAsciiLetter(share[0]) && share[1] == '$')
        {
            local = char.ToUpperInvariant(share[0]) + @":\";
        }
        else
        {
            local = Machine.PathOfShare(share);
        }

        if (string.IsNullOrEmpty(local))
        {
            throw new UsageException(
                $"{path} is a network share on this PC and Photo Filter cannot tell which folder it is. Use the normal path of the folder (for example D:\\Photos) instead of the share name.");
        }

        return rest.Length == 0 ? local : Path.Combine(local, rest);
    }

    /// <summary>True if <paramref name="child"/> is the same folder as <paramref name="parent"/> or below it (text comparison, fast).</summary>
    public static bool IsInside(string child, string parent) => IsInsideNormalised(Normalise(child), Normalise(parent));

    /// <summary>The same check on real locations. Use it for folders, not for every file.</summary>
    public static bool IsInsideReal(string child, string parent) => IsInsideNormalised(Real(child), Real(parent));

    /// <summary>
    /// Refuses a result folder (cache or output) that is inside a protected folder (a photos or people folder), contains one,
    /// is a drive root, is the developer root or sits directly in it. All comparisons use real locations, so a junction or
    /// a different spelling of the same folder does not get around them.
    /// </summary>
    public static void RequireSafeResultFolder(string what, string folder, IEnumerable<string> photoFolders, IEnumerable<string>? otherResultFolders = null)
    {
        var full = Real(folder);
        if (string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase))
        {
            throw new UsageException($"The {what} folder cannot be a drive root: {full}");
        }

        var dev = Real(DevRoot);
        if (string.Equals(full, dev, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetDirectoryName(full), dev, StringComparison.OrdinalIgnoreCase))
        {
            throw new UsageException(
                $"The {what} folder must not be {DevRoot} or directly inside it. Use a folder inside a project folder, for example {DevRoot}\\Projects\\<Project>\\...: {full}");
        }

        foreach (var photos in photoFolders)
        {
            var real = Real(photos);
            if (IsInsideNormalised(full, real))
            {
                throw new UsageException($"The {what} folder must not be inside a photos or people folder ({real}): {full}");
            }

            if (IsInsideNormalised(real, full))
            {
                throw new UsageException($"The {what} folder must not contain a photos or people folder ({real}): {full}");
            }
        }

        foreach (var other in otherResultFolders ?? [])
        {
            var real = Real(other);
            if (IsInsideNormalised(full, real) || IsInsideNormalised(real, full))
            {
                throw new UsageException($"The {what} folder and {real} must be separate folders: {full}");
            }
        }
    }

    private static bool IsInsideNormalised(string c, string p)
    {
        if (string.Equals(c, p, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = p.EndsWith('\\') ? p : p + "\\";
        return c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^\\\\(?<host>[^\\]+)\\(?<share>[^\\]+)(?:\\(?<rest>.*))?$")]
    private static partial Regex Unc();

    private static string? FinalPath(string folder)
    {
        using var handle = CreateFile(folder, 0, 7 /* share read, write, delete */, IntPtr.Zero, 3 /* open existing */,
            0x02000000 /* backup semantics: allows folders */, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        var buffer = new char[1024];
        while (true)
        {
            var n = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
            if (n == 0)
            {
                return null;
            }

            if (n < buffer.Length)
            {
                return new string(buffer, 0, (int)n);
            }

            buffer = new char[n + 1];
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, [Out] char[] path, uint length, uint flags);
}
