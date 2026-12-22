using System.Diagnostics;
using System.Net;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.CloudSettings;
using Portal.AiHost.Core.Tests.Backends;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

/// <summary>
/// Crash points on the money path: whatever moment the Host dies at, the record on disk may count too much, never too little.
/// </summary>
public sealed class CloudMoneyPathTests
{
    private static CloudRunInput Input() => new(CloudRig.Request(), 0.01, null);

    private static readonly Action<CloudRunUpdate> Ignore = _ => { };

    /// <summary>What the next start would count today if the Host died right now (read from a copy, so the running record is not touched).</summary>
    private static double SpentTodayAfterACrash(CloudRig rig)
    {
        var copy = Path.Combine(rig.Root, "restart-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        var file = Path.Combine(rig.Root, CloudSpendStore.FileName);
        if (File.Exists(file))
        {
            File.Copy(file, Path.Combine(copy, CloudSpendStore.FileName));
        }

        return new CloudSpendStore(copy, rig.Time).SpentToday();
    }

    [Fact]
    public async Task A_cap_cancel_has_the_cost_so_far_on_disk_before_the_cancel_is_sent()
    {
        // The job passes its own ceiling between two polls: the cost so far is above the ceiling a restart would count.
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 0.01; s.PricePerGpuSecondUsd = 0.01; });
        rig.Handler.FinalStatus = "IN_PROGRESS";
        var lastCost = 0.0;
        var atCancel = -1.0;
        rig.Handler.OnCancel = () => atCancel = SpentTodayAfterACrash(rig);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), u => lastCost = u.CostSoFarUsd, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.True(lastCost > 0.01);
        Assert.True(atCancel >= lastCost - 1e-9, $"a kill during the cancel would count {atCancel}, less than the {lastCost} already spent");
        Assert.Equal(lastCost, rig.Spend.SpentToday(), 6); // the cancel worked: counted once
        Assert.Empty(rig.Spend.UnresolvedCancels());
    }

    [Fact]
    public async Task A_failed_cancel_after_some_cost_never_leaves_less_than_the_ceiling_on_disk()
    {
        // The day cap stops the job after some cost, below its ceiling of 2; the cancel then fails.
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 2; s.MaxDayUsd = 0.025; s.PricePerGpuSecondUsd = 0.01; });
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.CancelStatus = HttpStatusCode.BadGateway;
        var onDisk = new List<double>();
        rig.Budget.OnRecord = () => onDisk.Add(SpentTodayAfterACrash(rig));
        rig.Handler.OnCancel = () => onDisk.Add(SpentTodayAfterACrash(rig));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.CancelFailed, ex.Reason);
        Assert.NotEmpty(onDisk);
        Assert.All(onDisk, usd => Assert.True(usd >= 2 - 1e-9, $"a kill at this point would count {usd}, less than the job ceiling of 2"));
        Assert.Equal(2, rig.Spend.SpentToday(), 6); // the cost so far plus what it may still cost: the ceiling, once
        Assert.Equal(2m, rig.Budget.Recorded.Sum(r => r.Usd));
        Assert.Contains("job-1", rig.Spend.UnresolvedCancels());
    }

    [Fact]
    public async Task A_monthly_budget_that_throws_while_settling_does_not_count_the_day_cost_twice()
    {
        using var rig = new CloudRig();
        rig.Handler.OutputJson = """{"video":"https://bucket.s3.amazonaws.com/out.mp4"}""";
        rig.Budget.OnRecord = () => throw new ArgumentException("budget refused");

        await Assert.ThrowsAsync<ArgumentException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(0.0008, rig.Spend.SpentToday(), 6); // one poll, one second at the saved price: counted once
        Assert.Equal(0.0008, rig.Spend.OwedToMonth(), 6); // still owed to the month, so the next settle passes it on
    }

    [Fact]
    public async Task The_card_counts_a_finished_job_once_while_its_output_downloads()
    {
        using var rig = new CloudRig();
        rig.Handler.OutputJson = """{"video":"https://bucket.s3.amazonaws.com/out.mp4"}""";
        CloudBackendFacts? during = null;
        rig.Handler.OnDownload = () => during = rig.Service.Facts();

        await rig.Service.RunAsync(Input(), Ignore, CancellationToken.None);

        Assert.NotNull(during);
        Assert.Equal(0.0008, during!.SpentTodayUsd, 6);
        Assert.Equal(0.0008, during.SpentMonthUsd, 6);
        Assert.Equal(0.0008, rig.Service.Facts().SpentTodayUsd, 6);
    }

    [Fact]
    public void A_routing_record_that_cannot_be_written_says_so_and_the_owed_amount_adds_nothing()
    {
        using var rig = new CloudRig(); // only its temp folder is used
        var routing = new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root);
        Assert.True(routing.SetMonthlyCap(10));
        var path = Path.Combine(rig.Root, Portal.AiHost.Core.Routing.CloudSpendStore.FileName);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) // readable, but no write reaches it
        {
            Assert.False(routing.TryRecord("gpu", 3m));
            Assert.Equal(0m, routing.SpentThisMonthRecorded()); // nothing added to the record: the caller still owes it
            Assert.Equal(3m, routing.SpentThisMonth()); // but every figure counts it, once
            Assert.False(routing.TryRecord("gpu", 3m)); // the caller passes its whole owed total again: still once
            Assert.Equal(3m, routing.SpentThisMonth());

            Assert.False(routing.Record("chat", 1m)); // a plain record says so too, and keeps counting it for this run
            Assert.Equal(4m, routing.SpentThisMonth());
        }

        Assert.True(routing.TryRecord("gpu", 3m));
        Assert.Equal(4m, routing.SpentThisMonth()); // on disk now: no longer held as owed on top
        Assert.Equal(4m, new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root).SpentThisMonth());
    }

    [Fact]
    public void Spend_stays_owed_while_the_shared_monthly_record_cannot_be_written()
    {
        using var rig = new CloudRig();
        var routing = new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root);
        Assert.True(routing.SetMonthlyCap(10));
        rig.Spend.Add(3); // counted today, owed to the month
        var path = Path.Combine(rig.Root, Portal.AiHost.Core.Routing.CloudSpendStore.FileName);
        CloudRenderService service;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            service = ServiceOver(rig, rig.Spend, routing); // the start tries to pass it on; the write fails
            Assert.Equal(3, rig.Spend.OwedToMonth(), 6);
            Assert.Equal(3, new CloudSpendStore(rig.Root, rig.Time).OwedToMonth(), 6);
            Assert.Equal(3, service.Facts().SpentMonthUsd, 6); // counted once, not in both records
            Assert.Equal(3m, routing.SpentThisMonth()); // and the other cloud features see it too
        }

        Assert.True(service.RecheckLedger());
        Assert.Equal(0, rig.Spend.OwedToMonth(), 6);
        Assert.Equal(3m, new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root).SpentThisMonth());
        Assert.Equal(3m, routing.SpentThisMonth());
        Assert.Equal(3, service.Facts().SpentMonthUsd, 6);
    }

    [Fact]
    public void A_video_amount_the_shared_record_could_not_write_still_counts_for_every_cloud_feature()
    {
        using var rig = new CloudRig();
        var routing = new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root);
        Assert.True(routing.SetMonthlyCap(10));
        Assert.True(routing.Record("openai", 6m)); // text spend, on disk
        rig.Spend.Add(3); // video spend, owed to the month
        var path = Path.Combine(rig.Root, Portal.AiHost.Core.Routing.CloudSpendStore.FileName);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var service = ServiceOver(rig, rig.Spend, routing); // passing it on fails
            Assert.Equal(3, rig.Spend.OwedToMonth(), 6);
            Assert.Equal(9m, routing.SpentThisMonth()); // what the text planner checks against the cap
            Assert.Equal(3m, routing.SpentThisMonth(CloudBackendIds.GpuVideoLedger));
            Assert.Equal(3m, routing.PerProviderThisMonth()[CloudBackendIds.GpuVideoLedger]);
            Assert.Equal(Portal.AiHost.Core.Routing.SpendLevel.Warning, routing.Level); // 9 of 10
            Assert.Equal(9, service.Facts().SpentMonthUsd, 6); // the video side counts it once
        }
    }

    [Fact]
    public async Task A_budget_that_throws_before_a_cancel_does_not_cancel_the_job_twice()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 0.01; s.PricePerGpuSecondUsd = 0.01; });
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Budget.OnRecord = () => throw new ArgumentException("budget refused");

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.Empty(rig.Spend.UnresolvedCancels()); // the cancel worked: no false "check the provider" card
        Assert.Equal(0.02, rig.Spend.SpentToday(), 6);
        Assert.Equal(0.02, rig.Spend.OwedToMonth(), 6); // still owed, passed on later
    }

    /// <summary>A clock the test moves by hand.</summary>
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static CloudRenderService ServiceOver(CloudRig rig, CloudSpendStore spend, IMonthlyCloudBudget budget) =>
        new(rig.Store, spend, new BackendStore(rig.Root, new XorKeyProtector()), rig.Http, () => null,
            new CloudRenderOptions { PersonalBuild = () => true, Time = rig.Time, PollInterval = TimeSpan.FromSeconds(1), Budget = budget });

    [Fact]
    public void A_reload_after_a_failed_startup_migration_does_not_charge_the_crash_estimate_to_the_month_twice()
    {
        using var rig = new CloudRig();
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        File.WriteAllText(path, """{"schema_version":1,"settings":{"days":{},"owed_to_month_usd":1,"pending_jobs":["job-5"],"pending_estimates":{"job-5":5}}}""");
        var budget = new TestBudget();
        CloudSpendStore store;
        CloudRenderService service;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) // readable, but no write reaches it
        {
            store = new CloudSpendStore(rig.Root, rig.Time);
            Assert.True(store.SaveFailed);
            service = ServiceOver(rig, store, budget); // the start passes the owed 1 and the crash estimate 5 to the month
            Assert.Equal(6m, budget.Recorded.Sum(r => r.Usd));
            Assert.Equal(0, store.OwedToMonth(), 6);

            Assert.True(service.RecheckLedger()); // the file still lists the job as pending and still owes 1
            Assert.Equal(6m, budget.Recorded.Sum(r => r.Usd));
            Assert.Equal(5, store.SpentToday(), 6);
        }

        Assert.True(service.RecheckLedger()); // the disk is free again
        Assert.Equal(6m, budget.Recorded.Sum(r => r.Usd));
        Assert.Equal(5, store.SpentToday(), 6);
        Assert.Equal(0, store.OwedToMonth(), 6);
        Assert.False(store.SaveFailed);

        var fresh = new CloudSpendStore(rig.Root, rig.Time);
        Assert.Equal(5, fresh.SpentToday(), 6);
        Assert.Equal(0, fresh.OwedToMonth(), 6);
        Assert.Contains("job-5", fresh.UnresolvedCancels());
    }

    [Fact]
    public void A_reload_after_utc_midnight_counts_a_crash_estimate_on_one_day_only()
    {
        using var rig = new CloudRig();
        var clock = new Clock(new DateTimeOffset(2026, 12, 21, 23, 0, 0, TimeSpan.Zero));
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        File.WriteAllText(path, """{"schema_version":1,"settings":{"days":{},"pending_jobs":["job-5"],"pending_estimates":{"job-5":5}}}""");
        CloudSpendStore store;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            store = new CloudSpendStore(rig.Root, clock);
            Assert.True(store.SaveFailed);
        }

        clock.Now = new DateTimeOffset(2026, 12, 22, 1, 0, 0, TimeSpan.Zero);
        store.Reload();

        Assert.Equal(5, store.SpentThisMonth(), 6);
        Assert.Equal(0, store.SpentToday(), 6);
        Assert.Equal(5, store.OwedToMonth(), 6);
        Assert.Equal(5, new CloudSpendStore(rig.Root, clock).SpentThisMonth(), 6);
    }

    [Fact]
    public void Damaged_day_amounts_and_dates_cannot_lower_the_caps()
    {
        using var rig = new CloudRig(); // the clock reads 2026-12-19
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        File.WriteAllText(path, """{"schema_version":1,"settings":{"days":{"2026-12-19":-100,"2026-12-01":-50,"2026-12-05":2,"2026-12-zz":-9,"2026-13-01":4}}}""");

        var store = new CloudSpendStore(rig.Root, rig.Time);

        Assert.Equal(0, store.SpentToday(), 6);
        Assert.Equal(2, store.SpentThisMonth(), 6);

        File.WriteAllText(path, """{"schema_version":1,"settings":{"days":{"2026-12-19":1e300}}}""");
        var absurd = new CloudSpendStore(rig.Root, rig.Time);
        Assert.Equal(1_000_000, absurd.SpentToday(), 6); // still far above any cap, and a finite number
    }

    [Fact]
    public void A_save_with_a_recheck_while_a_job_runs_changes_no_setting_and_no_cap()
    {
        using var rig = new CloudRig();
        var set = new List<decimal>();
        var before = rig.Service.Settings.MaxDayUsd;
        var run = rig.Spend.TryBeginExclusiveRun(1);
        Assert.NotNull(run);
        try
        {
            Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
                new CloudSettingsSaveCommand { MaxDayUsd = 33, MonthlyCapUsd = 40, RecheckLedger = true }, set.Add));
        }
        finally
        {
            rig.Spend.EndRun(run!.Value);
        }

        Assert.Empty(set);
        Assert.Equal(before, rig.Service.Settings.MaxDayUsd);
        Assert.Equal(before, new CloudRenderStore(rig.Root).Snapshot().MaxDayUsd);
    }

    [Fact]
    public void A_cap_the_shared_budget_refuses_leaves_the_other_settings_as_they_were()
    {
        using var rig = new CloudRig();
        var day = rig.Service.Settings.MaxDayUsd;
        var job = rig.Service.Settings.MaxJobUsd;

        Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { MaxDayUsd = 33, MaxJobUsd = 3, MonthlyCapUsd = 40 },
            _ => throw new ApiException(ErrorCodes.CloudRoutingBlocked, "The spend record cannot be used.")));

        Assert.Equal(day, rig.Service.Settings.MaxDayUsd);
        Assert.Equal(job, rig.Service.Settings.MaxJobUsd);
        Assert.Equal(day, new CloudRenderStore(rig.Root).Snapshot().MaxDayUsd);
    }

    private sealed class NoKeys : Portal.AiHost.Core.Routing.ICloudKeyAvailability
    {
        public bool HasKey(string id) => false;
    }

    [Fact]
    public void A_cap_that_cannot_be_written_is_an_error_and_the_old_cap_and_settings_stay()
    {
        using var rig = new CloudRig();
        var routing = new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root);
        Assert.True(routing.SetMonthlyCap(10));
        var shared = new Portal.AiHost.Core.Routing.CloudRoutingService(routing, new NoKeys(),
            () => new Portal.AiHost.Core.Dashboard.CloudPriceLoad(false, true, null, false, null));
        var service = ServiceOver(rig, rig.Spend, routing);
        var day = service.Settings.MaxDayUsd;
        var path = Path.Combine(rig.Root, Portal.AiHost.Core.Routing.CloudSpendStore.FileName);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) // readable, but no write reaches it
        {
            Assert.False(routing.SetMonthlyCap(40));
            Assert.Equal(10m, routing.MonthlyCap);
            var policy = routing.Policy;
            Assert.False(routing.SetPolicy(Portal.AiHost.Core.Routing.RoutingPolicy.LocalOnly)); // a policy is not reported saved either
            Assert.Equal(policy, routing.Policy);

            var ex = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(service,
                new CloudSettingsSaveCommand { MaxDayUsd = 33, MonthlyCapUsd = 40 }, shared.SetMonthlyCap));
            Assert.NotEqual(ErrorCodes.InvalidRequest, ex.Code); // not reported as a wrong amount
            Assert.Contains("could not be saved", ex.Message, StringComparison.Ordinal);
        }

        Assert.Equal(10m, routing.MonthlyCap);
        Assert.Equal(10, service.Facts().MaxMonthUsd, 6); // the old cap is the one enforced
        Assert.Equal(day, service.Settings.MaxDayUsd);
        Assert.Equal(10m, new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root).MonthlyCap);
    }

    [Fact]
    public void Reading_a_locked_routing_record_never_sleeps_while_holding_the_spend_gate()
    {
        using var rig = new CloudRig(); // only its temp folder is used
        var routing = new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root);
        Assert.True(routing.SetMonthlyCap(10)); // the file exists
        var held = new List<TimeSpan>();
        routing.IdleGate = action =>
        {
            var sw = Stopwatch.StartNew();
            action();
            held.Add(sw.Elapsed);
            return true;
        };
        var path = Path.Combine(rig.Root, Portal.AiHost.Core.Routing.CloudSpendStore.FileName);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(routing.ReloadIfIdle());
            Assert.Equal("locked", routing.UnusableReason);

            var direct = Stopwatch.StartNew();
            routing.Reload(); // what "Check again" on the cloud card runs inside the spend gate
            Assert.True(direct.Elapsed < TimeSpan.FromMilliseconds(120), $"a reload held its caller for {direct.Elapsed.TotalMilliseconds} ms");
        }

        Assert.True(held.Count >= 2, "a locked file is tried again, outside the gate");
        Assert.All(held, h => Assert.True(h < TimeSpan.FromMilliseconds(120), $"the gate was held for {h.TotalMilliseconds} ms"));
        Assert.True(routing.ReloadIfIdle());
        Assert.True(routing.LedgerUsable);
    }
}
