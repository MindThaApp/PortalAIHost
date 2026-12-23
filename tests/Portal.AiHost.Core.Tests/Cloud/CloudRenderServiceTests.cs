using System.Net;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.Tests.Backends;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

public sealed class CloudRenderServiceTests
{
    private static CloudRunInput Input(double? maxCost = null, string prompt = "a lighthouse") =>
        new(CloudRig.Request(prompt), 0.01, maxCost);

    private static readonly Action<CloudRunUpdate> Ignore = _ => { };

    private static void Script(ScriptedRunPod h, params string[] statuses)
    {
        foreach (var s in statuses)
        {
            h.Statuses.Enqueue(s);
        }
    }

    private static string OutputWithMp4()
    {
        var mp4 = new byte[64];
        System.Text.Encoding.ASCII.GetBytes("ftypisom").CopyTo(mp4, 4);
        return $$"""{"images":[{"filename":"c.mp4","type":"base64","data":"{{Convert.ToBase64String(mp4)}}"}]}""";
    }

    [Fact]
    public async Task A_job_runs_queue_progress_complete_and_the_spend_is_recorded_once()
    {
        using var rig = new CloudRig();
        rig.Handler.OutputJson = OutputWithMp4();
        Script(rig.Handler, "IN_QUEUE", "IN_PROGRESS", "COMPLETED");
        var seen = new List<string>();
        var file = await rig.Service.RunAsync(Input(), u => seen.Add(u.RawState), CancellationToken.None);
        Assert.Equal(".mp4", file.Extension);
        Assert.Equal(["IN_QUEUE", "IN_PROGRESS", "COMPLETED"], seen);
        Assert.Equal(3 * 0.0008, rig.Spend.SpentToday(), 6); // 3 s of GPU time at the saved price
        Assert.Equal(1, rig.Handler.CallsTo("/run"));
        Assert.Equal(0, rig.Handler.CallsTo("/cancel/"));
    }

