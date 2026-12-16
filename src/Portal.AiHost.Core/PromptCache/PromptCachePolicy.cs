namespace Portal.AiHost.Core.PromptCache;

/// <summary>One persisted KV slot file in the Host's own prompt-cache directory.</summary>
public sealed record PromptCacheEntry(
    string FileName,
    long SizeBytes,
    DateTimeOffset LastUsedUtc,
    bool IsPinned);

/// <summary>
/// Pure policy for llama-server prompt caching: validates that slot-save paths stay inside the Host's own data root
/// and computes deterministic LRU eviction plans within a disk budget.
/// </summary>
public static class PromptCachePolicy
{
    public const long DefaultMaxBytes = 2L * 1024 * 1024 * 1024; // 2 GiB
    public const int MinRestoreTokens = 256;

    /// <summary>Returns the slot-save directory strictly inside <paramref name="dataDirectory"/>.</summary>
    public static string SlotSaveDirectory(string dataDirectory, string instanceKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceKey);

        var safeKey = SanitizeKey(instanceKey);
        var root = Path.GetFullPath(dataDirectory);
        var target = Path.GetFullPath(Path.Combine(root, "prompt-cache", "slots", safeKey));
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!target.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Prompt cache directory must remain inside the Host data root.");

        return target;
    }

    /// <summary>
    /// Computes which unpinned entries to evict (oldest first) so total bytes plus <paramref name="incomingBytes"/>
    /// fit within <paramref name="maxBytes"/>. Pinned entries are never evicted.
    /// </summary>
    public static IReadOnlyList<string> PlanEvictions(
        IReadOnlyList<PromptCacheEntry> entries,
        long incomingBytes,
        long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (maxBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));

        long total = entries.Sum(e => Math.Max(0, e.SizeBytes)) + Math.Max(0, incomingBytes);
        if (total <= maxBytes)
            return [];

        var toEvict = new List<string>();
        foreach (var entry in entries.Where(e => !e.IsPinned).OrderBy(e => e.LastUsedUtc))
        {
            if (total <= maxBytes)
                break;
            toEvict.Add(entry.FileName);
            total -= Math.Max(0, entry.SizeBytes);
        }

        return toEvict;
    }

    private static string SanitizeKey(string raw)
    {
        Span<char> buf = stackalloc char[Math.Min(raw.Length, 64)];
        int n = 0;
        foreach (var c in raw)
        {
            if (n >= buf.Length) break;
            buf[n++] = char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_';
        }

        return n == 0 ? "default" : new string(buf[..n]);
    }
}
