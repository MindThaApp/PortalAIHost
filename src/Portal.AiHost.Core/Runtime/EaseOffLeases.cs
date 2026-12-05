namespace Portal.AiHost.Core.Runtime;

/// <summary>
/// The ease-off requests apps have made (POST /host/ease-off). One lease per app: a new request from the same app
/// replaces its earlier one (that is how it is renewed), a DELETE ends only the caller's own, and a lease that is
/// not renewed ends on its own when its time to live passes. Memory only; nothing is saved.
/// Reserved memory is capped per lease and in total with overflow-safe saturating addition.
/// </summary>
public sealed class EaseOffLeases(TimeProvider time, Func<long>? maxReservedBytes = null)
{
    public const int MinTtlMs = 1000;
    public const int MaxTtlMs = 120_000;
    public const int MaxReasonLength = 40;
    public const int MaxLeases = 64;

    /// <summary>Default cap (32 GiB) when physical RAM is unknown.</summary>
    public const long DefaultMaxReservedBytes = 32L * 1024 * 1024 * 1024;

    /// <summary>Lower bound for the RAM-derived cap (1 GiB) on tiny test profiles.</summary>
    public const long MinRamCapBytes = 1L * 1024 * 1024 * 1024;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Lease> _leases = new(StringComparer.Ordinal);

    private sealed record Lease(string Reason, DateTimeOffset Expires, long ReservedBytes);

    private long EffectiveCap()
    {
        var cap = maxReservedBytes?.Invoke() ?? DefaultMaxReservedBytes;
        return cap <= 0 ? 0 : cap;
    }

    /// <summary>Clamps a time to live into the allowed range.</summary>
    public static int ClampTtl(int ttlMs) => Math.Clamp(ttlMs, MinTtlMs, MaxTtlMs);

    /// <summary>Clamps a requested reservation to <c>[0, cap]</c>.</summary>
    public static long ClampReservedBytes(long? reservedBytes, long cap)
    {
        if (reservedBytes is not { } value || value <= 0 || cap <= 0)
        {
            return 0;
        }

        return Math.Min(value, cap);
    }

    /// <summary>A reason made of letters, digits, underscore and dash only, so it is safe to log and report.</summary>
    public static string CleanReason(string? reason)
    {
        var chars = (reason ?? "").Trim().Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            .Take(MaxReasonLength).ToArray();
        return chars.Length == 0 ? "busy" : new string(chars);
    }

    /// <summary>Starts or renews the app's lease. Returns false when too many apps hold one already.</summary>
    public bool Set(string appId, string? reason, int ttlMs, long? reservedBytes)
    {
        var now = time.GetUtcNow();
        var cap = EffectiveCap();
        var clamped = ClampReservedBytes(reservedBytes, cap);
        lock (_lock)
        {
            Prune(now);
            if (!_leases.ContainsKey(appId) && _leases.Count >= MaxLeases)
            {
                return false;
            }

            _leases[appId] = new Lease(CleanReason(reason), now.AddMilliseconds(ClampTtl(ttlMs)), clamped);
            return true;
        }
    }

    /// <summary>Ends the app's own lease. Returns false when it had none.</summary>
    public bool Clear(string appId)
    {
        lock (_lock)
        {
            return _leases.Remove(appId);
        }
    }

    /// <summary>True while any lease has not expired.</summary>
    public bool Any
    {
        get
        {
            lock (_lock)
            {
                Prune(time.GetUtcNow());
                return _leases.Count > 0;
            }
        }
    }

    /// <summary>Memory the apps with a live lease say their own models hold (clamped and overflow-safe).</summary>
    public long ReservedBytes
    {
        get
        {
            var cap = EffectiveCap();
            lock (_lock)
            {
                Prune(time.GetUtcNow());
                long total = 0;
                foreach (var lease in _leases.Values)
                {
                    var add = ClampReservedBytes(lease.ReservedBytes, cap);
                    if (total >= cap - add)
                    {
                        return cap;
                    }

                    total += add;
                }

                return total;
            }
        }
    }

    /// <summary>The soonest moment a lease ends, or null when there are none (so a caller knows when to look again).</summary>
    public DateTimeOffset? NextExpiry
    {
        get
        {
            lock (_lock)
            {
                Prune(time.GetUtcNow());
                return _leases.Count == 0 ? null : _leases.Values.Min(l => l.Expires);
            }
        }
    }

    private void Prune(DateTimeOffset now)
    {
        List<string>? gone = null;
        foreach (var (app, lease) in _leases)
        {
            if (lease.Expires <= now)
            {
                (gone ??= []).Add(app);
            }
        }

        if (gone is not null)
        {
            foreach (var app in gone)
            {
                _leases.Remove(app);
            }
        }
    }
}
