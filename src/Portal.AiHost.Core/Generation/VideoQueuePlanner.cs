using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Generation;

/// <summary>Queue tier for video generation jobs: fast interactive drafts run ahead of overnight finals.</summary>
public enum VideoQueueTier
{
    Draft = 0,
    OvernightFinal = 1,
}

/// <summary>Quantization level used when estimating video model VRAM requirements.</summary>
public enum VideoModelQuantization
{
    Q4,
    Q8,
    Fp16,
}

/// <summary>A queued video generation job entry for deterministic scheduling.</summary>
public sealed record VideoQueueItem(
    string JobId,
    VideoQueueTier Tier,
    DateTimeOffset SubmittedAt,
    string ModelId,
    int Width,
    int Height,
    int Frames);

/// <summary>Input for a dry-run VRAM and duration estimate before queuing a video job.</summary>
public sealed record VideoDryRunRequest(
    VideoQueueTier Tier,
    double ParameterBillions,
    VideoModelQuantization Quantization,
    int Width,
    int Height,
    int Frames,
    int Steps,
    long AvailableVramMb,
    bool IsGpuAccelerated = true);

/// <summary>Result of a dry-run video job estimate (<c>POST /host/video/jobs?dry_run=true</c>).</summary>
public sealed record VideoDryRunEstimate(
    long EstimatedVramMb,
    double EstimatedSeconds,
    bool FitsInMemory,
    VideoQueueTier RecommendedTier,
    string? Warning);

/// <summary>
/// Pure queue-ordering and dry-run estimation helpers for Phase 3 video jobs (draft vs overnight final).
/// Reuses <see cref="RequestPriority"/> so draft jobs preempt overnight batch jobs without duplicating the scheduler.
/// </summary>
public static class VideoQueuePlanner
{
    /// <summary>Maps a video queue tier to the host scheduler's <see cref="RequestPriority"/>.</summary>
    public static RequestPriority ToRequestPriority(VideoQueueTier tier) =>
        tier == VideoQueueTier.Draft ? RequestPriority.Interactive : RequestPriority.Batch;

    /// <summary>
    /// Orders queued video jobs deterministically: <see cref="VideoQueueTier.Draft"/> first, then
    /// <see cref="VideoQueueTier.OvernightFinal"/>; within each tier, earliest <see cref="VideoQueueItem.SubmittedAt"/>
    /// first, breaking ties by ordinal <see cref="VideoQueueItem.JobId"/>.
    /// </summary>
    public static IReadOnlyList<VideoQueueItem> OrderQueue(IEnumerable<VideoQueueItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items
            .OrderBy(i => i.Tier)
            .ThenBy(i => i.SubmittedAt)
            .ThenBy(i => i.JobId, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Estimates VRAM (MB) and wall-clock time (seconds) for a video generation job without starting any process
    /// or writing any files.
    /// </summary>
    public static VideoDryRunEstimate EstimateDryRun(VideoDryRunRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ParameterBillions <= 0 || !double.IsFinite(request.ParameterBillions))
        {
            throw new ArgumentOutOfRangeException(nameof(request), "ParameterBillions must be positive.");
        }

        if (request.Width <= 0 || request.Height <= 0 || request.Frames <= 0 || request.Steps <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Width, Height, Frames, and Steps must be positive.");
        }

        if (request.AvailableVramMb < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "AvailableVramMb cannot be negative.");
        }

        var bytesPerParam = request.Quantization switch
        {
            VideoModelQuantization.Q4 => 0.55,
            VideoModelQuantization.Q8 => 1.05,
            VideoModelQuantization.Fp16 => 2.05,
            _ => 1.05,
        };

        // Model weights + latent/activation working set + VAE overhead.
        var weightsMb = request.ParameterBillions * 1000.0 * bytesPerParam;
        var megapixels = (request.Width * (double)request.Height) / 1_000_000.0;
        var activationMb = megapixels * request.Frames * 18.0;
        var vaeOverheadMb = 1200.0;
        var estimatedVramMb = (long)Math.Ceiling(weightsMb + activationMb + vaeOverheadMb);

        // Baseline throughput scales with model size, pixel count, frames, and diffusion steps.
        var baseSecondsPerStep = request.ParameterBillions * 0.14 * Math.Max(0.25, megapixels) * (request.Frames / 24.0);
        if (!request.IsGpuAccelerated)
        {
            baseSecondsPerStep *= 6.5;
        }

        var estimatedSeconds = Math.Max(1.0, Math.Round(baseSecondsPerStep * request.Steps, 1));
        var fits = request.AvailableVramMb == 0 || estimatedVramMb <= request.AvailableVramMb;
        var recommendedTier = fits ? request.Tier : VideoQueueTier.Draft;
        var warning = fits
            ? null
            : $"Estimated {estimatedVramMb} MB exceeds available {request.AvailableVramMb} MB memory; use Draft tier or lower resolution.";

        return new VideoDryRunEstimate(estimatedVramMb, estimatedSeconds, fits, recommendedTier, warning);
    }
}
