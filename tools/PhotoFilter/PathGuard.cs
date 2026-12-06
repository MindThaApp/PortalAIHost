namespace PhotoFilter;

/// <summary>Folder checks that keep result files away from the photos and out of places they must not go.</summary>
internal static class PathGuard
{
    /// <summary>The developer root. Nothing may be created directly in it.</summary>
    public const string DevRoot = @"C:\Dev";

    public static string Normalise(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd('\\', '/') : full;
    }

    /// <summary>True if <paramref name="child"/> is the same folder as <paramref name="parent"/> or below it.</summary>
    public static bool IsInside(string child, string parent)
    {
        var c = Normalise(child);
        var p = Normalise(parent);
        if (string.Equals(c, p, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = p.EndsWith('\\') ? p : p + "\\";
        return c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Refuses a result folder (cache or output) that is inside a photos folder, contains one, is a drive root, is the
    /// developer root or sits directly in it.
    /// </summary>
    public static void RequireSafeResultFolder(string what, string folder, IEnumerable<string> photoFolders, IEnumerable<string>? otherResultFolders = null)
    {
        var full = Normalise(folder);
        if (string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase))
        {
            throw new UsageException($"The {what} folder cannot be a drive root: {full}");
        }

        var dev = Normalise(DevRoot);
        if (string.Equals(full, dev, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Normalise(Path.GetDirectoryName(full) ?? full), dev, StringComparison.OrdinalIgnoreCase))
        {
            throw new UsageException(
                $"The {what} folder must not be {DevRoot} or directly inside it. Use a folder inside a project folder, for example {DevRoot}\\Projects\\<Project>\\...: {full}");
        }

        foreach (var photos in photoFolders)
        {
            if (IsInside(full, photos))
            {
                throw new UsageException($"The {what} folder must not be inside the photos folder ({Normalise(photos)}): {full}");
            }

            if (IsInside(photos, full))
            {
                throw new UsageException($"The {what} folder must not contain the photos folder ({Normalise(photos)}): {full}");
            }
        }

        foreach (var other in otherResultFolders ?? [])
        {
            if (IsInside(full, other) || IsInside(other, full))
            {
                throw new UsageException($"The {what} folder and {Normalise(other)} must be separate folders: {full}");
            }
        }
    }
}
