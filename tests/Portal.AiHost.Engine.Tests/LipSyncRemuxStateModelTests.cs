using Portal.AiHost.Engine;
using Xunit;

namespace Portal.AiHost.Engine.Tests;

public sealed class LipSyncRemuxStateModelTests
{
    [Fact]
    public void Evaluate_CoversEveryStateWithUniqueStatusLinesAndTooltips()
    {
        var cases = new (LipSyncRemuxState Expected, LipSyncRemuxInput Input)[]
        {
            (LipSyncRemuxState.FfmpegMissing, new(false, true, true, false)),
            (LipSyncRemuxState.SourceVideoMissing, new(true, false, true, false)),
            (LipSyncRemuxState.DubbedAudioMissing, new(true, true, false, false)),
            (LipSyncRemuxState.Remuxing, new(true, true, true, true)),
            (LipSyncRemuxState.Failed, new(true, true, true, false, "Encoder exited with code 1")),
            (LipSyncRemuxState.Ready, new(true, true, true, false)),
        };

        var lines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (expected, input) in cases)
        {
            var view = LipSyncRemuxStateModel.Evaluate(input);
            Assert.Equal(expected, view.State);
            Assert.True(view.NeverOverwritesSource);
            Assert.False(string.IsNullOrWhiteSpace(view.StatusLine));
            Assert.True(lines.Add(view.StatusLine), $"Duplicate status line: {view.StatusLine}");
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionLabel));
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionTooltip));

            if (!view.CanStartRemux)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.StartDisabledReason));
            }

            if (!view.CanCancelRemux)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.CancelDisabledReason));
            }
        }
    }

    [Fact]
    public void CreateUniqueRemuxOutputPath_NeverOverwritesSourceOrExistingOutputs()
    {
        var source = @"C:\media\scene1.mp4";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\media\scene1-lipsync.mp4",
            @"C:\media\scene1-lipsync (2).mp4",
        };

        var output = LipSyncRemuxStateModel.CreateUniqueRemuxOutputPath(source, existing);

        Assert.Equal(@"C:\media\scene1-lipsync (3).mp4", output);
        Assert.NotEqual(source, output);
    }
}
