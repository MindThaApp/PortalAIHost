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
/// Copies photos into result folders. The original is only read. Each copy is made under a temporary name, checked by
/// size, given the original's last-write time and then renamed to a name that was free (<c>name.jpg</c>, <c>name (2).jpg</c>
/// ...). An existing file is never replaced. A file that is already there under the same name or any <c>name (N)</c> variant,
/// with the same size, the same time (within 2 seconds, for FAT and exFAT) and the same content (SHA-256), counts as an
/// earlier copy of the same photo, so running the command again does not pile up duplicates. One instance serves one run:
/// every destination folder is listed once and kept in memory, so thousands of copies into one folder stay fast.
/// </summary>
internal sealed class Copier : IDisposable
{
    private const FileAttributes CloudMask =
        FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    private static readonly TimeSpan TimeTolerance = TimeSpan.FromSeconds(2);

    private readonly string? _outRoot;
    private readonly TempManifest? _manifest;
    private readonly Dictionary<string, FolderIndex> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _foldersInsideOut = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="outRoot">
    /// The output folder. No folder below it down to a destination may be a link. Temporary files that a crashed earlier run
    /// left in it (listed in its manifests, older than an hour) are removed first. Null: no such checks (tests).
    /// </param>
    public Copier(string? outRoot = null)
    {
        _outRoot = outRoot is null ? null : PathGuard.Normalise(outRoot);
        if (_outRoot is not null)
        {
            StaleTempsRemoved = SafeFiles.CleanStaleTemps(_outRoot, TimeSpan.FromHours(1));
            _manifest = new TempManifest(_outRoot);
        }
    }

    /// <summary>Temporary files of an earlier crashed run that were removed when this run started.</summary>
    public int StaleTempsRemoved { get; }

    /// <summary>How many destination folders were listed (once each per run).</summary>
    public int FoldersListed { get; private set; }

    /// <summary>One copy with a throw-away instance. Use an instance for many copies.</summary>
    public static CopyResult CopyUnique(string source, string destinationFolder, string? outRoot = null, ScanItem? expected = null)
    {
        using var copier = new Copier(outRoot);
        return copier.Copy(source, destinationFolder, expected);
    }

    public void Dispose() => _manifest?.Dispose();

