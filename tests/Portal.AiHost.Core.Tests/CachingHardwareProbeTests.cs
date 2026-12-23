using System.Text.Json;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Tests;

public sealed class CachingHardwareProbeTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "PortalAIHost.hwcache-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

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
        public Func<int, HardwareProfile>? ProfileFactory;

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

            if (ProfileFactory is not null)
            {
                return ProfileFactory(n);
            }

            return new HardwareProfile("windows", "x64", 8, 16L << 30, [], [], "fp-" + n);
        }
    }

    private static HardwareEnvironmentStamp MakeStamp(
        long ramBytes = 16L << 30,
        int cores = 8,
        string gpuName = "NVIDIA GeForce RTX 4070",
        string vendor = "nvidia",
        long vramBytes = 12L << 30,
        string driver = "572.16") =>
        new("windows", "x64", cores, ramBytes, [new GpuCacheStamp(gpuName, vendor, vramBytes, driver)]);

    private static HardwareProfile MakeProfile(
        string fingerprint,
        long ramBytes = 16L << 30,
        int cores = 8,
        string gpuName = "NVIDIA GeForce RTX 4070",
        string vendor = "nvidia",
        long vramBytes = 12L << 30,
        string driver = "572.16") =>
        new(
            "windows",
            "x64",
            cores,
            ramBytes,
            [new GpuProfile(gpuName, vendor, "0x1", driver, vramBytes, vramBytes - (1L << 30))],
            [new DriveProfile(@"C:\", "NTFS", 100L << 30)],
            fingerprint);

    private string CachePath() => Path.Combine(_tempDir, CachingHardwareProbe.CacheFileName);

    [Fact]
    public async Task Coalesces_concurrent_probes_and_caches_within_ttl()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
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

    [Fact]
    public async Task Persistent_cache_reuses_remembered_hardware_across_restarts_when_stamp_matches()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var stamp = MakeStamp();
        var inner1 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-" + n) };
        var cache1 = new CachingHardwareProbe(inner1, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");

        var first = await cache1.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner1.ProbeCalls);
        Assert.Equal("fp-1", first.Fingerprint);
        Assert.True(File.Exists(CachePath()));

        // Simulate restart 2 hours later on identical hardware.
        time.Advance(TimeSpan.FromHours(2));
        var inner2 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-restart-" + n) };
        var cache2 = new CachingHardwareProbe(inner2, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");

        var second = await cache2.ProbeAsync(CancellationToken.None);
        Assert.Equal(0, inner2.ProbeCalls);
        Assert.Equal("fp-1", second.Fingerprint);
        Assert.Single(second.Gpus);
        Assert.Equal("NVIDIA GeForce RTX 4070", second.Gpus[0].Name);
    }

    [Fact]
    public async Task Gpu_change_invalidates_remembered_cache_and_reprobes()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var stamp = MakeStamp(gpuName: "NVIDIA GeForce RTX 4060", vramBytes: 8L << 30);
        var inner1 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-4060-" + n, gpuName: "NVIDIA GeForce RTX 4060", vramBytes: 8L << 30) };
        var cache1 = new CachingHardwareProbe(inner1, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");
        await cache1.ProbeAsync(CancellationToken.None);

        // New GPU installed (name and VRAM changed) -> must invalidate and re-probe.
        var newGpuStamp = MakeStamp(gpuName: "NVIDIA GeForce RTX 4090", vramBytes: 24L << 30);
        var inner2 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-4090-" + n, gpuName: "NVIDIA GeForce RTX 4090", vramBytes: 24L << 30) };
        var cache2 = new CachingHardwareProbe(inner2, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => newGpuStamp, time, "1.0.16");

        var result = await cache2.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner2.ProbeCalls);
        Assert.Equal("NVIDIA GeForce RTX 4090", result.Gpus[0].Name);

        // Live GPU swap within in-memory TTL also invalidates immediately.
        var thirdStamp = new HardwareEnvironmentStamp("windows", "x64", 8, 16L << 30, []);
        var inner3 = new CountingProbe { ProfileFactory = n => new HardwareProfile("windows", "x64", 8, 16L << 30, [], [], "fp-nogpu-" + n) };
        var activeStamp = stamp;
        var liveCache = new CachingHardwareProbe(inner3, TimeSpan.FromSeconds(30), cachePath: null, TimeSpan.FromHours(24), () => activeStamp, time, "1.0.16");
        await liveCache.ProbeAsync(CancellationToken.None);
        activeStamp = thirdStamp;
        var afterSwap = await liveCache.ProbeAsync(CancellationToken.None);
        Assert.Equal(2, inner3.ProbeCalls);
        Assert.Empty(afterSwap.Gpus);
    }

    [Fact]
    public async Task Driver_change_invalidates_remembered_cache_and_reprobes()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var oldDriver = MakeStamp(driver: "560.94");
        var inner1 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-560-" + n, driver: "560.94") };
        var cache1 = new CachingHardwareProbe(inner1, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => oldDriver, time, "1.0.16");
        await cache1.ProbeAsync(CancellationToken.None);

        // Driver updated -> must invalidate and re-probe.
        var newDriver = MakeStamp(driver: "572.16");
        var inner2 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-572-" + n, driver: "572.16") };
        var cache2 = new CachingHardwareProbe(inner2, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => newDriver, time, "1.0.16");

        var result = await cache2.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner2.ProbeCalls);
        Assert.Equal("572.16", result.Gpus[0].Driver);
    }

    [Fact]
    public async Task Ram_change_invalidates_remembered_cache_and_reprobes()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var oldRam = MakeStamp(ramBytes: 16L << 30);
        var inner1 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-16g-" + n, ramBytes: 16L << 30) };
        var cache1 = new CachingHardwareProbe(inner1, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => oldRam, time, "1.0.16");
        await cache1.ProbeAsync(CancellationToken.None);

        // Memory upgraded -> must invalidate and re-probe.
        var newRam = MakeStamp(ramBytes: 32L << 30);
        var inner2 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-32g-" + n, ramBytes: 32L << 30) };
        var cache2 = new CachingHardwareProbe(inner2, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => newRam, time, "1.0.16");

        var result = await cache2.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner2.ProbeCalls);
        Assert.Equal(32L << 30, result.RamBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"SchemaVersion\":1,\"ProbeVersion\":\"1.0.16\",\"CachedAtUtc\":\"2026-12-23T12:00:00Z\",\"Stamp\":null,\"Profile\":null}")]
    [InlineData("{\"SchemaVersion\":1,\"ProbeVersion\":\"1.0.16\",\"CachedAtUtc\":\"2026-12-23T12:00:00Z\",\"Stamp\":{\"Os\":\"windows\",\"Arch\":\"x64\",\"CpuCores\":8,\"RamBytes\":17179869184,\"Gpus\":[]},\"Profile\":{\"Os\":\"windows\",\"Arch\":\"x64\",\"CpuCores\":0,\"RamBytes\":0,\"Gpus\":[],\"Drives\":[],\"Fingerprint\":\"\"}}")]
    public async Task Corrupt_or_incomplete_cache_file_is_ignored_and_reprobed(string badJson)
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        Directory.CreateDirectory(_tempDir);
        await File.WriteAllTextAsync(CachePath(), badJson);

        var stamp = new HardwareEnvironmentStamp("windows", "x64", 8, 16L << 30, []);
        var inner = new CountingProbe { ProfileFactory = n => new HardwareProfile("windows", "x64", 8, 16L << 30, [], [], "fp-repaired-" + n) };
        var cache = new CachingHardwareProbe(inner, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");

        var result = await cache.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner.ProbeCalls);
        Assert.Equal("fp-repaired-1", result.Fingerprint);
    }

    [Fact]
    public async Task Unreadable_locked_cache_file_is_ignored_and_reprobed()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var stamp = MakeStamp();
        var inner1 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-" + n) };
        var cache1 = new CachingHardwareProbe(inner1, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");
        await cache1.ProbeAsync(CancellationToken.None);

        // Lock cache exclusively to simulate unreadable file.
        using var lockStream = new FileStream(CachePath(), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var inner2 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-fallback-" + n) };
        var cache2 = new CachingHardwareProbe(inner2, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");

        var result = await cache2.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner2.ProbeCalls);
        Assert.Equal("fp-fallback-1", result.Fingerprint);
    }

    [Theory]
    [InlineData(0, "1.0.16")]
    [InlineData(999, "1.0.16")]
    [InlineData(HardwareCacheEntry.CurrentSchemaVersion, "1.0.15")]
    [InlineData(HardwareCacheEntry.CurrentSchemaVersion, "")]
    public async Task Schema_or_version_mismatch_invalidates_remembered_cache(int schemaVersion, string probeVersion)
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var stamp = MakeStamp();
        var entry = new HardwareCacheEntry
        {
            SchemaVersion = schemaVersion,
            ProbeVersion = probeVersion,
            CachedAtUtc = time.GetUtcNow(),
            Stamp = stamp,
            Profile = MakeProfile("fp-old"),
        };
        Directory.CreateDirectory(_tempDir);
        await File.WriteAllBytesAsync(CachePath(), JsonSerializer.SerializeToUtf8Bytes(entry, HardwareCacheJsonContext.Default.HardwareCacheEntry));

        var inner = new CountingProbe { ProfileFactory = n => MakeProfile("fp-fresh-" + n) };
        var cache = new CachingHardwareProbe(inner, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");

        var result = await cache.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner.ProbeCalls);
        Assert.Equal("fp-fresh-1", result.Fingerprint);
    }

    [Fact]
    public async Task Stale_or_future_dated_cache_invalidates_and_reprobes()
    {
        var start = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        var time = new FakeTime(start);
        var stamp = MakeStamp();
        var inner1 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-" + n) };
        var cache1 = new CachingHardwareProbe(inner1, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");
        await cache1.ProbeAsync(CancellationToken.None);

        // Advance past disk TTL (24h).
        time.Advance(TimeSpan.FromHours(25));
        var inner2 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-stale-" + n) };
        var cache2 = new CachingHardwareProbe(inner2, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");

        var refreshed = await cache2.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner2.ProbeCalls);
        Assert.Equal("fp-stale-1", refreshed.Fingerprint);

        // Future-dated cache beyond clock skew must also be treated as invalid.
        var futureEntry = new HardwareCacheEntry
        {
            SchemaVersion = HardwareCacheEntry.CurrentSchemaVersion,
            ProbeVersion = "1.0.16",
            CachedAtUtc = time.GetUtcNow().AddHours(1),
            Stamp = stamp,
            Profile = MakeProfile("fp-future"),
        };
        await File.WriteAllBytesAsync(CachePath(), JsonSerializer.SerializeToUtf8Bytes(futureEntry, HardwareCacheJsonContext.Default.HardwareCacheEntry));
        var inner3 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-now-" + n) };
        var cache3 = new CachingHardwareProbe(inner3, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");

        var result = await cache3.ProbeAsync(CancellationToken.None);
        Assert.Equal(1, inner3.ProbeCalls);
        Assert.Equal("fp-now-1", result.Fingerprint);
    }

    [Fact]
    public async Task Null_or_throwing_stamp_provider_fails_closed_and_reprobes()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var stamp = MakeStamp();
        var inner1 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-" + n) };
        var cache1 = new CachingHardwareProbe(inner1, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");
        await cache1.ProbeAsync(CancellationToken.None);

        var inner2 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-null-stamp-" + n) };
        var cacheNull = new CachingHardwareProbe(inner2, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => null, time, "1.0.16");
        Assert.Equal("fp-null-stamp-1", (await cacheNull.ProbeAsync(CancellationToken.None)).Fingerprint);
        Assert.Equal(1, inner2.ProbeCalls);

        var inner3 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-throw-stamp-" + n) };
        var cacheThrow = new CachingHardwareProbe(inner3, TimeSpan.FromSeconds(5), CachePath(), TimeSpan.FromHours(24), () => throw new InvalidOperationException("dxgi failed"), time, "1.0.16");
        Assert.Equal("fp-throw-stamp-1", (await cacheThrow.ProbeAsync(CancellationToken.None)).Fingerprint);
        Assert.Equal(1, inner3.ProbeCalls);
    }

    [Fact]
    public async Task ReprobeAsync_bypasses_memory_and_disk_cache_and_updates_cached_entry()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var stamp = MakeStamp();
        var inner = new CountingProbe { ProfileFactory = n => MakeProfile("fp-" + n) };
        var cache = new CachingHardwareProbe(inner, TimeSpan.FromSeconds(30), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");

        Assert.Equal("fp-1", (await cache.ProbeAsync(CancellationToken.None)).Fingerprint);
        Assert.Equal("fp-1", (await cache.ProbeAsync(CancellationToken.None)).Fingerprint);
        Assert.Equal(1, inner.ProbeCalls);

        var reprobed = await cache.ReprobeAsync(CancellationToken.None);
        Assert.Equal(2, inner.ProbeCalls);
        Assert.Equal("fp-2", reprobed.Fingerprint);

        // Subsequent restart reads updated disk entry fp-2 without probing.
        var inner2 = new CountingProbe { ProfileFactory = n => MakeProfile("fp-unexpected-" + n) };
        var cache2 = new CachingHardwareProbe(inner2, TimeSpan.FromSeconds(30), CachePath(), TimeSpan.FromHours(24), () => stamp, time, "1.0.16");
        Assert.Equal("fp-2", (await cache2.ProbeAsync(CancellationToken.None)).Fingerprint);
        Assert.Equal(0, inner2.ProbeCalls);
    }
}
