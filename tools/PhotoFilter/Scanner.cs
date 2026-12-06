using System.IO.Enumeration;

namespace PhotoFilter;

/// <summary>What a folder scan found.</summary>
internal sealed class ScanResult
{
    public List<ScanItem> Items { get; } = [];

    /// <summary>Files of other types, counted by lower-case extension.</summary>
    public SortedDictionary<string, int> OtherExtensions { get; } = new(StringComparer.Ordinal);

    public int TooSmall { get; set; }
    public int TooLarge { get; set; }
}

/// <summary>Finds picture files below some folders. Read-only: it only lists directories.</summary>
internal static class Scanner
{
    public const long DefaultMinBytes = 20 * 1024;
    public const long DefaultMaxBytes = 64L * 1024 * 1024;

    private static readonly HashSet<string> PictureExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp",
    };

    public static bool IsPicture(string path) => PictureExtensions.Contains(Path.GetExtension(path));

    public static ScanResult Scan(IEnumerable<string> directories, long minBytes, long maxBytes, CancellationToken ct)
    {
        var result = new ScanResult();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint, // do not follow links; hidden and system files are fine
            ReturnSpecialDirectories = false,
        };
        foreach (var root in directories)
        {
            var full = Path.GetFullPath(root);
            var enumerable = new FileSystemEnumerable<ScanItem>(full,
                (ref FileSystemEntry e) => new ScanItem(e.ToFullPath(), e.Length, e.LastWriteTimeUtc.UtcTicks), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory,
            };
            foreach (var item in enumerable)
            {
                ct.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(item.Path).ToLowerInvariant();
                if (!PictureExtensions.Contains(ext))
                {
                    var key = ext.Length == 0 ? "(none)" : ext;
                    result.OtherExtensions[key] = result.OtherExtensions.GetValueOrDefault(key) + 1;
                    continue;
                }

                if (!seen.Add(item.Path))
                {
                    continue;
                }

                if (item.Size < minBytes)
                {
                    result.TooSmall++;
                }
                else if (item.Size > maxBytes)
                {
                    result.TooLarge++;
                }
                else
                {
                    result.Items.Add(item);
                }
            }
        }

        return result;
    }
}
