using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine;
using Portal.AiHost.Engine.Upscale;

namespace PortalAIHost.Service;

/// <summary>
/// The video upscale pipeline for the job code: ffmpeg for the frames and segments, the ONNX helper for the pictures
/// (Fast and Balanced tiers). The model files come from the model store (catalogue kind "upscale").
/// </summary>
internal sealed class VideoUpscaleRunner(FfmpegRunner ffmpeg, string helperExePath, Func<IModelStore?> store, Action<string>? log = null) : IVideoUpscaler
{
    private readonly FfmpegVideoUpscaleMedia _media = new(ffmpeg);
    private readonly Lock _lock = new();
    private DateTime _cachedAt = DateTime.MinValue;
    private IReadOnlyList<StoredModel> _models = [];

    /// <summary>Catalogue ids per tier, best first.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> TierModels = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["fast"] = ["realesr-general-x4v3", "realesr-animevideov3"],
        ["balanced"] = ["realesrgan-x4plus", "realesrgan-x4plus-anime-6b"],
    };

    // Tile sizes match the catalogue entries: the compact models use 256, the large ones 192.
    private static int TileFor(string tier) => tier == "fast" ? 256 : 192;

    private string? ModelPath(string tier)
    {
        IReadOnlyList<StoredModel> models;
        lock (_lock)
        {
            if (DateTime.UtcNow - _cachedAt > TimeSpan.FromSeconds(5))
            {
                try
                {
                    _models = store()?.ListAsync(CancellationToken.None).GetAwaiter().GetResult() ?? [];
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    _models = [];
                }

                _cachedAt = DateTime.UtcNow;
            }

            models = _models;
        }

        foreach (var id in TierModels.GetValueOrDefault(tier) ?? [])
        {
            var m = models.FirstOrDefault(x => x.Id == id && x.IsComplete);
            var file = m?.Files.FirstOrDefault(f => f.Path.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase));
            if (file is not null && File.Exists(file.Path))
            {
                return file.Path;
            }
        }

        return null;
    }

    public string? Blocker(string tier) =>
        !ffmpeg.Available ? "no_ffmpeg" : !File.Exists(helperExePath) ? "no_engine" : ModelPath(tier) is null ? "no_model" : null;

    public async Task<VideoClipInfo?> ProbeAsync(string path, CancellationToken ct)
    {
        var info = await _media.ProbeAsync(path, ct).ConfigureAwait(false);
        return info is null ? null : new VideoClipInfo(info.DurationSeconds, info.Width, info.Height, info.Fps);
    }

    public async Task RunAsync(VideoUpscaleRun run, IProgress<VideoUpscaleProgressInfo>? progress, CancellationToken ct)
    {
        var model = ModelPath(run.Tier) ?? throw new EngineException("model_not_installed", "No upscale model is installed for this tier.");
        var helper = new UpscaleHelper(helperExePath);
        await using var engine = new OnnxUpscaleEngine(run.Tier, new HelperFrameUpscaler(helper, helperExePath, TileFor(run.Tier), 16, 0),
            _ => model, run.Device);
        var job = new VideoUpscaleJob(run.InputPath, run.JobDir, run.OutputPath, model, run.Scale, run.TargetHeight, run.Steady, run.StartSeconds,
            run.EndSeconds, run.Audio);
        var report = progress is null ? null : new Progress<VideoUpscaleProgress>(p =>
            progress.Report(new VideoUpscaleProgressInfo(p.Stage, p.SegmentsDone, p.SegmentsTotal, p.FramesDone, p.FramesTotal)));
        try
        {
            await new VideoUpscalePipeline(_media).RunAsync(job, engine, report, ct).ConfigureAwait(false);
        }
        catch (UpscaleEngineException e)
        {
            log?.Invoke("Video upscale engine stopped: " + e.Code);
            throw new EngineException(e.Code, e.Message, e);
        }
    }
}
