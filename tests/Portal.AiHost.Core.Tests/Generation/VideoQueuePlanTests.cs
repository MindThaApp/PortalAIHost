using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Xunit;

namespace Portal.AiHost.Core.Tests.Generation;

public sealed class VideoQueuePlanTests
{
    private static GenerationJobRequest Req(Action<GenerationJobRequest>? tweak = null)
    {
        var r = new GenerationJobRequest { Prompt = "a clip" };
        tweak?.Invoke(r);
        return r;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("draft")]
    [InlineData("final")]
    public void A_known_priority_is_accepted_for_video(string? priority) =>
        VideoQueuePlan.Validate(Req(r => r.Priority = priority), video: true);

    [Fact]
    public void An_unknown_priority_is_refused()
    {
        var ex = Assert.Throws<ApiException>(() => VideoQueuePlan.Validate(Req(r => r.Priority = "rush"), video: true));
        Assert.Equal("priority", ex.Param);
    }

    [Fact]
    public void Image_jobs_take_neither_option()
    {
        Assert.Throws<ApiException>(() => VideoQueuePlan.Validate(Req(r => r.Priority = "draft"), video: false));
        Assert.Throws<ApiException>(() => VideoQueuePlan.Validate(Req(r => r.TrimStartSeconds = 1), video: false));
        VideoQueuePlan.Validate(Req(), video: false);
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(3601.0)]
    public void A_trim_outside_range_is_refused(double trim) =>
        Assert.Throws<ApiException>(() => VideoQueuePlan.Validate(Req(r => { r.TrimStartSeconds = trim; r.Container = GenerationContainers.Mp4; }), video: true));

    [Fact]
    public void A_trim_needs_mp4_and_zero_is_always_fine()
    {
        var ex = Assert.Throws<ApiException>(() => VideoQueuePlan.Validate(Req(r => r.TrimStartSeconds = 1.5), video: true));
        Assert.Equal("trim_start_seconds", ex.Param);
        VideoQueuePlan.Validate(Req(r => r.TrimStartSeconds = 0), video: true);
        VideoQueuePlan.Validate(Req(r => { r.TrimStartSeconds = 1.5; r.Container = GenerationContainers.Mp4; }), video: true);
    }

    [Fact]
    public void A_draft_caps_the_values_it_is_given_and_leaves_the_rest()
    {
        var r = Req(x => { x.Priority = "draft"; x.Steps = 50; x.Frames = 121; x.Width = 1280; x.Height = 480; });
        VideoQueuePlan.ApplyDraft(r);
        Assert.Equal(GenerationPriorities.DraftMaxSteps, r.Steps);
        Assert.Equal(GenerationPriorities.DraftMaxFrames, r.Frames);
        Assert.Equal(GenerationPriorities.DraftMaxSide, r.Width);
        Assert.Equal(480, r.Height);

        var small = Req(x => { x.Priority = "draft"; x.Steps = 4; });
        VideoQueuePlan.ApplyDraft(small);
        Assert.Equal(4, small.Steps);
        Assert.Null(small.Frames);
    }

    [Fact]
    public void A_final_job_is_never_capped()
    {
        var r = Req(x => { x.Priority = "final"; x.Steps = 50; x.Frames = 121; });
        VideoQueuePlan.ApplyDraft(r);
        Assert.Equal(50, r.Steps);
        Assert.Equal(121, r.Frames);
    }

    [Fact]
    public void The_estimate_scales_with_work_and_a_draft_is_cheaper()
    {
        var final = VideoQueuePlan.Estimate("m", "final", 1024, 576, 30, 81, 16, null);
        var draft = VideoQueuePlan.Estimate("m", "draft", 512, 288, 12, 33, 16, null);
        Assert.Equal("built_in_rate", final.Basis);
        Assert.Equal("final", final.Priority);
        Assert.Equal("draft", draft.Priority);
        Assert.True(draft.SecondsTotal < final.SecondsTotal / 10);
        Assert.Equal(Math.Round(1024 * 576 / 1_000_000d * 81 * 30 * VideoQueuePlan.BuiltInSecondsPerUnit, 1), final.SecondsTotal);
    }

    [Fact]
    public void The_output_length_drops_by_the_trim_and_never_goes_below_zero()
    {
        Assert.Equal(5.06, VideoQueuePlan.OutputSeconds(81, 16, 0));
        Assert.Equal(3.06, VideoQueuePlan.OutputSeconds(81, 16, 2));
        Assert.Equal(0, VideoQueuePlan.OutputSeconds(81, 16, 99));
        Assert.Equal(0, VideoQueuePlan.OutputSeconds(81, 0, null));
        var est = VideoQueuePlan.Estimate("m", null, 512, 512, 10, 32, 16, 1);
        Assert.Equal(1, est.TrimStartSeconds);
        Assert.Equal(1.0, est.OutputSeconds);
        Assert.Null(VideoQueuePlan.Estimate("m", null, 512, 512, 10, 32, 16, 0).TrimStartSeconds);
    }
}
