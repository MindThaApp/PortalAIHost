namespace PhotoFilter;

internal enum CopyStatus
{
    Copied,
    AlreadyThere,
    Failed,
}

internal sealed record CopyResult(CopyStatus Status, string? Destination, string? Message);

/// <summary>
/// Copies a photo into a result folder. The original is only read. The copy is made under a temporary name, checked by
/// size, given the original's last-write time and then renamed to a name that was free (<c>name.jpg</c>,
/// <c>name (2).jpg</c> ...). An existing file is never replaced. A file that is already there with the same size and
/// time counts as an earlier copy of the same photo, so running the command again does not pile up duplicates.
/// </summary>
internal static class Copier
{
    public static CopyResult CopyUnique(string source, string destinationFolder)
    {
        string? temp = null;
        try
        {
            Directory.CreateDirectory(destinationFolder);
            using var input = SafeFiles.OpenRead(source);
            var length = input.Length;
            var lastWrite = File.GetLastWriteTimeUtc(source);
            var name = Path.GetFileNameWithoutExtension(source);
            var extension = Path.GetExtension(source);

            // Is an earlier copy of this exact file already there?
            for (var n = 1; ; n++)
            {
                var candidate = Path.Combine(destinationFolder, SafeFiles.UniqueName(name, extension, n));
                if (!File.Exists(candidate))
                {
                    break;
                }

                var existing = new FileInfo(candidate);
                if (existing.Length == length && existing.LastWriteTimeUtc == lastWrite)
                {
                    return new CopyResult(CopyStatus.AlreadyThere, candidate, null);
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
}