    /// <param name="source">The original.</param>
    /// <param name="destinationFolder">Where the copy goes.</param>
    /// <param name="expected">Size and time the cache recorded. If the file is different now it is not copied.</param>
    public CopyResult Copy(string source, string destinationFolder, ScanItem? expected = null)
    {
        string? temp = null;
        try
        {
            if (_outRoot is not null && LinkBelow(_outRoot, destinationFolder) is { } link)
            {
                return new CopyResult(CopyStatus.Skipped, null, $"Not copied: {link}; nothing is copied through links.");
            }

            if ((File.GetAttributes(source) & CloudMask) != 0)
            {
                return new CopyResult(CopyStatus.Skipped, null, "Not copied: the file is online-only (a cloud placeholder); it was not read.");
            }

            Directory.CreateDirectory(destinationFolder);
            if (_outRoot is not null)
            {
                if (LinkBelow(_outRoot, destinationFolder) is { } link2)
                {
                    return new CopyResult(CopyStatus.Skipped, null, $"Not copied: {link2}; nothing is copied through links.");
                }

                var key = PathGuard.Normalise(destinationFolder);
                if (!_foldersInsideOut.Contains(key))
                {
                    if (!PathGuard.IsInsideReal(destinationFolder, _outRoot))
                    {
                        return new CopyResult(CopyStatus.Skipped, null,
                            $"Not copied: the destination folder is really {PathGuard.Real(destinationFolder)}, which is not inside the output folder (a link points elsewhere).");
                    }

                    _foldersInsideOut.Add(key);
                }
            }

            using var input = SafeFiles.OpenRead(source);
            var length = input.Length;
            var lastWrite = File.GetLastWriteTimeUtc(source);
            if (expected is not null && (length != expected.Size || lastWrite.Ticks != expected.MtimeTicks))
            {
                return new CopyResult(CopyStatus.Skipped, null, "Not copied: the file is not the one that was indexed (size or date changed); index it again.");
            }

            var name = Path.GetFileNameWithoutExtension(source);
            var extension = Path.GetExtension(source);
            var folder = FolderFor(destinationFolder);

            // Is an earlier copy of this exact file already there, under the plain name or any "name (N)" variant?
            if (folder.Candidates(name, extension) is { } candidates)
            {
                string? sourceHash = null;
                foreach (var existing in candidates)
                {
                    if (existing.Length != length || (existing.LastWriteUtc - lastWrite).Duration() > TimeTolerance)
                    {
                        continue;
                    }

                    sourceHash ??= HashAndRewind(input);
                    if (existing.Hash() is { } hash && string.Equals(hash, sourceHash, StringComparison.Ordinal))
                    {
                        return new CopyResult(CopyStatus.AlreadyThere, existing.Path, null);
                    }
                }
            }

            var tempFile = SafeFiles.NewTempPath(destinationFolder);
            _manifest?.Record(tempFile);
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
            var next = folder.NextNumber(name, extension);
            for (var n = next; ; n++)
            {
                var fileName = SafeFiles.UniqueName(name, extension, n);
                if (folder.Names.Contains(fileName))
                {
                    continue;
                }

                var target = Path.Combine(destinationFolder, fileName);
                try
                {
                    SafeFiles.CommitTemp(tempFile, target);
                    _manifest?.Resolved(tempFile);
                    temp = null;
                    folder.Added(fileName, target, length, lastWrite, n + 1, name, extension);
                    return new CopyResult(CopyStatus.Copied, target, null);
                }
                catch (IOException) when (File.Exists(target))
                {
                    folder.Names.Add(fileName); // taken in the meantime; try the next name
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UsageException)
        {
            return new CopyResult(CopyStatus.Failed, null, ex.Message);
        }
        finally
        {
            if (temp is not null)
            {
                SafeFiles.DeleteOwnTemp(temp);
                _manifest?.Resolved(temp);
            }
        }
    }

    private FolderIndex FolderFor(string destinationFolder)
    {
        var key = PathGuard.Normalise(destinationFolder);
        if (!_folders.TryGetValue(key, out var index))
        {
            index = FolderIndex.Load(destinationFolder);
            FoldersListed++;
            _folders[key] = index;
        }

        return index;
    }

    private static string HashAndRewind(Stream input)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(input);
        input.Position = 0;
        return Convert.ToHexString(hash);
    }

    /// <summary>
    /// True only for a junction (mount point) or symbolic link. Other reparse points, such as the placeholders of OneDrive and
    /// other cloud folders, are ordinary folders for this purpose.
    /// </summary>
    internal static bool IsLink(FileAttributes attributes, string? linkTarget) =>
        (attributes & FileAttributes.ReparsePoint) != 0 && linkTarget is not null;

    /// <summary>"a junction or symbolic link to X" if the folder is one, else null.</summary>
    internal static string? DescribeLink(string folder)
    {
        var info = new DirectoryInfo(folder);
        if (!info.Exists)
        {
            return null;
        }

        var (attributes, target) = Inspect(info);
        return IsLink(attributes, target) ? $"a junction or symbolic link to {target}" : null;
    }

    /// <summary>The attributes of a folder and, if it is a junction or symbolic link, where it points. Tests replace it.</summary>
    internal static Func<DirectoryInfo, (FileAttributes Attributes, string? Target)> Inspect { get; set; } = InspectFolder;

    private static (FileAttributes, string?) InspectFolder(DirectoryInfo info)
    {
        var attributes = info.Attributes;
        if ((attributes & FileAttributes.ReparsePoint) == 0)
        {
            return (attributes, null);
        }

        try
        {
            return (attributes, info.LinkTarget); // null for the reparse points of cloud folders and the like
        }
        catch (IOException)
        {
            return (attributes, "(unreadable target)"); // a reparse point that cannot be read is not trusted
        }
    }

    /// <summary>Why a folder from <paramref name="outRoot"/> down to <paramref name="destination"/> is a link, or null if none is.</summary>
    private static string? LinkBelow(string outRoot, string destination)
    {
        var root = PathGuard.Normalise(outRoot);
        var current = root;
        var relative = Path.GetRelativePath(root, PathGuard.Normalise(destination));
        var parts = relative == "." ? Array.Empty<string>() : relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Contains(".."))
        {
            return $"the destination {destination} is not below the output folder at all";
        }

        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            if (DescribeLink(current) is { } description)
            {
                return $"the folder {current} is {description}";
            }
        }