    [Fact]
    public async Task A_job_that_passes_the_per_job_cap_is_cancelled_with_reason_cap()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 0.01; s.PricePerGpuSecondUsd = 0.0008; });
        rig.Handler.ExecutionMsPerStatus = 10_000;
        rig.Handler.FinalStatus = "IN_PROGRESS";
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.True(rig.Spend.SpentToday() > 0.01);
    }

    [Fact]
    public async Task The_request_can_lower_the_cap_but_never_raise_it()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 0.01; s.PricePerGpuSecondUsd = 0.0008; });
        rig.Handler.ExecutionMsPerStatus = 10_000;
        rig.Handler.FinalStatus = "IN_PROGRESS";
        // A request asking for 100 dollars still runs under the saved 0.01 cap.
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(maxCost: 100), Ignore, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
    }

    [Fact]
    public async Task A_job_that_would_pass_the_day_cap_is_cancelled()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxDayUsd = 10; s.PricePerGpuSecondUsd = 0.1; s.MaxJobUsd = 1000; });
        rig.Spend.Add(9.95);
        rig.Handler.ExecutionMsPerStatus = 1000;
        rig.Handler.FinalStatus = "IN_PROGRESS";
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
    }

    [Fact]
    public async Task A_job_stuck_in_the_queue_is_cancelled_after_the_idle_time()
    {
        using var rig = new CloudRig(tweak: s => s.IdleCancelSeconds = 30);
        rig.Handler.FinalStatus = "IN_QUEUE";
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.TimedOut, ex.Reason);
        Assert.Contains("30 seconds", ex.Message);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.Equal(0, rig.Spend.SpentToday());
    }

    [Fact]
    public async Task Cancelling_the_job_cancels_it_at_the_provider_too()
    {
        using var rig = new CloudRig();
        rig.Handler.FinalStatus = "IN_PROGRESS";
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rig.Service.RunAsync(Input(), u => { if (u.RawState == "IN_PROGRESS") { cts.Cancel(); } }, cts.Token));
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
        Assert.True(rig.Spend.SpentToday() > 0); // the GPU time already used is still counted
    }

    [Fact]
    public async Task A_provider_that_fails_three_jobs_in_a_row_flips_the_state_and_a_success_flips_it_back()
    {
        using var rig = new CloudRig();
        rig.Handler.FinalStatus = "FAILED";
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(CloudBackendState.Ready, rig.Service.State().State);
            var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));
            Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        }

        Assert.Equal(CloudBackendState.ProviderFailing, rig.Service.State().State);
        Assert.Null(rig.Service.ActiveProvider());
        Assert.Contains("failed the last 3 jobs", rig.Service.State().StatusLine);

        rig.Service.ResetHealth(); // what the Test connection button does after a good answer
        Assert.Equal(CloudBackendState.Ready, rig.Service.State().State);
    }

    [Fact]
    public async Task A_cap_a_cancel_and_an_idle_cancel_are_not_counted_as_a_failing_provider()
    {
        using var rig = new CloudRig(tweak: s => s.IdleCancelSeconds = 30);
        rig.Handler.FinalStatus = "IN_QUEUE";
        for (var i = 0; i < 4; i++)
        {
            await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));
        }

        Assert.Equal(CloudBackendState.Ready, rig.Service.State().State);
    }

    [Fact]
    public async Task A_refused_key_during_a_run_counts_as_a_failure_with_the_key_reason()
    {
        using var rig = new CloudRig();
        rig.Handler.RunStatus = HttpStatusCode.Unauthorized;
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.NoKey, ex.Reason);
        Assert.DoesNotContain("rpa_TESTKEY", ex.ToString());
    }

    [Fact]
    public void Choose_follows_the_request_and_the_state()
    {
        using var rig = new CloudRig();
        Assert.Equal("local", rig.Service.Choose(null, localCanRun: true));
        Assert.Equal("local", rig.Service.Choose("auto", localCanRun: true));
        Assert.Equal("cloud:runpod", rig.Service.Choose("auto", localCanRun: false));
        Assert.Equal("cloud:runpod", rig.Service.Choose("cloud", localCanRun: true));
        Assert.Equal("local", rig.Service.Choose("local", localCanRun: false));
        var bad = Assert.Throws<ApiException>(() => rig.Service.Choose("moon", true));
        Assert.Equal(ErrorCodes.InvalidRequest, bad.Code);
    }

    [Fact]
    public void Choose_cloud_when_the_cloud_is_not_ready_gives_the_honest_reason_and_auto_falls_back_to_local()
    {
        using var rig = new CloudRig(key: "");
        var ex = Assert.Throws<ApiException>(() => rig.Service.Choose("cloud", true));
        Assert.Equal(ErrorCodes.BackendUnavailable, ex.Code);
        Assert.Contains("No RunPod key", ex.Message);
        Assert.Equal("no_key", ex.Details!["reason"].GetString());
        Assert.Equal("local", rig.Service.Choose("auto", localCanRun: false));
    }

    [Fact]
    public void Choose_cloud_when_the_day_cap_is_used_up_is_a_cap_refusal()
    {
        using var rig = new CloudRig();
        rig.Spend.Add(11);
        var ex = Assert.Throws<ApiException>(() => rig.Service.Choose("cloud", false));
        Assert.Equal(ErrorCodes.CloudCapReached, ex.Code);
        Assert.Equal("cap", ex.Details!["reason"].GetString());
    }

    [Fact]
    public void The_store_build_refuses_cloud_as_a_disabled_feature()
    {
        using var rig = new CloudRig(personal: false);
        var ex = Assert.Throws<ApiException>(() => rig.Service.Choose("cloud", true));
        Assert.Equal(ErrorCodes.FeatureDisabled, ex.Code);
        Assert.Equal("local", rig.Service.Choose("auto", false));
        var backends = rig.Service.Backends(true, 241, 2048);
        Assert.Equal("local", Assert.Single(backends).Id);
    }

    [Fact]
    public void Capabilities_list_this_pc_and_the_cloud_with_price_limits_and_the_reason_when_off()
    {
        using var rig = new CloudRig(enable: false);
        var list = rig.Service.Backends(localAvailable: false, 241, 2048);
        Assert.Equal(2, list.Count);
        Assert.Equal("local", list[0].Id);
        Assert.False(list[0].Available);
        Assert.Equal("no_model", list[0].Reason);
        Assert.Equal("cloud:runpod", list[1].Id);
        Assert.False(list[1].Available);
        Assert.Equal("disabled", list[1].Reason);
        Assert.Equal(0.0008, list[1].PricePerGpuSecondUsd);
        Assert.Equal(241, list[1].MaxFrames);
        Assert.Equal(1280, list[1].MaxSide);

        rig.Store.Update(s => s.Enabled = true);
        Assert.True(rig.Service.Backends(true, 241, 2048)[1].Available);
    }

    [Fact]
    public void Submit_caps_refuse_a_job_over_the_per_job_or_per_day_cap_with_reason_cap()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 1; s.MaxDayUsd = 5; });
        rig.Service.CheckCaps(0.5, null);
        var job = Assert.Throws<ApiException>(() => rig.Service.CheckCaps(1.5, null));
        Assert.Equal(ErrorCodes.CloudCapReached, job.Code);
        Assert.Contains("per-job cap", job.Message);
        var request = Assert.Throws<ApiException>(() => rig.Service.CheckCaps(0.5, 0.25));
        Assert.Equal(ErrorCodes.CloudCapReached, request.Code);
        rig.Spend.Add(4.8);
        var day = Assert.Throws<ApiException>(() => rig.Service.CheckCaps(0.5, null));
        Assert.Contains("today's cap", day.Message);
        Assert.Equal("cap", day.Details!["reason"].GetString());
    }

    [Fact]
    public void There_is_no_monthly_cap_until_one_is_set_and_then_submit_refuses_a_job_over_it()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 100; s.MaxDayUsd = 1000; });
        rig.Budget.Spent = 50;
        rig.Service.CheckCaps(40, null); // the shared cap is far away

        rig.Budget.MonthlyCap = 60;
        rig.Service.CheckCaps(9, null);
        var month = Assert.Throws<ApiException>(() => rig.Service.CheckCaps(11, null));
        Assert.Equal(ErrorCodes.CloudCapReached, month.Code);
        Assert.Contains("this month's cloud budget", month.Message);
        Assert.Equal("cap", month.Details!["reason"].GetString());
    }

    [Fact]
    public async Task A_running_job_that_would_pass_the_monthly_cap_is_cancelled()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxDayUsd = 1000; s.PricePerGpuSecondUsd = 0.1; s.MaxJobUsd = 1000; });
        rig.Budget.MonthlyCap = 10;
        rig.Budget.Spent = 9.95m;
        rig.Handler.ExecutionMsPerStatus = 1000;
        rig.Handler.FinalStatus = "IN_PROGRESS";
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(1, rig.Handler.CallsTo("/cancel/"));
    }

    [Fact]
    public void A_used_up_monthly_cap_is_a_cap_reached_state_with_its_own_sentence()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxDayUsd = 1000; });
        rig.Budget.MonthlyCap = 5;
        Assert.Equal(CloudBackendState.Ready, rig.Service.State().State);
        rig.Budget.Spent = 5;
        var v = rig.Service.State();
        Assert.Equal(CloudBackendState.CapReached, v.State);
        Assert.Contains("This month's cloud cap", v.StatusLine);
        Assert.False(v.Available);
    }

    [Fact]
    public async Task A_failed_cancel_is_never_swallowed_and_holds_new_cloud_jobs_until_the_owner_has_checked()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 0.01; s.PricePerGpuSecondUsd = 0.0008; });
        rig.Handler.ExecutionMsPerStatus = 10_000;
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.CancelStatus = HttpStatusCode.BadGateway;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.CancelFailed, ex.Reason);
        Assert.Contains("check the provider", ex.Message);
        Assert.Contains("job-1", ex.Message);
        var view = rig.Service.State();
        Assert.Equal(CloudBackendState.CancelFailed, view.State);
        Assert.Equal(CloudPrimaryAction.AcknowledgeCancel, view.PrimaryAction);
        Assert.False(view.Available);
        Assert.Throws<ApiException>(() => rig.Service.RequireReady());
        Assert.Equal(new[] { "job-1" }, rig.Spend.UnresolvedCancels());

        // It survives a restart, and only the owner's acknowledgement clears it.
        var again = new CloudSpendStore(rig.Root, rig.Time);
        Assert.Equal(new[] { "job-1" }, again.UnresolvedCancels());
        rig.Service.AcknowledgeCancelFailures(new[] { "job-1" });
        Assert.Equal(CloudBackendState.Ready, rig.Service.State().State);
    }

    [Fact]
    public void Cloud_runs_in_progress_count_against_the_day_and_month_caps_of_a_new_job()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 100; s.MaxDayUsd = 10; });
        rig.Budget.MonthlyCap = 100;
        var other = rig.Spend.BeginRun();
        rig.Spend.Progress(other, 9);
        rig.Service.CheckCaps(0.5, null);
        var day = Assert.Throws<ApiException>(() => rig.Service.CheckCaps(1.5, null));
        Assert.Contains("today's cap", day.Message);

        rig.Spend.EndRun(other);
        rig.Service.CheckCaps(1.5, null);
    }

    [Fact]
    public async Task A_second_cloud_job_is_not_sent_while_another_one_is_running()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxDayUsd = 1000; s.MaxJobUsd = 5; });
        var other = rig.Spend.BeginRun(); // a job is running: cloud jobs run one at a time, so no cap can be passed together
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.Equal(0, rig.Handler.CallsTo("/run"));
        rig.Spend.EndRun(other);
    }

    [Fact]
    public void Limits_refuse_more_frames_or_pixels_than_the_capabilities_promise()
    {
        using var rig = new CloudRig();
        rig.Service.CheckLimits(1280, 720, 241);
        Assert.Equal(ErrorCodes.UnsupportedParameter, Assert.Throws<ApiException>(() => rig.Service.CheckLimits(1280, 720, 242)).Code);
        Assert.Equal(ErrorCodes.UnsupportedParameter, Assert.Throws<ApiException>(() => rig.Service.CheckLimits(1920, 1080, 33)).Code);
    }

    [Fact]
    public void The_cost_estimate_is_seconds_times_the_saved_price_and_absent_in_the_store_build()
    {
        using var rig = new CloudRig();
        Assert.Equal(0.8, rig.Service.EstimateCostUsd(1000));
        using var store = new CloudRig(personal: false);
        Assert.Null(store.Service.EstimateCostUsd(1000));
    }

    [Fact]
    public async Task Test_connection_accepts_a_404_for_the_made_up_job_and_refuses_a_bad_key()
    {
        using var rig = new CloudRig();
        rig.Handler.StatusStatus = HttpStatusCode.NotFound;
        Assert.True((await rig.Service.TestAsync(CancellationToken.None)).Ok);
        rig.Handler.StatusStatus = HttpStatusCode.Unauthorized;
        var (ok, message) = await rig.Service.TestAsync(CancellationToken.None);
        Assert.False(ok);
        Assert.Equal("The provider refused the key.", message);
        rig.Handler.StatusStatus = HttpStatusCode.BadGateway;
        Assert.Contains("502", (await rig.Service.TestAsync(CancellationToken.None)).Message);
    }

    [Fact]
    public async Task Test_connection_without_a_key_makes_no_call_and_repeats_the_state_line()
    {
        using var rig = new CloudRig(key: "");
        var (ok, message) = await rig.Service.TestAsync(CancellationToken.None);
        Assert.False(ok);
        Assert.Contains("No RunPod key", message);
        Assert.Empty(rig.Handler.Calls);
    }

    [Fact]
    public void The_key_is_stored_protected_and_never_in_the_settings_file_or_a_status_line()
    {
        using var rig = new CloudRig(key: "rpa_PLAINTEXT_KEY_777");
        var file = File.ReadAllText(Path.Combine(rig.Root, CloudRenderStore.FileName));
        Assert.DoesNotContain("PLAINTEXT_KEY", file);
        Assert.Contains("key_protected", file);
        Assert.DoesNotContain("PLAINTEXT_KEY", rig.Service.State().StatusLine);
        Assert.Equal(CloudBackendState.Ready, rig.Service.State().State);
        rig.Service.ClearKey();
        Assert.Equal(CloudBackendState.NoKey, rig.Service.State().State);
    }

    [Fact]
    public void A_key_that_is_too_long_or_has_spaces_is_refused_and_not_saved()
    {
        using var rig = new CloudRig(key: "");
        Assert.Throws<ApiException>(() => rig.Service.SaveKey("has space"));
        Assert.Throws<ApiException>(() => rig.Service.SaveKey(new string('a', 600)));
        Assert.Equal(CloudBackendState.NoKey, rig.Service.State().State);
    }

    [Fact]
    public void A_hand_edited_settings_file_cannot_switch_the_caps_off()
    {
        using var rig = new CloudRig();
        File.WriteAllText(Path.Combine(rig.Root, CloudRenderStore.FileName),
            """{"schema_version":1,"settings":{"enabled":true,"endpoint_id":"../x","max_job_usd":1e99,"max_day_usd":-5,"price_per_gpu_second_usd":-1,"idle_cancel_seconds":0}}""");
        var s = new CloudRenderStore(rig.Root).Snapshot();
        Assert.Equal("", s.EndpointId);
        Assert.Equal(1000, s.MaxJobUsd);
        Assert.Equal(0.01, s.MaxDayUsd);
        Assert.Equal(CloudRenderSettings.DefaultPricePerGpuSecondUsd, s.PricePerGpuSecondUsd); // a price of zero would do just that
        Assert.Equal(30, s.IdleCancelSeconds);
    }

    [Fact]
    public void The_spend_ledger_adds_per_day_survives_a_reload_and_ignores_nonsense()
    {
        using var rig = new CloudRig();
        rig.Spend.Add(1.25);
        rig.Spend.Add(double.NaN);
        rig.Spend.Add(-3);
        rig.Spend.Add(0.5);
        Assert.Equal(1.75, rig.Spend.SpentToday(), 6);
        Assert.Equal(1.75, new CloudSpendStore(rig.Root, rig.Time).SpentToday(), 6);
    }

    [Fact]
    public void Cloud_video_spend_is_recorded_in_the_one_monthly_budget_and_counts_with_other_cloud_spend()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 100; s.MaxDayUsd = 1000; });
        rig.Budget.MonthlyCap = 10;
        rig.Budget.Spent = 7; // spent elsewhere in the cloud this month
        Assert.Throws<ApiException>(() => rig.Service.CheckCaps(4, null));
        rig.Service.CheckCaps(2.5, null);
    }

    [Fact]
    public async Task A_failed_status_call_cancels_the_provider_job_instead_of_leaving_it_running()
    {
        using var rig = new CloudRig();
        rig.Handler.StatusStatus = HttpStatusCode.InternalServerError;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.Contains(rig.Handler.Calls, c => c.Path.Contains("/cancel/", StringComparison.Ordinal));
        Assert.Empty(rig.Spend.UnresolvedCancels());
        Assert.Empty(new CloudSpendStore(rig.Root, rig.Time).UnresolvedCancels());
    }

    [Fact]
    public async Task A_failed_status_call_and_a_failed_cancel_hold_new_cloud_jobs()
    {
        using var rig = new CloudRig();
        rig.Handler.StatusStatus = HttpStatusCode.InternalServerError;
        rig.Handler.CancelStatus = HttpStatusCode.BadGateway;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.CancelFailed, ex.Reason);
        Assert.Equal(new[] { "job-1" }, rig.Spend.UnresolvedCancels());
        Assert.Equal(CloudBackendState.CancelFailed, rig.Service.State().State);
    }

    [Fact]
    public void A_job_that_was_submitted_and_never_seen_finishing_is_held_after_a_crash()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPending("job-9"); // the process died right after the submit

        var restarted = new CloudSpendStore(rig.Root, rig.Time);

        Assert.Equal(new[] { "job-9" }, restarted.UnresolvedCancels());
        Assert.Equal(new[] { "job-9" }, new CloudSpendStore(rig.Root, rig.Time).UnresolvedCancels()); // and it stays until the owner checks
    }

    [Fact]
    public void Adding_spend_never_drops_the_ids_of_jobs_still_pending_or_flagged()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPending("job-b");
        rig.Spend.AddUnresolvedCancel("job-old");
        rig.Spend.Add(1.5);

        var restarted = new CloudSpendStore(rig.Root, rig.Time);

        Assert.Contains("job-b", restarted.UnresolvedCancels());
        Assert.Contains("job-old", restarted.UnresolvedCancels());
        Assert.Equal(1.5, restarted.SpentToday(), 3);
    }

    [Fact]
    public async Task A_submit_the_provider_never_answered_flags_a_job_that_may_be_running()
    {
        using var rig = new CloudRig();
        rig.Handler.RunStatus = HttpStatusCode.BadGateway;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.CancelFailed, ex.Reason);
        Assert.Single(rig.Spend.UnresolvedCancels());
        Assert.Equal(CloudBackendState.CancelFailed, rig.Service.State().State);
    }

    [Fact]
    public async Task A_submit_the_provider_clearly_refused_flags_nothing()
    {
        using var rig = new CloudRig();
        rig.Handler.RunStatus = HttpStatusCode.BadRequest;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.Empty(rig.Spend.UnresolvedCancels());
    }

    [Fact]
    public void A_spend_record_that_cannot_be_read_or_saved_refuses_cloud_jobs_until_it_can()
    {
        using var rig = new CloudRig();
        File.WriteAllText(Path.Combine(rig.Root, CloudSpendStore.FileName), """{"schema_version":99,"settings":{}}""");
        var bad = new CloudSpendStore(rig.Root, rig.Time);
        Assert.False(bad.LedgerUsable);
        var service = new CloudRenderService(rig.Store, bad, new BackendStore(rig.Root, new XorKeyProtector()), rig.Http, () => null,
            new CloudRenderOptions { PersonalBuild = () => true, Time = rig.Time, PollInterval = TimeSpan.FromSeconds(1) });

        var view = service.State();

        Assert.Equal(CloudBackendState.LedgerUnavailable, view.State);
        Assert.Equal(CloudPrimaryAction.RecheckLedger, view.PrimaryAction);
        Assert.False(view.Available);
        Assert.Throws<ApiException>(() => service.RequireReady());

        File.Delete(Path.Combine(rig.Root, CloudSpendStore.FileName));
        service.RecheckLedger();
        Assert.True(bad.LedgerUsable);
        Assert.NotEqual(CloudBackendState.LedgerUnavailable, service.State().State);
    }

    [Fact]
    public void The_cloud_scheduler_slot_is_one_and_runs_never_overlap()
    {
        // Guard: the day and month caps are enforced per run because only one cloud job runs at a time.
        Assert.Equal(1, new Portal.AiHost.Core.Scheduling.FairSchedulerOptions().DefaultSlots);
        using var rig = new CloudRig();
        var first = rig.Spend.TryBeginExclusiveRun(1);
        Assert.NotNull(first);
        Assert.Null(rig.Spend.TryBeginExclusiveRun(1));
        rig.Spend.EndRun(first!.Value);
        Assert.NotNull(rig.Spend.TryBeginExclusiveRun(1));
    }

    [Fact]
    public void An_unusable_shared_budget_refuses_cloud_jobs_with_the_same_state()
    {
        using var rig = new CloudRig();
        rig.Budget.LedgerUsable = false;

        var view = rig.Service.State();

        Assert.Equal(CloudBackendState.LedgerUnavailable, view.State);
        Assert.False(view.Available);
        Assert.Throws<ApiException>(() => rig.Service.RequireReady());
    }

    [Fact]
    public void A_damaged_spend_record_holds_cloud_jobs_and_is_never_written_over_until_the_owner_moves_it_away()
    {
        using var rig = new CloudRig();
        rig.Spend.AddUnresolvedCancel("job-keep");
        File.WriteAllText(Path.Combine(rig.Root, CloudSpendStore.FileName), "{ not json");
        var bad = new CloudSpendStore(rig.Root, rig.Time);

        Assert.False(bad.LedgerUsable);
        Assert.Equal("damaged", bad.LedgerProblem);
        Assert.Empty(bad.UnresolvedCancels()); // the hold is in the kept copy, so the state must refuse until the owner decides
        var service = new CloudRenderService(rig.Store, bad, new BackendStore(rig.Root, new XorKeyProtector()), rig.Http, () => null,
            new CloudRenderOptions { PersonalBuild = () => true, Time = rig.Time, PollInterval = TimeSpan.FromSeconds(1) });
        Assert.Equal(CloudBackendState.LedgerUnavailable, service.State().State);
        Assert.Equal(CloudPrimaryAction.RecheckLedger, service.State().PrimaryAction);
        Assert.Throws<InvalidOperationException>(() => bad.MarkPendingStrict("x"));

        // The damaged file is never written over; the owner moves it away and checks again.
        bad.AddUnresolvedCancel("job-x");
        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(rig.Root, CloudSpendStore.FileName)));
        File.Delete(Path.Combine(rig.Root, CloudSpendStore.FileName));
        service.RecheckLedger();
        Assert.True(bad.LedgerUsable);
    }

    [Fact]
    public void A_newer_spend_record_is_never_written_over()
    {
        using var rig = new CloudRig();
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        File.WriteAllText(path, """{"schema_version":99,"settings":{}}""");
        var store = new CloudSpendStore(rig.Root, rig.Time);

        store.AddUnresolvedCancel("job-y");
        Assert.False(store.LedgerUsable);
        Assert.Equal("""{"schema_version":99,"settings":{}}""", File.ReadAllText(path));
        Assert.Throws<InvalidOperationException>(() => store.MarkPendingStrict("x"));
    }

    [Fact]
    public void A_pending_entry_saved_before_a_submit_survives_a_crash_and_holds_the_next_start()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPendingStrict("submit in progress abc");

        Assert.Contains("submit in progress abc", new CloudSpendStore(rig.Root, rig.Time).UnresolvedCancels());
    }

    [Fact]
    public async Task A_refused_send_leaves_no_pending_entry_behind()
    {
        using var rig = new CloudRig();
        rig.Handler.RunStatus = HttpStatusCode.BadRequest;

        await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Empty(new CloudSpendStore(rig.Root, rig.Time).UnresolvedCancels());
    }

    [Fact]
    public async Task A_crash_between_the_request_and_the_save_cannot_send_a_second_job()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPendingStrict("submit in progress crashed"); // the Host died after the request left, before the answer was saved

        var restarted = new CloudSpendStore(rig.Root, rig.Time);
        var service = new CloudRenderService(rig.Store, restarted, new BackendStore(rig.Root, new XorKeyProtector()), rig.Http, () => null,
            new CloudRenderOptions { PersonalBuild = () => true, Time = rig.Time, PollInterval = TimeSpan.FromSeconds(1) });

        Assert.Equal(CloudBackendState.CancelFailed, service.State().State);
        Assert.Throws<ApiException>(() => service.RequireReady());
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(Input(), Ignore, CancellationToken.None));
        Assert.NotNull(ex);
        Assert.Equal(0, rig.Handler.CallsTo("/run"));
    }

    [Theory]
    [InlineData("locked")]
    [InlineData("newer version")]
    [InlineData("damaged")]
    public void The_shared_budget_names_each_cause_and_refuses_cloud_jobs(string reason)
    {
        using var rig = new CloudRig();
        rig.Budget.LedgerUsable = false;
        rig.Budget.UnusableReason = reason;

        var view = rig.Service.State();

        Assert.Equal(CloudBackendState.LedgerUnavailable, view.State);
        Assert.False(view.Available);
        Assert.Equal(CloudPrimaryAction.RecheckLedger, view.PrimaryAction);
    }

    [Fact]
    public async Task No_cloud_run_can_start_while_the_records_are_read_again()
    {
        using var rig = new CloudRig();
        Guid? started = null;
        Task? racer = null;
        rig.Budget.OnReload = () =>
        {
            racer = Task.Run(() => started = rig.Spend.TryBeginExclusiveRun(1));
            Thread.Sleep(300); // a run that could start now would have started by this point
            Assert.Null(started);
        };

        Assert.True(rig.Service.RecheckLedger());
        await racer!;

        Assert.NotNull(started); // it only got in after the reload finished
    }

    [Fact]
    public void Checking_again_is_refused_while_a_cloud_run_is_in_progress_and_says_so()
    {
        using var rig = new CloudRig();
        var run = rig.Spend.TryBeginExclusiveRun(1);
        Assert.NotNull(run);

        Assert.False(rig.Service.RecheckLedger());

        rig.Spend.EndRun(run!.Value);
        Assert.True(rig.Service.RecheckLedger());
    }

    [Fact]
    public void A_job_that_never_reported_back_counts_at_its_ceiling_after_a_crash()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPendingStrict("submit in progress x", 4.5);
        rig.Spend.MarkPending("job-1", 4.5);
        rig.Spend.ClearPending("submit in progress x");

        var restarted = new CloudSpendStore(rig.Root, rig.Time);

        Assert.Equal(4.5, restarted.SpentToday(), 3); // once, not once per id
        Assert.Contains("job-1", restarted.UnresolvedCancels());
        Assert.Equal(4.5, new CloudSpendStore(rig.Root, rig.Time).SpentToday(), 3); // and not again on the next start
    }

    [Fact]
    public void A_damaged_spend_record_is_copied_once_however_often_it_is_read()
    {
        using var rig = new CloudRig();
        File.WriteAllText(Path.Combine(rig.Root, CloudSpendStore.FileName), "{ not json");

        var bad = new CloudSpendStore(rig.Root, rig.Time);
        bad.Reload();
        bad.Reload();
        _ = new CloudSpendStore(rig.Root, rig.Time);

        Assert.Single(Directory.GetFiles(rig.Root, "*.corrupt*.bak"));
    }

    [Fact]
    public void The_routing_check_again_waits_for_a_running_cloud_job_too()
    {
        using var rig = new CloudRig();
        var routing = new Portal.AiHost.Core.Routing.CloudSpendStore(rig.Root);
        routing.IdleGate = rig.Service.RunWhileIdle;
        var run = rig.Spend.TryBeginExclusiveRun(1);
        Assert.NotNull(run);

        Assert.False(routing.ReloadIfIdle());

        rig.Spend.EndRun(run!.Value);
        Assert.True(routing.ReloadIfIdle());
    }

    private CloudRenderService Restart(CloudRig rig) =>
        new(rig.Store, new CloudSpendStore(rig.Root, rig.Time), new BackendStore(rig.Root, new XorKeyProtector()), rig.Http, () => null,
            new CloudRenderOptions { PersonalBuild = () => true, Time = rig.Time, PollInterval = TimeSpan.FromSeconds(1), Budget = rig.Budget });

    [Fact]
    public void After_a_crash_the_monthly_cap_counts_the_job_ceiling_once_as_well_as_the_day_cap()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPending("job-9", 4.5); // the Host died while job-9 ran

        _ = Restart(rig); // the next start

        Assert.Equal(4.5m, rig.Budget.Recorded.Sum(r => r.Usd)); // the month, not only the day
        _ = Restart(rig); // and a second restart does not count it again
        Assert.Equal(4.5m, rig.Budget.Recorded.Sum(r => r.Usd));
        Assert.Equal(4.5, new CloudSpendStore(rig.Root, rig.Time).SpentToday(), 3);
    }

    [Fact]
    public void The_monthly_cap_holds_even_while_the_shared_budget_is_not_readable_after_a_crash()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPending("job-9", 4.5);
        rig.Budget.LedgerUsable = false;

        var service = Restart(rig);

        Assert.Empty(rig.Budget.Recorded); // cannot be told yet
        Assert.Equal(4.5, new CloudSpendStore(rig.Root, rig.Time).OwedToMonth(), 3); // but remembered
        rig.Budget.LedgerUsable = true;
        Assert.True(service.RecheckLedger());
        Assert.Equal(4.5m, rig.Budget.Recorded.Sum(r => r.Usd));
    }

    [Fact]
    public async Task A_failed_cancel_counts_the_job_at_its_ceiling_in_the_day_and_the_month()
    {
        using var rig = new CloudRig();
        rig.Handler.StatusStatus = HttpStatusCode.InternalServerError;
        rig.Handler.CancelStatus = HttpStatusCode.BadGateway;
        var jobCap = rig.Store.Snapshot().MaxJobUsd;

        await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(jobCap, rig.Spend.SpentToday(), 3); // it may run on to its ceiling and bill
        Assert.Equal((decimal)jobCap, rig.Budget.Recorded.Sum(r => r.Usd));
        Assert.Equal(0, rig.Spend.OwedToMonth(), 3);
    }

    [Fact]
    public void An_unanswered_submit_counts_at_the_ceiling_too()
    {
        using var rig = new CloudRig();
        rig.Spend.AddUnresolvedCancel("unknown job (submit unanswered)", 0, 7);

        Assert.Equal(7, rig.Spend.SpentToday(), 3);
        Assert.Equal(7, rig.Spend.OwedToMonth(), 3);
    }

    [Fact]
    public async Task A_finished_job_is_counted_before_the_download_so_a_kill_during_it_loses_nothing()
    {
        using var rig = new CloudRig();
        var counted = -1.0;
        rig.Handler.OutputJson = """{"video":"https://bucket.s3.amazonaws.com/out.mp4"}""";
        rig.Handler.OnDownload = () => counted = new CloudSpendStore(rig.Root, rig.Time).SpentToday();

        await rig.Service.RunAsync(Input(), Ignore, CancellationToken.None);

        Assert.True(counted > 0, "the cost must be on disk before the output is fetched");
        Assert.Equal(counted, rig.Spend.SpentToday(), 6); // and counted once, not again at the end
    }

    [Fact]
    public void A_damaged_owed_or_estimate_cannot_make_the_cap_negative_or_crash_the_start()
    {
        using var rig = new CloudRig();
        File.WriteAllText(Path.Combine(rig.Root, CloudSpendStore.FileName),
            """{"schema_version":1,"settings":{"days":{},"owed_to_month_usd":-50,"pending_estimates":{"x":1e300},"pending_jobs":["x"]}}""");

        var store = new CloudSpendStore(rig.Root, rig.Time);
        var service = Restart(rig);

        Assert.True(store.OwedToMonth() >= 0);
        Assert.True(service.State() is not null);
    }

    [Fact]
    public async Task A_kill_while_the_cancel_is_in_flight_still_counts_the_ceiling_after_the_restart()
    {
        using var rig = new CloudRig();
        rig.Handler.StatusStatus = HttpStatusCode.InternalServerError;
        rig.Handler.CancelStatus = HttpStatusCode.BadGateway;
        var jobCap = rig.Store.Snapshot().MaxJobUsd;
        var afterKill = -1.0;
        IReadOnlyList<string>? held = null;
        rig.Handler.OnCancel = () =>
        {
            var restarted = new CloudSpendStore(rig.Root, rig.Time); // what the next start would see if the Host died right now
            afterKill = restarted.SpentToday();
            held = restarted.UnresolvedCancels();
        };

        await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.InRange(afterKill, jobCap - 1e-9, jobCap + 0.01); // the job may run to its ceiling: counted, with the second already used
        Assert.Contains("job-1", held!);   // and held
    }

    [Fact]
    public void A_kill_between_counting_the_cost_and_clearing_the_pending_entry_never_counts_less_than_the_cost()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPending("job-1", 5);
        rig.Spend.Add(1.25); // the cost was counted, then the Host died before the pending entry was cleared

        var restarted = new CloudSpendStore(rig.Root, rig.Time);

        Assert.True(restarted.SpentToday() >= 1.25); // the safe direction: at least the cost, plus the ceiling of the unseen job
        Assert.Contains("job-1", restarted.UnresolvedCancels());
    }

    [Fact]
    public void An_acknowledgement_clears_only_the_jobs_that_were_shown()
    {
        using var rig = new CloudRig();
        rig.Spend.AddUnresolvedCancel("job-a");
        var shown = rig.Service.UnresolvedCancelIds().ToList();
        Assert.Contains("job-a", rig.Service.State().StatusLine);

        rig.Spend.AddUnresolvedCancel("job-b"); // flagged after the owner was shown the list
        rig.Service.AcknowledgeCancelFailures(shown);

        Assert.Equal(new[] { "job-b" }, rig.Spend.UnresolvedCancels()); // still held
        Assert.Equal(CloudBackendState.CancelFailed, rig.Service.State().State);
        Assert.Equal(new[] { "job-b" }, new CloudSpendStore(rig.Root, rig.Time).UnresolvedCancels());
    }

    [Fact]
    public void Saving_the_monthly_cap_goes_through_the_routing_setter_and_an_answer_reports_the_unresolved_ids()
    {
        using var rig = new CloudRig();
        decimal? seen = null;
        var answer = Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Save(rig.Service,
            new Portal.AiHost.Core.CloudSettings.CloudSettingsSaveCommand { MonthlyCapUsd = 25 }, cap => seen = cap);
        Assert.Equal(25m, seen);
        Assert.NotNull(answer);

        Assert.Throws<ApiException>(() => Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Save(rig.Service,
            new Portal.AiHost.Core.CloudSettings.CloudSettingsSaveCommand { MonthlyCapUsd = 25 }));
        Assert.Throws<ApiException>(() => Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Save(rig.Service,
            new Portal.AiHost.Core.CloudSettings.CloudSettingsSaveCommand { MonthlyCapUsd = double.NaN }, _ => { }));

        rig.Spend.AddUnresolvedCancel("job-z");
        Assert.Equal(new[] { "job-z" }, Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Answer(rig.Service).UnresolvedCancelIds);
    }

    [Fact]
    public void A_failed_ledger_write_is_shown_holds_the_state_in_memory_and_can_be_saved_again()
    {
        using var rig = new CloudRig();
        rig.Spend.AddUnresolvedCancel("job-1");
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        Assert.False(rig.Spend.SaveFailed);

        CloudBackendView during;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) // the disk refuses the write
        {
            rig.Spend.AddUnresolvedCancel("job-2");
            Assert.True(rig.Spend.SaveFailed);
            Assert.False(rig.Spend.RetrySave());
            during = rig.Service.State();
        }

        Assert.Equal(CloudBackendState.LedgerNotSaved, during.State);
        Assert.Equal(CloudPrimaryAction.SaveLedgerAgain, during.PrimaryAction);
        Assert.False(during.Available);
        Assert.Equal(new[] { "job-1", "job-2" }, rig.Spend.UnresolvedCancels()); // still held in memory

        Assert.True(rig.Service.RetryLedgerSave());
        Assert.False(rig.Spend.SaveFailed);
        Assert.Equal(new[] { "job-1", "job-2" }, new CloudSpendStore(rig.Root, rig.Time).UnresolvedCancels()); // now on disk
    }

    [Fact]
    public void A_refused_save_changes_nothing_and_an_empty_acknowledgement_is_an_error()
    {
        using var rig = new CloudRig();
        var set = new List<decimal>();
        Assert.Throws<ApiException>(() => Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Save(rig.Service,
            new Portal.AiHost.Core.CloudSettings.CloudSettingsSaveCommand { MaxDayUsd = 33, MonthlyCapUsd = 0 }, set.Add));
        Assert.Empty(set);
        Assert.NotEqual(33, rig.Service.Settings.MaxDayUsd);

        Assert.Throws<ApiException>(() => Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Save(rig.Service,
            new Portal.AiHost.Core.CloudSettings.CloudSettingsSaveCommand { AcknowledgeCancelIds = new List<string>() }));

        Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Save(rig.Service,
            new Portal.AiHost.Core.CloudSettings.CloudSettingsSaveCommand { MaxDayUsd = 33, MonthlyCapUsd = 40 }, set.Add);
        Assert.Equal(new[] { 40m }, set);
        Assert.Equal(33, rig.Service.Settings.MaxDayUsd);
    }

    [Fact]
    public void Reloading_after_a_failed_write_keeps_the_money_held_in_memory_and_saves_it_again()
    {
        using var rig = new CloudRig();
        rig.Spend.AddUnresolvedCancel("job-1");
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        double before = rig.Spend.SpentToday();
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) // the write fails
        {
            rig.Spend.Add(3.0);
            Assert.True(rig.Spend.SaveFailed);
            rig.Spend.Reload(); // the file still holds the old numbers
            Assert.Equal(before + 3.0, rig.Spend.SpentToday(), 6);
            Assert.Equal(3.0, rig.Spend.OwedToMonth(), 6);
            Assert.True(rig.Spend.SaveFailed);
        }

        rig.Spend.Reload(); // disk is free again: what memory holds is written
        Assert.False(rig.Spend.SaveFailed);
        var fresh = new CloudSpendStore(rig.Root, rig.Time);
        Assert.Equal(before + 3.0, fresh.SpentToday(), 6);
        Assert.Equal(3.0, fresh.OwedToMonth(), 6);
    }

    [Fact]
    public void Reloading_does_not_count_a_crash_estimate_twice_when_memory_already_counted_it()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPending("job-9", 5); // on disk: pending with an estimate of 5
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        var before = rig.Spend.SpentToday();
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            rig.Spend.AddUnresolvedCancel("job-9", 0, 5); // memory counts the ceiling once; the write fails
            Assert.True(rig.Spend.SaveFailed);
        }

        rig.Spend.Reload(); // the file still lists job-9 as pending: its estimate must not be added on top of memory's
        Assert.Equal(before + 5, rig.Spend.SpentToday(), 6);
        Assert.Equal(5, rig.Spend.OwedToMonth(), 6);
        Assert.False(rig.Spend.SaveFailed);
    }

    [Fact]
    public void Reloading_keeps_the_crash_estimate_of_a_job_only_memory_knew_as_pending()
    {
        using var rig = new CloudRig();
        rig.Spend.AddUnresolvedCancel("seed");
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        var before = rig.Spend.SpentToday();
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            rig.Spend.MarkPending("job-7", 4); // the write fails: the file never hears of job-7
            Assert.True(rig.Spend.SaveFailed);
        }

        rig.Spend.Reload();
        Assert.Contains("job-7", rig.Spend.UnresolvedCancels());
        Assert.Equal(before + 4, rig.Spend.SpentToday(), 6); // it may have run to its ceiling: counted once
        Assert.Equal(4, rig.Spend.OwedToMonth(), 6);
    }

    [Fact]
    public void Reloading_counts_one_job_estimate_when_the_placeholder_is_on_disk_and_the_real_id_only_in_memory()
    {
        using var rig = new CloudRig();
        rig.Spend.MarkPendingStrict("placeholder", 5);
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);
        var before = rig.Spend.SpentToday();
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            rig.Spend.MarkPending("remote", 5); // neither this write nor the placeholder's clearing reaches the file
            rig.Spend.ClearPending("placeholder");
        }

        rig.Spend.Reload();
        Assert.Equal(before + 5, rig.Spend.SpentToday(), 6); // one job capped at 5: counted once, not twice
        Assert.Equal(5, rig.Spend.OwedToMonth(), 6);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task A_cancel_returning_4xx_for_an_already_finished_job_applies_cancel_failed_hold_without_crash(HttpStatusCode cancelStatus)
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 0.01; s.PricePerGpuSecondUsd = 0.0008; });
        rig.Handler.ExecutionMsPerStatus = 10_000;
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.CancelStatus = cancelStatus;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.CancelFailed, ex.Reason);
        Assert.Contains("job-1", ex.Message);
        var view = rig.Service.State();
        Assert.Equal(CloudBackendState.CancelFailed, view.State);
        Assert.Equal(CloudPrimaryAction.AcknowledgeCancel, view.PrimaryAction);
        Assert.False(view.Available);
        Assert.Equal(new[] { "job-1" }, rig.Spend.UnresolvedCancels());
    }
}
