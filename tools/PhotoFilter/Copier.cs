using System.Text.RegularExpressions;

namespace PhotoFilter;

internal enum CopyStatus
{
    Copied,
    AlreadyThere,
    Failed,

    /// <summary>Not copied on purpose: changed since it was indexed, online-only, or the destination is a link.</summary>
    Skipped,
}

internal sealed record CopyResult(CopyStatus Status, string? Destination, string? Message);

/// <summary>
/// Copies a photo into a result folder. The original is only read. The copy is made under a temporary name, checked by
/// size, given the original's last-write time and then renamed to a name that was free (<c>name.jpg</c>,
/// <c>name (2).jpg</c> ...). An existing file is never replaced. A file that is already there under the same name or any
/// <c>name (N)</c> variant, with the same size and (within 2 seconds, for FAT and exFAT) the same time, counts as an
/// earlier copy of the same photo, so running the command again does not pile up duplicates.
/// </summary>
internal static class Copier
{
    private const FileAttributes CloudMask =
        FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    private static readonly TimeSpan TimeTolerance = TimeSpan.FromSeconds(2);

    /// <param name="source">The original.</param>
    /// <param name="destinationFolder">Where the copy goes.</param>
    /// <param name="outRoot">The output folder. Neither it nor any folder below it down to the destination may be a link.</param>
    /// <param name="expected">Size and time the cache recorded. If the file is different now it is not copied.</param>
    public static CopyResult CopyUnique(string source, string destinationFolder, string? outRoot = null, ScanItem? expected = null)
    {
        string? temp = null;
        try
        {
            if (outRoot is not null && LinkBelow(outRoot, destinationFolder) is { } link)
            {
                return new CopyResult(CopyStatus.Skipped, null, $"The folder {link} is a link (junction or symbolic link); nothing is copied through links.");
            }

            if ((File.GetAttributes(source) & CloudMask) != 0)
            {
                return new CopyResult(CopyStatus.Skipped, null, "The file is online-only (a cloud placeholder); it was not read.");
            }

            Directory.CreateDirectory(destinationFolder);
            if (outRoot is not null && (LinkBelow(outRoot, destinationFolder) is not null
                || !PathGuard.IsInsideReal(destinationFolder, outRoot)))
            {
                return new CopyResult(CopyStatus.Skipped, null, "The destination is not really inside the output folder (a link points elsewhere).");
            }

            using var input = SafeFiles.OpenRead(source);
            var length = input.Length;
            var lastWrite = File.GetLastWriteTimeUtc(source);
            if (expected is not null && (length != expected.Size || lastWrite.Ticks != expected.MtimeTicks))
            {
                return new CopyResult(CopyStatus.Skipped, null, "The file is not the one that was indexed (size or date changed); index it again.");
            }

            var name = Path.GetFileNameWithoutExtension(source);
            var extension = Path.GetExtension(source);

            // Is an earlier copy of this exact file already there, under any "name (N)" variant?
            var variant = new Regex("^" + Regex.Escape(name) + @"( \(\d+\))?" + Regex.Escape(extension) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (var existing in Directory.EnumerateFiles(destinationFolder).Where(f => variant.IsMatch(Path.GetFileName(f))))
            {
                var info = new FileInfo(existing);
                if (info.Length == length && (info.LastWriteTimeUtc - lastWrite).Duration() <= TimeTolerance)
                {
                    return new CopyResult(CopyStatus.AlreadyThere, existing, null);
                }
            }

            var tempFile = SafeFiles.NewTempPath(destinationFolder);
            temp = tempFile;
            long copied;
            using (var output = SafeFiles.CreateTemp(tempFile))
            {
                input.CopyTo(output);
                output.Flush(true);
                copied = output.Length;
            }

            if (copied != length || new FileInfo(tempFile).Length != length)
            {
                return new CopyResult(CopyStatus.Failed, null, $"The copy has a different size ({copied} of {length} bytes).");
            }

            SafeFiles.SetLastWrite(tempFile, lastWrite);
            for (var n = 1; ; n++)
            {
                var target = Path.Combine(destinationFolder, SafeFiles.UniqueName(name, extension, n));
                if (File.Exists(target))
                {
                    continue;
                }

                try
                {
                    SafeFiles.CommitTemp(tempFile, target);
                    temp = null;
                    return new CopyResult(CopyStatus.Copied, target, null);
                }
                catch (IOException) when (File.Exists(target))
                {
                    // taken in the meantime; try the next name
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new CopyResult(CopyStatus.Failed, null, ex.Message);
        }
        finally
        {
            if (temp is not null)
            {
                SafeFiles.DeleteOwnTemp(temp);
            }
        }
    }

    /// <summary>The first existing folder from <paramref name="outRoot"/> down to <paramref name="destination"/> that is a link, or null.</summary>
    private static string? LinkBelow(string outRoot, string destination)
    {
        var root = PathGuard.Normalise(outRoot);
        var current = root;
        var relative = Path.GetRelativePath(root, PathGuard.Normalise(destination));
        var parts = relative == "." ? Array.Empty<string>() : relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Contains(".."))
        {
            return destination; // not below the output folder at all
        }

        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            if (Directory.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                return current;
            }
        }

        return null;
    }
}
