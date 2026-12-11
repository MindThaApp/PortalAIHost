using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Dashboard;

public sealed class DashboardCollectorTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _dir.Dispose();

    private (DashboardStore Store, DashboardCollector Collector) Create()
    {
        var store = new DashboardStore(_dir.Path, _time, TimeZoneInfo.Utc);
        return (store, new DashboardCollector(store, _time));
    }

    private static DashboardModelDay Row(DashboardStore store) =>
        Assert.Single(Assert.Single(store.ReadDays(new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 20))).Models);

    [Fact]
    public void A_streamed_request_gives_first_token_prompt_speed_and_generation_speed()
    {
        var (store, collector) = Create();
        using (store)
        {
            using (var scope = collector.BeginRequest("chat", "qwen3-8b", streaming: true))
            {
                scope.StartGeneration();
                _time.Advance(TimeSpan.FromMilliseconds(100));
                scope.FirstToken();
                _time.Advance(TimeSpan.FromMilliseconds(1000));
                scope.SetTokens(10, 50);
            }

            var row = Row(store);
            Assert.Equal(1, row.TtftCount);
            Assert.Equal(100, row.TtftMsSum);
            Assert.Equal(1000, row.GenMs);
            Assert.Equal(50, row.GenTokens);
            Assert.Equal(100, row.PromptEvalMs);
            Assert.Equal(10, row.PromptEvalTokens);
            Assert.Equal(1100, row.ActiveMs);
        }
    }

    [Fact]
    public void A_request_that_is_not_streamed_leaves_first_token_and_prompt_speed_unknown()
    {
        var (store, collector) = Create();
        using (store)
        {
            using (var scope = collector.BeginRequest("chat", "qwen3-8b", streaming: false))
            {
                scope.StartGeneration();
                _time.Advance(TimeSpan.FromSeconds(2));
                scope.SetTokens(10, 40);
            }

            var row = Row(store);
            Assert.Equal(0, row.TtftCount);
            Assert.Equal(0, row.PromptEvalMs);
            Assert.Equal(2000, row.GenMs);
            Assert.Equal(40, row.GenTokens);
        }
    }

    [Fact]
    public void A_very_short_request_gives_no_speed_instead_of_a_wild_one()
    {
        var (store, collector) = Create();
        using (store)
        {
            using (var scope = collector.BeginRequest("chat", "m1", false))
            {
                scope.StartGeneration();
                _time.Advance(TimeSpan.FromMilliseconds(10));
                scope.SetTokens(5, 5);
            }

            var row = Row(store);
            Assert.Equal(0, row.GenMs);
            Assert.Equal(1, row.Requests);
        }
    }

    [Fact]
    public void A_failed_request_counts_the_error_code_and_a_cancelled_wait_counts_nothing()
    {
        var (store, collector) = Create();
        using (store)
        {
            using (var scope = collector.BeginRequest("chat", "m1", false))
            {
                scope.Fail("queue_full");
            }

            Assert.Equal(1, Row(store).ErrorCodes["queue_full"]);

            using (var gone = collector.BeginRequest("chat", "m2", false))
            {
                // never started, never failed: the caller went away while waiting
            }

            Assert.Single(store.ReadDays(new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 20))[0].Models);
        }
    }

    [Fact]
    public void Disposing_twice_records_once()
    {
        var (store, collector) = Create();
        using (store)
        {
            var scope = collector.BeginRequest("chat", "m1", false);
            scope.StartGeneration();
            _time.Advance(TimeSpan.FromSeconds(1));
            scope.SetTokens(1, 100);
            scope.Dispose();
            scope.Dispose();
            Assert.Equal(1, Row(store).Requests);
        }
    }

    private sealed class FakeProbe : IProcessUsageProbe
    {
        public Dictionary<int, ProcessUsage?> Readings { get; } = [];

        public ProcessUsage? Read(int processId) => Readings.GetValueOrDefault(processId);
    }

    [Fact]
    public void The_sampler_tracks_current_and_peak_memory_per_model_and_loaded_time()
    {
        var store = new DashboardStore(_dir.Path, _time, TimeZoneInfo.Utc);
        using (store)
        {
            var probe = new FakeProbe();
            probe.Readings[10] = new ProcessUsage(4_000, 8_000, TimeSpan.Zero);
            probe.Readings[20] = new ProcessUsage(1_000, 0, TimeSpan.Zero);
            IReadOnlyList<DashboardLoadedEngine> loaded =
            [
                new("chat", "qwen3-8b", 10), new("embedding", "bge-small", 20), new("image", "sd-1.5", null),
            ];
            var sampler = new DashboardSampler(store, probe, () => loaded, _time);

            sampler.Sample();
            _time.Advance(TimeSpan.FromSeconds(5));
            probe.Readings[10] = new ProcessUsage(3_000, 6_000, TimeSpan.Zero); // smaller now, the peak stays
            sampler.Sample();

            var live = sampler.Live.Single(m => m.ModelId == "qwen3-8b");
            Assert.Equal(3_000, live.RamBytes);
            Assert.Equal(4_000, live.RamPeakBytes);
            Assert.Equal(8_000, live.VramPeakBytes);
            Assert.Equal(2, sampler.Live.Count); // the engine without a process shows no reading
            Assert.DoesNotContain(sampler.Live, m => m.RamBytes < 0 || m.VramBytes < 0);

            var rows = store.ReadDays(new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 20))[0].Models;
            var chat = rows.Single(r => r.ModelId == "qwen3-8b");
            Assert.Equal(5, chat.LoadedSeconds);
            Assert.Equal(4_000, chat.RamPeakBytes);
            Assert.Equal(3_000, chat.RamLastBytes);
            Assert.Equal(5, rows.Single(r => r.ModelId == "sd-1.5").LoadedSeconds);

            // an unloaded model leaves the live list; its day numbers stay
            loaded = [new DashboardLoadedEngine("embedding", "bge-small", 20)];
            sampler.Sample();
            Assert.Single(sampler.Live);
            Assert.Equal(4_000, store.ReadDays(new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 20))[0].Models
                .Single(r => r.ModelId == "qwen3-8b").RamPeakBytes);
        }
    }

    [Fact]
    public void The_sampler_survives_a_missing_process_and_a_throwing_probe()
    {
        var store = new DashboardStore(_dir.Path, _time, TimeZoneInfo.Utc);
        using (store)
        {
            var sampler = new DashboardSampler(store, new ThrowingProbe(), () => [new DashboardLoadedEngine("chat", "m1", 1)], _time);
            sampler.Sample();
            Assert.Empty(sampler.Live);
        }
    }

    private sealed class ThrowingProbe : IProcessUsageProbe
    {
        public ProcessUsage? Read(int processId) => throw new InvalidOperationException("gone");
    }
}
