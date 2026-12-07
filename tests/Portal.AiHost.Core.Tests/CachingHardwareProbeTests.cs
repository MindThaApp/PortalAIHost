using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Tests;

public sealed class CachingHardwareProbeTests
{
    private sealed class FakeTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class CountingProbe : IHardwareProbe
    {
        public int ProbeCalls;
        public int MemoryCalls;
        public bool Battery;
        public bool ThrowNext;
        public TaskCompletionSource? Gate;

        public bool IsOnBattery => Battery;

        public MemorySnapshot GetMemory()
        {
            MemoryCalls++;
            return new MemorySnapshot(16L << 30, 8L << 30, [4L << 30]);
        }

        public async Task<HardwareProfile> ProbeAsync(CancellationToken ct)
        {
            var n = Interlocked.Increment(ref ProbeCalls);
            if (Gate is { } g) await g.Task.WaitAsync(ct);
            if (ThrowNext)
            {
                ThrowNext = false;
                throw new InvalidOperationException("probe failed");
            }

            return new HardwareProfile("windows", "x64", 8, 16L << 30, [], [], "fp-" + n);
        }
    }

    [Fact]
    public async Task Coalesces_concurrent_probes_and_caches_within_ttl()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var inner = new CountingProbe { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var cache = new CachingHardwareProbe(inner, TimeSpan.FromSeconds(5), time);

        var t1 = cache.ProbeAsync(CancellationToken.None);
        var t2 = cache.ProbeAsync(CancellationToken.None);
        inner.Gate.SetResult();
        var results = await Task.WhenAll(t1, t2);

        Assert.Equal(1, inner.ProbeCalls);
        Assert.Equal("fp-1", results[0].Fingerprint);
        Assert.Equal("fp-1", results[1].Fingerprint);

        time.Advance(TimeSpan.FromSeconds(3));
        var cached = await cache.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner.ProbeCalls);
        Assert.Equal("fp-1", cached.Fingerprint);

        time.Advance(TimeSpan.FromSeconds(3));
        var refreshed = await cache.ProbeAsync(CancellationToken.None);
        Assert.Equal(2, inner.ProbeCalls);
        Assert.Equal("fp-2", refreshed.Fingerprint);
    }

    [Fact]
    public async Task Failed_probe_does_not_poison_cache_and_live_memory_is_uncached()
    {
        var inner = new CountingProbe { ThrowNext = true };
        var cache = new CachingHardwareProbe(inner, TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.ProbeAsync(CancellationToken.None));
        var ok = await cache.ProbeAsync(CancellationToken.None);
        Assert.Equal("fp-2", ok.Fingerprint);

        _ = cache.GetMemory();
        _ = cache.GetMemory();
        Assert.Equal(2, inner.MemoryCalls);

        inner.Battery = true;
        Assert.True(cache.IsOnBattery);
    }
}
