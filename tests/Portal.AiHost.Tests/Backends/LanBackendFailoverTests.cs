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

    [Fact]
    public void CircuitBreaker_TripsAfterTwoFailures_AndRestoresAfterThreeHealthyPolls()
    {
        var breaker = new LanFailoverCircuitBreaker();
        Assert.Equal(LanFailoverState.Main, breaker.State);
        Assert.Equal(TimeSpan.FromSeconds(15), breaker.NextPollInterval);

        // 1st failure stays Main
        Assert.Equal(LanFailoverState.Main, breaker.RecordMainFailure(backupHealthy: true));
        // 2nd failure trips to Backup + backoff increases
        Assert.Equal(LanFailoverState.Backup, breaker.RecordMainFailure(backupHealthy: true));
        Assert.True(breaker.NextPollInterval > LanFailoverCircuitBreaker.BasePollInterval);

        // 1st and 2nd healthy polls keep Backup
        Assert.Equal(LanFailoverState.Backup, breaker.RecordMainSuccess());
        Assert.Equal(LanFailoverState.Backup, breaker.RecordMainSuccess());
        // 3rd consecutive healthy poll restores Main
        Assert.Equal(LanFailoverState.Main, breaker.RecordMainSuccess());
        Assert.Equal(LanFailoverCircuitBreaker.BasePollInterval, breaker.NextPollInterval);
    }

    [Fact]
    public void CircuitBreaker_StatusCoversAllFourStates()
    {
        var breaker = new LanFailoverCircuitBreaker();
        var mainStatus = breaker.GetStatus(BackendDisplayNaming.LocalRouterLabel, "LM Studio");
        Assert.Equal(LanFailoverState.Main, mainStatus.State);
        Assert.True(mainStatus.CanSendRequests);
        Assert.True(mainStatus.AllowModelLoadOrSwap);

        breaker.BeginSwitch();
        var switching = breaker.GetStatus(BackendDisplayNaming.LocalRouterLabel, "LM Studio");
        Assert.Equal(LanFailoverState.Switching, switching.State);
        Assert.False(switching.CanSendRequests);
        breaker.EndSwitch();

        breaker.RecordMainFailure(backupHealthy: true);
        breaker.RecordMainFailure(backupHealthy: true);
        var backup = breaker.GetStatus(BackendDisplayNaming.LocalRouterLabel, "LM Studio");
        Assert.Equal(LanFailoverState.Backup, backup.State);
        Assert.Contains("Running on the backup connection", backup.BannerText);
        Assert.False(backup.AllowModelLoadOrSwap);

        breaker.SetBackupHealth(false);
        var down = breaker.GetStatus(BackendDisplayNaming.LocalRouterLabel, "LM Studio");
        Assert.Equal(LanFailoverState.BothDown, down.State);
        Assert.False(down.CanSendRequests);
        Assert.True(down.CanRetry);
    }

    [Fact]
    public void SafeModeBackupGuard_EnforcesLoadedModelsPromptCapAndSingleFlight()
    {
        using var guard = new SafeModeBackupGuard(maxPromptChars: 1000);
        string[] loaded = ["qwen2.5-7b"];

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