        return null;
    }

    /// <summary>One destination folder as it was when it was first needed, kept up to date by this run's own copies.</summary>
    private sealed class FolderIndex
    {
        private readonly Dictionary<string, List<Existing>> _byStem = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _next = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

        public static FolderIndex Load(string folder)
        {
            var index = new FolderIndex();
            var dir = new DirectoryInfo(folder);
            if (dir.Exists)
            {
                foreach (var file in dir.EnumerateFiles())
                {
                    index.Add(file.Name, file.FullName, file.Length, file.LastWriteTimeUtc);
                }
            }

            return index;
        }

        /// <summary>The files that are this name or this name with a " (N)" number.</summary>
        public List<Existing>? Candidates(string stem, string extension) =>
            _byStem.GetValueOrDefault(Key(stem, extension));

        /// <summary>The first number to try when looking for a free name for this stem.</summary>
        public int NextNumber(string stem, string extension) => _next.GetValueOrDefault(Key(stem, extension), 1);

        public void Added(string fileName, string path, long length, DateTime lastWriteUtc, int nextNumber, string stem, string extension)
        {
            Add(fileName, path, length, lastWriteUtc);
            _next[Key(stem, extension)] = nextNumber;
        }

        private void Add(string fileName, string path, long length, DateTime lastWriteUtc)
        {
            var extension = Path.GetExtension(fileName);
            var stem = fileName[..^extension.Length];
            var entry = new Existing(path, length, lastWriteUtc);
            Names.Add(fileName);
            Put(Key(stem, extension), entry);
            if (StripNumber(stem) is { } baseStem)
            {
                Put(Key(baseStem, extension), entry);
            }
        }

        private void Put(string key, Existing entry)
        {
            if (!_byStem.TryGetValue(key, out var list))
            {
                _byStem[key] = list = [];
            }

            list.Add(entry);
        }

        private static string Key(string stem, string extension) => stem + "\0" + extension;

        /// <summary>"photo (3)" gives "photo"; anything else gives null.</summary>
        private static string? StripNumber(string stem)
        {
            if (!stem.EndsWith(')'))
            {
                return null;
            }

            var open = stem.LastIndexOf(" (", StringComparison.Ordinal);
            if (open < 0 || open + 2 >= stem.Length - 1)
            {
                return null;
            }

            for (var i = open + 2; i < stem.Length - 1; i++)
            {
                if (!char.IsAsciiDigit(stem[i]))
                {
                    return null;
                }
            }

            return stem[..open];
        }
    }

    /// <summary>A file already in a destination folder. Its content hash is only worked out if a copy could be the same file.</summary>
    private sealed class Existing(string path, long length, DateTime lastWriteUtc)
    {
        private string? _hash;
        private bool _failed;

        public string Path { get; } = path;

        public long Length { get; } = length;

        public DateTime LastWriteUtc { get; } = lastWriteUtc;

        public string? Hash()
        {
            if (_hash is null && !_failed)
            {
                try
                {
                    _hash = SafeFiles.Sha256(Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _failed = true; // cannot be compared, so it does not count as the same file
                }
            }

            return _hash;
        }
    }
}
