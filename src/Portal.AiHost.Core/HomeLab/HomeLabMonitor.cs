namespace Portal.AiHost.Core.HomeLab;

/// <summary>One sample in the 24 hour history of a service.</summary>
public readonly record struct HomeLabSample(DateTimeOffset At, HomeLabState State, int? RoundTripMs);

/// <summary>A service together with what the checks found. A snapshot: it never changes after it is handed out.</summary>
public sealed record HomeLabStatus(
    HomeLabService Service,
    HomeLabState State,
    DateTimeOffset? LastCheck,
    DateTimeOffset? LastUp,
    int? RoundTripMs,
    string? LastError);

/// <summary>The narrow face of the monitor (design section 8): list, status stream, probe now.</summary>
public interface IHomeLabMonitor
{
    /// <summary>Raised after every round or change of the list. May come from any thread.</summary>
    event Action? Changed;

    IReadOnlyList<HomeLabStatus> Snapshot();

    /// <summary>Replaces the list of services. Services whose address and check did not change keep their state.</summary>
    void SetServices(IReadOnlyList<HomeLabService> services);

    /// <summary>Checks every service now (nothing is checked while paused).</summary>
    Task ProbeNowAsync(CancellationToken ct = default);
}

/// <summary>Settings of the monitor. The defaults are the design's: every 60 s, 5 s timeout, 4 at a time.</summary>
public sealed class HomeLabMonitorOptions
{
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);

    public int MaxInFlight { get; init; } = 4;

    /// <summary>An answer slower than this shows as Slow.</summary>
    public TimeSpan SlowThreshold { get; init; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>A service turns Down after this many failed checks in a row (one lost packet is not an outage).</summary>
    public int FailuresForDown { get; init; } = 2;

    public TimeSpan HistoryLength { get; init; } = TimeSpan.FromHours(24);

    /// <summary>Upper bound of samples kept per service (24 h at one a minute is 1440).</summary>
    public int HistoryCapacity { get; init; } = 1500;
}

/// <summary>
/// Checks the services on a schedule and keeps their state in memory. Nothing runs while <c>isPaused</c> says so
/// (host paused or gaming pause). A Down service raises <see cref="WentDown"/> once per outage.
/// </summary>
public sealed class HomeLabMonitor : IHomeLabMonitor, IAsyncDisposable
{
    private readonly IHomeLabProbe _probe;
    private readonly Func<bool> _isPaused;
    private readonly Func<DateTimeOffset> _now;
    private readonly HomeLabMonitorOptions _o;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private readonly SemaphoreSlim _round = new(1, 1);
    private CancellationTokenSource? _loop;
    private Task? _loopTask;

    public HomeLabMonitor(IHomeLabProbe probe, Func<bool>? isPaused = null, Func<DateTimeOffset>? now = null,
        HomeLabMonitorOptions? options = null)
    {
        _probe = probe;
        _isPaused = isPaused ?? (() => false);
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _o = options ?? new HomeLabMonitorOptions();
    }

    public event Action? Changed;

    /// <summary>A service turned Down and the outage has not been reported yet. Raised once per outage.</summary>
    public event Action<HomeLabService>? WentDown;

    public IReadOnlyList<HomeLabStatus> Snapshot()
    {
        lock (_gate)
        {
            return _order.Select(id => _entries[id].ToStatus()).ToList();
        }
    }

