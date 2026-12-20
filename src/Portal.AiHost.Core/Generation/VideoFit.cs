using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Planning;

namespace Portal.AiHost.Core.Generation;

/// <summary>
/// Works out <c>GET /host/video/fit</c> from the catalogue, the engine state and the host's own fit check
/// (<c>AiHostRuntime.FitOf</c>, the same planner that refuses loads). Pure: nothing here reads the disk or the hardware.
/// </summary>
public static class VideoFit
{
    /// <summary>Models that have been run end to end on this host. Everything else is listed but unavailable.</summary>
    public static readonly IReadOnlySet<string> VerifiedModels = new HashSet<string>(StringComparer.Ordinal) { "wan2.1-t2v-1.3b" };

    /// <summary>
    /// Timed runs, keyed by model id. A run is only quoted for a card of the size it was timed on (MinVramBytes to MaxVramBytes).
    /// Wan 2.1 1.3B: AMD Radeon RX 6600 (8 GB, Vulkan), 832x480, 17 frames, 15 steps, 274 s wall from a warm start
    /// (about 14.6 s a step plus 45 s of picture decoding), peak card memory 7.45 GiB.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, MeasuredClip> Measured = new Dictionary<string, MeasuredClip>(StringComparer.Ordinal)
    {
        ["wan2.1-t2v-1.3b"] = new(274, 832, 480, 17, 7L << 30, 10L << 30),
    };

    public sealed record MeasuredClip(int Seconds, int Width, int Height, int Frames, long MinVramBytes = 0, long MaxVramBytes = long.MaxValue);

    public sealed record Input(
        IReadOnlyList<CatalogueEntry> Catalogue,
        IReadOnlySet<string> InstalledIds,
        GenerationEngineCheck Engine,
        Func<CatalogueEntry, bool> EngineSupports,
        Func<CatalogueEntry, FitResult> FitOf,
        string? GpuName,
        long? VramBytes);

    public static VideoFitReport Build(Input i)
    {
        var report = new VideoFitReport
        {
            Hardware = new VideoFitHardware { GpuName = i.GpuName, VramBytes = i.VramBytes, HasGpu = i.VramBytes is > 0 },
            Engine = new VideoFitEngine { Present = i.Engine.Present, GpuBuild = i.Engine.GpuBuild, Reason = i.Engine.Present ? null : "engine_missing" },
        };

        var rows = new List<(VideoFitModel Row, double Quality)>();
        foreach (var e in i.Catalogue.Where(x => x.Kind == ModelKinds.Video))
        {
            var fit = i.FitOf(e);
            var verdict = Verdict(fit, report.Hardware.HasGpu);
            var row = new VideoFitModel
            {
                Id = e.Id,
                DisplayName = e.DisplayName,
                Family = e.Family,
                Quant = e.Quant,
                Licence = e.Licence.Spdx,
                Installed = i.InstalledIds.Contains(e.Id),
                DownloadSizeBytes = e.Files.Sum(f => f.Size),
                Fit = verdict,
                FitReason = verdict == VideoFitVerdicts.FitsFully ? null : fit.Reason,
                Features = FeaturesOf(e),
                AudioToVideo = false,
            };
            if (Measured.TryGetValue(e.Id, out var m) && i.VramBytes is { } card && card >= m.MinVramBytes && card <= m.MaxVramBytes)
            {
                row.EstSecondsPerClip = m.Seconds;
                row.EstSource = "measured";
                row.EstClip = new VideoFitClip { Width = m.Width, Height = m.Height, Frames = m.Frames };
            }

            (row.Available, row.UnavailableReason) = Availability(e, verdict, i);
            rows.Add((row, e.Quality));
        }

        report.Models = rows.Select(r => r.Row).ToList();
        report.Recommended = rows
            .Where(r => VerifiedModels.Contains(r.Row.Id) && r.Row.Fit is VideoFitVerdicts.FitsFully or VideoFitVerdicts.FitsPartial)
            .OrderBy(r => r.Row.Fit == VideoFitVerdicts.FitsFully ? 0 : 1)
            .ThenByDescending(r => r.Quality)
            .Select(r => r.Row.Id)
            .FirstOrDefault();
        return report;
    }

    private static string Verdict(FitResult fit, bool hasGpu) => fit.Level switch
    {
        FitLevels.Yes => VideoFitVerdicts.FitsFully,
        FitLevels.Tight => VideoFitVerdicts.FitsPartial,
        FitLevels.No when fit.Reason == FitReasons.NeedsGpu || !hasGpu => VideoFitVerdicts.CpuOnly,
        FitLevels.No => VideoFitVerdicts.TooBig,
        _ => VideoFitVerdicts.Unknown,
    };

    private static (bool, string?) Availability(CatalogueEntry e, string verdict, Input i)
    {
        if (!e.Available)
        {
            return (false, "coming_soon");
        }

        if (!VerifiedModels.Contains(e.Id))
        {
            return (false, "not_verified");
        }

        if (!i.Engine.Present || !i.EngineSupports(e))
        {
            return (false, "engine_missing");
        }

        return verdict == VideoFitVerdicts.TooBig ? (false, "too_big") : (true, null);
    }

    private static List<string> FeaturesOf(CatalogueEntry e)
    {
        var g = e.Generation;
        var list = new List<string>(3);
        if (g?.ImageToVideo == true)
        {
            list.Add(VideoFeatureNames.ImageToVideo);
        }

        if (g?.FirstLastFrame == true)
        {
            list.Add(VideoFeatureNames.FirstLastFrame);
        }

        return list;
    }
}
