using Portal.AiHost.Core.Runtime;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class ActivityTrackerEdgeTests
{
    private sealed class FakeTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    [Fact]
    public void InitialState_IsEmptyWithNullTokensPerSecond()
    {
        var tracker = new ActivityTracker(new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero)), TimeZoneInfo.Utc);
        Assert.Empty(tracker.Snapshot());
        Assert.Null(tracker.LastTokensPerSecond);
    }

    [Fact]
    public void BeginAndDispose_TracksRequestsAndRunningStateIdempotently()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var tracker = new ActivityTracker(time, TimeZoneInfo.Utc);

        using (var scope = tracker.Begin("app-1"))
        {
            Assert.Equal(0, tracker.Snapshot().Single().Running);
            scope.StartGeneration();
            Assert.Equal(1, tracker.Snapshot().Single().Running);
            scope.Dispose();
            Assert.Equal(0, tracker.Snapshot().Single().Running);
            // Second dispose does not go negative
            scope.Dispose();
            Assert.Equal(0, tracker.Snapshot().Single().Running);
        }

        Assert.Equal(1, tracker.Snapshot().Single().Requests);
    }

    [Fact]
    public void Snapshot_OrdersMostRecentlySeenFirstAndAppliesNameMapper()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var tracker = new ActivityTracker(time, TimeZoneInfo.Utc);

        using (tracker.Begin("app-old")) { }
        time.Advance(TimeSpan.FromMinutes(5));
        using (tracker.Begin("app-new")) { }

        var snap = tracker.Snapshot(id => id == "app-new" ? "New App" : null);
        Assert.Equal(2, snap.Count);
        Assert.Equal("app-new", snap[0].AppId);
        Assert.Equal("New App", snap[0].AppName);
        Assert.Equal("app-old", snap[1].AppId);
        Assert.Equal("app-old", snap[1].AppName);
    }

    [Fact]
    public void MidnightRollover_ClearsIdleAppsButKeepsRunningApps()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 23, 59, 0, TimeSpan.Zero));
        var tracker = new ActivityTracker(time, TimeZoneInfo.Utc);

        using (tracker.Begin("idle-app")) { }
        using var active = tracker.Begin("active-app");
        active.StartGeneration();

        // Cross UTC midnight
        time.Advance(TimeSpan.FromMinutes(2));

        var snap = tracker.Snapshot();
        Assert.Single(snap);
        Assert.Equal("active-app", snap[0].AppId);
        Assert.Equal(1, snap[0].Running);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(25)]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(200)]
    public void Begin_AccumulatesExactRequestCount(int count)
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var tracker = new ActivityTracker(time, TimeZoneInfo.Utc);

        for (int i = 0; i < count; i++)
        {
            using (tracker.Begin("app-x")) { }
        }

        Assert.Equal(count, tracker.Snapshot().Single().Requests);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(128)]
    public void ParallelBegin_IsThreadSafeAndExact(int threads)
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var tracker = new ActivityTracker(time, TimeZoneInfo.Utc);

        Parallel.For(0, threads, _ =>
        {
            using var s = tracker.Begin("parallel-app");
            s.StartGeneration();
        });

        var row = tracker.Snapshot().Single();
        Assert.Equal(threads, row.Requests);
        Assert.Equal(0, row.Running);
    }
}
