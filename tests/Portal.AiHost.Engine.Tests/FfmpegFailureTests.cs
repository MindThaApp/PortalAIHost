using Portal.AiHost.Contracts;
using Portal.AiHost.Engine;

namespace Portal.AiHost.Engine.Tests;

public sealed class FfmpegFailureTests
{
    [Theory]
    [InlineData("[aac_mf @ 000001f0] could not find any MFT for the given media type")]
    [InlineData("[aac_mf @ 000001f0] Error while opening encoder for output stream #0:1")]
    [InlineData("Unknown encoder 'aac_mf'")]
    public void A_missing_windows_AAC_encoder_gets_its_own_code(string line)
    {
        var ex = FfmpegFailure.ToException(["frame=  10 fps=0", line], "ffmpeg failed (exit code 1).");

        Assert.Equal(ErrorCodes.AudioEncoderMissing, ex.ErrorCode);
        Assert.Contains("Media Feature Pack", ex.Message);
    }

    [Fact]
    public void Other_failures_stay_plain_engine_errors()
    {
        var ex = FfmpegFailure.ToException(["Invalid data found when processing input"], "ffmpeg failed (exit code 1).");

        Assert.Equal(ErrorCodes.EngineError, ex.ErrorCode);
    }

    [Fact]
    public void The_h264_encoder_failing_is_not_taken_for_the_audio_encoder()
    {
        Assert.False(FfmpegFailure.IsAacEncoderMissing(["[h264_mf @ 0000] Error while opening encoder"]));
    }
}
