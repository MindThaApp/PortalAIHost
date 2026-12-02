using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine;

/// <summary>
/// Runs <c>portal-upscale.exe</c> through <see cref="UpscaleHelper"/> for one job at a time. Each call starts a fresh
/// helper process and disposes it when done, so GPU and CPU lanes never block each other and graphics memory is
/// returned immediately after the picture is written. Never overwrites an existing file.
/// </summary>
public sealed class UpscaleHelperRunner : IUpscaleHelper
{
    private readonly string _exePath;
    private readonly int _tile;
    private readonly int _overlap;
    private readonly int _threads;
    private readonly TimeSpan? _killWait;
    private readonly ISmartAppControlProbe? _smartAppControl;

    public UpscaleHelperRunner(string exePath, int tile = 256, int overlap = 16, int threads = 0, TimeSpan? killWait = null,
        ISmartAppControlProbe? smartAppControl = null)
    {
        _exePath = exePath ?? string.Empty;
        _tile = tile > 0 ? tile : 256;
        _overlap = overlap >= 0 ? overlap : 16;
        _threads = threads >= 0 ? threads : 0;
        _killWait = killWait;
        _smartAppControl = smartAppControl;
    }

    public bool EnginePresent => _exePath.Length > 0 && File.Exists(_exePath);

    public async Task UpscaleAsync(string modelPath, string input, string outputPath, int scale, string device,
        Action<double> progress, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(modelPath);
        ArgumentException.ThrowIfNullOrEmpty(input);
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        ArgumentNullException.ThrowIfNull(progress);

        if (!EnginePresent)
        {
            throw new EngineException(ErrorCodes.EngineMissing, "The upscale helper is not installed on this PC.");
        }

        if (File.Exists(outputPath) || Directory.Exists(outputPath))
        {
            throw new InvalidOperationException("The output path already exists.");
        }

        var outputDir = Path.GetDirectoryName(outputPath);
        var stem = Path.GetFileNameWithoutExtension(outputPath);
        if (string.IsNullOrEmpty(outputDir) || string.IsNullOrEmpty(stem))
        {
            throw new ArgumentException("outputPath must include a folder and file name.", nameof(outputPath));
        }

        await using var helper = new UpscaleHelper(_exePath, _killWait, _smartAppControl);
        await helper.LoadAsync(modelPath, device, _tile, _overlap, _threads, ct).ConfigureAwait(false);
        await helper.UpscaleFileAsync(input, outputDir, stem, scale,
            (done, total) =>
            {
                if (total > 0)
                {
                    progress(Math.Clamp((double)done / total, 0, 1));
                }
            },
            ct).ConfigureAwait(false);
    }
}
