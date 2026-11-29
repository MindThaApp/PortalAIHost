using System.Text;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Upscale;

/// <summary>The video upscale pipeline's ffmpeg calls on the host's <see cref="FfmpegRunner"/> (one child process per call).</summary>
public sealed class FfmpegVideoUpscaleMedia(FfmpegRunner runner) : IVideoUpscaleMedia
{
    public async Task<VideoSourceInfo?> ProbeAsync(string path, CancellationToken ct) =>
        await runner.ProbeTextAsync(VideoUpscaleArgs.Probe(path), ct).ConfigureAwait(false) is { } text ? VideoUpscaleArgs.ParseProbe(text) : null;

    public Task RunAsync(IReadOnlyList<string> args, CancellationToken ct) => runner.RunToolAsync(args, TimeSpan.FromMinutes(30), ct);
}
