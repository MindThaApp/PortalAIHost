using System.Globalization;
using System.Text.RegularExpressions;

namespace Portal.AiHost.Core.Store;

/// <summary>Parsed identity of one shard from a split GGUF set (<c>name-00001-of-00003.gguf</c>).</summary>
public sealed record SplitGgufPart(
    string Path,
    string Directory,
    string Prefix,
    int PartIndex,
    int TotalParts)
{
    /// <summary>Case-insensitive key matching shards belonging to the same split sequence.</summary>
    public string SequenceKey => string.Create(
        CultureInfo.InvariantCulture,
        $"{Prefix.ToUpperInvariant()}|{TotalParts}");
}

public enum SplitShardProblem
{
    None,
    Missing,
    Unreadable,
}

public sealed record SplitShardVerification(
    bool IsComplete,
    int MissingOrUnreadablePart = 0,
    int TotalParts = 0,
    SplitShardProblem Problem = SplitShardProblem.None,
    string? ErrorMessage = null);

public sealed record SplitShardSet(
    string Prefix,
    int TotalParts,
    IReadOnlyDictionary<int, string> ShardsByIndex,
    IReadOnlyList<int> MissingIndices,
    IReadOnlyList<string> OrderedPresentPaths)
{
    public bool IsComplete => MissingIndices.Count == 0 && ShardsByIndex.Count == TotalParts;

    public string? PrimaryPath =>
        ShardsByIndex.TryGetValue(1, out var p1)
            ? p1
            : (OrderedPresentPaths.Count > 0 ? OrderedPresentPaths[0] : null);

    public string FormatMissingMessage() => MissingIndices.Count > 0
        ? SplitGguf.FormatMissingPartMessage(MissingIndices[0], TotalParts)
        : string.Empty;
}

public sealed record SplitShardSummary(
    string Prefix,
    int TotalParts,
    IReadOnlyDictionary<int, string> PresentShardsByIndex,
    IReadOnlyList<int> MissingParts,
    string? PrimaryPath);

