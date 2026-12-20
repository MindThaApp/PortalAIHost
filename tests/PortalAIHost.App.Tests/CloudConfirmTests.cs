using PortalAIHost.App.Services;

namespace PortalAIHost.App.Tests;

/// <summary>The owner confirms the shown price of every cloud video job; nothing is sent without that answer.</summary>
public sealed class CloudConfirmTests
{
    [Fact]
    public async Task Each_cloud_job_is_asked_once_and_the_answer_reaches_the_host()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var answers = new Queue<bool?>(new bool?[] { true, false, null });
        var shown = new List<(string Id, double Usd)>();
        rig.Shell.CloudConfirm.Presenter = r => { shown.Add((r.JobId, r.EstimateUsd)); return Task.FromResult(answers.Dequeue()); };
        await rig.Shell.InitializeAsync();

        rig.Host.RaiseCloudConfirm("job-1", 0.12);
        rig.Host.RaiseCloudConfirm("job-2", 0.30);
        rig.Host.RaiseCloudConfirm("job-3", 0.05);
        await rig.Shell.CloudConfirm.PumpAsync();

        Assert.Equal(new[] { ("job-1", 0.12), ("job-2", 0.30), ("job-3", 0.05) }, shown);
        Assert.Equal(new[] { ("job-1", 0.12) }, rig.Host.CloudConfirmed);
        Assert.Equal(new[] { "job-2" }, rig.Host.CloudDeclined);
        // Closed without an answer: nothing was sent, the job keeps waiting in the host (and expires there).
        Assert.Equal(new[] { "job-3" }, rig.Host.CloudWaiting.Select(w => w.JobId));
    }

    [Fact]
    public async Task A_changed_price_is_asked_again_and_only_the_new_price_is_ever_sent()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var shown = new List<double>();
        rig.Shell.CloudConfirm.Presenter = r => { shown.Add(r.EstimateUsd); return Task.FromResult<bool?>(true); };
        await rig.Shell.InitializeAsync();
        rig.Host.CloudPriceChangesTo = 0.24;

        rig.Host.RaiseCloudConfirm("job-1", 0.12);
        await rig.Shell.CloudConfirm.PumpAsync();

        Assert.Equal(new[] { 0.12, 0.24 }, shown);
        Assert.Equal(new[] { ("job-1", 0.24) }, rig.Host.CloudConfirmed);
    }

    [Fact]
    public async Task A_job_that_already_expired_is_never_shown()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var shown = 0;
        rig.Shell.CloudConfirm.Presenter = _ => { shown++; return Task.FromResult<bool?>(true); };
        await rig.Shell.InitializeAsync();
        var r = rig.Host.RaiseCloudConfirm("job-1", 0.1);
        rig.Host.CloudWaiting.Clear();

        rig.Shell.CloudConfirm.Enqueue(new Portal.AiHost.Contracts.Control.CloudConfirmRequest
        {
            JobId = "old", EstimateUsd = 0.1, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1),
        });
        await rig.Shell.CloudConfirm.PumpAsync();

        Assert.Equal(1, shown); // only job-1
        Assert.DoesNotContain(rig.Host.CloudConfirmed, c => c.JobId == "old");
    }

    [Fact]
    public async Task A_job_waiting_before_the_window_opened_is_asked_when_it_connects()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.CloudWaiting.Add(new Portal.AiHost.Contracts.Control.CloudConfirmRequest
        {
            JobId = "early", EstimateUsd = 0.2, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10),
        });
        var shown = new List<string>();
        rig.Shell.CloudConfirm.Presenter = r => { shown.Add(r.JobId); return Task.FromResult<bool?>(false); };

        await rig.Shell.CloudConfirm.LoadPendingAsync();

        Assert.Equal(new[] { "early" }, shown);
        Assert.Equal(new[] { "early" }, rig.Host.CloudDeclined);
    }

    [Fact]
    public async Task Without_a_presenter_nothing_is_ever_confirmed()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        rig.Host.RaiseCloudConfirm("job-1", 0.12);
        await rig.Shell.CloudConfirm.PumpAsync();
        Assert.Empty(rig.Host.CloudConfirmed);
        Assert.Equal(1, rig.Shell.CloudConfirm.PendingCount);
    }

    [Fact]
    public async Task A_confirm_that_does_not_reach_a_waiting_job_is_reported_not_taken_for_a_send()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var reasons = new List<string>();
        rig.Shell.CloudConfirm.ConfirmFailed += reasons.Add;
        rig.Shell.CloudConfirm.Presenter = _ => Task.FromResult<bool?>(true);
        await rig.Shell.InitializeAsync();

        rig.Host.CloudWaiting.Clear();
        rig.Shell.CloudConfirm.Enqueue(new Portal.AiHost.Contracts.Control.CloudConfirmRequest
        {
            JobId = "gone", EstimateUsd = 0.1, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        });
        await rig.Shell.CloudConfirm.PumpAsync();

        Assert.Single(reasons);
        Assert.Empty(rig.Host.CloudConfirmed);
    }

    [Fact]
    public async Task A_prompt_postponed_or_not_shown_comes_back_while_the_job_still_waits()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Shell.CloudConfirm.ReaskDelay = TimeSpan.FromMilliseconds(20);
        var calls = 0;
        rig.Shell.CloudConfirm.Presenter = _ =>
        {
            calls++;
            if (calls == 1) throw new InvalidOperationException("no window");
            return Task.FromResult<bool?>(calls == 2 ? null : true);
        };
        await rig.Shell.InitializeAsync();
        rig.Host.RaiseCloudConfirm("job-1", 0.12);
        await rig.Shell.CloudConfirm.PumpAsync();

        for (var i = 0; i < 200 && rig.Host.CloudConfirmed.Count == 0; i++) await Task.Delay(20);

        Assert.Equal(3, calls);
        Assert.Equal(new[] { ("job-1", 0.12) }, rig.Host.CloudConfirmed);
    }
}
