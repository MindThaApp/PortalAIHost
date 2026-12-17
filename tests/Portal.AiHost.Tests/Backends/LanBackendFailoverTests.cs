using Portal.AiHost.Core.Backends;
using Xunit;

namespace Portal.AiHost.Tests.Backends;

public sealed class LanBackendFailoverTests
{
    [Fact]
    public void LoopbackGuard_AcceptsPrivateLanOpenAiEndpoints_AndRefusesPublicInternet()
    {
        var main = LoopbackGuard.Parse("http://192.168.4.10:1240/v1", out var mainErr);
        var backup = LoopbackGuard.Parse("http://192.168.4.10:1234/v1", out var backupErr);
        var pub = LoopbackGuard.Parse("http://8.8.8.8:1240/v1", out var pubErr);

        Assert.NotNull(main);
        Assert.Null(mainErr);
        Assert.Equal("192.168.4.10", main!.Host);
        Assert.Equal(1240, main.Port);

        Assert.NotNull(backup);
        Assert.Null(backupErr);
        Assert.Equal(1234, backup!.Port);

        Assert.Null(pub);
        Assert.NotNull(pubErr);
    }

    [Fact]
    public void GenericProfile_NotesMentionHomeNetwork()
    {
        Assert.Contains("on this PC or on your home network", BuiltInProfiles.Generic.Notes);
    }

