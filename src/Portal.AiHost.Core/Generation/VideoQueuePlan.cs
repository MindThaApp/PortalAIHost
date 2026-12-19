using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Generation;

/// <summary>
/// The video queue options of a job request: draft or final priority, a trim of the clip start, and the rough time estimate
/// of <c>POST /host/video/jobs?dry_run=true</c>. Pure: no I/O, so every rule is unit tested.
/// </summary>
public static class VideoQueuePlan
{
    /// <summary>Seconds of work per megapixel, frame and step. A fixed rate, not measured on this PC.</summary>
    public const double BuiltInSecondsPerUnit = 0.12;

    /// <summary>Longest start trim a request may ask for (an hour).</summary>
    public const double MaxTrimSeconds = 3600;

    public static bool IsDraft(string? priority) =>
        string.Equals(priority, GenerationPriorities.Draft, StringComparison.Ordinal);

    /// <summary>Refuses an unknown priority and a trim that cannot work. Image jobs take neither option.</summary>
    public static void Validate(GenerationJobRequest r, bool video)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.Priority is not null && r.Priority is not (GenerationPriorities.Draft or GenerationPriorities.Final))
        {
            throw Bad("priority", "priority is draft or final.");
        }

        if (!video)
        {
            if (r.Priority is not null)
            {
                throw Bad("priority", "priority is for video jobs only.");
            }

            if (r.TrimStartSeconds is not null)
            {
                throw Bad("trim_start_seconds", "trim_start_seconds is for video jobs only.");
            }

            return;
        }

        if (r.TrimStartSeconds is { } trim)
        {
            if (double.IsNaN(trim) || double.IsInfinity(trim) || trim < 0 || trim > MaxTrimSeconds)
            {
                throw Bad("trim_start_seconds", $"trim_start_seconds is 0 to {MaxTrimSeconds:0} seconds.");
            }

            if (trim > 0 && !string.Equals(r.Container, GenerationContainers.Mp4, StringComparison.Ordinal))
            {
                throw Bad("trim_start_seconds", "trim_start_seconds needs container mp4.");
            }
        }
    }

    /// <summary>A draft lowers the values the request sets (steps, frames, width, height); values left out stay the model's.</summary>
    public static void ApplyDraft(GenerationJobRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (!IsDraft(r.Priority))
        {
            return;
        }

        r.Steps = Cap(r.Steps, GenerationPriorities.DraftMaxSteps);
        r.Frames = Cap(r.Frames, GenerationPriorities.DraftMaxFrames);
        r.Width = Cap(r.Width, GenerationPriorities.DraftMaxSide);
        r.Height = Cap(r.Height, GenerationPriorities.DraftMaxSide);
    }

    /// <summary>The trim of a clip of <paramref name="clipSeconds"/>: the seconds that remain (never below zero).</summary>
    public static double OutputSeconds(int frames, int fps, double? trimStartSeconds)
    {
        var clip = fps > 0 ? (double)frames / fps : 0;
        return Math.Round(Math.Max(0, clip - Math.Max(0, trimStartSeconds ?? 0)), 2);
    }

    public static GenerationEstimate Estimate(string model, string? priority, int width, int height, int steps, int frames, int fps,
        double? trimStartSeconds, string? backend = null, Func<double, double?>? costOf = null)
    {
        var megapixels = (double)width * height / 1_000_000d;
        var seconds = Math.Round(megapixels * Math.Max(frames, 1) * Math.Max(steps, 1) * BuiltInSecondsPerUnit, 1);
        return new GenerationEstimate
        {
            Model = model,
            Priority = IsDraft(priority) ? GenerationPriorities.Draft : GenerationPriorities.Final,
            Width = width,
            Height = height,
            Steps = steps,
            Frames = frames,
            Fps = fps,
            OutputSeconds = OutputSeconds(frames, fps, trimStartSeconds),
            TrimStartSeconds = trimStartSeconds is > 0 ? trimStartSeconds : null,
            SecondsTotal = seconds,
            Backend = backend,
            EstimatedCostUsd = costOf?.Invoke(seconds),
            CostBasis = costOf is null ? null : "built_in_rate",
        };
    }

    private static int? Cap(int? value, int max) => value is { } v ? Math.Min(v, max) : null;

    private static ApiException Bad(string param, string message) => new(ErrorCodes.InvalidRequest, message, param);
}
