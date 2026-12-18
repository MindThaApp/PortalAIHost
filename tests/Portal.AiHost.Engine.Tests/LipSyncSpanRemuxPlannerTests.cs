using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine.Video;

namespace Portal.AiHost.Engine.Tests;

public sealed class LipSyncSpanRemuxPlannerTests
{
    private const string OriginalVideo = @"C:\media\source\interview.mp4";
    private const string ReplacementAudio = @"C:\media\dub\interview_fr.wav";
    private const string WorkDir = @"C:\media\.work\lipsync_001";
    private const string DesiredOut = @"C:\media\exports\interview_synced.mp4";
    private const string Span1 = @"C:\media\.work\lipsync_001\span_1.mp4";
    private const string Span2 = @"C:\media\.work\lipsync_001\span_2.mp4";

    private static string After(IReadOnlyList<string> args, string flag)
    {
        var idx = args.ToList().IndexOf(flag);
        Assert.True(idx >= 0 && idx + 1 < args.Count, $"Expected flag '{flag}' in args.");
        return args[idx + 1];
    }

    [Fact]
    public void SingleMiddleSpanBuildsLeadingAndTrailingTrimsAndNonDestructiveConcat()
    {
        var request = new LipSyncRemuxRequest(
            OriginalVideo,
            OriginalDurationSeconds: 12.5,
            Spans: [new LipSyncSpanClip(Span1, 3.0, 7.5)],
            WorkDirectory: WorkDir,
            DesiredOutputPath: DesiredOut);

        var plan = LipSyncSpanRemuxPlanner.BuildPlan(request, _ => false);

        Assert.Equal(DesiredOut, plan.FinalOutputPath);
        Assert.Equal(3, plan.Segments.Count);

        Assert.False(plan.Segments[0].IsLipSynced);
        Assert.Equal(0.0, plan.Segments[0].StartSeconds, 6);
        Assert.Equal(3.0, plan.Segments[0].EndSeconds, 6);

        Assert.True(plan.Segments[1].IsLipSynced);
        Assert.Equal(Span1, plan.Segments[1].SourcePath);
        Assert.Equal(3.0, plan.Segments[1].StartSeconds, 6);
        Assert.Equal(7.5, plan.Segments[1].EndSeconds, 6);

        Assert.False(plan.Segments[2].IsLipSynced);
        Assert.Equal(7.5, plan.Segments[2].StartSeconds, 6);
        Assert.Equal(12.5, plan.Segments[2].EndSeconds, 6);

        Assert.Equal(2, plan.TrimSteps.Count);

        var leadArgs = plan.TrimSteps[0].FfmpegArgs;
        Assert.Contains("-n", leadArgs);
        Assert.Equal("0", After(leadArgs, "-ss"));
        Assert.Equal("3", After(leadArgs, "-t"));
        Assert.Equal("file,pipe", After(leadArgs, "-protocol_whitelist"));
        Assert.Equal(OriginalVideo, After(leadArgs, "-i"));
        Assert.Equal(FfmpegArgs.VideoEncoder, After(leadArgs, "-c:v"));
        Assert.Equal("yuv420p", After(leadArgs, "-pix_fmt"));
        Assert.Equal("+cgop", After(leadArgs, "-flags"));
        Assert.Equal(plan.Segments[0].SegmentOutputPath, leadArgs[^1]);

        var tailArgs = plan.TrimSteps[1].FfmpegArgs;
        Assert.Contains("-n", tailArgs);
        Assert.Equal("7.5", After(tailArgs, "-ss"));
        Assert.Equal("5", After(tailArgs, "-t"));
        Assert.Equal(plan.Segments[2].SegmentOutputPath, tailArgs[^1]);

        var muxArgs = plan.ConcatAndMuxStep.FfmpegArgs;
        Assert.Contains("-n", muxArgs);
        Assert.Equal("concat", After(muxArgs, "-f"));
        Assert.Equal("0", After(muxArgs, "-safe"));
        Assert.Equal("copy", After(muxArgs, "-c:v"));
        Assert.Equal(FfmpegArgs.AudioEncoder, After(muxArgs, "-c:a"));
        Assert.Equal("+faststart", After(muxArgs, "-movflags"));
        Assert.Contains("1:a:0?", muxArgs);
        Assert.Contains(OriginalVideo, muxArgs);
        Assert.Equal(DesiredOut, muxArgs[^1]);

        var lines = plan.ConcatListContent.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Contains(plan.Segments[0].SegmentOutputPath, lines[0]);
        Assert.Contains(Span1, lines[1]);
        Assert.Contains(plan.Segments[2].SegmentOutputPath, lines[2]);
    }

