using System.Net;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.CloudSettings;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

public sealed class CloudSettingsApiTests
{
    [Fact]
    public void Save_with_empty_acknowledge_ids_throws_invalid_request_and_changes_nothing()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 2; s.MaxDayUsd = 10; });
        rig.Spend.AddUnresolvedCancel("job-1");
        var monthlyCalls = new List<decimal>();

        var ex = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand
            {
                Enabled = false,
                EndpointId = "ep999",
                MaxJobUsd = 5,
                MaxDayUsd = 50,
                MonthlyCapUsd = 75,
                IdleCancelSeconds = 120,
                AcknowledgeCancelIds = [],
            },
            monthlyCalls.Add));

        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
        Assert.Equal("acknowledge_cancel_ids", ex.Param);
        Assert.Contains("nothing to confirm", ex.Message);
        Assert.Empty(monthlyCalls);
        Assert.Equal(new[] { "job-1" }, rig.Spend.UnresolvedCancels());
        Assert.Equal(CloudBackendState.CancelFailed, rig.Service.State().State);
        Assert.True(rig.Service.Settings.Enabled);
        Assert.Equal("ep123", rig.Service.Settings.EndpointId);
        Assert.Equal(2, rig.Service.Settings.MaxJobUsd);
        Assert.Equal(10, rig.Service.Settings.MaxDayUsd);
        Assert.Equal(CloudRenderSettings.DefaultIdleCancelSeconds, rig.Service.Settings.IdleCancelSeconds);
    }

    [Fact]
    public void Save_with_acknowledge_ids_clears_only_matching_ids_and_keeps_settings_unchanged()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 3; s.MaxDayUsd = 15; s.IdleCancelSeconds = 300; });
        rig.Spend.AddUnresolvedCancel("job-a");
        rig.Spend.AddUnresolvedCancel("job-b");

        // Unknown id leaves both real ids held.
        var afterUnknown = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { AcknowledgeCancelIds = ["job-unknown"] });
        Assert.Equal(CloudBackendState.CancelFailed, afterUnknown.View.State);
        Assert.Equal(["job-a", "job-b"], afterUnknown.UnresolvedCancelIds);

        // Partial acknowledgement clears only job-a.
        var afterPartial = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { AcknowledgeCancelIds = ["job-a"] });
        Assert.Equal(CloudBackendState.CancelFailed, afterPartial.View.State);
        Assert.Equal(["job-b"], afterPartial.UnresolvedCancelIds);

        // Clearing the remaining id restores Ready without touching other settings.
        var afterAll = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { AcknowledgeCancelIds = ["job-b"] });
        Assert.Equal(CloudBackendState.Ready, afterAll.View.State);
        Assert.Empty(afterAll.UnresolvedCancelIds);
        Assert.True(afterAll.Enabled);
        Assert.Equal("ep123", afterAll.EndpointId);
        Assert.Equal(3, afterAll.MaxJobUsd);
        Assert.Equal(15, afterAll.MaxDayUsd);
        Assert.Equal(300, afterAll.IdleCancelSeconds);
    }

    [Fact]
    public void Save_with_monthly_cap_only_updates_budget_and_leaves_other_settings_intact()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 4; s.MaxDayUsd = 20; s.IdleCancelSeconds = 180; });
        decimal? captured = null;

        var answer = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { MonthlyCapUsd = 42.5 },
            cap =>
            {
                captured = cap;
                rig.Budget.MonthlyCap = cap;
            });

        Assert.Equal(42.5m, captured);
        Assert.Equal(42.5, answer.MonthlyCapUsd);
        Assert.True(answer.Enabled);
        Assert.Equal("ep123", answer.EndpointId);
        Assert.Equal(4, answer.MaxJobUsd);
        Assert.Equal(20, answer.MaxDayUsd);
        Assert.Equal(180, answer.IdleCancelSeconds);
    }

    [Fact]
    public void Save_with_job_cap_only_updates_max_job_usd_without_monthly_setter()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 2; s.MaxDayUsd = 15; s.IdleCancelSeconds = 240; });

        var answer = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { MaxJobUsd = 7.25 });

        Assert.Equal(7.25, answer.MaxJobUsd);
        Assert.True(answer.Enabled);
        Assert.Equal("ep123", answer.EndpointId);
        Assert.Equal(15, answer.MaxDayUsd);
        Assert.Equal(240, answer.IdleCancelSeconds);
    }

    [Fact]
    public void Save_with_day_cap_only_updates_max_day_usd_and_clears_cap_reached()
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 2; s.MaxDayUsd = 10; s.IdleCancelSeconds = 240; });
        rig.Spend.Add(10);
        Assert.Equal(CloudBackendState.CapReached, rig.Service.State().State);

        var answer = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { MaxDayUsd = 25 });

        Assert.Equal(CloudBackendState.Ready, answer.View.State);
        Assert.Equal(25, answer.MaxDayUsd);
        Assert.Equal(2, answer.MaxJobUsd);
        Assert.Equal(240, answer.IdleCancelSeconds);
        Assert.Equal("ep123", answer.EndpointId);
        Assert.True(answer.Enabled);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2.5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Save_rejects_invalid_job_and_day_caps(double badCap)
    {
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 3; s.MaxDayUsd = 12; });

        var jobEx = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { MaxJobUsd = badCap }));
        Assert.Equal(ErrorCodes.InvalidRequest, jobEx.Code);
        Assert.Equal("max_job_usd", jobEx.Param);
        Assert.Equal(3, rig.Service.Settings.MaxJobUsd);

        var dayEx = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { MaxDayUsd = badCap }));
        Assert.Equal(ErrorCodes.InvalidRequest, dayEx.Code);
        Assert.Equal("max_day_usd", dayEx.Param);
        Assert.Equal(12, rig.Service.Settings.MaxDayUsd);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1_000_000.01)]
    [InlineData(double.NaN)]
    [InlineData(double.NegativeInfinity)]
    public void Save_rejects_out_of_range_monthly_cap_without_invoking_setter(double badMonth)
    {
        using var rig = new CloudRig();
        var calls = 0;

        var ex = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { MonthlyCapUsd = badMonth },
            _ => calls++));

        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
        Assert.Equal("monthly_cap_usd", ex.Param);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Save_with_monthly_cap_refuses_when_ledger_is_unusable()
    {
        using var rig = new CloudRig();
        rig.Budget.LedgerUsable = false;
        rig.Budget.UnusableReason = "damaged";
        var calls = 0;

        var ex = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { MonthlyCapUsd = 50 },
            _ => calls++));

        Assert.Equal(ErrorCodes.CloudRoutingBlocked, ex.Code);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Save_trims_valid_endpoint_clears_blank_endpoint_and_rejects_invalid_endpoint()
    {
        using var rig = new CloudRig();

        var trimmed = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { EndpointId = "  ep-99_a  " });
        Assert.Equal("ep-99_a", trimmed.EndpointId);
        Assert.Equal(CloudBackendState.Ready, trimmed.View.State);

        var bad = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { EndpointId = "bad/endpoint" }));
        Assert.Equal(ErrorCodes.InvalidRequest, bad.Code);
        Assert.Equal("endpoint_id", bad.Param);
        Assert.Equal("ep-99_a", rig.Service.Settings.EndpointId);

        var cleared = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { EndpointId = "   " });
        Assert.Equal("", cleared.EndpointId);
        Assert.Equal(CloudBackendState.NoEndpoint, cleared.View.State);
    }

    [Theory]
    [InlineData(29)]
    [InlineData(3601)]
    public void Save_rejects_out_of_range_idle_cancel_seconds(int badSeconds)
    {
        using var rig = new CloudRig(tweak: s => s.IdleCancelSeconds = 120);

        var ex = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { IdleCancelSeconds = badSeconds }));

        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
        Assert.Equal("idle_cancel_seconds", ex.Param);
        Assert.Equal(120, rig.Service.Settings.IdleCancelSeconds);
    }

    [Fact]
    public void Save_recheck_ledger_handles_in_flight_refusal_and_recovery()
    {
        using var rig = new CloudRig();
        var run = rig.Spend.BeginRun();
        try
        {
            var running = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
                new CloudSettingsSaveCommand { RecheckLedger = true }));
            Assert.Equal(ErrorCodes.InvalidRequest, running.Code);
            Assert.Contains("running", running.Message);
        }
        finally
        {
            rig.Spend.EndRun(run);
        }

        rig.Budget.LedgerUsable = false;
        Assert.Equal(CloudBackendState.LedgerUnavailable, CloudSettingsApi.Answer(rig.Service).View.State);

        rig.Budget.OnReload = () => rig.Budget.LedgerUsable = true;
        var recovered = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { RecheckLedger = true });
        Assert.Equal(CloudBackendState.Ready, recovered.View.State);
    }

    [Fact]
    public void Save_retry_ledger_save_throws_while_disk_fails_and_recovers_when_writable()
    {
        using var rig = new CloudRig();
        rig.Spend.Add(0.5);
        var path = Path.Combine(rig.Root, CloudSpendStore.FileName);

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            rig.Spend.Add(0.25);
            Assert.True(rig.Spend.SaveFailed);

            var blocked = Assert.Throws<ApiException>(() => CloudSettingsApi.Save(rig.Service,
                new CloudSettingsSaveCommand { RetryLedgerSave = true }));
            Assert.Equal(ErrorCodes.CloudRoutingBlocked, blocked.Code);
        }

        var recovered = CloudSettingsApi.Save(rig.Service,
            new CloudSettingsSaveCommand { RetryLedgerSave = true });
        Assert.Equal(CloudBackendState.Ready, recovered.View.State);
        Assert.False(rig.Spend.SaveFailed);
    }

    [Fact]
    public void Store_build_refuses_save_save_key_and_clear_key()
    {
        using var rig = new CloudRig(personal: false);

        Assert.Equal(ErrorCodes.FeatureDisabled, Assert.Throws<ApiException>(() =>
            CloudSettingsApi.Save(rig.Service, new CloudSettingsSaveCommand { Enabled = true })).Code);
        Assert.Equal(ErrorCodes.FeatureDisabled, Assert.Throws<ApiException>(() =>
            CloudSettingsApi.SaveKey(rig.Service, new CloudKeyCommand { Key = "rpa_123" })).Code);
        Assert.Equal(ErrorCodes.FeatureDisabled, Assert.Throws<ApiException>(() =>
            CloudSettingsApi.ClearKey(rig.Service)).Code);
    }

    [Fact]
    public void SaveKey_and_ClearKey_validate_and_update_state()
    {
        using var rig = new CloudRig(key: "");
        Assert.False(CloudSettingsApi.Answer(rig.Service).HasKey);

        var blank = Assert.Throws<ApiException>(() =>
            CloudSettingsApi.SaveKey(rig.Service, new CloudKeyCommand { Key = "   " }));
        Assert.Equal(ErrorCodes.InvalidRequest, blank.Code);
        Assert.Equal("key", blank.Param);

        var saved = CloudSettingsApi.SaveKey(rig.Service, new CloudKeyCommand { Key = "  rpa_NEWKEY  " });
        Assert.True(saved.HasKey);
        Assert.Equal(CloudBackendState.Ready, saved.View.State);

        var cleared = CloudSettingsApi.ClearKey(rig.Service);
        Assert.False(cleared.HasKey);
        Assert.Equal(CloudBackendState.NoKey, cleared.View.State);
    }

    [Fact]
    public async Task TestAsync_populates_test_ok_and_message()
    {
        using var rig = new CloudRig();
        rig.Handler.StatusStatus = HttpStatusCode.NotFound;

        var ok = await CloudSettingsApi.TestAsync(rig.Service, CancellationToken.None);
        Assert.True(ok.TestOk);
        Assert.Equal("The provider answers.", ok.Message);

        rig.Handler.StatusStatus = HttpStatusCode.Unauthorized;
        var bad = await CloudSettingsApi.TestAsync(rig.Service, CancellationToken.None);
        Assert.False(bad.TestOk);
        Assert.Equal("The provider refused the key.", bad.Message);
    }
}