    [Fact]
    public void DisplayNaming_PromotesRouterWithoutUsingInternalName()
    {
        Assert.Equal(
            BackendDisplayNaming.GenericServerLabel,
            BackendDisplayNaming.ResolveLabel(BuiltInProfiles.GenericId, answeredRouterHealth: false, sentRulesVersionHeader: false));

        var byHealth = BackendDisplayNaming.ResolveLabel(BuiltInProfiles.GenericId, answeredRouterHealth: true, sentRulesVersionHeader: false);
        var byHeader = BackendDisplayNaming.ResolveLabel(BuiltInProfiles.GenericId, answeredRouterHealth: false, sentRulesVersionHeader: true);

        Assert.Equal(BackendDisplayNaming.LocalRouterLabel, byHealth);
        Assert.Equal(BackendDisplayNaming.LocalRouterLabel, byHeader);
        Assert.DoesNotContain("AI Max", byHealth, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(MainProbeOutcomeKind.ConnectionRefused)]
    [InlineData(MainProbeOutcomeKind.ServerError5xx)]
    [InlineData(MainProbeOutcomeKind.Timeout)]
    public void Failover_Refused5xxOrTimeout_RetriesOnceAfter2s_ThenSwitchesToBackup(MainProbeOutcomeKind failure)
    {
        var breaker = new LanFailoverCircuitBreaker();

        var first = breaker.EvaluateMainProbe(failure, backupHealthy: true, backupLoadedModelCount: 1);
        Assert.Equal(LanFailoverState.Main, first.NextState);
        Assert.True(first.RetryMainOnce);
        Assert.Equal(TimeSpan.FromSeconds(2), first.WaitBeforeRetry);

        var second = breaker.EvaluateMainProbe(failure, backupHealthy: true, backupLoadedModelCount: 1);
        Assert.Equal(LanFailoverState.Backup, second.NextState);
        Assert.False(second.RetryMainOnce);
        Assert.True(breaker.NextPollInterval > LanFailoverCircuitBreaker.BasePollInterval);
    }

    [Fact]
    public void RouterHealth_Degraded_StaysMainWithWarningLine()
    {
        var payload = RouterHealthPayload.TryParse("""{"status":"degraded","default_loaded":true,"npu_ok":false,"mem_available_gb":18.4,"rules_version":"v3","uptime_s":420}""");
        Assert.NotNull(payload);
        Assert.Equal(MainProbeOutcomeKind.Degraded, payload!.ToOutcomeKind());

        var breaker = new LanFailoverCircuitBreaker();
        var decision = breaker.EvaluateMainProbe(payload.ToOutcomeKind());
        Assert.Equal(LanFailoverState.Main, decision.NextState);
        Assert.False(decision.RetryMainOnce);
        Assert.NotNull(decision.WarningLine);

        var status = breaker.GetStatus(BackendDisplayNaming.LocalRouterLabel, "LM Studio");
        Assert.Equal(LanFailoverState.Main, status.State);
        Assert.Contains("degraded", status.StatusLine, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RouterHealth_SwappingWithRetryAfter_WaitsWithoutFailingOver()
    {
        var payload = RouterHealthPayload.TryParse("""{"status":"swapping","default_loaded":false,"npu_ok":true,"lease":"vision-1"}""");
        Assert.NotNull(payload);
        Assert.Equal(MainProbeOutcomeKind.Swapping, payload!.ToOutcomeKind());

        var breaker = new LanFailoverCircuitBreaker();
        var decision = breaker.EvaluateMainProbe(payload.ToOutcomeKind(), retryAfterHeader: "6");
        Assert.Equal(LanFailoverState.Main, decision.NextState);
        Assert.True(decision.RetryMainOnce);
        Assert.Equal(TimeSpan.FromSeconds(6), decision.WaitBeforeRetry);
    }

    [Fact]
    public void Recovery_RestoresMainAfterThreeConsecutiveHealthyPolls()
    {
        var breaker = new LanFailoverCircuitBreaker();
        breaker.EvaluateMainProbe(MainProbeOutcomeKind.ConnectionRefused);
        breaker.EvaluateMainProbe(MainProbeOutcomeKind.ConnectionRefused);
        Assert.Equal(LanFailoverState.Backup, breaker.State);

        Assert.Equal(LanFailoverState.Backup, breaker.EvaluateMainProbe(MainProbeOutcomeKind.Up).NextState);
        Assert.Equal(LanFailoverState.Backup, breaker.EvaluateMainProbe(MainProbeOutcomeKind.Up).NextState);
        Assert.Equal(LanFailoverState.Main, breaker.EvaluateMainProbe(MainProbeOutcomeKind.Up).NextState);
        Assert.Equal(LanFailoverCircuitBreaker.BasePollInterval, breaker.NextPollInterval);
    }

    [Fact]
    public void BackupWithNoLoadedModels_ReportsBothDownWithHonestCause()
    {
        var breaker = new LanFailoverCircuitBreaker();
        breaker.EvaluateMainProbe(MainProbeOutcomeKind.ConnectionRefused, backupHealthy: true, backupLoadedModelCount: 0);
        var tripped = breaker.EvaluateMainProbe(MainProbeOutcomeKind.ConnectionRefused, backupHealthy: true, backupLoadedModelCount: 0);

        Assert.Equal(LanFailoverState.BothDown, tripped.NextState);
        var status = breaker.GetStatus(BackendDisplayNaming.LocalRouterLabel, "LM Studio");
        Assert.Equal(LanFailoverState.BothDown, status.State);
        Assert.False(status.CanSendRequests);
        Assert.True(status.CanRetry);
        Assert.Contains("no models loaded", status.StatusLine, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SafeModeBackupGuard_EnforcesLoadedModelsPromptCapAndSingleFlight()
    {
        using var guard = new SafeModeBackupGuard(maxPromptChars: 1000);
        string[] loaded = ["qwen2.5-7b"];

        Assert.False(guard.TryValidateRequest("qwen2.5-7b", [], 100, out var noneErr));
        Assert.Contains("no models loaded", noneErr, StringComparison.OrdinalIgnoreCase);

        Assert.True(guard.TryValidateRequest("qwen2.5-7b", loaded, 500, out var okErr));
        Assert.Null(okErr);

        Assert.False(guard.TryValidateRequest("qwen2.5-72b", loaded, 500, out var unloadedErr));
        Assert.Contains("not loaded", unloadedErr, StringComparison.OrdinalIgnoreCase);

        Assert.False(guard.TryValidateRequest("qwen2.5-7b", loaded, 2000, out var capErr));
        Assert.Contains("limit", capErr, StringComparison.OrdinalIgnoreCase);

        Assert.True(guard.TryEnterSingleFlight());
        Assert.False(guard.TryEnterSingleFlight());
        guard.ExitSingleFlight();
        Assert.True(guard.TryEnterSingleFlight());
        guard.ExitSingleFlight();
    }

    [Fact]
    public void RetryAfterPolicy_ParsesSecondsAndCapsDelay()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), RetryAfterPolicy.ParseDelay("5"));
        Assert.Equal(TimeSpan.FromSeconds(15), RetryAfterPolicy.ParseDelay("120"));
        Assert.Null(RetryAfterPolicy.ParseDelay(null));
        Assert.Null(RetryAfterPolicy.ParseDelay("invalid"));
    }
}
