using Portal.AiHost.Core.Runtime;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class EaseOffLeasesEdgeTests
{
    private sealed class FakeTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    [Theory]
    [InlineData(-5000, EaseOffLeases.MinTtlMs)]
    [InlineData(0, EaseOffLeases.MinTtlMs)]
    [InlineData(999, EaseOffLeases.MinTtlMs)]
    [InlineData(1000, 1000)]
    [InlineData(30_000, 30_000)]
    [InlineData(120_000, 120_000)]
    [InlineData(999_999, EaseOffLeases.MaxTtlMs)]
    public void ClampTtl_EnforcesMinAndMaxBounds(int input, int expected)
    {
        Assert.Equal(expected, EaseOffLeases.ClampTtl(input));
    }

    [Theory]
    [InlineData(null, 1024L, 0L)]
    [InlineData(0L, 1024L, 0L)]
    [InlineData(-50L, 1024L, 0L)]
    [InlineData(512L, 0L, 0L)]
    [InlineData(512L, -10L, 0L)]
    [InlineData(512L, 1024L, 512L)]
    [InlineData(2048L, 1024L, 1024L)]
    public void ClampReservedBytes_HandlesNullNegativeZeroAndCap(long? requested, long cap, long expected)
    {
        Assert.Equal(expected, EaseOffLeases.ClampReservedBytes(requested, cap));
    }

    [Theory]
    [InlineData(null, "busy")]
    [InlineData("", "busy")]
    [InlineData("   ", "busy")]
    [InlineData("!!!@@@", "busy")]
    [InlineData("export_video-1", "export_video-1")]
    [InlineData("render 4K! (fast)", "render4Kfast")]
    public void CleanReason_SanitizesAndFallsBackToBusy(string? raw, string expected)
    {
        Assert.Equal(expected, EaseOffLeases.CleanReason(raw));
    }

    [Fact]
    public void CleanReason_TruncatesToMaxReasonLength()
    {
        var raw = new string('a', 80);
        Assert.Equal(EaseOffLeases.MaxReasonLength, EaseOffLeases.CleanReason(raw).Length);
    }

    [Fact]
    public void SetAndClear_TracksActiveLeaseAndExpiry()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var leases = new EaseOffLeases(time);

        Assert.False(leases.Any);
        Assert.False(leases.Clear("app-1"));

        Assert.True(leases.Set("app-1", "gaming", 5_000, 1024));
        Assert.True(leases.Any);

        // Advance past TTL -> automatically pruned
        time.Advance(TimeSpan.FromSeconds(6));
        Assert.False(leases.Any);

        // Renew and explicitly clear
        Assert.True(leases.Set("app-1", "gaming", 5_000, 1024));
        Assert.True(leases.Clear("app-1"));
        Assert.False(leases.Any);
    }

    [Fact]
    public void Set_EnforcesMaxLeasesCapButAllowsExistingAppRenewal()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var leases = new EaseOffLeases(time);

        for (int i = 0; i < EaseOffLeases.MaxLeases; i++)
        {
            Assert.True(leases.Set($"app-{i}", "work", 60_000, 1024));
        }

        // New app rejected at cap
        Assert.False(leases.Set("app-overflow", "work", 60_000, 1024));

        // Existing app can still renew
        Assert.True(leases.Set("app-0", "renewed", 60_000, 2048));

        // After expiry, new app succeeds
        time.Advance(TimeSpan.FromSeconds(61));
        Assert.True(leases.Set("app-overflow", "work", 60_000, 1024));
    }
}
