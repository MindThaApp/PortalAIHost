using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Planning;
using Xunit;

namespace Portal.AiHost.Core.Tests.Generation;

public sealed class VideoFitTests
{
    private const long GiB = 1L << 30;

    private static CatalogueEntry Video(string id, double quality = 1, bool available = true) => new()
    {
        Id = id,
        DisplayName = id,
        Family = "wan",
        Kind = ModelKinds.Video,
        Available = available,
        Quality = quality,
        Files = [new CatalogueFile { Name = id + ".gguf", Size = 6 * GiB }],
    };

    private static VideoFitReport Build(string level, string? reason, bool enginePresent, bool hasGpu = true, params CatalogueEntry[] entries) =>
        VideoFit.Build(new VideoFit.Input(
            entries,
            new HashSet<string>(),
            new GenerationEngineCheck(enginePresent, enginePresent, enginePresent ? null : "missing"),
            _ => enginePresent,
            _ => new FitResult(level, reason),
            hasGpu ? "AMD Radeon RX 6600" : null,
            hasGpu ? 8 * GiB : null));

    [Fact]
    public void Wan21_OnAnEightGibCard_FitsPartially_AndIsRecommended_ButNeedsTheEngine()
    {
        var r = Build(FitLevels.Tight, FitReasons.VramShort, enginePresent: false, hasGpu: true, Video("wan2.1-t2v-1.3b"), Video("wan2.2-ti2v-5b-q4", quality: 9));
        var wan21 = r.Models.Single(m => m.Id == "wan2.1-t2v-1.3b");
        Assert.Equal(VideoFitVerdicts.FitsPartial, wan21.Fit);
        Assert.Equal(FitReasons.VramShort, wan21.FitReason);
        Assert.False(wan21.Available);
        Assert.Equal("engine_missing", wan21.UnavailableReason);
        Assert.Equal("wan2.1-t2v-1.3b", r.Recommended);   // the unverified 5B model is never recommended, whatever its quality
        Assert.Equal("engine_missing", r.Engine.Reason);
        Assert.Equal(8 * GiB, r.Hardware.VramBytes);
    }

    [Fact]
    public void OtherModels_AreListedButUnavailable_NotVerified()
    {
        var r = Build(FitLevels.Yes, null, enginePresent: true, hasGpu: true, Video("wan2.2-ti2v-5b-q4"));
        var m = Assert.Single(r.Models);
        Assert.False(m.Available);
        Assert.Equal("not_verified", m.UnavailableReason);
        Assert.Null(r.Recommended);
    }

    [Fact]
    public void WithTheEngine_Wan21_IsAvailable_WithItsMeasuredTime()
    {
        var r = Build(FitLevels.Tight, FitReasons.VramShort, enginePresent: true, hasGpu: true, Video("wan2.1-t2v-1.3b"));
        var m = Assert.Single(r.Models);
        Assert.True(m.Available);
        Assert.Null(m.UnavailableReason);
        Assert.Equal("measured", m.EstSource);
        Assert.Equal(274, m.EstSecondsPerClip);
        Assert.Equal(832, m.EstClip!.Width);
        Assert.False(m.AudioToVideo);
        Assert.Equal(6 * GiB, m.DownloadSizeBytes);
    }

    [Theory]
    [InlineData(FitLevels.Yes, null, true, VideoFitVerdicts.FitsFully)]
    [InlineData(FitLevels.No, FitReasons.VramShort, true, VideoFitVerdicts.TooBig)]
    [InlineData(FitLevels.No, FitReasons.NeedsGpu, true, VideoFitVerdicts.CpuOnly)]
    [InlineData(FitLevels.No, FitReasons.RamShort, false, VideoFitVerdicts.CpuOnly)]
    [InlineData(FitLevels.Unknown, FitReasons.NoHardwareInfo, true, VideoFitVerdicts.Unknown)]
    public void Verdicts_MapTheHostsFitLevels(string level, string? reason, bool hasGpu, string expected)
    {
        var r = Build(level, reason, enginePresent: true, hasGpu, Video("wan2.1-t2v-1.3b"));
        Assert.Equal(expected, r.Models.Single().Fit);
    }

    [Fact]
    public void TooBig_IsNeverAvailable_AndNeverRecommended()
    {
        var r = Build(FitLevels.No, FitReasons.VramShort, enginePresent: true, hasGpu: true, Video("wan2.1-t2v-1.3b"));
        var m = r.Models.Single();
        Assert.False(m.Available);
        Assert.Equal("too_big", m.UnavailableReason);
        Assert.Null(r.Recommended);
    }

    [Fact]
    public void ComingSoon_EntriesSayWhy()
    {
        var r = Build(FitLevels.Yes, null, enginePresent: true, hasGpu: true, Video("wan2.1-t2v-1.3b", available: false));
        Assert.Equal("coming_soon", r.Models.Single().UnavailableReason);
    }

    [Theory]
    [InlineData(8_541_929_472L, true)]
    [InlineData(4L << 30, false)]
    [InlineData(24L << 30, false)]
    public void TheMeasuredTime_IsQuotedOnlyForACardOfTheSizeItWasTimedOn(long vram, bool quoted)
    {
        var r = VideoFit.Build(new VideoFit.Input(
            [Video("wan2.1-t2v-1.3b")], new HashSet<string>(),
            new GenerationEngineCheck(true, true, null), _ => true, _ => new FitResult(FitLevels.Tight, FitReasons.VramShort), "Card", vram));
        var m = r.Models.Single();
        Assert.Equal(quoted, m.EstSecondsPerClip is not null);
        Assert.Equal(quoted ? "measured" : "not_measured", m.EstSource);
        if (quoted)
        {
            Assert.Equal(17, m.EstClip!.Frames);
        }
    }

    [Fact]
    public void Report_RoundTripsThroughTheHostsJsonContext_WithSnakeCaseNames()
    {
        var r = Build(FitLevels.Tight, FitReasons.VramShort, enginePresent: false, hasGpu: true, Video("wan2.1-t2v-1.3b"));
        var json = System.Text.Json.JsonSerializer.Serialize(r, AiHostJsonContext.Default.VideoFitReport);
        Assert.Contains("\"download_size_bytes\"", json);
        Assert.Contains("\"unavailable_reason\":\"engine_missing\"", json);
        Assert.Contains("\"object\":\"video.fit\"", json);
        Assert.Contains("\"est_seconds_per_clip\":274", json);
    }
}
