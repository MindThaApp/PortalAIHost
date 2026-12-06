using System.Text;

namespace PhotoFilter;

/// <summary>
/// The only place in the tool that creates, renames or removes files. Everything here works on files the tool
/// creates itself (cache segments, result files, copies). Photos in the source folders are only ever opened
/// for reading. A test greps the other sources for file-changing calls, so keep them all in this class.
/// </summary>
internal static class SafeFiles
{
    /// <summary>Prefix of every temporary file this tool creates. Only files with this prefix are ever removed.</summary>
    public const string TempPrefix = ".pf-tmp-";

    /// <summary>Opens a file for reading only, sharing it with everyone, so a recovered disk's files are never locked.</summary>
    public static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920,
            FileOptions.SequentialScan | FileOptions.Asynchronous);

    /// <summary>
    /// Writes <paramref name="bytes"/> as a new file in <paramref name="directory"/> using the name made by
    /// <paramref name="nameFor"/> (called with 1, 2, ... until a free name is found). The data goes to a new temporary
    /// file first and is then renamed, so a reader never sees half a file and an existing file is never replaced.
    /// Returns the final path.
    /// </summary>
    public static string WriteNewAtomic(string directory, Func<int, string> nameFor, byte[] bytes)
    {
        Directory.CreateDirectory(directory);
        var temp = NewTempPath(directory);
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }

            for (var n = 1; ; n++)
            {
                var target = Path.Combine(directory, nameFor(n));
                if (File.Exists(target))
                {
                    continue;
                }

                try
                {
                    File.Move(temp, target, overwrite: false);
                    return target;
                }
                catch (IOException) when (File.Exists(target))
                {
                    // someone else took the name between the check and the rename: try the next one
                }
            }
        }
        catch
        {
            DeleteOwnTemp(temp);
            throw;
        }
    }

    /// <summary>
    /// Writes a text result file (csv, summary) under a unique name: <c>name.ext</c>, then <c>name (2).ext</c> ...
    /// Never replaces an earlier file. Returns the final path.
    /// </summary>
    public static string WriteNewText(string directory, string baseName, string extension, string text) =>
        WriteNewAtomic(directory, n => UniqueName(baseName, extension, n), new UTF8Encoding(false).GetBytes(text));

    /// <summary><c>name.ext</c> for 1, <c>name (n).ext</c> after.</summary>
    public static string UniqueName(string baseName, string extension, int n) =>
        n <= 1 ? baseName + extension : $"{baseName} ({n}){extension}";

    /// <summary>A path for a new temporary file inside <paramref name="directory"/>.</summary>
    public static string NewTempPath(string directory) =>
        Path.Combine(directory, TempPrefix + Guid.NewGuid().ToString("N") + ".tmp");

    /// <summary>Creates a new temporary file (never an existing one).</summary>
    public static FileStream CreateTemp(string path)
    {
        RequireTempName(path);
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
    }

    /// <summary>Moves a finished temporary file to its final name. Fails (IOException) if the name is taken.</summary>
    public static void CommitTemp(string tempPath, string finalPath)
    {
        RequireTempName(tempPath);
        File.Move(tempPath, finalPath, overwrite: false);
    }

    /// <summary>Removes a temporary file this tool created. Refuses any other name.</summary>
    public static void DeleteOwnTemp(string path)
    {
        if (!Path.GetFileName(path).StartsWith(TempPrefix, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // leave it; it is harmless and the next run ignores it
        }
    }

    /// <summary>Sets the last-write time of a temporary file this tool just created. Refuses any other name.</summary>
    public static void SetLastWrite(string tempPath, DateTime utc)
    {
        RequireTempName(tempPath);
        File.SetLastWriteTimeUtc(tempPath, utc);
    }

    private static void RequireTempName(string path)
    {
        if (!Path.GetFileName(path).StartsWith(TempPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Not a temporary file of this tool.");
        }
    }
}

/// <summary>Remembers whether reading the wrapped file stream failed, because HTTP wraps such errors as connection errors.</summary>
internal sealed class TrackingStream(Stream inner) : Stream
{
    public bool ReadFailed { get; private set; }

    public override bool CanRead => true;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;

    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        try
        {
            return inner.Read(buffer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReadFailed = true;
            throw;
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        try
        {
            return await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReadFailed = true;
            throw;
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
