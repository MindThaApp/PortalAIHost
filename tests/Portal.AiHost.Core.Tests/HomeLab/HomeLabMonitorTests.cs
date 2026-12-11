using Portal.AiHost.Core.HomeLab;

namespace Portal.AiHost.Core.Tests.HomeLab;

public sealed class HomeLabMonitorTests
{
    private sealed class FakeProbe : IHomeLabProbe
    {
        private readonly Lock _gate = new();
        private int _running;
        public Dictionary<string, Func<HomeLabProbeResult>> Script { get; } = new(StringComparer.Ordinal);
        public Func<HomeLabService, CancellationToken, Task<HomeLabProbeResult>>? Custom { get; set; }
        public int Calls { get; private set; }
        public int MaxConcurrent { get; private set; }

        public async Task<HomeLabProbeResult> ProbeAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct)
        {
            lock (_gate)
            {
                Calls++;
                _running++;
                MaxConcurrent = Math.Max(MaxConcurrent, _running);
            }

            try
            {
                if (Custom is { } custom)
                {
                    return await custom(service, ct);
                }

                await Task.Delay(5, ct);
                return Script.TryGetValue(service.Id, out var f) ? f() : HomeLabProbeResult.Up(TimeSpan.FromMilliseconds(10));
            }
            finally
            {
                lock (_gate)
                {
                    _running--;
                }
            }
        }
    }

    private static HomeLabService Svc(string id, string address = "http://media.example.test:8096") =>
        new() { Id = id, Name = "Service " + id, Group = "media", Probe = HomeLabProbeKinds.Http, Address = address };

    private static HomeLabProbeResult Ok(int ms = 10) => HomeLabProbeResult.Up(TimeSpan.FromMilliseconds(ms));

    private static HomeLabProbeResult Bad() => HomeLabProbeResult.Down("Cannot reach it. It may be switched off.");

    private static HomeLabState StateOf(HomeLabMonitor m, string id) => m.Snapshot().Single(s => s.Service.Id == id).State;

    [Fact]
    public async Task A_new_service_is_unknown_until_it_is_checked()
    {
        var m = new HomeLabMonitor(new FakeProbe());
        m.SetServices([Svc("a")]);
        Assert.Equal(HomeLabState.Unknown, StateOf(m, "a"));
        await m.ProbeNowAsync();
        Assert.Equal(HomeLabState.Up, StateOf(m, "a"));
    }

    [Fact]
    public async Task One_failure_is_not_an_outage_and_two_in_a_row_turn_the_service_down()
    {
        var probe = new FakeProbe();
        var m = new HomeLabMonitor(probe);
        m.SetServices([Svc("a")]);
        await m.ProbeNowAsync();
        probe.Script["a"] = Bad;
        await m.ProbeNowAsync();
        Assert.Equal(HomeLabState.Up, StateOf(m, "a"));
        await m.ProbeNowAsync();
        var s = m.Snapshot().Single();
        Assert.Equal(HomeLabState.Down, s.State);
        Assert.NotNull(s.LastError);
        Assert.NotNull(s.LastUp);
    }

    [Fact]
    public async Task One_success_clears_a_down_service()
    {
        var probe = new FakeProbe();
        probe.Script["a"] = Bad;
        var m = new HomeLabMonitor(probe);
        m.SetServices([Svc("a")]);
        await m.ProbeNowAsync();
        await m.ProbeNowAsync();
        Assert.Equal(HomeLabState.Down, StateOf(m, "a"));
        probe.Script["a"] = () => Ok();
        await m.ProbeNowAsync();
        var s = m.Snapshot().Single();
        Assert.Equal(HomeLabState.Up, s.State);
        Assert.Null(s.LastError);
        Assert.Equal(10, s.RoundTripMs);
    }

    [Fact]
    public async Task A_failed_check_in_between_successes_never_goes_down()
    {
        var probe = new FakeProbe();
        var m = new HomeLabMonitor(probe);
        m.SetServices([Svc("a")]);
        for (var i = 0; i < 4; i++)
        {
            probe.Script["a"] = i % 2 == 0 ? () => Ok() : Bad;
            await m.ProbeNowAsync();
            Assert.NotEqual(HomeLabState.Down, StateOf(m, "a"));
        }
    }

    [Fact]
    public async Task A_slow_answer_shows_as_slow()
    {
        var probe = new FakeProbe();
        probe.Script["a"] = () => Ok(2500);
        var m = new HomeLabMonitor(probe, options: new HomeLabMonitorOptions { Timeout = TimeSpan.FromSeconds(5) });
        m.SetServices([Svc("a")]);
        await m.ProbeNowAsync();
        Assert.Equal(HomeLabState.Slow, StateOf(m, "a"));
        probe.Script["a"] = () => Ok(100);
        await m.ProbeNowAsync();
        Assert.Equal(HomeLabState.Up, StateOf(m, "a"));
    }

    [Fact]
    public async Task A_probe_that_never_answers_counts_as_a_failure()
    {
        var probe = new FakeProbe { Custom = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return Ok(); } };
        var m = new HomeLabMonitor(probe, options: new HomeLabMonitorOptions { Timeout = TimeSpan.FromMilliseconds(20) });
        m.SetServices([Svc("a")]);
        await m.ProbeNowAsync();
        Assert.Equal(HomeLabState.Unknown, StateOf(m, "a"));
        await m.ProbeNowAsync();
        var s = m.Snapshot().Single();
        Assert.Equal(HomeLabState.Down, s.State);
        Assert.Contains("time", s.LastError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_probe_that_throws_is_a_failure_not_a_crash()
    {
        var probe = new FakeProbe { Custom = (_, _) => throw new InvalidOperationException("boom") };
        var m = new HomeLabMonitor(probe);
        m.SetServices([Svc("a")]);
        await m.ProbeNowAsync();
        await m.ProbeNowAsync();
        Assert.Equal(HomeLabState.Down, StateOf(m, "a"));
    }

    [Fact]
    public async Task While_paused_nothing_is_probed_and_every_service_shows_paused()
    {
        var probe = new FakeProbe();
        var paused = true;
        var m = new HomeLabMonitor(probe, () => paused);
        m.SetServices([Svc("a"), Svc("b")]);
        await m.ProbeNowAsync();
        Assert.Equal(0, probe.Calls);
        Assert.All(m.Snapshot(), s => Assert.Equal(HomeLabState.Paused, s.State));
        paused = false;
        await m.ProbeNowAsync();
        Assert.Equal(2, probe.Calls);
        Assert.All(m.Snapshot(), s => Assert.Equal(HomeLabState.Up, s.State));
    }

    [Fact]
    public async Task A_down_service_is_reported_once_per_outage()
    {
        var probe = new FakeProbe();
        probe.Script["a"] = Bad;
        var m = new HomeLabMonitor(probe);
        var told = new List<string>();
        m.WentDown += s => told.Add(s.Id);
        m.SetServices([Svc("a")]);
        for (var i = 0; i < 5; i++)
        {
            await m.ProbeNowAsync();
        }

        Assert.Equal(["a"], told);
        probe.Script["a"] = () => Ok();
        await m.ProbeNowAsync();
        probe.Script["a"] = Bad;
        for (var i = 0; i < 3; i++)
        {
            await m.ProbeNowAsync();
        }

        Assert.Equal(["a", "a"], told);
    }

    [Fact]
    public async Task A_pause_in_the_middle_of_an_outage_does_not_report_it_again()
    {
        var probe = new FakeProbe();
        probe.Script["a"] = Bad;
        var paused = false;
        var m = new HomeLabMonitor(probe, () => paused);
        var told = 0;
        m.WentDown += _ => told++;
        m.SetServices([Svc("a")]);
        await m.ProbeNowAsync();
        await m.ProbeNowAsync();
        paused = true;
        await m.ProbeNowAsync();
        paused = false;
        await m.ProbeNowAsync();
        Assert.Equal(1, told);
        Assert.Equal(HomeLabState.Down, StateOf(m, "a"));
    }

    [Fact]
    public async Task At_most_four_checks_run_at_the_same_time()
    {
        var probe = new FakeProbe { Custom = async (_, ct) => { await Task.Delay(30, ct); return Ok(); } };
        var m = new HomeLabMonitor(probe);
        m.SetServices(Enumerable.Range(0, 12).Select(i => Svc("s" + i)).ToList());
        await m.ProbeNowAsync();
        Assert.Equal(12, probe.Calls);
        Assert.InRange(probe.MaxConcurrent, 1, 4);
    }

    [Fact]
    public async Task History_keeps_the_last_24_hours_only()
    {
        var now = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var m = new HomeLabMonitor(new FakeProbe(), now: () => now);
        m.SetServices([Svc("a")]);
        await m.ProbeNowAsync();
        now += TimeSpan.FromHours(12);
        await m.ProbeNowAsync();
        Assert.Equal(2, m.History("a").Count);
        now += TimeSpan.FromHours(13);
        await m.ProbeNowAsync();
        var history = m.History("a");
        Assert.Equal(2, history.Count);
        Assert.Equal(now, history[^1].At);
    }

    [Fact]
    public async Task History_is_a_ring_buffer_with_a_fixed_size()
    {
        var now = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var m = new HomeLabMonitor(new FakeProbe(), now: () => now, options: new HomeLabMonitorOptions { HistoryCapacity = 5 });
        m.SetServices([Svc("a")]);
        for (var i = 0; i < 9; i++)
        {
            now += TimeSpan.FromMinutes(1);
            await m.ProbeNowAsync();
        }

        Assert.Equal(5, m.History("a").Count);
    }

    [Fact]
    public async Task Changing_the_list_keeps_state_for_unchanged_services_and_drops_removed_ones()
    {
        var probe = new FakeProbe();
        var m = new HomeLabMonitor(probe);
        m.SetServices([Svc("a"), Svc("b")]);
        await m.ProbeNowAsync();
        m.SetServices([Svc("b"), Svc("a", "http://other.example.test")]);
        Assert.Equal(["b", "a"], m.Snapshot().Select(s => s.Service.Id).ToArray());
        Assert.Equal(HomeLabState.Up, StateOf(m, "b"));
        Assert.Equal(HomeLabState.Unknown, StateOf(m, "a"));
        m.SetServices([Svc("b")]);
        Assert.Single(m.Snapshot());
        Assert.Empty(m.History("a"));
    }

    [Fact]
    public async Task The_snapshot_is_a_copy()
    {
        var m = new HomeLabMonitor(new FakeProbe());
        m.SetServices([Svc("a")]);
        await m.ProbeNowAsync();
        var first = m.Snapshot();
        first[0].Service.Name = "changed";
        Assert.Equal("Service a", m.Snapshot()[0].Service.Name);
    }

    [Fact]
    public async Task The_schedule_runs_rounds_and_stops_on_dispose()
    {
        var probe = new FakeProbe();
        var m = new HomeLabMonitor(probe, options: new HomeLabMonitorOptions { Interval = TimeSpan.FromMilliseconds(30) });
        m.SetServices([Svc("a")]);
        m.Start();
        var until = DateTime.UtcNow.AddSeconds(5);
        while (probe.Calls < 3 && DateTime.UtcNow < until)
        {
            await Task.Delay(20);
        }

        await m.DisposeAsync();
        var calls = probe.Calls;
        Assert.True(calls >= 3);
        await Task.Delay(120);
        Assert.Equal(calls, probe.Calls);
    }
}
