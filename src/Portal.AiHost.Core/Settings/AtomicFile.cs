using System.Security.AccessControl;

namespace Portal.AiHost.Core.Settings;

/// <summary>
/// Crash-safe file writes for the host's own state files (settings, client registry, host key).
/// The new content goes to a unique temp file next to the target, is flushed to disk, and only then
/// replaces the target in one step. The existing file is never opened for writing or truncated, so a
/// crash or a failed write leaves the previous version intact. If Windows gives up half way through the replace and the
/// previous version is already gone, the new version takes its place, or is kept under its temp name when that fails too.
/// </summary>
public static class AtomicFile
{
    /// <summary>Suffix of the temp files this class creates. Only files with it are ever deleted.</summary>
    public const string TempSuffix = ".pah-tmp";

    /// <summary>
    /// Raised with a message that names the file when a temp file is kept because it may hold the only copy. Many callers
    /// carry on after a failed save, so the host logs this in one place.
    /// </summary>
    public static event Action<string>? CopyKept;

    /// <summary>Writes the bytes to <paramref name="path"/> atomically.</summary>
    public static void WriteAllBytes(string path, ReadOnlySpan<byte> bytes)
    {
        var copy = bytes.ToArray();
        Write(path, stream => stream.Write(copy));
    }

    /// <summary>
    /// Writes to <paramref name="path"/> atomically. <paramref name="write"/> fills a fresh temp file; if it
    /// throws, the temp file is removed and the target is left as it was. An <see cref="IOException"/> that names the
    /// temp file means that it now holds the only copy.
    /// </summary>
    public static void Write(string path, Action<Stream> write) =>
        // ReplaceFile: swaps the content in one step; no backup copy is kept.
        Write(path, write, static (temp, full) =>
            File.Replace(temp, full, destinationBackupFileName: null, ignoreMetadataErrors: true));

