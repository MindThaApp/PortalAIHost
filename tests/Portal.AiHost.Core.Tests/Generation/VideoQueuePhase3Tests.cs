using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Xunit;

namespace Portal.AiHost.Core.Tests.Generation;

public sealed class VideoQueuePhase3Tests
{
    [Fact]
    public void OrderQueue_PlacesDraftAheadOfOvernightFinal_AndFifoWithinTier()
    {
        var t0 = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);
        var items = new[]
        {
            new VideoQueueItem("job-overnight-1", VideoQueueTier.OvernightFinal, t0, "wan2.2-14b", 1280, 720, 81),
            new VideoQueueItem("job-draft-2", VideoQueueTier.Draft, t0.AddMinutes(2), "wan2.2-5b", 832, 480, 49),
            new VideoQueueItem("job-draft-1", VideoQueueTier.Draft, t0.AddMinutes(1), "wan2.2-5b", 832, 480, 49),
            new VideoQueueItem("job-overnight-2", VideoQueueTier.OvernightFinal, t0.AddMinutes(3), "wan2.2-14b", 1280, 720, 81),
        };

        var ordered = VideoQueuePlanner.OrderQueue(items);

        Assert.Equal(
            ["job-draft-1", "job-draft-2", "job-overnight-1", "job-overnight-2"],
            ordered.Select(x => x.JobId).ToArray());
    }

    [Fact]
    public void ToRequestPriority_MapsDraftToInteractiveAndOvernightToBatch()
    {
        Assert.Equal(RequestPriority.Interactive, VideoQueuePlanner.ToRequestPriority(VideoQueueTier.Draft));
        Assert.Equal(RequestPriority.Batch, VideoQueuePlanner.ToRequestPriority(VideoQueueTier.OvernightFinal));
    }

    [Fact]
    public void EstimateDryRun_Draft5BFitsIn16GbVram_WithoutWarning()
    {
        var req = new VideoDryRunRequest(
            Tier: VideoQueueTier.Draft,
            ParameterBillions: 5.0,
            Quantization: VideoModelQuantization.Q8,
            Width: 832,
            Height: 480,
            Frames: 49,
            Steps: 20,
            AvailableVramMb: 16_384,
            IsGpuAccelerated: true);

        var est = VideoQueuePlanner.EstimateDryRun(req);

        Assert.True(est.FitsInMemory);
        Assert.Equal(VideoQueueTier.Draft, est.RecommendedTier);
        Assert.Null(est.Warning);
        Assert.True(est.EstimatedVramMb > 5000 && est.EstimatedVramMb < 16_384);
        Assert.True(est.EstimatedSeconds > 0);
    }

    [Fact]
    public void EstimateDryRun_Final14BFp16Exceeds16GbVram_RecommendsDraftWithWarning()
    {
        var req = new VideoDryRunRequest(
            Tier: VideoQueueTier.OvernightFinal,
            ParameterBillions: 14.0,
            Quantization: VideoModelQuantization.Fp16,
            Width: 1280,
            Height: 720,
            Frames: 81,
            Steps: 30,
            AvailableVramMb: 16_384,
            IsGpuAccelerated: true);

        var est = VideoQueuePlanner.EstimateDryRun(req);

        Assert.False(est.FitsInMemory);
        Assert.Equal(VideoQueueTier.Draft, est.RecommendedTier);
        Assert.NotNull(est.Warning);
        Assert.Contains("Draft", est.Warning);
    }

    [Fact]
    public void StateModel_EveryStateHasUniqueHonestStatusLineAndValidAction()
    {
        var cases = new (VideoQueueState Expected, VideoQueueSnapshot Snapshot)[]
        {
            (VideoQueueState.Unpaired, new(true, false, false, false, 0, 0, 0, 0)),
            (VideoQueueState.GuestReadOnly, new(true, false, true, false, 0, 1, 0, 1)),
            (VideoQueueState.BackendOffline, new(false, true, false, false, 0, 0, 0, 0)),
            (VideoQueueState.PausedForGaming, new(true, true, false, true, 0, 2, 0, 0)),
            (VideoQueueState.Error, new(true, true, false, false, 0, 0, 1, 0, "VRAM limit exceeded")),
            (VideoQueueState.Busy, new(true, true, false, false, 1, 3, 0, 2)),
            (VideoQueueState.Empty, new(true, true, false, false, 0, 0, 0, 0)),
            (VideoQueueState.Ready, new(true, true, false, false, 0, 2, 0, 1)),
        };

        var statusLines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (expected, snapshot) in cases)
        {
            var view = VideoQueueStateModel.Evaluate(snapshot);
            Assert.Equal(expected, view.State);
            Assert.False(string.IsNullOrWhiteSpace(view.StatusLine));
            Assert.True(statusLines.Add(view.StatusLine), $"Duplicate status line for {expected}: {view.StatusLine}");
            Assert.NotEqual(VideoQueuePrimaryAction.None, view.PrimaryAction);
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionLabel));
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionTooltip));

            if (!view.CanSubmitDraft)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.SubmitDisabledReason));
            }

            if (!view.CanCancelJob)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.CancelDisabledReason));
            }

            if (!view.CanRetryJob)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.RetryDisabledReason));
            }

            if (!view.CanClearFinished)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.ClearDisabledReason));
            }
        }
    }
}
