using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine;
using Xunit;

namespace Portal.AiHost.Engine.Tests;

public sealed class FfmpegArgsTrimStartTests
{
    private static readonly FfmpegMediaInfo DefaultInfo = new(1280, 720, "24/1", 5.0);

    [Fact]
    public void Join_WithoutTrimStart_KeepsOriginalArgsAndDuration()
    {
        var plan = new MediaJoinPlan(
            Clips: [@"C:\clips\a.mp4", @"C:\clips\b.mp4"],
            Transitions: [new MediaTransition(MediaTransitions.Cut, 0)],
            Audio: [],
            Duck: false);

        var args = FfmpegArgs.Join(plan, DefaultInfo, [5.0, 4.0], @"C:\out\joined.mp4", out var total);

        Assert.Equal(9.0, total, precision: 3);
        Assert.DoesNotContain("-ss", args);
        Assert.Contains("-n", args);
    }

    [Fact]
    public void Join_WithTrimStart_PlacesSsBeforeInputAndAdjustsCrossfadeOffset()
    {
        var plan = new MediaJoinPlan(
            Clips: [@"C:\clips\a.mp4", @"C:\clips\b.mp4"],
            Transitions: [new MediaTransition(MediaTransitions.Crossfade, 0.5)],
            Audio: [],
            Duck: false,
            TrimStartSeconds: [1.5, 0.5]);

        // Effective durations: 5.0 - 1.5 = 3.5s, and 4.0 - 0.5 = 3.5s.
        // Crossfade 0.5s => offset = 3.5 - 0.5 = 3.0s, total = 3.5 + 3.5 - 0.5 = 6.5s.
        var args = FfmpegArgs.Join(plan, DefaultInfo, [5.0, 4.0], @"C:\out\joined.mp4", out var total);

        Assert.Equal(6.5, total, precision: 3);
        Assert.Contains("-n", args);

        var ssIndices = args
            .Select((v, idx) => (v, idx))
            .Where(x => x.v == "-ss")
            .Select(x => x.idx)
            .ToList();
        Assert.Equal(2, ssIndices.Count);
        Assert.Equal("1.5", args[ssIndices[0] + 1]);
        Assert.Equal("0.5", args[ssIndices[1] + 1]);

        var filterIndex = args.ToList().IndexOf("-filter_complex");
        Assert.True(filterIndex >= 0);
        var filter = args[filterIndex + 1];
        Assert.Contains("xfade=transition=fade:duration=0.5:offset=3", filter);
    }

    [Fact]
    public void Join_WithZeroTrimOnSecondClip_OnlyEmitsSsForTrimmedClip()
    {
        var plan = new MediaJoinPlan(
            Clips: [@"C:\clips\a.mp4", @"C:\clips\b.mp4"],
            Transitions: [new MediaTransition(MediaTransitions.Cut, 0)],
            Audio: [],
            Duck: false,
            TrimStartSeconds: [1.0, 0.0]);

        var args = FfmpegArgs.Join(plan, DefaultInfo, [5.0, 4.0], @"C:\out\joined.mp4", out var total);

        Assert.Equal(8.0, total, precision: 3);
        Assert.Single(args, a => a == "-ss");
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(5.0)]
    [InlineData(6.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Join_WithInvalidTrimStart_ThrowsArgumentException(double badTrim)
    {
        var plan = new MediaJoinPlan(
            Clips: [@"C:\clips\a.mp4"],
            Transitions: [],
            Audio: [],
            Duck: false,
            TrimStartSeconds: [badTrim]);

        Assert.Throws<ArgumentException>(() =>
            FfmpegArgs.Join(plan, DefaultInfo, [5.0], @"C:\out\joined.mp4", out _));
    }

    [Fact]
    public void Join_WithMismatchedTrimStartCount_ThrowsArgumentException()
    {
        var plan = new MediaJoinPlan(
            Clips: [@"C:\clips\a.mp4", @"C:\clips\b.mp4"],
            Transitions: [new MediaTransition(MediaTransitions.Cut, 0)],
            Audio: [],
            Duck: false,
            TrimStartSeconds: [0.5]);

        Assert.Throws<ArgumentException>(() =>
            FfmpegArgs.Join(plan, DefaultInfo, [5.0, 4.0], @"C:\out\joined.mp4", out _));
    }
}
