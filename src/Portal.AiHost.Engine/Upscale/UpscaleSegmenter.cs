namespace Portal.AiHost.Engine.Upscale;

/// <summary>A run of whole frames of the source range: <see cref="StartFrame"/> counts from the start of the range.</summary>
public sealed record UpscaleSegment(int Index, long StartFrame, int FrameCount);

/// <summary>Splits a clip into segments of whole frames (about 2-4 s each) so a stopped job loses at most one segment.</summary>
public static class UpscaleSegmenter
{
    public const double DefaultSegmentSeconds = 3;

    /// <summary>Frames in a range of <paramref name="seconds"/> at the rate (at least 1).</summary>
    public static long FrameCount(double seconds, int fpsNum, int fpsDen) =>
        Math.Max(1, (long)Math.Round(seconds * fpsNum / fpsDen, MidpointRounding.AwayFromZero));

    /// <summary>Frames of one full segment.</summary>
    public static int SegmentFrames(double segmentSeconds, int fpsNum, int fpsDen) =>
        (int)Math.Clamp(FrameCount(segmentSeconds, fpsNum, fpsDen), 1, 100_000);

    public static IReadOnlyList<UpscaleSegment> Plan(long totalFrames, int segmentFrames)
    {
        if (totalFrames < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(totalFrames));
        }

        if (segmentFrames < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(segmentFrames));
        }

        var list = new List<UpscaleSegment>();
        for (long start = 0; start < totalFrames; start += segmentFrames)
        {
            list.Add(new UpscaleSegment(list.Count, start, (int)Math.Min(segmentFrames, totalFrames - start)));
        }

        return list;
    }
}
