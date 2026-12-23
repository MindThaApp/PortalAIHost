using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Cloud;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

/// <summary>A paid cloud job is stopped before a spend cap, never after it. Scripted provider and a fake clock: nothing is sent or paid.</summary>
public sealed class CloudCostLimitTests
{
    private static readonly TimeSpan Start = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Stop = TimeSpan.FromSeconds(25);
    private static readonly Action<CloudRunUpdate> Ignore = _ => { };

    private static CloudRunInput Input() => new(CloudRig.Request(), 0.01, null);

    private static CloudRig Rig(double jobCap, double dayCap = 10, double price = 0.001) =>
        new(tweak: s => { s.MaxJobUsd = jobCap; s.MaxDayUsd = dayCap; s.PricePerGpuSecondUsd = price; }, startAllowance: Start, stopAllowance: Stop);

    private static int WorkLimitMs(CloudRig rig)
    {
        var body = rig.Handler.Calls.Single(c => c.Path.EndsWith("/run", StringComparison.Ordinal)).Body;
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("policy").GetProperty("executionTimeout").GetInt32();
    }

    [Fact]
    public async Task A_provider_that_names_no_time_while_working_is_still_stopped_before_the_cap()
    {
        using var rig = Rig(jobCap: 0.10); // 100 s of money, 55 s kept for the start and the stop
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.NamesTimeWhileWorking = false;
        rig.Handler.OnCancel = () => rig.Time.Advance(TimeSpan.FromSeconds(10)); // the stop takes a while and is billed
        var began = rig.Time.GetUtcNow();
        var last = 0.0;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), u => last = u.CostSoFarUsd, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.InRange((rig.Time.GetUtcNow() - began).TotalSeconds, 54, 56); // 45 s of work and the 10 s stop
        Assert.Equal(0.055, rig.Spend.SpentToday(), 3); // the stop is counted too
        Assert.Equal(rig.Spend.SpentToday(), last, 6); // and reported as the final cost
        Assert.True(rig.Spend.SpentToday() + (Start.TotalSeconds * 0.001) <= 0.10);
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
        Assert.Equal(0.945, rig.Spend.SpentToday(), 3);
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
    public async Task Without_a_price_the_cost_cannot_be_watched_so_nothing_is_sent()
    {
        using var rig = Rig(jobCap: 1, price: 0);

        Assert.Throws<ApiException>(() => rig.Service.CheckCaps(0, null));
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(0, rig.Handler.CallsTo("/run"));
    }

    [Fact]
    public async Task A_status_call_that_hangs_near_the_cap_does_not_keep_the_job_running()
    {
        using var rig = Rig(jobCap: 0.057); // two seconds of work: the last look gets its shortest time, five real seconds
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.OnStatus = (_, ct) => Task.Delay(Timeout.Infinite, ct);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.RunAsync(Input(), Ignore, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.True(rig.Spend.SpentToday() > 0);
    }

    [Fact]
    public async Task Waiting_in_the_queue_costs_nothing_and_uses_up_no_limit()
    {
        using var rig = Rig(jobCap: 0.10);
        for (var i = 0; i < 200; i++) rig.Handler.Statuses.Enqueue("IN_QUEUE");
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.NamesTimeWhileWorking = false;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(0.045, rig.Spend.SpentToday(), 3);
    }

    [Fact]
    public async Task A_job_that_ended_while_this_pc_slept_costs_what_the_provider_says_and_is_not_cancelled()
    {
        using var rig = Rig(jobCap: 0.10);
        rig.Handler.OutputJson = """{"video":"https://bucket.s3.amazonaws.com/out.mp4"}""";
        rig.Handler.Statuses.Enqueue("IN_QUEUE");
        rig.Handler.OnStatus = (status, _) =>
        {
            if (status == "COMPLETED") rig.Time.Advance(TimeSpan.FromMinutes(30)); // half an hour asleep
            return Task.CompletedTask;
        };

        await rig.Service.RunAsync(Input(), Ignore, CancellationToken.None);

        Assert.Equal(0, rig.Handler.CallsTo("/cancel/"));
        Assert.Equal(0.002, rig.Spend.SpentToday(), 6); // the provider's two seconds
    }
}
