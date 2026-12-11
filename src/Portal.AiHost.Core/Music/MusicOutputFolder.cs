using System.Globalization;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Music;

/// <summary>
/// The Host-owned folders of music and stems jobs: results in <c>generated\music</c> and <c>generated\stems</c>, and one
/// work folder per job in <c>work\&lt;job id&gt;</c>, all under the Host's data folder. Results get new unique names
/// (<c>&lt;yyyyMMdd-HHmmss&gt;-&lt;job id&gt;-&lt;role&gt;.&lt;ext&gt;</c>) and are moved in without ever replacing a file.
/// Deletes touch only work folders and result files whose names match the Host's own patterns, inside these folders.
/// </summary>
public sealed partial class MusicOutputFolder
{
    [GeneratedRegex("^(mus|stm)_[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex JobIdPattern();

    [GeneratedRegex(@"^\d{8}-\d{6}-(mus|stm)_[0-9a-f]{32}-[a-z0-9_]{1,32}( \(\d{1,3}\))?\.(wav|flac|mp3)$", RegexOptions.CultureInvariant)]
    private static partial Regex ResultPattern();

    [GeneratedRegex("^[a-z0-9_]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex RolePattern();

    /// <param name="dataRoot">The Host's data folder.</param>
    public MusicOutputFolder(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        var root = Path.GetFullPath(dataRoot);
        MusicFolder = Path.Combine(root, "generated", "music");
        StemsFolder = Path.Combine(root, "generated", "stems");
        WorkRoot = Path.Combine(root, "work");
    }

    public string MusicFolder { get; }
    public string StemsFolder { get; }
    public string WorkRoot { get; }

    public static bool IsJobId(string id) => JobIdPattern().IsMatch(id);

    public string ResultsFolder(bool stems) => stems ? StemsFolder : MusicFolder;

    /// <summary>Creates the job's own work folder (new and empty; a folder of that name left by a crash is cleaned first).</summary>
    public string CreateWorkFolder(string jobId)
    {
        var dir = WorkFolderOf(jobId);
        if (Directory.Exists(dir))
        {
            CleanWorkFolder(dir);
        }

        Directory.CreateDirectory(dir);
        return dir;
    }

    private string WorkFolderOf(string jobId) =>
        IsJobId(jobId) ? Path.Combine(WorkRoot, jobId) : throw new ArgumentException("Not a music job id.", nameof(jobId));

    /// <summary>Removes a job's work folder: only a folder directly under the work root named like a music or stems job.</summary>
    public bool CleanWorkFolder(string path)
    {
        var full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetDirectoryName(full), WorkRoot, StringComparison.OrdinalIgnoreCase) ||
            !IsJobId(Path.GetFileName(full)))
        {
            return false;
        }

        if (Directory.Exists(full))
        {
            Directory.Delete(full, recursive: true);
        }

        return true;
    }

    /// <summary>At start (no job is live): removes the work folders the Host's own jobs left behind. Returns how many went.</summary>
    public int SweepWork()
    {
        if (!Directory.Exists(WorkRoot))
        {
            return 0;
        }

        var removed = 0;
        foreach (var dir in Directory.EnumerateDirectories(WorkRoot))
        {
            if (IsJobId(Path.GetFileName(dir)) && CleanWorkFolder(dir))
            {
                removed++;
            }
        }

        return removed;
    }

    /// <summary>The result file name of one output (without a collision suffix).</summary>
    public static string ResultName(string jobId, string role, string extension, DateTimeOffset createdAt)
    {
        if (!IsJobId(jobId) || !RolePattern().IsMatch(role) || !MusicFormats.IsKnown(extension))
        {
            throw new ArgumentException("Not a music result name.");
        }

        return createdAt.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + jobId + "-" + role + "." + extension;
    }

    /// <summary>
    /// Moves a finished file from the job's work folder into the results folder under a new unique name and returns the
    /// new path. Never replaces a file: an existing name gets " (2)", " (3)"... The work file must sit in the job's work folder.
    /// </summary>
    public string Publish(string workFile, bool stems, string jobId, string role, string extension, DateTimeOffset createdAt)
    {
        var src = Path.GetFullPath(workFile);
        if (!string.Equals(Path.GetDirectoryName(src), WorkFolderOf(jobId), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only a file of the job's own work folder can be published.");
        }

        var folder = ResultsFolder(stems);
        Directory.CreateDirectory(folder);
        var name = ResultName(jobId, role, extension, createdAt);
        var stem = Path.GetFileNameWithoutExtension(name);
        for (var n = 1; n < 1000; n++)
        {
            var dest = Path.Combine(folder, n == 1 ? name : string.Create(CultureInfo.InvariantCulture, $"{stem} ({n}).{extension}"));
            if (File.Exists(dest))
            {
                continue;
            }

            try
            {
                File.Move(src, dest, overwrite: false);
                return dest;
            }
            catch (IOException) when (File.Exists(dest) && File.Exists(src))
            {
                // Taken between the check and the move: try the next name.
            }
        }

        throw new IOException("No free result name.");
    }

    /// <summary>
    /// Deletes one result file the Host made: only in the music or stems results folder and only when the name matches
    /// the Host's own result pattern. False when it did not go (or was not the Host's).
    /// </summary>
    public bool DeleteResult(string path)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!(string.Equals(dir, MusicFolder, StringComparison.OrdinalIgnoreCase) || string.Equals(dir, StemsFolder, StringComparison.OrdinalIgnoreCase)) ||
            !ResultPattern().IsMatch(Path.GetFileName(full)))
        {
            return false;
        }

        if (File.Exists(full))
        {
            File.Delete(full);
        }

        return true;
    }

    /// <summary>
    /// "Clear music results": deletes the Host's own result files (names that match the result pattern, directly inside the music
    /// and stems results folders; nothing in a sub folder, nothing else) that are older than <paramref name="olderThan"/> (null: all).
    /// Links are skipped. A file that cannot be deleted is left. Returns how many files and bytes went.
    /// </summary>
    public (int Files, long Bytes) ClearResults(TimeSpan? olderThan, DateTimeOffset now)
    {
        var files = 0;
        long bytes = 0;
        foreach (var folder in new[] { MusicFolder, StemsFolder })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            IEnumerable<string> names;
            try
            {
                names = Directory.EnumerateFiles(folder).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var path in names)
            {
                try
                {
                    var info = new FileInfo(path);
                    if (!ResultPattern().IsMatch(info.Name) || info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                        || (olderThan is { } age && now - new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) < age))
                    {
                        continue;
                    }

                    var length = info.Length;
                    if (DeleteResult(path))
                    {
                        files++;
                        bytes += length;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // In use or protected: left alone.
                }
            }
        }

        return (files, bytes);
    }

    /// <summary>How many result files <see cref="ClearResults"/> would delete now and their size. Deletes nothing.</summary>
    public (int Files, long Bytes) CountResults()
    {
        var files = 0;
        long bytes = 0;
        foreach (var folder in new[] { MusicFolder, StemsFolder })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            try
            {
                foreach (var path in Directory.EnumerateFiles(folder))
                {
                    var info = new FileInfo(path);
                    if (ResultPattern().IsMatch(info.Name) && !info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        files++;
                        bytes += info.Length;
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be read counts as empty.
            }
        }

        return (files, bytes);
    }

    /// <summary>True when the name is one the Host gives its music and stems results.</summary>
    public static bool IsResultName(string fileName) => ResultPattern().IsMatch(fileName);
}