    /// <summary>The samples of the last 24 hours for one service, oldest first.</summary>
    public IReadOnlyList<HomeLabSample> History(string id)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(id, out var e) ? e.History.ToList() : [];
        }
    }

    public void SetServices(IReadOnlyList<HomeLabService> services)
    {
        lock (_gate)
        {
            var next = new Dictionary<string, Entry>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var s in services)
            {
                if (next.ContainsKey(s.Id))
                {
                    continue;
                }

                var copy = s.Clone();
                if (_entries.TryGetValue(s.Id, out var old) && old.SameCheck(copy))
                {
                    old.Service = copy;
                    next[s.Id] = old;
                }
                else
                {
                    next[s.Id] = new Entry(copy);
                }

                order.Add(s.Id);
            }

            _entries.Clear();
            foreach (var (k, v) in next)
            {
                _entries[k] = v;
            }

            _order.Clear();
            _order.AddRange(order);
        }

        Changed?.Invoke();
    }

    public async Task ProbeNowAsync(CancellationToken ct = default)
    {
        await _round.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            List<HomeLabService> due;
            lock (_gate)
            {
                due = _order.Select(id => _entries[id].Service).ToList();
            }

            if (_isPaused())
            {
                MarkPaused();
                return;
            }

            using var limit = new SemaphoreSlim(Math.Max(1, _o.MaxInFlight));
            await Task.WhenAll(due.Select(async service =>
            {
                await limit.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await CheckOneAsync(service, ct).ConfigureAwait(false);
                }
                finally
                {
                    limit.Release();
                }
            })).ConfigureAwait(false);
        }
        finally
        {
            _round.Release();
        }

        Changed?.Invoke();
    }

    /// <summary>Starts the schedule: one round now, then one every <see cref="HomeLabMonitorOptions.Interval"/>.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_loop is not null)
            {
                return;
            }

            _loop = new CancellationTokenSource();
            var token = _loop.Token;
            _loopTask = Task.Run(() => LoopAsync(token), CancellationToken.None);
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? loop;
        Task? task;
        lock (_gate)
        {
            loop = _loop;
            task = _loopTask;
            _loop = null;
            _loopTask = null;
        }

        if (loop is null)
        {
            return;
        }

        await loop.CancelAsync().ConfigureAwait(false);
        try
        {
            if (task is not null)
            {
                await task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }

        loop.Dispose();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ProbeNowAsync(ct).ConfigureAwait(false);
                await Task.Delay(_o.Interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                try
                {
                    await Task.Delay(_o.Interval, ct).ConfigureAwait(false); // A bad round must not stop the schedule.
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private void MarkPaused()
    {
        lock (_gate)
        {
            foreach (var e in _entries.Values)
            {
                e.State = HomeLabState.Paused;
            }
        }

        Changed?.Invoke();
    }

    private async Task CheckOneAsync(HomeLabService service, CancellationToken ct)
    {
        HomeLabProbeResult result;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_o.Timeout + TimeSpan.FromSeconds(1)); // The probe has its own timeout; this one is the safety net.
            result = await _probe.ProbeAsync(service, _o.Timeout, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            result = HomeLabProbeResult.Down("No answer in time.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            result = HomeLabProbeResult.Down("The check could not run.");
        }

        if (result.Success && result.RoundTrip > _o.Timeout)
        {
            result = HomeLabProbeResult.Down("No answer in time.");
        }

        var at = _now();
        var announce = false;
        HomeLabService? announced = null;
        lock (_gate)
        {
            if (!_entries.TryGetValue(service.Id, out var e) || !e.SameCheck(service))
            {
                return; // Removed or changed while the check ran: the result no longer belongs to it.
            }

            e.LastCheck = at;
            if (result.Success)
            {
                e.Failures = 0;
                e.Reported = false;
                e.LastError = null;
                e.LastUp = at;
                e.RoundTripMs = (int)Math.Round(result.RoundTrip.TotalMilliseconds);
                e.State = result.RoundTrip > _o.SlowThreshold ? HomeLabState.Slow : HomeLabState.Up;
            }
            else
            {
                e.Failures++;
                e.LastError = result.Error;
                e.RoundTripMs = null;
                if (e.Failures >= _o.FailuresForDown)
                {
                    e.State = HomeLabState.Down;
                    if (!e.Reported)
                    {
                        e.Reported = true;
                        announce = true;
                        announced = e.Service;
                    }
                }
                else if (e.State == HomeLabState.Paused)
                {
                    e.State = HomeLabState.Unknown; // One failure is not an outage; do not claim Up or Down yet.
                }
            }

            e.Add(new HomeLabSample(at, e.State, e.RoundTripMs), at - _o.HistoryLength, _o.HistoryCapacity);
        }

        if (announce && announced is not null)
        {
            try
            {
                WentDown?.Invoke(announced);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A listener that fails must not stop the checks.
            }
        }
    }

    private sealed class Entry(HomeLabService service)
    {
        public HomeLabService Service { get; set; } = service;
        public HomeLabState State { get; set; } = HomeLabState.Unknown;
        public DateTimeOffset? LastCheck { get; set; }
        public DateTimeOffset? LastUp { get; set; }
        public int? RoundTripMs { get; set; }
        public string? LastError { get; set; }
        public int Failures { get; set; }
        public bool Reported { get; set; }
        public Queue<HomeLabSample> History { get; } = new();

        public bool SameCheck(HomeLabService other) =>
            Service.Probe == other.Probe && Service.Address == other.Address && Service.Port == other.Port
            && Service.ExpectText == other.ExpectText;

        public void Add(HomeLabSample sample, DateTimeOffset oldest, int capacity)
        {
            History.Enqueue(sample);
            while (History.Count > 0 && (History.Count > capacity || History.Peek().At < oldest))
            {
                History.Dequeue();
            }
        }

        public HomeLabStatus ToStatus() => new(Service.Clone(), State, LastCheck, LastUp, RoundTripMs, LastError);
    }
}
