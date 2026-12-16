using Portal.AiHost.Core.PromptCache;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class PromptCachePolicyTests
{
    [Fact]
    public void SlotSaveDirectory_stays_inside_data_root_even_with_traversal_chars()
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), "pah-pc-root");
        var dir = PromptCachePolicy.SlotSaveDirectory(dataRoot, @"..\..\evil/slot");
        Assert.StartsWith(Path.GetFullPath(dataRoot), dir, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("prompt-cache", dir, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("..", dir, StringComparison.Ordinal);
    }

    [Fact]
    public void PlanEvictions_evicts_oldest_unpinned_entries_and_never_evicts_pinned()
    {
        var t0 = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var entries = new PromptCacheEntry[]
        {
            new("pinned.kvbin", 600, t0.AddMinutes(-30), IsPinned: true),
            new("old.kvbin", 400, t0.AddMinutes(-20), IsPinned: false),
            new("mid.kvbin", 400, t0.AddMinutes(-10), IsPinned: false),
            new("new.kvbin", 400, t0, IsPinned: false),
        };

        var evict = PromptCachePolicy.PlanEvictions(entries, incomingBytes: 300, maxBytes: 1300);
        Assert.Equal(["old.kvbin", "mid.kvbin"], evict);
    }
}
