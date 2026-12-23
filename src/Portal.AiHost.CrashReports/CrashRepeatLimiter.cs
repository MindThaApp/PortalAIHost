namespace Portal.AiHost.CrashReports;

/// <summary>
/// Keeps one fault from being sent again and again: the same key goes at most once per <paramref name="interval"/> (the held-back
/// repeats are counted and given with the next one), and at most <paramref name="limit"/> reports go in one interval altogether.
/// Safe from any thread.
/// </summary>
internal sealed class CrashRepeatLimiter(TimeSpan interval, int limit, TimeProvider? time = null)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _seen = new(StringComparer.Ordinal);
    private readonly Queue<DateTimeOffset> _sent = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>True when the fault may go now; <paramref name="skipped"/> is how many repeats were held back since the last one.</summary>
    public bool TryAcquire(string key, out int skipped)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            skipped = 0;
            var now = _time.GetUtcNow();
            while (_sent.TryPeek(out var first) && now - first >= interval)
            {
                _sent.Dequeue();
            }

            var known = _seen.TryGetValue(key, out var entry);
            if (_sent.Count >= limit || (known && now - entry.Last < interval))
            {
                // A new fault over the total is not remembered, so the list stays small and the fault can go in the next interval.
                if (known)
                {
                    _seen[key] = entry with { Skipped = entry.Skipped + 1 };
                }

                return false;
            }

            skipped = entry.Skipped;
            // The host runs for weeks: forget faults that have been quiet for a day.
            foreach (var old in _seen.Where(p => now - p.Value.Last >= interval + TimeSpan.FromDays(1)).Select(static p => p.Key).ToList())
            {
                _seen.Remove(old);
            }

            _seen[key] = new Entry(now, 0);
            _sent.Enqueue(now);
            return true;
        }
    }

    private readonly record struct Entry(DateTimeOffset Last, int Skipped);
}
