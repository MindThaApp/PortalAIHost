using Portal.AiHost.Engine;
using Xunit;

namespace Portal.AiHost.Engine.Tests;

public sealed class FfmpegTrimTests
{
    private static readonly string In = Path.Combine(Path.GetTempPath(), "trim-in.avi");
    private static readonly string Out = Path.Combine(Path.GetTempPath(), "trim-out.mp4");

    [Fact]
    public void A_trim_adds_an_output_seek_after_the_input_and_never_writes_over_it()
    {
        var args = FfmpegArgs.ConvertToMp4(In, Out, null, 1.5);
        var i = args.ToList().IndexOf("-i");
        var ss = args.ToList().IndexOf("-ss");
        Assert.True(i >= 0 && ss > i, "-ss must come after -i (an exact cut of the new file).");
        Assert.Equal("1.5", args[ss + 1]);
        Assert.Contains("-n", args);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void No_trim_means_no_seek(double trim) =>
        Assert.DoesNotContain("-ss", FfmpegArgs.ConvertToMp4(In, Out, null, trim));
}
