using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Upscale;

/// <summary>The picture calls of the ONNX helper that the segment engine needs (so tests can stand in for the helper).</summary>
public interface IOnnxFrameUpscaler : IAsyncDisposable
{
    bool EnginePresent { get; }

    Task LoadAsync(string modelPath, string device, CancellationToken ct);

    /// <summary>Upscales one PNG into a new file <paramref name="name"/>.png (no extension in the name) in <paramref name="outputDir"/>.</summary>
    Task UpscaleFrameAsync(string input, string outputDir, string name, int scale, CancellationToken ct);
}

/// <summary><see cref="IOnnxFrameUpscaler"/> on the host's <see cref="UpscaleHelper"/> (tile and overlap from the caller).</summary>
public sealed class HelperFrameUpscaler(UpscaleHelper helper, string exePath, int tile, int overlap, int threads) : IOnnxFrameUpscaler
{
    public bool EnginePresent => File.Exists(exePath);

    public Task LoadAsync(string modelPath, string device, CancellationToken ct) =>
        helper.LoadAsync(modelPath, device, tile, overlap, threads, ct);

    public Task UpscaleFrameAsync(string input, string outputDir, string name, int scale, CancellationToken ct) =>
        helper.UpscaleFileAsync(input, outputDir, name, scale, null, ct);

    public ValueTask DisposeAsync() => helper.DisposeAsync();
}

/// <summary>
/// The Fast and Balanced tiers for video: the ONNX helper upscales a segment's frames one by one. A frame already in
/// the output folder is kept and skipped, which is how a stopped segment resumes. Output frames take the input's names.
/// </summary>
public sealed class OnnxUpscaleEngine(string tier, IOnnxFrameUpscaler frames, Func<string, string?> modelPath, string device = "dml")
    : IUpscaleEngine
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _loaded;

    public string Tier => tier;

    public Task<UpscaleEngineState> CheckAsync(CancellationToken ct) => Task.FromResult(
        !frames.EnginePresent
            ? new UpscaleEngineState(UpscaleEngineStatus.NotInstalled, "The upscale helper is not installed on this PC.")
            : new UpscaleEngineState(UpscaleEngineStatus.Ready));

    public async Task UpscaleSegmentAsync(UpscaleSegmentRequest request, IProgress<UpscaleProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var model = modelPath(request.Model);
        if (model is null || !File.Exists(model))
        {
            throw new UpscaleEngineException("model_not_installed", "That upscale model is not installed.");
        }

        var inputs = Directory.EnumerateFiles(request.InputDir, "*.png").Order(StringComparer.Ordinal).ToList();
        Directory.CreateDirectory(request.OutputDir);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!string.Equals(_loaded, model, StringComparison.OrdinalIgnoreCase))
            {
                await frames.LoadAsync(model, device, ct).ConfigureAwait(false);
                _loaded = model;
            }

            var done = 0;
            foreach (var file in inputs)
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                if (!File.Exists(Path.Combine(request.OutputDir, name)))
                {
                    await frames.UpscaleFrameAsync(file, request.OutputDir, Path.GetFileNameWithoutExtension(name), request.Scale, ct).ConfigureAwait(false);
                    if (!File.Exists(Path.Combine(request.OutputDir, name)))
                    {
                        throw new UpscaleEngineException("engine_error", "The helper wrote a picture under another name.");
                    }
                }

                progress?.Report(new UpscaleProgress(request.Segment, ++done, inputs.Count));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public ValueTask DisposeAsync() => frames.DisposeAsync();
}
