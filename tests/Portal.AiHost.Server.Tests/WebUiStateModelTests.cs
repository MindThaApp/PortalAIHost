using Portal.AiHost.Server.WebUi;
using Xunit;

namespace Portal.AiHost.Server.Tests;

public sealed class WebUiStateModelTests
{
    [Fact]
    public void PairingStateModel_CoversEveryStateWithDistinctHonestStatusAndValidControls()
    {
        var cases = new (WebPairingStatus Expected, WebPairingInput Input)[]
        {
            (WebPairingStatus.OffNetworkBlocked, new WebPairingInput(false, WebSessionMode.Unauthenticated, true, true, HostName: "DeskPC")),
            (WebPairingStatus.PairingUnavailable, new WebPairingInput(true, WebSessionMode.Unauthenticated, false, false, HostName: "DeskPC")),
            (WebPairingStatus.ReadyToPair, new WebPairingInput(true, WebSessionMode.Unauthenticated, true, true, HostName: "DeskPC")),
            (WebPairingStatus.Verifying, new WebPairingInput(true, WebSessionMode.Unauthenticated, true, true, IsVerifying: true, HostName: "DeskPC")),
            (WebPairingStatus.CodeInvalid, new WebPairingInput(true, WebSessionMode.Unauthenticated, true, true, LastCodeInvalid: true, HostName: "DeskPC")),
            (WebPairingStatus.CodeExpired, new WebPairingInput(true, WebSessionMode.Unauthenticated, false, true, LastCodeExpired: true, HostName: "DeskPC")),
            (WebPairingStatus.RateLimited, new WebPairingInput(true, WebSessionMode.Unauthenticated, true, true, RetryAfterSeconds: 30, HostName: "DeskPC")),
            (WebPairingStatus.GuestReadOnly, new WebPairingInput(true, WebSessionMode.GuestReadOnly, false, true, HostName: "DeskPC")),
            (WebPairingStatus.Paired, new WebPairingInput(true, WebSessionMode.PairedDevice, false, true, PairedDeviceName: "Living Room Tablet", HostName: "DeskPC")),
        };

        var seenStatuses = new HashSet<WebPairingStatus>();
        var seenLines = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (expected, input) in cases)
        {
            var state = WebPairingStateModel.Evaluate(input);
            Assert.Equal(expected, state.Status);
            Assert.True(seenStatuses.Add(state.Status), $"Duplicate status {state.Status}");
            Assert.False(string.IsNullOrWhiteSpace(state.StatusLine));
            Assert.True(seenLines.Add(state.StatusLine), $"Reused status line: {state.StatusLine}");
            Assert.False(string.IsNullOrWhiteSpace(state.PrimaryAction.Label));
            Assert.False(string.IsNullOrWhiteSpace(state.PrimaryAction.Tooltip));
            AssertControlsValid(state.Controls);
        }