    /// <summary>As above; <paramref name="replace"/> (temp, target) is the swap step, so that tests can make it fail.</summary>
    internal static void Write(string path, Action<Stream> write, Action<string, string> replace)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(write);

        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full) ?? throw new ArgumentException("Path has no directory.", nameof(path));
        Directory.CreateDirectory(dir);

        // Unique name + CreateNew: we never open (let alone truncate) a file we did not just create.
        var temp = full + "." + Guid.NewGuid().ToString("N") + TempSuffix;
        var created = false;
        var complete = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       bufferSize: 4096, FileOptions.WriteThrough))
            {
                created = true;

                // While it is still empty: whichever copy survives a failure has the access rights of the old file.
                if (File.Exists(full))
                {
                    TryCopyAccess(full, temp);
                }

                write(stream);
                stream.Flush(flushToDisk: true);
            }

            complete = true;
            if (File.Exists(full))
            {
                replace(temp, full);
            }
            else
            {
                File.Move(temp, full, overwrite: false);
            }
        }
        catch (Exception ex)
        {
            if (!created)
            {
                throw;
            }

            // A half-written temp file is of no use. A complete one goes only while the target is certainly still there.
            if (!complete || IsCertainlyThere(full))
            {
                TryDeleteOwnTemp(temp);
                throw;
            }

            if (!TryMoveIntoPlace(temp, full))
            {
                var message = $"Could not save {full}. The new version {(File.Exists(temp) ? "is" : "may be")} kept in {temp}";
                try
                {
                    CopyKept?.Invoke(message);
                }
                catch (Exception)
                {
                    // A log that fails must not hide why the save failed.
                }

                throw new IOException(message, ex);
            }
        }
    }

    /// <summary>
    /// Returns a path in the same folder that does not exist yet: "name.ext", then "name (2).ext", "name (3).ext"...
    /// Used for backups so that an existing file is never overwritten.
    /// </summary>
    public static string UniquePath(string directory, string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var candidate = Path.Combine(directory, fileName);
        for (var n = 2; File.Exists(candidate) || Directory.Exists(candidate); n++)
        {
            candidate = Path.Combine(directory, $"{stem} ({n}){ext}");
        }

        return candidate;
    }

    /// <summary>
    /// Like <see cref="CopyToUniqueBackup"/>, but when a backup with exactly the same bytes already exists (same name prefix) it is
    /// returned instead: starting the app or checking again repeatedly must not fill the disk with identical copies.
    /// </summary>
    public static string CopyToUniqueBackupOnce(string source, string backupFileName, byte[]? sourceBytes = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(source))!;
        long length;
        byte[]? bytes = sourceBytes;
        try
        {
            length = bytes?.LongLength ?? new FileInfo(source).Length;
            if (length <= 8 * 1024 * 1024) bytes ??= File.ReadAllBytes(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CopyToUniqueBackup(source, backupFileName); // cannot compare: keep a copy rather than none
        }

        if (length <= 8 * 1024 * 1024 && bytes is not null)
        {
            var hash = System.Security.Cryptography.SHA256.HashData(bytes);
            var stem = Path.GetFileNameWithoutExtension(backupFileName);
            foreach (var existing in Directory.EnumerateFiles(dir, stem + "*" + Path.GetExtension(backupFileName)))
            {
                try
                {
                    if (new FileInfo(existing).Length == length &&
                        System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(existing)).AsSpan().SequenceEqual(hash))
                    {
                        return existing;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        return CopyToUniqueBackup(source, backupFileName);
    }

    /// <summary>Copies a file to a new unique backup path (never overwrites) and returns that path.</summary>
    public static string CopyToUniqueBackup(string source, string backupFileName)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(source))!;
        var target = UniquePath(dir, backupFileName);
        File.Copy(source, target, overwrite: false);
        return target;
    }

    /// <summary>Puts the only remaining copy under its real name. Never overwrites.</summary>
    private static bool TryMoveIntoPlace(string temp, string full)
    {
        try
        {
            File.Move(temp, full, overwrite: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// True only when the file can be opened or is in use. <see cref="File.Exists"/> also says yes to a file that is
    /// being deleted and goes away once its last user closes it.
    /// </summary>
    private static bool IsCertainlyThere(string path)
    {
        const int SharingViolation = unchecked((int)0x80070020);
        try
        {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (IOException ex)
        {
            return ex.HResult == SharingViolation;
        }
        catch (UnauthorizedAccessException)
        {
            // Being deleted, or not ours to read: this looks the same. A spare temp file is better than no file.
            return false;
        }
    }

    /// <summary>
    /// Gives <paramref name="to"/> the access rights of <paramref name="from"/> when these differ from what the folder
    /// gives every new file. Best effort: some drives have no access rights or refuse to change them, and a normal
    /// replace keeps those of the old file anyway, so this never stops a save.
    /// </summary>
    private static void TryCopyAccess(string from, string to)
    {
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                var mode = File.GetUnixFileMode(from);
                if (File.GetUnixFileMode(to) != mode)
                {
                    File.SetUnixFileMode(to, mode);
                }

                return;
            }

            const AccessControlSections Access = AccessControlSections.Access;
            var current = new FileInfo(from).GetAccessControl(Access);
            if (!current.AreAccessRulesProtected &&
                current.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(System.Security.Principal.SecurityIdentifier)).Count == 0)
            {
                return;
            }

            var copy = new FileSecurity();
            copy.SetSecurityDescriptorSddlForm(current.GetSecurityDescriptorSddlForm(Access), Access);
            new FileInfo(to).SetAccessControl(copy);
        }
        catch (SystemException)
        {
            // Covers everything the access-rights calls throw: I/O, access denied, not supported, invalid data.
        }
    }

    private static void TryDeleteOwnTemp(string temp)
    {
        // Only the exact temp file created above, identified by its unique name and suffix.
        if (!temp.EndsWith(TempSuffix, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            File.Delete(temp);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
