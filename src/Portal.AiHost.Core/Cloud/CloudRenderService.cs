using System.Globalization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Backends.ComfyUi;

namespace Portal.AiHost.Core.Cloud;

public sealed class CloudRenderOptions
{
    /// <summary>True in the personal build only. Tests set it directly.</summary>
    public Func<bool> PersonalBuild { get; init; } = static () => BuildFlavor.IsPersonalBuild;

    /// <summary>True when the environment asks for the test provider (<c>PORTALAIHOST_FAKE_CLOUD=1</c>).</summary>
    public Func<bool> FakeFromEnvironment { get; init; } = static () =>
        Environment.GetEnvironmentVariable("PORTALAIHOST_FAKE_CLOUD") == "1";

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Billed time before the work: the provider bills a worker while it loads the model, but does not count that as work.
    /// It is added to the cost of every job that worked. The caps do not depend on this guess: they use the time since the
    /// job was sent.
    /// </summary>
    public TimeSpan StartAllowance { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a job may go on after the Host decides to stop it: the last status call (5 s) and the cancel (15 s).
    /// </summary>
    public TimeSpan StopAllowance { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>The worker's billed idle time after a job (the provider's default is 5 s).</summary>
    public TimeSpan IdleAllowance { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The one monthly cloud budget (the Hub's cap and ledger). Null: no monthly cap.</summary>
    public IMonthlyCloudBudget? Budget { get; init; }

    /// <summary>The longest a cloud job may take from submit to result.</summary>
    public TimeSpan MaxRun { get; init; } = TimeSpan.FromMinutes(60);

    public int MaxFrames { get; init; } = 241;
    public int MaxSide { get; init; } = 1280;
    public TimeProvider Time { get; init; } = TimeProvider.System;
    public FakeCloudOptions Fake { get; init; } = new();
    public Action<string>? Log { get; init; }
}

/// <summary>What one cloud run reports while it goes on.</summary>
public sealed record CloudRunUpdate(string RawState, double CostSoFarUsd, double? Fraction);

/// <summary>
/// The one monthly cloud budget the owner sets (the Hub's cloud accounts cap). Cloud video GPU spend counts against it
/// together with every other cloud spend, and is recorded in the same ledger.
/// </summary>
public interface IMonthlyCloudBudget
{
    /// <summary>The monthly cap in US dollars; zero or less means paused.</summary>
    decimal MonthlyCap { get; }

    /// <summary>False when the budget's record cannot be read or saved (locked, newer version, damaged): no cloud job may be sent then.</summary>
    bool LedgerUsable { get; }

    /// <summary>Why the record cannot be used ("locked", "newer version", "damaged", "too large"), or null.</summary>
    string? UnusableReason { get; }


    /// <summary>Reads the record again after the owner fixed what blocked it.</summary>
    void Reload();

    /// <summary>Everything spent in the cloud this UTC month, all providers together.</summary>
    decimal SpentThisMonth();

    /// <summary>
    /// <see cref="SpentThisMonth()"/> without the amounts a <see cref="TryRecord"/> caller still owes because their write failed:
    /// that caller counts those itself, so it adds this figure to what it owes.
    /// </summary>
    decimal SpentThisMonthRecorded();

    /// <summary>
    /// Adds <paramref name="usd"/> under <paramref name="providerId"/> and writes the record. True only when it reached the disk;
    /// on false nothing was added, so the caller keeps owing the amount and tries again later.
    /// </summary>
    bool TryRecord(string providerId, decimal usd);
}

/// <summary>What one cloud run needs.</summary>
public sealed record CloudRunInput(CloudRenderRequest Request, double EstimatedCostUsd, double? MaxCostUsd)
{
    /// <summary>What the owner confirmed: when set, the run is refused unless the active provider and its price per GPU second are exactly these.</summary>
    public string? ExpectedBackend { get; init; }
    public double? ExpectedPricePerGpuSecondUsd { get; init; }

    /// <summary>Told the provider's job id as soon as the provider took the job. Must not throw.</summary>
    public Action<string>? OnAccepted { get; init; }
}

/// <summary>
/// The cloud video backend: which provider is active, whether it may take a job (state model, caps), the run itself
/// (submit, poll, idle cancel, cancel, spend) and the cost of an estimate. Nothing here talks to a paid API unless the
/// personal build has a saved key and endpoint, and the user switched cloud rendering on.
/// </summary>
public sealed class CloudRenderService
{
    private readonly CloudRenderStore _store;
    private readonly CloudSpendStore _spend;
    private readonly BackendStore _keys;
    private readonly HttpClient _http;
    private readonly CloudRenderOptions _o;
    private readonly FakeCloudProvider _fake;
    private int _failures;
    private string? _lastFailure;

    public CloudRenderService(CloudRenderStore store, CloudSpendStore spend, BackendStore keys, HttpClient http,
        Func<string?> ffmpegPath, CloudRenderOptions? options = null)
    {
        _store = store;
        _spend = spend;
        _keys = keys;
        _http = http;
        _o = options ?? new CloudRenderOptions();
        _fake = new FakeCloudProvider(ffmpegPath, _o.Fake);
        SettleOwedToMonth();
    }

    /// <summary>Tells the shared monthly budget about spend the day ledger counted first (a crash estimate, a failed cancel), once.</summary>
    private void SettleOwedToMonth()
    {
        var owed = _spend.OwedToMonth();
        if (owed <= 0 || _o.Budget is not { LedgerUsable: true } budget) return;
        try
        {
            if (!budget.TryRecord(CloudBackendIds.GpuVideoLedger, (decimal)owed))
            {
                _o.Log?.Invoke("Cloud spend could not be written to the monthly budget; it stays owed.");
                return; // the day ledger keeps owing it: the next settle tries again
            }

            _spend.SettledToMonth(owed); // told first, cleared second: a crash between counts it twice, never zero times
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or OverflowException)
        {
            _o.Log?.Invoke("Cloud spend could not be passed to the monthly budget: " + ex.GetType().Name);
        }
    }

    /// <summary>The test provider, for tests that inject failures.</summary>
    public FakeCloudProvider Fake => _fake;

    public CloudRenderSettings Settings => _store.Snapshot();

    public bool PersonalBuild => _o.PersonalBuild();

    /// <summary>The monthly cap all cloud features share (0 while there is no shared budget).</summary>
    public double MonthlyCapUsd => _o.Budget is { } b ? (double)b.MonthlyCap : 0;

    /// <summary>The monthly cap: the shared budget when there is one, else none.</summary>
    private double MonthCap() => _o.Budget is { } b ? (b.MonthlyCap <= 0 ? 0.0000001 : (double)b.MonthlyCap) : 0; // a cap of zero pauses, it never switches the cap off

    /// <summary>Everything spent this month: the shared ledger when there is one, else this ledger's own month.</summary>
    private double MonthSpent() => _o.Budget is { } b ? (double)b.SpentThisMonthRecorded() + _spend.OwedToMonth() : _spend.SpentThisMonth();

    private bool UsesFake(CloudRenderSettings s) => PersonalBuild && (s.FakeEnabled || _o.FakeFromEnvironment());

    public CloudBackendFacts Facts()
    {
        var s = _store.Snapshot();
        return new CloudBackendFacts(PersonalBuild, s.Enabled, UsesFake(s), s.KeyProtected is { Length: > 0 }, s.EndpointId.Length > 0,
            _spend.SpentToday() + _spend.InFlightCostTotal(), s.MaxDayUsd, Volatile.Read(ref _failures), Volatile.Read(ref _lastFailure),
            MonthSpent() + _spend.InFlightCostTotal(), MonthCap(), _spend.UnresolvedCancels().Count, _spend.LedgerUsable && (_o.Budget?.LedgerUsable ?? true), LedgerProblem(), LedgerFileName(), _spend.UnresolvedCancels(), _spend.SaveFailed);
    }

    public CloudBackendView State() => CloudBackendStateModel.From(Facts());

    /// <summary>The provider that would take a job now, or null while the state does not allow one.</summary>
    public ICloudRenderProvider? ActiveProvider()
    {
        var s = _store.Snapshot();
        var view = CloudBackendStateModel.From(Facts());
        if (!view.Available)
        {
            return null;
        }

        return UsesFake(s) ? _fake : CreateRunPod(s);
    }

    /// <summary>
    /// The provider to ask about a job that was sent before a restart, or null when another one is set up now. Also given while
    /// new jobs are held (that is the usual case after a crash): asking costs nothing.
    /// </summary>
    public ICloudRenderProvider? ProviderForLookUp(string? backendId)
    {
        var s = _store.Snapshot();
        return !PersonalBuild || ActiveId != backendId ? null : UsesFake(s) ? _fake : CreateRunPod(s);
    }

    private RunPodServerlessProvider CreateRunPod(CloudRenderSettings s) =>
        new(_http, () => _keys.OpenKey(_store.Snapshot().KeyProtected), s.EndpointId, s.PricePerGpuSecondUsd);

    public string ActiveId => UsesFake(_store.Snapshot()) ? CloudBackendIds.Fake : CloudBackendIds.RunPod;

    /// <summary>Money spent on cloud renders this UTC month (from the per-day ledger) and the day the month started.</summary>
    public (double Usd, string MonthStart) SpentThisMonth() => (_spend.SpentThisMonth(), _spend.MonthStart);

    /// <summary>The <c>video.backends</c> list of /host/capabilities.</summary>
    public List<VideoBackendInfo> Backends(bool localAvailable, int localMaxFrames, int localMaxSide)
    {
        var s = _store.Snapshot();
        var view = CloudBackendStateModel.From(Facts());
        var list = new List<VideoBackendInfo>
        {
            new()
            {
                Id = CloudBackendIds.Local, Available = localAvailable, Reason = localAvailable ? null : "no_model",
                MaxFrames = localMaxFrames, MaxSide = localMaxSide,
            },
        };
        if (PersonalBuild)
        {
            var fake = UsesFake(s);
            list.Add(new VideoBackendInfo
            {
                Id = ActiveId, Available = view.Available, Reason = view.UnavailableReason,
                PricePerGpuSecondUsd = fake ? _o.Fake.PricePerGpuSecondUsd : s.PricePerGpuSecondUsd,
                MaxFrames = _o.MaxFrames, MaxSide = _o.MaxSide,
            });
        }

        return list;
    }

    /// <summary>The conservative cost of a job of <paramref name="seconds"/> of GPU work.</summary>
    public double? EstimateCostUsd(double seconds)
    {
        var p = ActiveProviderPrice();
        return p is null ? null : Math.Round(seconds * p.Value, 4);
    }

    public double? ActiveProviderPrice()
    {
        var s = _store.Snapshot();
        if (!PersonalBuild)
        {
            return null;
        }

        return UsesFake(s) ? _o.Fake.PricePerGpuSecondUsd : s.PricePerGpuSecondUsd;
    }

    /// <summary>
    /// Chooses where a video job runs: <c>local</c>, or the active cloud backend id. <c>cloud</c> needs the cloud ready (else
    /// the honest reason is thrown); <c>auto</c> is local when it can run the job, else cloud when it is ready.
    /// </summary>
    public string Choose(string? requested, bool localCanRun)
    {
        var want = string.IsNullOrWhiteSpace(requested) ? VideoBackendChoices.Auto : requested.Trim().ToLowerInvariant();
        switch (want)
        {
            case VideoBackendChoices.Local:
                return CloudBackendIds.Local;
            case VideoBackendChoices.Cloud:
                RequireReady();
                return ActiveId;
            case VideoBackendChoices.Auto:
                if (localCanRun)
                {
                    return CloudBackendIds.Local;
                }

                return State().Available ? ActiveId : CloudBackendIds.Local;
            default:
                throw new ApiException(ErrorCodes.InvalidRequest, "backend must be auto, local or cloud.", "backend");
        }
    }

    /// <summary>Throws the honest reason when a cloud job cannot start now.</summary>
    public void RequireReady()
    {
        var view = State();
        if (view.Available)
        {
            return;
        }

        throw view.State == CloudBackendState.CapReached
            ? new ApiException(ErrorCodes.CloudCapReached, view.StatusLine) { Details = Detail(CloudFailureReasons.Cap) }
            : new ApiException(view.State == CloudBackendState.DisabledInStoreBuild ? ErrorCodes.FeatureDisabled : ErrorCodes.BackendUnavailable,
                view.StatusLine) { Details = Detail(view.UnavailableReason ?? CloudFailureReasons.Disabled) };
    }

    private static Dictionary<string, System.Text.Json.JsonElement> Detail(string reason) =>
        new() { ["reason"] = System.Text.Json.JsonSerializer.SerializeToElement(reason, AiHostJsonContext.Default.String) };

    /// <summary>The most one job can cost now: the smaller of the app's own limit and the per-job cap.</summary>
    public double EffectiveJobCapUsd(double? requestMaxUsd)
    {
        var s = _store.Snapshot();
        return requestMaxUsd is > 0 ? Math.Min(requestMaxUsd.Value, s.MaxJobUsd) : s.MaxJobUsd;
    }

    /// <summary>What the start and the stop of a job can cost at <paramref name="price"/>: kept free under every cap.</summary>
    private double ReserveUsd(double price) => (_o.StartAllowance + _o.StopAllowance + _o.IdleAllowance).TotalSeconds * price;

    /// <summary>What a run may cost in all before it passes the first of its caps. Read fresh: other cloud spend moves it.</summary>
    private double LimitUsd(Guid runId, double jobCap, double dayCap)
    {
        var others = _spend.InFlightTotal(runId);
        var limit = Math.Min(jobCap, dayCap - _spend.SpentToday() - others);
        return MonthCap() > 0 ? Math.Min(limit, MonthCap() - MonthSpent() - others) : limit;
    }

    private static bool IsPrice(double price) => double.IsFinite(price) && price > 0;

    private const string NoPriceMessage = "No price per GPU second is set, so the cost of a cloud job cannot be watched. Set the price first.";

    /// <summary>Refuses a job at submit when its estimated cost, with its start and stop, is over a cap.</summary>
    public void CheckCaps(double? estimatedUsd, double? requestMaxUsd)
    {
        var s = _store.Snapshot();
        var price = ActiveProviderPrice();
        if (price is { } known && !IsPrice(known))
        {
            throw new ApiException(ErrorCodes.CloudCapReached, NoPriceMessage) { Details = Detail(CloudFailureReasons.Cap) };
        }

        var cost = (estimatedUsd ?? 0) + ReserveUsd(price ?? 0);
        var jobCap = requestMaxUsd is > 0 ? Math.Min(requestMaxUsd.Value, s.MaxJobUsd) : s.MaxJobUsd;
        if (cost > jobCap)
        {
            throw new ApiException(ErrorCodes.CloudCapReached,
                $"The job could cost up to about {CloudBackendStateModel.Usd(cost)} with its start and stop, above the per-job cap of {CloudBackendStateModel.Usd(jobCap)}.")
            { Details = Detail(CloudFailureReasons.Cap) };
        }

        var running = _spend.InFlightTotal();
        if (MonthCap() > 0 && MonthSpent() + running + cost > MonthCap())
        {
            throw new ApiException(ErrorCodes.CloudCapReached,
                $"The job would pass this month's cloud budget of {CloudBackendStateModel.Usd(MonthCap())} with up to about {CloudBackendStateModel.Usd(cost)} (start and stop included; {CloudBackendStateModel.Usd(MonthSpent() + running)} spent or running).")
            { Details = Detail(CloudFailureReasons.Cap) };
        }

        var spent = _spend.SpentToday() + running;
        if (spent + cost > s.MaxDayUsd)
        {
            throw new ApiException(ErrorCodes.CloudCapReached,
                $"The job would pass today's cap of {CloudBackendStateModel.Usd(s.MaxDayUsd)} with up to about {CloudBackendStateModel.Usd(cost)} (start and stop included; {CloudBackendStateModel.Usd(spent)} spent).")
            { Details = Detail(CloudFailureReasons.Cap) };
        }
    }

    /// <summary>Checks the frames and side a cloud job asks for against the limits the capabilities promise.</summary>
    public void CheckLimits(int width, int height, int frames)
    {
        if (frames > _o.MaxFrames || Math.Max(width, height) > _o.MaxSide)
        {
            throw new ApiException(ErrorCodes.UnsupportedParameter,
                $"A cloud job takes at most {_o.MaxFrames} frames and {_o.MaxSide} pixels on the long side.");
        }
    }

    /// <summary>Tests the saved key and endpoint with one harmless status call. Returns the provider's honest answer.</summary>
    public async Task<(bool Ok, string Message)> TestAsync(CancellationToken ct)
    {
        var s = _store.Snapshot();
        var view = State();
        if (view.State is CloudBackendState.DisabledInStoreBuild or CloudBackendState.NoKey or CloudBackendState.NoEndpoint or CloudBackendState.Off)
        {
            return (false, view.StatusLine);
        }

        if (UsesFake(s))
        {
            return (true, "The test provider answers.");
        }

        try
        {
            // An unknown job id answers 404 when the key and the endpoint are right; 401 or 403 when the key is not.
            await CreateRunPod(s).GetStatusAsync("portal-ai-host-connection-test", ct).ConfigureAwait(false);
            return (true, "The provider answers.");
        }
        catch (CloudProviderException ex) when (ex.Reason == CloudFailureReasons.NoKey)
        {
            return (false, "The provider refused the key.");
        }
        catch (CloudProviderException ex)
        {
            // HTTP 404 for the made-up id still proves the key and endpoint were accepted.
            return ex.Message.EndsWith("HTTP 404.", StringComparison.Ordinal)
                ? (true, "The provider answers.")
                : (false, ex.Message);
        }
    }

    /// <summary>Changes the saved cloud settings (values are put back into their allowed ranges) and clears the failure count.</summary>
    public CloudRenderSettings UpdateSettings(Action<CloudRenderSettings> change)
    {
        var next = _store.Update(change);
        ResetHealth();
        return next;
    }

    public void SaveKey(string key)
    {
        var blob = _keys.ProtectKey(key.Trim());
        _store.Update(s => s.KeyProtected = blob);
        ResetHealth();
    }

    public void ClearKey()
    {
        _store.Update(s => s.KeyProtected = null);
        ResetHealth();
    }

    public void ResetHealth()
    {
        Volatile.Write(ref _failures, 0);
        Volatile.Write(ref _lastFailure, null);
    }

    /// <summary>Runs one cloud job to its output file. Spend is recorded once, whatever happens.</summary>
    public async Task<ComfyUiOutputFile> RunAsync(CloudRunInput input, Action<CloudRunUpdate> onUpdate, CancellationToken ct)
    {
        var provider = ActiveProvider();
        if (provider is null)
        {
            RequireReady();
            throw new CloudProviderException(CloudFailureReasons.Disabled, "Cloud rendering is not available.");
        }

        var s = _store.Snapshot();
        var price = provider.PricePerGpuSecondUsd ?? s.PricePerGpuSecondUsd;
        if (input.ExpectedBackend is not null && (input.ExpectedBackend != ActiveId ||
            (input.ExpectedPricePerGpuSecondUsd is { } expectedPrice && Math.Abs(expectedPrice - price) > 1e-9)))
        {
            throw new CloudProviderException(CloudFailureReasons.ConfirmationStale, "The provider or the price changed after the owner confirmed.");
        }

        var jobCap = input.MaxCostUsd is > 0 ? Math.Min(input.MaxCostUsd.Value, s.MaxJobUsd) : s.MaxJobUsd;
        if (!IsPrice(price))
        {
            throw new CloudProviderException(CloudFailureReasons.Cap, NoPriceMessage) { NotAccepted = true };
        }

        var reserve = ReserveUsd(price);
        // Cloud jobs run one at a time: the check and the start are one step, so two jobs can never pass the caps together.
        var runId = _spend.TryBeginExclusiveRun(jobCap) ??
            throw new CloudProviderException(CloudFailureReasons.Cap, "Another cloud job is still running. Cloud jobs run one at a time.");
        var started = _o.Time.GetTimestamp(); // not the clock on the wall: that one can be set back while a job runs
        var cost = 0.0;
        string? remote = null;
        var finished = false;
        var costRecorded = false;
        var lastRaw = "";
        var maxRunSeconds = 0;
        var limitAtStart = 0.0;
        var notWorkingAt = started; // the last look that found the job queued, before it was first seen working
        var worked = false;
        var queued = false;
        var requeued = false; // the provider lost a worker and began again: its last figure leaves out the first try
        var reportedSeconds = 0.0; // the most work time the provider has named

        // Nothing is billed before the job is sent, so this, with the stop, is the most the job can have cost. The caps go by it:
        // a worker that loads its model is billed while the provider may still call the job queued.
        double SinceSent() => _o.Time.GetElapsedTime(started).TotalSeconds;

        // For the ledger: the work, plus the loading before it and the idle time after it, which the provider bills but does not report.
        double WithStartAndIdle(double work) =>
            Math.Max(work, Math.Min(work + (_o.StartAllowance + _o.IdleAllowance).TotalSeconds, SinceSent() + _o.IdleAllowance.TotalSeconds)) * price;

        // The provider may name the work time only once the job has ended, so the Host's own clock counts as well. Hours of sleep
        // of this PC are not work: the provider ends the job when its money is used up.
        double ClockCost()
        {
            var work = _o.Time.GetElapsedTime(notWorkingAt).TotalSeconds;
            return Math.Min(limitAtStart, WithStartAndIdle(work)); // a job that still says queued may have loaded: too much is the safe side
        }

        // The cost so far goes into the day ledger (and through it the month) once. It is counted before every cancel, so a
        // kill during or after the cancel can only count too much, never too little.
        void CountCost()
        {
            if (costRecorded) return;
            _spend.Add(cost, runId); // the run's live cost stops showing on top of the ledger in the same step
            costRecorded = true; // before the month is told: a throw there must not add the day cost a second time
            SettleOwedToMonth();
        }

        // The cancel is answered: what the job cost while it was being stopped is added, and the final figure is reported.
        void CountStop()
        {
            var final = Math.Max(cost, ClockCost());
            var more = final - cost;
            cost = final;
            onUpdate(new CloudRunUpdate(lastRaw.Length > 0 ? lastRaw : "CANCELLED", cost, null));
            if (more > 0)
            {
                _spend.Add(more);
                SettleOwedToMonth();
            }
        }

        async Task CountThenCancelAsync(string id)
        {
            try
            {
                cost = Math.Max(cost, ClockCost());
                CountCost();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The day ledger holds the cost (and still owes it to the month): the cancel goes out once, here, whatever the
                // monthly budget did. Rethrowing would make the caller cancel a second time.
                _o.Log?.Invoke("Cloud spend could not be passed on before the cancel: " + ex.GetType().Name);
            }

            await CancelOrFlagAsync(provider, id, () => cost, CountStop).ConfigureAwait(false);
        }

        async Task<CloudProviderException> StopAtCapAsync(string id)
        {
            if (queued)
            {
                // It never said it worked, but it is stopped because all of this time may have been billed as loading: count it.
                cost = Math.Max(cost, Math.Min(limitAtStart, (SinceSent() + _o.IdleAllowance.TotalSeconds) * price));
            }

            await CountThenCancelAsync(id).ConfigureAwait(false);
            finished = true;
            return new CloudProviderException(CloudFailureReasons.Cap,
                $"The job was stopped so that it does not pass a spend cap. It cost about {CloudBackendStateModel.Usd(cost)} (estimated).");
        }

        try
        {
            if (_spend.UnresolvedCancels().Count > 0)
            {
                throw new CloudProviderException(CloudFailureReasons.CancelFailed, "A cloud job's cancel failed meanwhile. New cloud jobs wait until you have checked the provider.");
            }

            limitAtStart = LimitUsd(runId, jobCap, s.MaxDayUsd);
            var headroom = limitAtStart - reserve;
            if (!(headroom > 0))
            {
                throw new CloudProviderException(CloudFailureReasons.Cap,
                    $"Starting and stopping a cloud job alone can cost about {CloudBackendStateModel.Usd(reserve)}, which would pass a spend cap. Nothing was sent.")
                { NotAccepted = true };
            }

            maxRunSeconds = (int)Math.Clamp(Math.Floor(headroom / price), 5, 3600);
            // The provider ends the job by itself, a little after the Host would have: for a PC that sleeps or a Host that crashed.
            var maxLifeSeconds = (int)Math.Clamp(Math.Floor(limitAtStart / price - _o.IdleAllowance.TotalSeconds), 10, 7200);

            // Saved before the request leaves: a power cut during the upload leaves this entry, and the next start holds new jobs.
            var placeholder = "submit in progress " + runId.ToString("N");
            try
            {
                _spend.MarkPendingStrict(placeholder, jobCap);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                throw new CloudProviderException(CloudFailureReasons.LedgerUnavailable, "The spend record could not be saved, so the job was not sent.") { NotAccepted = true };
            }

            try
            {
                remote = await provider.SubmitAsync(input.Request with { MaxRunSeconds = maxRunSeconds, MaxLifeSeconds = maxLifeSeconds }, ct).ConfigureAwait(false);
                _spend.MarkPending(remote, jobCap);
                _spend.ClearPending(placeholder);
            }
            catch (CloudProviderException notSent) when (notSent.NotAccepted)
            {
                _spend.ClearPending(placeholder);
                throw;
            }
            catch (Exception ex) when (!(ex is CloudProviderException { Reason: CloudFailureReasons.CancelFailed }))
            {
                // The request may have reached the provider and started a job we never got the id of.
                _spend.AddUnresolvedCancel(UnknownSubmitId, 0, jobCap); // the hold first: if only one write lands, it must be this one
                SettleOwedToMonth();
                _spend.ClearPending(placeholder);
                throw new CloudProviderException(CloudFailureReasons.CancelFailed,
                    "The provider did not answer the submit, so a job may be running and billing without being listed here. Check the provider's dashboard.");
            }

            input.OnAccepted?.Invoke(remote);
            var lastChange = started;
            while (true)
            {
                // Seconds until the job, with its stop, could reach the first cap.
                double SecondsLeft() => (LimitUsd(runId, jobCap, s.MaxDayUsd) - Math.Max(reportedSeconds, SinceSent()) * price) / price -
                                        (_o.StopAllowance + _o.IdleAllowance).TotalSeconds;

                var wait = TimeSpan.FromSeconds(Math.Clamp(SecondsLeft(), 0.001, _o.PollInterval.TotalSeconds));
                await Task.Delay(wait, _o.Time, ct).ConfigureAwait(false);
                var now = _o.Time.GetTimestamp();

                // A status call that hangs must not carry the job past the cap. A last short look is always taken: the job may be done.
                CloudRenderStatus st;
                using (var look = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(SecondsLeft(), 5, 3600))))
                using (var either = CancellationTokenSource.CreateLinkedTokenSource(ct, look.Token))
                {
                    try
                    {
                        st = await provider.GetStatusAsync(remote, either.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (look.IsCancellationRequested && !ct.IsCancellationRequested &&
                                               ex is OperationCanceledException or CloudProviderException)
                    {
                        throw await StopAtCapAsync(remote).ConfigureAwait(false);
                    }
                }

                var reported = st.ExecutionSeconds is { } sec && double.IsFinite(sec) && sec > 0 ? sec : (double?)null;
                reportedSeconds = Math.Max(reportedSeconds, reported ?? 0);
                queued = st.State == CloudJobState.Queued && !worked; // a job put back into the queue has worked and was billed
                requeued |= worked && st.State == CloudJobState.Queued;
                if (queued)
                {
                    notWorkingAt = now;
                }
                else if (st.State is CloudJobState.Queued or CloudJobState.Running)
                {
                    worked = true;
                    cost = Math.Max(cost, Math.Max(ClockCost(), WithStartAndIdle(reported ?? 0)));
                }
                else
                {
                    cost = reported is { } work && !requeued ? WithStartAndIdle(work) : Math.Max(cost, ClockCost()); // the provider's own figure for an ended job is the better one
                }

                _spend.Progress(runId, cost);
                if (!string.Equals(st.RawState, lastRaw, StringComparison.Ordinal))
                {
                    lastRaw = st.RawState;
                    lastChange = now;
                }

                onUpdate(new CloudRunUpdate(st.RawState, cost, null));
                switch (st.State)
                {
                    case CloudJobState.Completed when st.Output is { } output:
                        finished = true; // the provider is done: a failed download must not trigger a cancel
                        CountCost(); // counted BEFORE the pending entry goes: a kill during the download must not leave the job uncounted
                        _spend.ClearPending(remote);
                        var file = await provider.FetchOutputAsync(output, ct).ConfigureAwait(false);
                        NoteSuccess();
                        return file;
                    case CloudJobState.Completed:
                    case CloudJobState.Failed:
                        finished = true;
                        throw new CloudProviderException(CloudFailureReasons.ProviderFailed, st.Error ?? "The provider failed the job.");
                    case CloudJobState.TimedOut:
                        finished = true;
                        throw new CloudProviderException(CloudFailureReasons.TimedOut, "The provider timed the job out.");
                    case CloudJobState.Cancelled:
                        finished = true;
                        throw new CloudProviderException(CloudFailureReasons.Cancelled, "The provider cancelled the job.");
                }

                // After the look: a job that ended while this PC slept keeps its result.
                if (_o.Time.GetElapsedTime(started) > _o.MaxRun)
                {
                    await CountThenCancelAsync(remote).ConfigureAwait(false);
                    finished = true;
                    throw new CloudProviderException(CloudFailureReasons.TimedOut, "The cloud job ran too long and was cancelled.");
                }

                // The day and month figures are read fresh each poll and include every other cloud run in progress.
                if (!(SecondsLeft() > 0.001)) // the shortest wait above
                {
                    throw await StopAtCapAsync(remote).ConfigureAwait(false);
                }

                if (st.State == CloudJobState.Queued && _o.Time.GetElapsedTime(lastChange) > TimeSpan.FromSeconds(s.IdleCancelSeconds))
                {
                    await CountThenCancelAsync(remote).ConfigureAwait(false);
                    finished = true;
                    throw new CloudProviderException(CloudFailureReasons.TimedOut,
                        $"No GPU became free in {s.IdleCancelSeconds.ToString(CultureInfo.InvariantCulture)} seconds. The job was cancelled. It is counted with about {CloudBackendStateModel.Usd(cost)} (estimated).");
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (remote is not null && !finished)
            {
                await CountThenCancelAsync(remote).ConfigureAwait(false);
            }

            throw;
        }
        catch (CloudProviderException ex)
        {
            // A failed status call or any other provider error while the job may still run: cancel it, or flag it.
            if (remote is not null && !finished && ex.Reason != CloudFailureReasons.CancelFailed)
            {
                try
                {
                    await CountThenCancelAsync(remote).ConfigureAwait(false);
                    finished = true;
                }
                catch (CloudProviderException cancelFailed)
                {
                    NoteFailure(cancelFailed);
                    throw;
                }
            }

            NoteFailure(ex);
            throw;
        }
        catch (Exception) when (remote is not null && !finished)
        {
            await CountThenCancelAsync(remote).ConfigureAwait(false);
            finished = true;
            throw;
        }
        finally
        {
            try
            {
                try
                {
                    CountCost();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    _o.Log?.Invoke("Cloud spend could not be written to the ledger: " + ex.GetType().Name);
                }

                if (remote is not null && finished)
                {
                    _spend.ClearPending(remote);
                }
            }
            finally
            {
                _spend.EndRun(runId);
            }
        }
    }

    private const string UnknownSubmitId = "unknown job (submit unanswered)";

    private void NoteSuccess() => ResetHealth();

    private void NoteFailure(CloudProviderException ex)
    {
        // A cap, a cancel and an idle cancel are the user's rules working, not a failing provider.
        if (ex.Reason is CloudFailureReasons.ProviderFailed or CloudFailureReasons.NoKey)
        {
            Interlocked.Increment(ref _failures);
            Volatile.Write(ref _lastFailure, ex.Message);
        }
    }

    /// <summary>
    /// Cancels the provider job. A cancel that fails is never swallowed: the job id is kept in the ledger, new cloud jobs
    /// wait until the owner has checked the provider, and the run ends with <see cref="CloudFailureReasons.CancelFailed"/>.
    /// </summary>
    private async Task CancelOrFlagAsync(ICloudRenderProvider provider, string remote, Func<double> costSoFar, Action stopped)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)); // part of CloudRenderOptions.StopAllowance
            await provider.CancelAsync(remote, cts.Token).ConfigureAwait(false);
            try
            {
                stopped(); // before the pending entry goes: a kill in between then counts the ceiling, never too little
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _o.Log?.Invoke("The cost of stopping a cloud job could not be passed on: " + ex.GetType().Name);
            }

            _spend.ClearPending(remote);
        }
        catch (Exception ex)
        {
            _spend.AddUnresolvedCancel(remote, costSoFar()); // the job may run on to its ceiling: that is counted now
            SettleOwedToMonth();
            _o.Log?.Invoke("Cloud cancel failed: " + ex.GetType().Name);
            throw new CloudProviderException(CloudFailureReasons.CancelFailed,
                $"Cancelling the job at the provider failed. It may still be running and billing: check the provider's dashboard (job {remote}).");
        }
    }

    /// <summary>The owner checked the provider: new cloud jobs may run again.</summary>
    /// <summary>"Save again" after a failed write of the spend record.</summary>
    public bool RetryLedgerSave() => _spend.RetrySave();

    public void AcknowledgeCancelFailures(IReadOnlyCollection<string> checkedIds)
    {
        _spend.ClearUnresolvedCancels(checkedIds);
        UnresolvedJobsChecked?.Invoke(checkedIds);
    }

    /// <summary>The end of this job stays unknown: the owner is asked to check it before another cloud job runs. Without an id: one whose submit was not answered.</summary>
    public void HoldForCheck(string? remoteId)
    {
        var id = remoteId ?? UnknownSubmitId;
        if (!_spend.UnresolvedCancels().Contains(id))
        {
            _spend.AddUnresolvedCancel(id, 0, 0);
        }
    }

    /// <summary>The owner has checked these job ids at the provider.</summary>
    public event Action<IReadOnlyCollection<string>>? UnresolvedJobsChecked;

    /// <summary>The job ids the owner is asked to check at the provider (what the card shows and what an acknowledgement may clear).</summary>
    public IReadOnlyList<string> UnresolvedCancelIds() => _spend.UnresolvedCancels();

    /// <summary>The owner fixed what blocked the spend record: read it again.</summary>
    private string? LedgerFileName() => _spend.LedgerProblem is not null ? "cloud-spend.json" : _o.Budget?.UnusableReason is not null ? "cloud-routing.json" : null;

    private string? LedgerProblem()
    {
        var p = _spend.LedgerProblem ?? _o.Budget?.UnusableReason;
        return p is null ? null : p.Contains("newer", StringComparison.Ordinal) ? "newer version" : p == "locked" ? "locked" : "damaged";
    }

    /// <summary>Runs <paramref name="action"/> only while no cloud job runs, and no job can start meanwhile; false when one runs.</summary>
    public bool RunWhileIdle(Action action) => _spend.TryWhileIdle(action);

    /// <summary>
    /// Reads both records again. False when a cloud job is running: no job can start while the records are read, and none is
    /// touched while it runs. A shared record another program holds locked is tried again a few times; the waits between tries
    /// happen outside the spend gate, so they never hold up anything that needs it.
    /// </summary>
    public bool RecheckLedger()
    {
        for (var attempt = 1; ; attempt++)
        {
            var idle = _spend.TryWhileIdle(() =>
            {
                _spend.Reload();
                _o.Budget?.Reload();
                SettleOwedToMonth();
            });
            if (!idle) return false;
            if (_o.Budget?.UnusableReason != "locked" || attempt >= 3) return true;
            Thread.Sleep(TimeSpan.FromMilliseconds(150));
        }
    }
}
