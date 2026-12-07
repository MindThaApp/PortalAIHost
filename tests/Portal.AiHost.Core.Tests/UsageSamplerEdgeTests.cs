using Portal.AiHost.Core.Runtime;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class UsageSamplerEdgeTests
{
    private sealed class FakeTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private sealed class StubProbe : IProcessUsageProbe
    {
        public Dictionary<int, ProcessUsage?> Readings { get; } = new();
        public int ReadCalls { get; private set; }
        public ProcessUsage? Read(int processId)
        {
            ReadCalls++;
            return Readings.TryGetValue(processId, out var u) ? u : null;
        }
    }

    [Fact]
    public void Get_CachesWithinMinIntervalButAlwaysUpdatesTokensPerSecond()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var probe = new StubProbe();
        probe.Readings[100] = new ProcessUsage(1024, 2048, TimeSpan.FromSeconds(1));
        var sampler = new UsageSampler(() => [100], probe, time, cores: 4);

        var first = sampler.Get(12.5);
        Assert.Equal(1024, first.RamUsedBytes);
        Assert.Equal(2048, first.VramUsedBytes);
        Assert.Equal(12.5, first.GenerationTokensPerSecond);
        Assert.Equal(1, probe.ReadCalls);

        // Within MinInterval -> cached probe, fresh tokensPerSecond
        time.Advance(TimeSpan.FromMilliseconds(500));
        var cached = sampler.Get(25.0);
        Assert.Equal(1, probe.ReadCalls);
        Assert.Equal(25.0, cached.GenerationTokensPerSecond);

        // Past MinInterval -> re-samples
        time.Advance(UsageSampler.MinInterval);
        _ = sampler.Get(null);
        Assert.Equal(2, probe.ReadCalls);
    }

    [Fact]
    public void Get_SumsMultipleProcessesAndSkipsNullReadings()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var probe = new StubProbe();
        probe.Readings[1] = new ProcessUsage(100, 200, TimeSpan.Zero);
        probe.Readings[2] = null;
        probe.Readings[3] = new ProcessUsage(300, 400, TimeSpan.Zero);

        var sampler = new UsageSampler(() => [1, 2, 3], probe, time, cores: 2);
        var u = sampler.Get(null);

        Assert.Equal(400, u.RamUsedBytes);
        Assert.Equal(600, u.VramUsedBytes);
    }

    [Theory]
    [InlineData(0.0, 2.0, 4, 0)]
    [InlineData(2.0, 2.0, 4, 25)]
    [InlineData(4.0, 2.0, 4, 50)]
    [InlineData(8.0, 2.0, 4, 100)]
    [InlineData(20.0, 2.0, 4, 100)] // clamped to 100
    [InlineData(1.0, 2.0, 1, 50)]
    [InlineData(2.0, 2.0, 1, 100)]
    public void Get_ComputesCpuPercentAndClampsToZeroThroughHundred(double cpuDeltaSec, double wallSec, int cores, int expectedPercent)
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var probe = new StubProbe();
        probe.Readings[1] = new ProcessUsage(0, 0, TimeSpan.FromSeconds(10));
        var sampler = new UsageSampler(() => [1], probe, time, cores: cores);

        _ = sampler.Get(null);
        time.Advance(TimeSpan.FromSeconds(wallSec));
        probe.Readings[1] = new ProcessUsage(0, 0, TimeSpan.FromSeconds(10 + cpuDeltaSec));

        var second = sampler.Get(null);
        Assert.Equal(expectedPercent, second.CpuPercent);
    }

    [Fact]
    public void Get_CpuRewindAfterProcessRestartYieldsZeroPercent()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var probe = new StubProbe();
        probe.Readings[1] = new ProcessUsage(0, 0, TimeSpan.FromSeconds(50));
        var sampler = new UsageSampler(() => [1], probe, time, cores: 4);

        _ = sampler.Get(null);
        time.Advance(TimeSpan.FromSeconds(2));
        probe.Readings[1] = new ProcessUsage(0, 0, TimeSpan.FromSeconds(1)); // restarted process

        Assert.Equal(0, sampler.Get(null).CpuPercent);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-16)]
    public void Constructor_ClampsNonPositiveCoresToOne(int cores)
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var probe = new StubProbe();
        probe.Readings[1] = new ProcessUsage(0, 0, TimeSpan.Zero);
        var sampler = new UsageSampler(() => [1], probe, time, cores: cores);

        _ = sampler.Get(null);
        time.Advance(TimeSpan.FromSeconds(2));
        probe.Readings[1] = new ProcessUsage(0, 0, TimeSpan.FromSeconds(1));
        Assert.Equal(50, sampler.Get(null).CpuPercent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(1.5)]
    [InlineData(42.0)]
    [InlineData(100.0)]
    [InlineData(250.5)]
    [InlineData(999.9)]
    public void Get_EchoesTokensPerSecondUnchanged(double? tps)
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var sampler = new UsageSampler(() => [], new StubProbe(), time, cores: 2);
        Assert.Equal(tps, sampler.Get(tps).GenerationTokensPerSecond);
    }
}
