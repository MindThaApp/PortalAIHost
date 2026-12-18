using Portal.AiHost.Server.WebUi;
using Xunit;

namespace Portal.AiHost.Server.Tests;

public sealed class WebUiSecurityAndGuardTests
{
    [Fact]
    public void PairingSignInEnforcement_UnauthenticatedSessionsRequireSignInAcrossAllPages()
    {
        var jobs = WebJobsPageStateModel.Evaluate(new WebJobsInput(WebSessionMode.Unauthenticated, true, false, null, 2, 1, 3));
        var downloads = WebDownloadsPageStateModel.Evaluate(new WebDownloadsInput(WebSessionMode.Unauthenticated, true, 3, false, 1));
        var health = WebHealthPageStateModel.Evaluate(new WebHealthInput(WebSessionMode.Unauthenticated, true, true, 0, 0));

        Assert.Equal(WebJobsStatus.SignInRequired, jobs.Status);
        Assert.Equal(WebDownloadsStatus.SignInRequired, downloads.Status);
        Assert.Equal(WebHealthStatus.SignInRequired, health.Status);

        AssertAllMutatingControlsDisabled(jobs.Controls);
        AssertAllMutatingControlsDisabled(downloads.Controls);
        AssertAllMutatingControlsDisabled(health.Controls);
    }

    [Fact]
    public void GuestReadOnlyMode_BlocksMutatingActionsAcrossJobsDownloadsAndHealth()
    {
        var jobs = WebJobsPageStateModel.Evaluate(new WebJobsInput(WebSessionMode.GuestReadOnly, true, false, null, 2, 1, 3));
        var downloads = WebDownloadsPageStateModel.Evaluate(new WebDownloadsInput(WebSessionMode.GuestReadOnly, true, 3, false, 1));
        var health = WebHealthPageStateModel.Evaluate(new WebHealthInput(WebSessionMode.GuestReadOnly, true, true, 0, 0));

        Assert.Equal(WebJobsStatus.GuestReadOnly, jobs.Status);
        Assert.Equal(WebDownloadsStatus.GuestReadOnly, downloads.Status);
        Assert.Equal(WebHealthStatus.GuestReadOnly, health.Status);

        AssertAllMutatingControlsDisabled(jobs.Controls);
        AssertAllMutatingControlsDisabled(downloads.Controls);
        AssertAllMutatingControlsDisabled(health.Controls);
    }

    [Fact]
    public void LanOnlyGuard_OffNetworkBlocksPairingEvenWhenCodeIsOpen()
    {
        var state = WebPairingStateModel.Evaluate(new WebPairingInput(
            IsOnAllowedNetwork: false,
            SessionMode: WebSessionMode.Unauthenticated,
            PairingCodeOpen: true,
            GuestReadOnlyAllowed: true,
            HostName: "DeskPC"));

        Assert.Equal(WebPairingStatus.OffNetworkBlocked, state.Status);
        foreach (var control in state.Controls)
        {
            if (control.Id.Contains("pair", StringComparison.OrdinalIgnoreCase)
                || control.Id.Contains("guest", StringComparison.OrdinalIgnoreCase))
            {
                Assert.False(control.Enabled);
                Assert.False(string.IsNullOrWhiteSpace(control.DisabledReason));
            }
        }
    }

    [Theory]
    [InlineData("/ui", true)]
    [InlineData("/ui/", true)]
    [InlineData("/ui/index.html", true)]
    [InlineData("/v1/chat/completions", false)]
    [InlineData("/host/status", false)]
    public void WebUiHandler_IsWebUiPath_MatchesOnlyWebUiRoutes(string path, bool expected)
    {
        Assert.Equal(expected, WebUiHandler.IsWebUiPath(path));
    }

    private static void AssertAllMutatingControlsDisabled(IReadOnlyList<WebControlState> controls)
    {
        foreach (var control in controls)
        {
            if (control.Id.Contains("cancel", StringComparison.OrdinalIgnoreCase)
                || control.Id.Contains("retry", StringComparison.OrdinalIgnoreCase)
                || control.Id.Contains("clear", StringComparison.OrdinalIgnoreCase)
                || control.Id.Contains("delete", StringComparison.OrdinalIgnoreCase)
                || control.Id.Contains("restart", StringComparison.OrdinalIgnoreCase))
            {
                Assert.False(control.Enabled, $"Expected mutating control '{control.Id}' to be disabled.");
                Assert.False(string.IsNullOrWhiteSpace(control.DisabledReason));
            }
        }
    }
}