        Assert.Equal(Enum.GetValues<WebPairingStatus>().Length, seenStatuses.Count);
    }

    [Fact]
    public void PairingStateModel_GuestReadOnly_EnablesCodeEntryOnlyWhenCodeIsOpen()
    {
        var closed = WebPairingStateModel.Evaluate(new WebPairingInput(true, WebSessionMode.GuestReadOnly, false, true));
        var open = WebPairingStateModel.Evaluate(new WebPairingInput(true, WebSessionMode.GuestReadOnly, true, true));

        var closedSubmit = Assert.Single(closed.Controls, c => c.Id == "pair-submit");
        Assert.True(closedSubmit.Visible);
        Assert.False(closedSubmit.Enabled);
        Assert.False(string.IsNullOrWhiteSpace(closedSubmit.DisabledReason));

        var openSubmit = Assert.Single(open.Controls, c => c.Id == "pair-submit");
        Assert.True(openSubmit.Visible);
        Assert.True(openSubmit.Enabled);
    }

    [Fact]
    public void JobsStateModel_CoversEveryStateWithDistinctHonestStatusAndValidControls()
    {
        var cases = new (WebJobsStatus Expected, WebJobsInput Input)[]
        {
            (WebJobsStatus.SignInRequired, new WebJobsInput(WebSessionMode.Unauthenticated, true, false, null, 0, 0, 0)),
            (WebJobsStatus.GuestReadOnly, new WebJobsInput(WebSessionMode.GuestReadOnly, true, false, null, 1, 2, 3)),
            (WebJobsStatus.HostOffline, new WebJobsInput(WebSessionMode.PairedDevice, false, false, null, 0, 0, 0)),
            (WebJobsStatus.PausedByHost, new WebJobsInput(WebSessionMode.PairedDevice, true, true, "quiet hours", 1, 0, 2)),
            (WebJobsStatus.Empty, new WebJobsInput(WebSessionMode.PairedDevice, true, false, null, 0, 0, 1)),
            (WebJobsStatus.Active, new WebJobsInput(WebSessionMode.PairedDevice, true, false, null, 2, 1, 4)),
            (WebJobsStatus.Error, new WebJobsInput(WebSessionMode.PairedDevice, true, false, null, 0, 0, 0, "queue timed out")),
        };

        var seenStatuses = new HashSet<WebJobsStatus>();
        var seenLines = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (expected, input) in cases)
        {
            var state = WebJobsPageStateModel.Evaluate(input);
            Assert.Equal(expected, state.Status);
            Assert.True(seenStatuses.Add(state.Status), $"Duplicate status {state.Status}");
            Assert.False(string.IsNullOrWhiteSpace(state.StatusLine));
            Assert.True(seenLines.Add(state.StatusLine), $"Reused status line: {state.StatusLine}");
            Assert.False(string.IsNullOrWhiteSpace(state.PrimaryAction.Label));
            AssertControlsValid(state.Controls);
        }

        Assert.Equal(Enum.GetValues<WebJobsStatus>().Length, seenStatuses.Count);
    }

    [Fact]
    public void DownloadsStateModel_CoversEveryStateWithDistinctHonestStatusAndValidControls()
    {
        var cases = new (WebDownloadsStatus Expected, WebDownloadsInput Input)[]
        {
            (WebDownloadsStatus.SignInRequired, new WebDownloadsInput(WebSessionMode.Unauthenticated, true, false, 0, 0, 0)),
            (WebDownloadsStatus.GuestReadOnly, new WebDownloadsInput(WebSessionMode.GuestReadOnly, true, false, 1, 0, 0, 45)),
            (WebDownloadsStatus.DiskSpaceLow, new WebDownloadsInput(WebSessionMode.PairedDevice, true, true, 0, 1, 0, 20)),
            (WebDownloadsStatus.Offline, new WebDownloadsInput(WebSessionMode.PairedDevice, false, false, 0, 1, 0, 10)),
            (WebDownloadsStatus.Empty, new WebDownloadsInput(WebSessionMode.PairedDevice, true, false, 0, 0, 0, 0)),
            (WebDownloadsStatus.Downloading, new WebDownloadsInput(WebSessionMode.PairedDevice, true, false, 2, 0, 0, 62)),
            (WebDownloadsStatus.Error, new WebDownloadsInput(WebSessionMode.PairedDevice, true, false, 0, 0, 1, 0, "checksum mismatch")),
        };

        var seenStatuses = new HashSet<WebDownloadsStatus>();
        var seenLines = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (expected, input) in cases)
        {
            var state = WebDownloadsPageStateModel.Evaluate(input);
            Assert.Equal(expected, state.Status);
            Assert.True(seenStatuses.Add(state.Status), $"Duplicate status {state.Status}");
            Assert.False(string.IsNullOrWhiteSpace(state.StatusLine));
            Assert.True(seenLines.Add(state.StatusLine), $"Reused status line: {state.StatusLine}");
            Assert.False(string.IsNullOrWhiteSpace(state.PrimaryAction.Label));
            AssertControlsValid(state.Controls);
        }

        Assert.Equal(Enum.GetValues<WebDownloadsStatus>().Length, seenStatuses.Count);
    }

    [Fact]
    public void HealthStateModel_CoversEveryStateWithDistinctHonestStatusAndValidControls()
    {
        var cases = new (WebHealthStatus Expected, WebHealthInput Input)[]
        {
            (WebHealthStatus.SignInRequired, new WebHealthInput(WebSessionMode.Unauthenticated, true, 1, HostName: "DeskPC", Port: 7433)),
            (WebHealthStatus.GuestReadOnly, new WebHealthInput(WebSessionMode.GuestReadOnly, true, 1, HostName: "DeskPC", Port: 7433)),
            (WebHealthStatus.ListenerError, new WebHealthInput(WebSessionMode.PairedDevice, false, 0, ListenerProblem: "Port 7433 is in use.", HostName: "DeskPC", Port: 7433)),
            (WebHealthStatus.Degraded, new WebHealthInput(WebSessionMode.PairedDevice, true, 1, DegradedReason: "GPU memory pressure is high.", HostName: "DeskPC", Port: 7433)),
            (WebHealthStatus.NoModelsLoaded, new WebHealthInput(WebSessionMode.PairedDevice, true, 0, HostName: "DeskPC", Port: 7433)),
            (WebHealthStatus.Healthy, new WebHealthInput(WebSessionMode.PairedDevice, true, 2, HostName: "DeskPC", Port: 7433)),
        };

        var seenStatuses = new HashSet<WebHealthStatus>();
        var seenLines = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (expected, input) in cases)
        {
            var state = WebHealthPageStateModel.Evaluate(input);
            Assert.Equal(expected, state.Status);
            Assert.True(seenStatuses.Add(state.Status), $"Duplicate status {state.Status}");
            Assert.False(string.IsNullOrWhiteSpace(state.StatusLine));
            Assert.True(seenLines.Add(state.StatusLine), $"Reused status line: {state.StatusLine}");
            Assert.False(string.IsNullOrWhiteSpace(state.PrimaryAction.Label));
            AssertControlsValid(state.Controls);
        }

        Assert.Equal(Enum.GetValues<WebHealthStatus>().Length, seenStatuses.Count);
    }

    private static void AssertControlsValid(IReadOnlyList<WebControlState> controls)
    {
        Assert.NotEmpty(controls);
        foreach (var control in controls)
        {
            Assert.False(string.IsNullOrWhiteSpace(control.Id));
            Assert.False(string.IsNullOrWhiteSpace(control.Label));
            Assert.False(string.IsNullOrWhiteSpace(control.Tooltip));
            if (control.Visible && !control.Enabled)
            {
                Assert.False(string.IsNullOrWhiteSpace(control.DisabledReason),
                    $"Visible disabled control '{control.Id}' must provide a DisabledReason tooltip.");
            }
        }
    }
}