    [Fact]
    public void UnsortedSpansAreOrderedAndInterleavedWithOriginalGaps()
    {
        var request = new LipSyncRemuxRequest(
            OriginalVideo,
            OriginalDurationSeconds: 20.0,
            Spans:
            [
                new LipSyncSpanClip(Span2, 12.0, 15.0),
                new LipSyncSpanClip(Span1, 2.0, 5.0),
            ],
            WorkDirectory: WorkDir,
            DesiredOutputPath: DesiredOut);

        var plan = LipSyncSpanRemuxPlanner.BuildPlan(request, _ => false);

        Assert.Equal(5, plan.Segments.Count);
        Assert.Equal([false, true, false, true, false], plan.Segments.Select(s => s.IsLipSynced).ToArray());
        Assert.Equal(Span1, plan.Segments[1].SourcePath);
        Assert.Equal(Span2, plan.Segments[3].SourcePath);
        Assert.Equal(3, plan.TrimSteps.Count);
        Assert.Equal("5", After(plan.TrimSteps[1].FfmpegArgs, "-ss"));
        Assert.Equal("7", After(plan.TrimSteps[1].FfmpegArgs, "-t"));
    }

    [Fact]
    public void FullDurationSpanProducesZeroTrimSteps()
    {
        var request = new LipSyncRemuxRequest(
            OriginalVideo,
            OriginalDurationSeconds: 8.0,
            Spans: [new LipSyncSpanClip(Span1, 0.0, 8.0)],
            WorkDirectory: WorkDir,
            DesiredOutputPath: DesiredOut);

        var plan = LipSyncSpanRemuxPlanner.BuildPlan(request, _ => false);

        Assert.Single(plan.Segments);
        Assert.True(plan.Segments[0].IsLipSynced);
        Assert.Empty(plan.TrimSteps);
        Assert.Contains("-n", plan.ConcatAndMuxStep.FfmpegArgs);
    }

    [Fact]
    public void AdjacentSpansDoNotEmitTinyGapTrims()
    {
        var request = new LipSyncRemuxRequest(
            OriginalVideo,
            OriginalDurationSeconds: 10.0,
            Spans:
            [
                new LipSyncSpanClip(Span1, 0.0, 5.0),
                new LipSyncSpanClip(Span2, 5.0, 10.0),
            ],
            WorkDirectory: WorkDir,
            DesiredOutputPath: DesiredOut);

        var plan = LipSyncSpanRemuxPlanner.BuildPlan(request, _ => false);

        Assert.Equal(2, plan.Segments.Count);
        Assert.All(plan.Segments, s => Assert.True(s.IsLipSynced));
        Assert.Empty(plan.TrimSteps);
    }

    [Fact]
    public void ReplacementAudioIsMappedDirectlyIntoConcatAndMux()
    {
        var request = new LipSyncRemuxRequest(
            OriginalVideo,
            OriginalDurationSeconds: 10.0,
            Spans: [new LipSyncSpanClip(Span1, 1.0, 4.0)],
            WorkDirectory: WorkDir,
            DesiredOutputPath: DesiredOut,
            ReplacementAudioPath: ReplacementAudio);

        var plan = LipSyncSpanRemuxPlanner.BuildPlan(request, _ => false);
        var muxArgs = plan.ConcatAndMuxStep.FfmpegArgs;

        Assert.Contains(ReplacementAudio, muxArgs);
        Assert.Contains("1:a:0", muxArgs);
        Assert.DoesNotContain("1:a:0?", muxArgs);
    }

