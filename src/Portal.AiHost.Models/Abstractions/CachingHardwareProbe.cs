namespace Portal.AiHost.Core.Abstractions;

/// <summary>
/// Coalesces concurrent <see cref="ProbeAsync"/> calls and caches the hardware inventory for a short TTL so startup
/// and initial status/health/catalogue checks share one DXGI and drive scan. Live memory (<see cref="GetMemory"/>)
/// and battery state (<see cref="IsOnBattery"/>) are never cached.
/// </summary>
public sealed class CachingHardwareProbe : IHardwareProbe
{
    private readonly IHardwareProbe _inner;
    private readonly TimeSpan _ttl;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private HardwareProfile? _cached;
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;
    private Task<HardwareProfile>? _inFlight;

    public CachingHardwareProbe(IHardwareProbe inner, TimeSpan ttl, TimeProvider? time = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _ttl = ttl < TimeSpan.Zero ? TimeSpan.Zero : ttl;
        _time = time ?? TimeProvider.System;
    }

    public bool IsOnBattery => _inner.IsOnBattery;

    public MemorySnapshot GetMemory() => _inner.GetMemory();

    public Task<HardwareProfile> ProbeAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Task<HardwareProfile> task;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_cached is { } hit && now - _cachedAt < _ttl)
            {
                return Task.FromResult(hit);
            }

            if (_inFlight is { IsCompleted: false } running)
            {
                task = running;
            }
            else
            {
                task = ProbeCoreAsync();
                _inFlight = task;
            }
        }

        return ct.CanBeCanceled ? task.WaitAsync(ct) : task;
    }

    private async Task<HardwareProfile> ProbeCoreAsync()
    {
        try
        {
            var profile = await _inner.ProbeAsync(CancellationToken.None).ConfigureAwait(false);
            lock (_gate)
            {
                _cached = profile;
                _cachedAt = _time.GetUtcNow();
                _inFlight = null;
            }

            return profile;
        }
        catch
        {
            lock (_gate)
            {
                _inFlight = null;
            }

            throw;
        }
    }
}
