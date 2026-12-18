using Portal.AiHost.Server.WebUi;
using Xunit;

namespace Portal.AiHost.Server.Tests;

public sealed class WebUiOverdubDownloadsRestartTests
{
    [Fact]
    public void OverdubReviewStateModel_CoversEveryStateWithUniqueStatusLinesAndTooltips()
    {
        var cases = new (WebOverdubReviewState Expected, WebOverdubReviewInput Input)[]
        {
            (WebOverdubReviewState.Unpaired, new(false, true, false, false, 1, 0, true, true)),
            (WebOverdubReviewState.BackendOffline, new(true, false, false, false, 1, 0, true, true)),
            (WebOverdubReviewState.GuestReadOnly, new(false, true, true, false, 1, 0, true, true)),
            (WebOverdubReviewState.SynthesizingPreview, new(true, true, false, true, 1, 0, true, false)),
            (WebOverdubReviewState.AwaitingDecision, new(true, true, false, false, 2, 0, true, true)),
            (WebOverdubReviewState.ReadyToExport, new(true, true, false, false, 0, 2, true, true)),
            (WebOverdubReviewState.NoPendingSpans, new(true, true, false, false, 0, 0, true, false)),
        };

        var lines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (expected, input) in cases)
        {
            var snap = WebOverdubReviewStateModel.Evaluate(input);
            Assert.Equal(expected, snap.State);
            Assert.False(string.IsNullOrWhiteSpace(snap.StatusLine));
            Assert.True(lines.Add(snap.StatusLine), $"Duplicate status line: {snap.StatusLine}");
            Assert.False(string.IsNullOrWhiteSpace(snap.PrimaryAction.Label));
            AssertDisabledHasReason(snap.ApproveSpanControl);
            AssertDisabledHasReason(snap.RejectSpanControl);
            AssertDisabledHasReason(snap.PlayBeforeControl);
            AssertDisabledHasReason(snap.PlayAfterControl);
            AssertDisabledHasReason(snap.ExportUniqueCopyControl);
        }
    }

    [Fact]
    public void DownloadsPageStateModel_CoversEveryStateAndGeneratesUniqueNames()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "clip.mp4", "clip (2).mp4" };
        Assert.Equal("clip (3).mp4", WebExportDownloadsStateModel.MakeUniqueFileName("clip.mp4", existing));
        Assert.Equal("fresh.wav", WebExportDownloadsStateModel.MakeUniqueFileName("fresh.wav", existing));

        var cases = new (WebExportDownloadsState Expected, WebExportDownloadsInput Input)[]
        {
            (WebExportDownloadsState.Unpaired, new(false, true, false, false, 1, 1)),
            (WebExportDownloadsState.BackendOffline, new(true, false, false, false, 1, 1)),
            (WebExportDownloadsState.Exporting, new(true, true, false, true, 1, 1)),
            (WebExportDownloadsState.GuestReadOnly, new(false, true, true, false, 2, 1)),
            (WebExportDownloadsState.Empty, new(true, true, false, false, 0, 0)),
            (WebExportDownloadsState.Ready, new(true, true, false, false, 3, 2)),
        };

        var lines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (expected, input) in cases)
        {
            var snap = WebExportDownloadsStateModel.Evaluate(input);
            Assert.Equal(expected, snap.State);
            Assert.True(snap.NeverDeletesUserMedia);
            Assert.True(lines.Add(snap.StatusLine), $"Duplicate status line: {snap.StatusLine}");
            AssertDisabledHasReason(snap.DownloadFileControl);
            AssertDisabledHasReason(snap.ClearCacheControl);
        }
    }

    [Fact]
    public void BackendRestartStateModel_CoversEveryStateAndConfirmDialog()
    {
        var cases = new (WebBackendRestartState Expected, WebBackendRestartInput Input)[]
        {
            (WebBackendRestartState.Unpaired, new(false, false, false, false, true, false, 0)),
            (WebBackendRestartState.GuestReadOnly, new(false, true, false, false, true, false, 0)),
            (WebBackendRestartState.Restarting, new(true, false, true, false, true, false, 0)),
            (WebBackendRestartState.ConfirmRestart, new(true, false, false, true, true, false, 2)),
            (WebBackendRestartState.Offline, new(true, false, false, false, false, false, 0)),
            (WebBackendRestartState.Degraded, new(true, false, false, false, true, true, 0, "Worker timeout")),
            (WebBackendRestartState.Healthy, new(true, false, false, false, true, false, 0)),
        };

        var lines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (expected, input) in cases)
        {
            var snap = WebBackendRestartStateModel.Evaluate(input);
            Assert.Equal(expected, snap.State);
            Assert.True(lines.Add(snap.StatusLine), $"Duplicate status line: {snap.StatusLine}");
            AssertDisabledHasReason(snap.RestartButtonControl);
            AssertDisabledHasReason(snap.ConfirmRestartControl);
            AssertDisabledHasReason(snap.CancelRestartControl);
            AssertDisabledHasReason(snap.RefreshHealthControl);

            if (expected == WebBackendRestartState.ConfirmRestart)
            {
                Assert.True(snap.RequiresConfirmationDialog);
                Assert.Contains("2 active job", snap.ConfirmDialogMessage);
                Assert.True(snap.ConfirmRestartControl.IsEnabled);
                Assert.True(snap.CancelRestartControl.IsEnabled);
            }
            else
            {
                Assert.False(snap.RequiresConfirmationDialog);
            }
        }
    }

    private static void AssertDisabledHasReason(WebGuardedControl control)
    {
        if (!control.IsEnabled)
        {
            Assert.False(string.IsNullOrWhiteSpace(control.DisabledReason));
        }
    }
}