    [Fact]
    public void ResolveUniqueOutputPathAppendsNumericSuffixWhenExistingOrCollidingWithInput()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            DesiredOut,
            @"C:\media\exports\interview_synced (2).mp4",
        };

        var resolved = LipSyncSpanRemuxPlanner.ResolveUniqueOutputPath(DesiredOut, existing.Contains);
        Assert.Equal(@"C:\media\exports\interview_synced (3).mp4", resolved);

        var requestSameAsOriginal = new LipSyncRemuxRequest(
            OriginalVideo,
            OriginalDurationSeconds: 10.0,
            Spans: [new LipSyncSpanClip(Span1, 2.0, 4.0)],
            WorkDirectory: WorkDir,
            DesiredOutputPath: OriginalVideo);

        var plan = LipSyncSpanRemuxPlanner.BuildPlan(requestSameAsOriginal, _ => false);
        Assert.Equal(@"C:\media\source\interview (2).mp4", plan.FinalOutputPath);
        Assert.NotEqual(OriginalVideo, plan.FinalOutputPath);
    }

    [Fact]
    public void ConcatLineEscapesSingleQuotes()
    {
        var quoted = @"C:\media\owner's clips\span'1.mp4";
        var line = LipSyncSpanRemuxPlanner.ConcatLine(quoted);
        Assert.Equal(@"file 'C:\media\owner'\''s clips\span'\''1.mp4'", line);
    }

    [Fact]
    public void CustomEncodeSettingsAreForwardedToTrimSteps()
    {
        var encode = new MediaEncodeSettings(Codec: EncodeValues.H264, EncoderId: "h264_nvenc", Preset: EncodeValues.Fast, RateMode: EncodeValues.Quality, Quality: 70, Kbps: null, MaxKbps: null);
        var request = new LipSyncRemuxRequest(
            OriginalVideo,
            OriginalDurationSeconds: 10.0,
            Spans: [new LipSyncSpanClip(Span1, 3.0, 6.0)],
            WorkDirectory: WorkDir,
            DesiredOutputPath: DesiredOut,
            Encode: encode);

        var plan = LipSyncSpanRemuxPlanner.BuildPlan(request, _ => false);
        var trimArgs = plan.TrimSteps[0].FfmpegArgs;
        Assert.Equal("h264_nvenc", After(trimArgs, "-c:v"));
        Assert.Equal("yuv420p", After(trimArgs, "-pix_fmt"));
    }

    [Theory]
    [InlineData("relative.mp4")]
    [InlineData("http://example.com/v.mp4")]
    [InlineData("pipe:0")]
    public void InvalidMediaPathsAreRejected(string badPath)
    {
        var request = new LipSyncRemuxRequest(
            badPath,
            OriginalDurationSeconds: 10.0,
            Spans: [new LipSyncSpanClip(Span1, 1.0, 2.0)],
            WorkDirectory: WorkDir,
            DesiredOutputPath: DesiredOut);

        Assert.Throws<ArgumentException>(() => LipSyncSpanRemuxPlanner.BuildPlan(request, _ => false));
    }

    [Fact]
    public void OverlappingOrOutOfRangeOrEmptySpansAreRejected()
    {
        var emptyRequest = new LipSyncRemuxRequest(OriginalVideo, 10.0, [], WorkDir, DesiredOut);
        Assert.Throws<ArgumentException>(() => LipSyncSpanRemuxPlanner.BuildPlan(emptyRequest, _ => false));

        var overlapRequest = new LipSyncRemuxRequest(
            OriginalVideo,
            10.0,
            [new LipSyncSpanClip(Span1, 2.0, 5.0), new LipSyncSpanClip(Span2, 4.5, 7.0)],
            WorkDir,
            DesiredOut);
        Assert.Throws<ArgumentException>(() => LipSyncSpanRemuxPlanner.BuildPlan(overlapRequest, _ => false));

        var outOfRangeRequest = new LipSyncRemuxRequest(
            OriginalVideo,
            10.0,
            [new LipSyncSpanClip(Span1, 8.0, 10.5)],
            WorkDir,
            DesiredOut);
        Assert.Throws<ArgumentOutOfRangeException>(() => LipSyncSpanRemuxPlanner.BuildPlan(outOfRangeRequest, _ => false));

        var zeroDurationRequest = new LipSyncRemuxRequest(
            OriginalVideo,
            0.0,
            [new LipSyncSpanClip(Span1, 0.0, 1.0)],
            WorkDir,
            DesiredOut);
        Assert.Throws<ArgumentOutOfRangeException>(() => LipSyncSpanRemuxPlanner.BuildPlan(zeroDurationRequest, _ => false));
    }
}
