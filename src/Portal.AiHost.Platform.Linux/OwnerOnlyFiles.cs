using System.Security.Cryptography;

namespace Portal.AiHost.Platform.Linux;

/// <summary>
/// Owner-only folders (<c>0700</c>) and files (<c>0600</c>) for the host's secrets. A file is written to a fresh temp file
/// beside it (created new with mode <c>0600</c>) and then renamed, so the final name never shows a partial or readable file.
/// </summary>
public static class OwnerOnlyFiles
{
    public static readonly UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    public static readonly UnixFileMode FolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// Creates the folder with mode <c>0700</c>, or tightens an existing folder to <c>0700</c>. Throws
    /// <see cref="IOException"/> when an existing folder cannot be made owner-only (for example it belongs to another user).
    /// </summary>
    public static void EnsureFolder(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        if (!Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder, FolderMode);
        }

        try
        {
            if (File.GetUnixFileMode(folder) != FolderMode)
            {
                File.SetUnixFileMode(folder, FolderMode);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"The secrets folder {folder} is open to other users and could not be made owner-only (0700); refusing to use it.", ex);
        }

        if (File.GetUnixFileMode(folder) != FolderMode)
        {
            throw new IOException($"The secrets folder {folder} is open to other users and could not be made owner-only (0700); refusing to use it.");
        }
    }

    /// <summary>True when the file grants nothing to group or others.</summary>
    public static bool IsOwnerOnly(string path) => (File.GetUnixFileMode(path) & ~FileMode) == 0;

    /// <summary>
    /// Writes <paramref name="data"/> to <paramref name="path"/> through a temp file in the same folder (created new,
    /// <c>0600</c>, flushed to disk) and a rename. With <paramref name="replace"/> false the file is claimed with an exclusive create instead and an existing file is
    /// never replaced: the method returns false and leaves it as it is. The temp file is removed when anything fails.
    /// </summary>
    public static bool WriteAtomically(string path, ReadOnlySpan<byte> data, bool replace)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!replace)
        {
            return CreateExclusively(path, data);
        }

        var temp = path + "." + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant() + ".tmp";
        var created = false;
        var moved = false;
        try
        {
            var options = new FileStreamOptions
            {
                Mode = System.IO.FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = FileMode,
            };
            using (var stream = new FileStream(temp, options))
            {
                created = true;
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }

            try
            {
                // Replace is only used for the admin token, inside the host's own secrets folder.
                File.Move(temp, path, overwrite: replace);
            }
            catch (IOException) when (!replace && File.Exists(path))
            {
                return false;
            }

            moved = true;
            return true;
        }
        finally
        {
            if (created && !moved)
            {
                // Only the temp file this call created (random name, CreateNew) is removed.
                TryDelete(temp);
            }
        }
    }

    /// <summary>
    /// Claims <paramref name="path"/> with an exclusive create (<c>O_EXCL</c>, mode <c>0600</c>): exactly one of several racing
    /// callers wins and the others see false and read the winner's file. A reader that meets the file before the winner has
    /// finished writing waits for the full length (see the master key reader), and a failed write removes the file this call created.
    /// </summary>
    private static bool CreateExclusively(string path, ReadOnlySpan<byte> data)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, new FileStreamOptions
            {
                Mode = System.IO.FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = FileMode,
            });
        }
        catch (IOException) when (File.Exists(path))
        {
            return false;
        }

        var done = false;
        try
        {
            using (stream)
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }

            done = true;
            return true;
        }
        finally
        {
            if (!done)
            {
                // Only the file this call just created with CreateNew is removed.
                TryDelete(path);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
