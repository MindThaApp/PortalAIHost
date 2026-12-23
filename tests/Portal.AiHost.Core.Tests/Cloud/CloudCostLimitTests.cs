using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Cloud;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

/// <summary>A paid cloud job is stopped before a spend cap, never after it. Scripted provider and a fake clock: nothing is sent or paid.</summary>
public sealed class CloudCostLimitTests
{
    private static readonly TimeSpan Start = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Stop = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(5);
    private static readonly Action<CloudRunUpdate> Ignore = _ => { };

    private static CloudRunInput Input() => new(CloudRig.Request(), 0.01, null);

    private static CloudRig Rig(double jobCap, double dayCap = 10, double price = 0.001) =>
        new(tweak: s => { s.MaxJobUsd = jobCap; s.MaxDayUsd = dayCap; s.PricePerGpuSecondUsd = price; }, startAllowance: Start, stopAllowance: Stop, idleAllowance: Idle);

    private static int WorkLimitMs(CloudRig rig)
    {
        var body = rig.Handler.Calls.Single(c => c.Path.EndsWith("/run", StringComparison.Ordinal)).Body;
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("policy").GetProperty("executionTimeout").GetInt32();
    }

    [Fact]
    public async Task A_provider_that_names_no_time_while_working_is_still_stopped_before_the_cap()
    {
        using var rig = Rig(jobCap: 0.10); // 100 s of money, 25 s kept for the stop
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.NamesTimeWhileWorking = false;
        rig.Handler.OnCancel = () => rig.Time.Advance(TimeSpan.FromSeconds(10)); // the stop takes a while and is billed
        var began = rig.Time.GetTimestamp();
        var last = 0.0;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), u => last = u.CostSoFarUsd, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.InRange(rig.Time.GetElapsedTime(began).TotalSeconds, 84, 86); // stopped after 75 s, and the 10 s stop
        Assert.Equal(0.090, rig.Spend.SpentToday(), 3); // all 85 s and the idle time after them
        Assert.Equal(rig.Spend.SpentToday(), last, 6); // and reported as the final cost
        Assert.True(rig.Spend.SpentToday() <= 0.10);
        Assert.Contains("It cost about $", ex.Message);
        Assert.Equal((decimal)last, rig.Budget.Recorded.Sum(r => r.Usd), 6);
        Assert.Empty(rig.Spend.UnresolvedCancels());
    }

    [Fact]
    public async Task The_provider_is_told_to_end_the_job_when_the_money_is_used_up()
    {
        using var rig = Rig(jobCap: 0.10);
        rig.Handler.FinalStatus = "FAILED";

        await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.InRange(WorkLimitMs(rig), 44_000, 45_000);
    }

    [Fact]
    public async Task A_large_cap_keeps_the_one_hour_work_limit()
    {
        using var rig = Rig(jobCap: 1000, dayCap: 1000);
        rig.Handler.FinalStatus = "FAILED";

        await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(3_600_000, WorkLimitMs(rig));
    }

    [Fact]
    public async Task The_day_cap_keeps_the_same_margin()
    {
        using var rig = Rig(jobCap: 5, dayCap: 1);
        rig.Spend.Add(0.9);
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.NamesTimeWhileWorking = false;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(0.98, rig.Spend.SpentToday(), 3); // 75 s and the idle time: under the cap of 1
    }

    [Fact]
    public async Task A_job_whose_start_and_stop_alone_would_pass_the_cap_is_never_sent()
    {
        using var rig = Rig(jobCap: 0.05);

        var submit = Assert.Throws<ApiException>(() => rig.Service.CheckCaps(0, null));
        var run = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(ErrorCodes.CloudCapReached, submit.Code);
        Assert.Equal(CloudFailureReasons.Cap, run.Reason);
        Assert.True(run.NotAccepted);
        Assert.Equal(0, rig.Handler.CallsTo("/run"));
        Assert.Equal(0, rig.Spend.SpentToday());
        Assert.Empty(rig.Spend.UnresolvedCancels());
        Assert.Empty(new CloudSpendStore(rig.Root, rig.Time).UnresolvedCancels()); // nothing is held after a restart
    }

    [Fact]
    public void An_estimate_that_only_fits_without_the_margin_is_refused_at_submit()
    {
        using var rig = Rig(jobCap: 0.10);
        rig.Service.CheckCaps(0.04, null);
        Assert.Throws<ApiException>(() => rig.Service.CheckCaps(0.05, null));
    }

    [Fact]
    public void A_saved_price_of_zero_does_not_switch_the_caps_off()
    {
        using var rig = Rig(jobCap: 1, price: 0);
        Assert.Equal(CloudRenderSettings.DefaultPricePerGpuSecondUsd, rig.Store.Snapshot().PricePerGpuSecondUsd);
    }

    [Fact]
    public async Task A_status_call_that_hangs_near_the_cap_does_not_keep_the_job_running()
    {
        using var rig = Rig(jobCap: 0.057); // stopped after 32 s: a look at 30 s gets the shortest time, five real seconds
        rig.Handler.FinalStatus = "IN_PROGRESS";
        var began = rig.Time.GetTimestamp();
        rig.Handler.OnStatus = (_, ct) => rig.Time.GetElapsedTime(began).TotalSeconds < 30 ? Task.CompletedTask : Task.Delay(Timeout.Infinite, ct);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.RunAsync(Input(), Ignore, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.True(rig.Spend.SpentToday() > 0);
    }

    [Fact]
    public async Task A_job_that_still_says_queued_is_stopped_before_its_loading_could_pass_the_cap()
    {
        using var rig = Rig(jobCap: 0.10);
        rig.Handler.FinalStatus = "IN_QUEUE";
        var began = rig.Time.GetTimestamp();

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.InRange(rig.Time.GetElapsedTime(began).TotalSeconds, 74, 76);
        Assert.InRange(rig.Spend.SpentToday(), 0.078, 0.10); // the loading may have been billed: counted, not shown as free
    }

    [Fact]
    public async Task A_job_stopped_by_the_idle_time_counts_loading_and_idle_time_not_the_whole_wait()
    {
        using var rig = Rig(jobCap: 5);
        rig.Handler.FinalStatus = "IN_QUEUE";
        var began = rig.Time.GetTimestamp();
        var last = 0.0;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), u => last = u.CostSoFarUsd, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.TimedOut, ex.Reason);
        Assert.True(rig.Time.GetElapsedTime(began).TotalSeconds > 100, "it waited much longer than what is counted");
        Assert.InRange(rig.Spend.SpentToday(), 0.0349, 0.037);
        Assert.Equal(rig.Spend.SpentToday(), last, 6);
        Assert.Contains("No GPU became free", ex.Message);
        Assert.Contains("(estimated)", ex.Message);
    }

    [Fact]
    public async Task A_job_put_back_into_the_queue_keeps_the_cost_of_its_first_try()
    {
        using var rig = Rig(jobCap: 1);
        rig.Handler.OutputJson = """{"video":"https://bucket.s3.amazonaws.com/out.mp4"}""";
        foreach (var state in new[] { "IN_PROGRESS", "IN_PROGRESS", "IN_PROGRESS", "IN_PROGRESS", "IN_QUEUE", "IN_PROGRESS" })
        {
            rig.Handler.Statuses.Enqueue(state);
        }

        rig.Handler.ExecutionMsPerStatus = 1; // the provider's figure for the second try: next to nothing
        var looks = 0;
        await rig.Service.RunAsync(Input(), _ => { if (++looks == 1) { rig.Time.SleepInNextWait(TimeSpan.FromSeconds(100)); } }, CancellationToken.None);

        Assert.InRange(rig.Spend.SpentToday(), 0.10, 0.15); // the 100 s of the first try, not the 0.035 of the last figure
    }

    [Fact]
    public async Task A_clock_set_back_does_not_give_the_job_more_time()
    {
        using var rig = Rig(jobCap: 0.10);
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.NamesTimeWhileWorking = false;
        var began = rig.Time.GetTimestamp();
        var looks = 0;

        await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(),
            _ => { if (++looks == 1) { rig.Time.SetWallClock(TimeSpan.FromMinutes(-10)); } }, CancellationToken.None));

        Assert.InRange(rig.Time.GetElapsedTime(began).TotalSeconds, 74, 76);
    }

    [Fact]
    public async Task A_job_that_ended_while_this_pc_slept_keeps_its_result_and_costs_its_work_with_start_and_idle()
    {
        using var rig = Rig(jobCap: 0.10);
        rig.Handler.OutputJson = """{"video":"https://bucket.s3.amazonaws.com/out.mp4"}""";
        rig.Handler.Statuses.Enqueue("IN_QUEUE");
        var looks = 0;

        await rig.Service.RunAsync(Input(), _ => { if (++looks == 1) { rig.Time.SleepInNextWait(TimeSpan.FromMinutes(90)); } }, CancellationToken.None);

        Assert.Equal(0, rig.Handler.CallsTo("/cancel/"));
        Assert.Equal(0.037, rig.Spend.SpentToday(), 6); // the provider's 2 s of work, 30 s of loading, 5 s of idle time
    }
}