/// <summary>
/// Helpers for recognizing, grouping, ordering, and verifying split GGUF shard sets
/// (<c>*-0000N-of-0000M.gguf</c>, case-insensitive).
/// </summary>
public static partial class SplitGguf
{
    [GeneratedRegex(@"^(?<prefix>.+)-(?<part>\d{5})-of-(?<total>\d{5})\.gguf$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SplitFileRegex();

    public static bool TryParse(string pathOrFileName, out SplitGgufPart part)
    {
        part = null!;
        if (string.IsNullOrWhiteSpace(pathOrFileName))
        {
            return false;
        }

        var fileName = Path.GetFileName(pathOrFileName);
        var match = SplitFileRegex().Match(fileName);
        if (!match.Success)
        {
            return false;
        }

        if (!int.TryParse(match.Groups["part"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
            !int.TryParse(match.Groups["total"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var total))
        {
            return false;
        }

        if (total < 2 || index < 1 || index > total)
        {
            return false;
        }

        var directory = Path.GetDirectoryName(pathOrFileName) ?? string.Empty;
        part = new SplitGgufPart(pathOrFileName, directory, match.Groups["prefix"].Value, index, total);
        return true;
    }

    public static bool IsSplitPart(string pathOrFileName) => TryParse(pathOrFileName, out _);

    public static bool IsPrimaryPart(string pathOrFileName) =>
        TryParse(pathOrFileName, out var part) && part.PartIndex == 1;

    public static string FormatShardFileName(string safePrefix, int partIndex, int totalParts) =>
        string.Create(CultureInfo.InvariantCulture, $"{safePrefix}-{partIndex:00000}-of-{totalParts:00000}.gguf");

    public static string FormatMissingPartMessage(int partIndex, int totalParts) =>
        string.Create(CultureInfo.InvariantCulture, $"Part {partIndex} of {totalParts} missing");

    public static string FormatMissingPartsMessage(IReadOnlyList<int> missingIndices, int totalParts) =>
        missingIndices.Count == 0
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"Parts missing: {string.Join(", ", missingIndices)} of {totalParts}");

    public static string FormatUnreadablePartMessage(int partIndex, int totalParts) =>
        string.Create(CultureInfo.InvariantCulture, $"Part {partIndex} of {totalParts} cannot be read");

    /// <summary>Summarizes the split shard count and which 1-based shard numbers are missing on disk.</summary>
    public static SplitShardSummary? SummarizeFiles(IReadOnlyList<string> modelFiles)
    {
        if (modelFiles is null || modelFiles.Count == 0)
        {
            return null;
        }

        SplitGgufPart? anchor = null;
        var present = new Dictionary<int, string>();
        foreach (var file in modelFiles)
        {
            if (!TryParse(file, out var part))
            {
                continue;
            }

            anchor ??= part;
            if (string.Equals(part.SequenceKey, anchor.SequenceKey, StringComparison.OrdinalIgnoreCase) && File.Exists(file))
            {
                present.TryAdd(part.PartIndex, file);
            }
        }

        if (anchor is null)
        {
            return null;
        }

        var missing = new List<int>();
        for (var i = 1; i <= anchor.TotalParts; i++)
        {
            if (!present.ContainsKey(i))
            {
                missing.Add(i);
            }
        }

        var primary = present.TryGetValue(1, out var p1) ? p1 : SelectPrimaryModelFile(modelFiles);
        return new SplitShardSummary(anchor.Prefix, anchor.TotalParts, present, missing, primary);
    }

    /// <summary>Returns the part-1 shard path if present; otherwise falls back to the lowest shard or first path.</summary>
    public static string SelectPrimaryModelFile(IReadOnlyList<string> modelFiles)
    {
        ArgumentNullException.ThrowIfNull(modelFiles);
        if (modelFiles.Count == 0)
        {
            throw new ArgumentException("At least one model file is required.", nameof(modelFiles));
        }

        string? bestSplit = null;
        var bestIndex = int.MaxValue;
        foreach (var file in modelFiles)
        {
            if (TryParse(file, out var part) && part.PartIndex < bestIndex)
            {
                bestIndex = part.PartIndex;
                bestSplit = file;
                if (bestIndex == 1)
                {
                    return bestSplit;
                }
            }
        }

        return bestSplit ?? modelFiles[0];
    }

    /// <summary>Orders split shards ascending (<c>00001..0000M</c>), keeping non-split entries afterward.</summary>
    public static List<T> OrderFiles<T>(IEnumerable<T> items, Func<T, string> pathSelector)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(pathSelector);

        return items
            .Select((item, originalOrder) =>
            {
                var path = pathSelector(item);
                var parsed = TryParse(path, out var part);
                return (
                    Item: item,
                    IsSplitRank: parsed ? 0 : 1,
                    PartIndex: parsed ? part.PartIndex : int.MaxValue,
                    OriginalOrder: originalOrder);
            })
            .OrderBy(x => x.IsSplitRank)
            .ThenBy(x => x.PartIndex)
            .ThenBy(x => x.OriginalOrder)
            .Select(x => x.Item)
            .ToList();
    }

    /// <summary>
    /// Resolves shards for <paramref name="anchorFilePath"/> from its own directory and, if still incomplete,
    /// immediate non-link subdirectories of its parent folder, plus optional deep search roots (watched/own/known folders).
    /// </summary>
    public static SplitShardSet? FindSiblingShardsWithNearbyFolders(
        string anchorFilePath,
        IEnumerable<string>? extraSearchRoots = null,
        IReadOnlyList<string>? seedPaths = null)
    {
        var seeds = seedPaths is { Count: > 0 } ? seedPaths : [anchorFilePath];
        if (!TryParse(anchorFilePath, out var anchor))
        {
            return null;
        }

        var initial = FindSiblingShards(seeds);
        if (initial is null || initial.IsComplete)
        {
            return initial;
        }

        var extraDirs = new List<string>();
        var anchorDir = Path.GetDirectoryName(anchorFilePath);
        var parentDir = string.IsNullOrEmpty(anchorDir) ? null : Directory.GetParent(anchorDir)?.FullName;
        if (!string.IsNullOrEmpty(parentDir) && Directory.Exists(parentDir))
        {
            AddImmediateNonLinkSubdirs(parentDir, extraDirs);
        }

        if (extraSearchRoots is not null)
        {
            foreach (var root in extraSearchRoots)
            {
                if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
                {
                    CollectNonLinkDirsRecursive(root, maxDepth: 4, extraDirs);
                }
            }
        }

        return extraDirs.Count == 0 ? initial : FindSiblingShards(seeds, extraDirs);
    }

    private static void AddImmediateNonLinkSubdirs(string parentDir, List<string> target)
    {
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(parentDir))
            {
                try
                {
                    var di = new DirectoryInfo(sub);
                    if (di.Exists && di.LinkTarget is null && !di.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        target.Add(sub);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void CollectNonLinkDirsRecursive(string root, int maxDepth, List<string> target)
    {
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            try
            {
                var di = new DirectoryInfo(dir);
                if (!di.Exists || di.LinkTarget is not null || di.Attributes.HasFlag(FileAttributes.ReparsePoint) || di.Attributes.HasFlag(FileAttributes.Offline))
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                continue;
            }

            target.Add(dir);
            if (depth >= maxDepth)
            {
                continue;
            }

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    queue.Enqueue((sub, depth + 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Discovers all shards belonging to <paramref name="anchorFilePath"/> in its directory and optional extra directories.
    /// Extra directories only fill missing shard indices so independent complete copies elsewhere stay isolated.
    /// </summary>
    public static SplitShardSet? FindSiblingShards(
        string anchorFilePath,
        IEnumerable<string>? extraSearchDirectories = null) =>
        FindSiblingShards([anchorFilePath], extraSearchDirectories);

    public static SplitShardSet? FindSiblingShards(
        IReadOnlyList<string> seedPaths,
        IEnumerable<string>? extraSearchDirectories = null)
    {
        if (seedPaths is null || seedPaths.Count == 0)
        {
            return null;
        }

        SplitGgufPart? anchor = null;
        var found = new Dictionary<int, string>();
        var searchedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var seed in seedPaths)
        {
            if (!TryParse(seed, out var part))
            {
                continue;
            }

            anchor ??= part;
            if (!string.Equals(part.SequenceKey, anchor.SequenceKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (File.Exists(seed))
            {
                found.TryAdd(part.PartIndex, Path.GetFullPath(seed));
            }
        }

        if (anchor is null)
        {
            return null;
        }

        foreach (var seed in seedPaths)
        {
            var dir = Path.GetDirectoryName(seed);
            if (!string.IsNullOrEmpty(dir))
            {
                CollectFromDirectory(dir, anchor, found, overwriteOnlyMissing: found.Count > 0, searchedDirs);
            }
        }

        if (found.Count < anchor.TotalParts && extraSearchDirectories is not null)
        {
            foreach (var dir in extraSearchDirectories)
            {
                if (string.IsNullOrWhiteSpace(dir))
                {
                    continue;
                }

                CollectFromDirectory(dir, anchor, found, overwriteOnlyMissing: true, searchedDirs);
                if (found.Count >= anchor.TotalParts)
                {
                    break;
                }
            }
        }

        var missing = new List<int>();
        var ordered = new List<string>(found.Count);
        for (var i = 1; i <= anchor.TotalParts; i++)
        {
            if (found.TryGetValue(i, out var path))
            {
                ordered.Add(path);
            }
            else
            {
                missing.Add(i);
            }
        }

        return new SplitShardSet(anchor.Prefix, anchor.TotalParts, found, missing, ordered);
    }

    /// <summary>
    /// Verifies that every shard <c>1..M</c> of a split GGUF model is present and readable on disk before engine launch.
    /// Non-split models pass through untouched.
    /// </summary>
    public static SplitShardVerification VerifyShardsComplete(IReadOnlyList<string> modelFiles)
    {
        if (modelFiles is null || modelFiles.Count == 0)
        {
            return new SplitShardVerification(true);
        }

        SplitGgufPart? anchor = null;
        var byIndex = new Dictionary<int, string>();
        foreach (var file in modelFiles)
        {
            if (!TryParse(file, out var part))
            {
                continue;
            }

            anchor ??= part;
            if (string.Equals(part.SequenceKey, anchor.SequenceKey, StringComparison.OrdinalIgnoreCase))
            {
                byIndex.TryAdd(part.PartIndex, file);
            }
        }

        if (anchor is null)
        {
            return new SplitShardVerification(true);
        }

        // If the manifest only listed part 1 (e.g., an older registration), look alongside it on disk too.
        if (byIndex.Count < anchor.TotalParts)
        {
            var primaryDir = Path.GetDirectoryName(byIndex.Values.First());
            if (!string.IsNullOrEmpty(primaryDir) && Directory.Exists(primaryDir))
            {
                var scanned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                CollectFromDirectory(primaryDir, anchor, byIndex, overwriteOnlyMissing: true, scanned);
            }
        }

        for (var i = 1; i <= anchor.TotalParts; i++)
        {
            if (!byIndex.TryGetValue(i, out var path) || !File.Exists(path))
            {
                return new SplitShardVerification(
                    IsComplete: false,
                    MissingOrUnreadablePart: i,
                    TotalParts: anchor.TotalParts,
                    Problem: SplitShardProblem.Missing,
                    ErrorMessage: FormatMissingPartMessage(i, anchor.TotalParts));
            }

            if (!IsReadableFile(path))
            {
                return new SplitShardVerification(
                    IsComplete: false,
                    MissingOrUnreadablePart: i,
                    TotalParts: anchor.TotalParts,
                    Problem: SplitShardProblem.Unreadable,
                    ErrorMessage: FormatUnreadablePartMessage(i, anchor.TotalParts));
            }
        }

        return new SplitShardVerification(true, TotalParts: anchor.TotalParts);
    }

    private static void CollectFromDirectory(
        string directory,
        SplitGgufPart anchor,
        Dictionary<int, string> found,
        bool overwriteOnlyMissing,
        HashSet<string> searchedDirs)
    {
        var fullDir = Path.GetFullPath(directory);
        if (!searchedDirs.Add(fullDir) || !Directory.Exists(fullDir))
        {
            return;
        }

        IEnumerable<string> candidates;
        try
        {
            candidates = Directory.EnumerateFiles(fullDir, "*.gguf", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return;
        }

        foreach (var candidate in candidates)
        {
            if (!TryParse(candidate, out var parsed))
            {
                continue;
            }

            if (!string.Equals(parsed.SequenceKey, anchor.SequenceKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var fi = new FileInfo(candidate);
                if (!fi.Exists || fi.LinkTarget is not null)
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (overwriteOnlyMissing)
            {
                found.TryAdd(parsed.PartIndex, candidate);
            }
            else
            {
                found[parsed.PartIndex] = candidate;
            }
        }
    }

    private static bool IsReadableFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
