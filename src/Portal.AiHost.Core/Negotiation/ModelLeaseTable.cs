using System.Security.Cryptography;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Negotiation;

/// <summary>
/// Model leases (docs/specs/model-negotiation.md 3.3). A lease holds its slot in the residency pool: while held, the
/// model is never evicted and not unloaded for being idle. A lease ends when released, when the PC owner ends it, when its
/// app is paused or its access revoked, or when no heartbeat came before <c>expires_at</c> (the reaper, or any read).
/// Bound to the app and device that took it. Memory only; ids and names only, never prompts or paths.
/// </summary>
public sealed class ModelLeaseTable(TimeProvider time, ModelResidencyPool? pool = null)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Lease> _leases = new(StringComparer.Ordinal);

    /// <summary>Raised outside the lock after a lease ended (slot key), so waiting negotiations can try again.</summary>
    public event Action<string>? Released;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _leases.Count;
            }
        }
    }

    /// <summary>Takes a lease on a slot for an app (and device). <paramref name="ttlSec"/> is clamped to 30..1800.</summary>
    public ModelLeaseInfo Acquire(string appId, string? appName, string? deviceId, string modelId, string slot, string priority, int ttlSec)
    {
        ArgumentException.ThrowIfNullOrEmpty(appId);
        ArgumentException.ThrowIfNullOrEmpty(modelId);
        ArgumentException.ThrowIfNullOrEmpty(slot);
        var ttl = Math.Clamp(ttlSec, NegotiationDefaults.MinLeaseTtlSec, NegotiationDefaults.MaxLeaseTtlSec);
        var lease = new Lease
        {
            Id = "lease_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)),
            AppId = appId,
            AppName = appName,
            DeviceId = deviceId,
            ModelId = modelId,
            Slot = slot,
            Priority = priority == PriorityValues.Batch ? PriorityValues.Batch : PriorityValues.Interactive,
            TtlSec = ttl,
            ExpiresAt = time.GetUtcNow().AddSeconds(ttl),
            Hold = pool?.HoldLease(slot),
        };
        lock (_lock)
        {
            _leases[lease.Id] = lease;
        }

        return lease.ToInfo(admin: false);
    }

    /// <summary>Renews a lease of this caller by its lifetime. Null when unknown, expired or someone else's.</summary>
    public ModelLeaseInfo? Heartbeat(string leaseId, string appId, string? deviceId)
    {
        Sweep();
        lock (_lock)
        {
            if (!_leases.TryGetValue(leaseId, out var lease) || !lease.IsOwnedBy(appId, deviceId))
            {
                return null;
            }

            lease.ExpiresAt = time.GetUtcNow().AddSeconds(lease.TtlSec);
            return lease.ToInfo(admin: false);
        }
    }

    /// <summary>Releases a lease of this caller. False when unknown, already ended or someone else's.</summary>
    public bool Release(string leaseId, string appId, string? deviceId) =>
        EndWhere(l => l.Id == leaseId && l.IsOwnedBy(appId, deviceId)) > 0;

    /// <summary>The PC owner ends a lease (admin pipe).</summary>
    public bool ForceRelease(string leaseId) => EndWhere(l => l.Id == leaseId) > 0;

    /// <summary>Ends every lease of an app (paused or access revoked). Returns how many ended.</summary>
    public int ExpireForApp(string appId) => EndWhere(l => l.AppId == appId);

    /// <summary>Ends every lease of a paired device. Returns how many ended.</summary>
    public int ExpireForDevice(string deviceId) => EndWhere(l => l.DeviceId == deviceId);

    /// <summary>Ends every lease whose holder may no longer call the host (app paused, access revoked, device removed).</summary>
    public int ExpireInactive(Func<string, string?, bool> isActive)
    {
        ArgumentNullException.ThrowIfNull(isActive);
        return EndWhere(l => !isActive(l.AppId, l.DeviceId));
    }

    /// <summary>Ends every lease on a slot (the PC owner unloaded it). Returns how many ended.</summary>
    public int ExpireForSlot(string slot) => EndWhere(l => l.Slot == slot);

    /// <summary>Ends every lease whose time is up. Returns how many ended.</summary>
    public int Sweep()
    {
        var now = time.GetUtcNow();
        return EndWhere(l => now >= l.ExpiresAt);
    }

    /// <summary>The caller's own live leases, soonest expiry first.</summary>
    public List<ModelLeaseInfo> ListFor(string appId, string? deviceId)
    {
        Sweep();
        lock (_lock)
        {
            return [.. _leases.Values.Where(l => l.IsOwnedBy(appId, deviceId)).OrderBy(l => l.ExpiresAt).ThenBy(l => l.Id, StringComparer.Ordinal)
                .Select(l => l.ToInfo(admin: false))];
        }
    }

    /// <summary>Every live lease with its holder (admin pipe).</summary>
    public List<ModelLeaseInfo> ListAll()
    {
        Sweep();
        lock (_lock)
        {
            return [.. _leases.Values.OrderBy(l => l.ExpiresAt).ThenBy(l => l.Id, StringComparer.Ordinal).Select(l => l.ToInfo(admin: true))];
        }
    }

    /// <summary>Live leases on a slot.</summary>
    public int CountFor(string slot)
    {
        lock (_lock)
        {
            return _leases.Values.Count(l => l.Slot == slot);
        }
    }

    private int EndWhere(Func<Lease, bool> match)
    {
        List<Lease> ended;
        lock (_lock)
        {
            ended = [.. _leases.Values.Where(match)];
            foreach (var l in ended)
            {
                _leases.Remove(l.Id);
            }
        }

        foreach (var l in ended)
        {
            l.Hold?.Dispose();
            Released?.Invoke(l.Slot);
        }

        return ended.Count;
    }

    private sealed class Lease
    {
        public required string Id { get; init; }
        public required string AppId { get; init; }
        public string? AppName { get; init; }
        public string? DeviceId { get; init; }
        public required string ModelId { get; init; }
        public required string Slot { get; init; }
        public required string Priority { get; init; }
        public int TtlSec { get; init; }
        public DateTimeOffset ExpiresAt { get; set; }
        public IDisposable? Hold { get; init; }

        public bool IsOwnedBy(string appId, string? deviceId) =>
            string.Equals(AppId, appId, StringComparison.Ordinal) && string.Equals(DeviceId, deviceId, StringComparison.Ordinal);

        public ModelLeaseInfo ToInfo(bool admin) => new()
        {
            LeaseId = Id,
            ModelId = ModelId,
            Slot = Slot,
            Priority = Priority,
            ExpiresAt = ExpiresAt,
            TtlSec = TtlSec,
            HeartbeatIntervalSec = Math.Max(1, TtlSec / 3),
            AppId = admin ? AppId : null,
            AppName = admin ? AppName : null,
            DeviceId = admin ? DeviceId : null,
        };
    }
}
