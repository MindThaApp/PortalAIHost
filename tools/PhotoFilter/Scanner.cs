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

    /// <summary>Online-only files (OneDrive and similar placeholders). They are never read, so nothing is downloaded.</summary>
    public int CloudPlaceholders { get; set; }

    /// <summary>
    /// Pictures whose names are not valid text (an unpaired surrogate can exist on NTFS). They cannot be stored or written
    /// to a csv exactly, so they are skipped and listed here with each bad character shown as a \uXXXX escape.
    /// </summary>
    public List<string> InvalidNames { get; } = [];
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

    private const FileAttributes CloudMask =
        FileAttributes.Offline | (FileAttributes)0x00040000 /* recall on open */ | (FileAttributes)0x00400000 /* recall on data access */;

    /// <summary>The text with every unpaired surrogate written as a \uXXXX escape; null if the text is valid.</summary>
    public static string? EscapeIfInvalid(string text)
    {
        System.Text.StringBuilder? sb = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var bad = false;
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    sb?.Append(c).Append(text[i + 1]);
                    i++;
                    continue;
                }

                bad = true;
            }
            else if (char.IsLowSurrogate(c))
            {
                bad = true;
            }

            if (bad)
            {
                sb ??= new System.Text.StringBuilder(text[..i]);
                sb.Append("\\u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                sb?.Append(c);
            }
        }

        return sb?.ToString();
    }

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
            var enumerable = new FileSystemEnumerable<(ScanItem Item, FileAttributes Attributes)>(full,
                (ref FileSystemEntry e) => (new ScanItem(e.ToFullPath(), e.Length, e.LastWriteTimeUtc.UtcTicks), e.Attributes), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory,
            };
            foreach (var (item, attributes) in enumerable)
            {
                ct.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(item.Path).ToLowerInvariant();
                if (!PictureExtensions.Contains(ext))
                {
                    var key = ext.Length == 0 ? "(none)" : ext;
                    result.OtherExtensions[key] = result.OtherExtensions.GetValueOrDefault(key) + 1;
                    continue;
                }

                if (EscapeIfInvalid(item.Path) is { } escaped)
                {
                    result.InvalidNames.Add(escaped);
                    continue;
                }

                if (!seen.Add(item.Path))
                {
                    continue;
                }

                if ((attributes & CloudMask) != 0)
                {
                    result.CloudPlaceholders++;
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
