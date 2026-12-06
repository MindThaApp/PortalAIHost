using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Vision;

public sealed class FaceAnalyserOptions
{
    public required VisionModelRegistry Models { get; init; }
    public required IPictureDecoder Decoder { get; init; }

    /// <summary>The tensor runner (normally a <see cref="VisionHelper"/>).</summary>
    public required ITensorRunner Runner { get; init; }

    /// <summary>True while the helper can start (its exe is installed).</summary>
    public Func<bool> RunnerPresent { get; init; } = () => true;

    /// <summary>Ends the helper process to give its memory back; called after <see cref="IdleUnload"/> without work.</summary>
    public Action? StopRunner { get; init; }

    public TimeSpan IdleUnload { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>Longer side of the decoded picture that alignment works on.</summary>
    public int DecodeEdge { get; init; } = 1280;

    /// <summary>Plain status lines only: never a path, box or embedding.</summary>
    public Action<string>? Log { get; init; }
}

/// <summary>
/// <see cref="IFaceAnalyser"/> on this PC: ffmpeg decodes the upload, the vision helper runs YuNet and SFace (or a custom
/// face model), and this class does the rest. One picture at a time; the helper is stopped after a few idle minutes.
/// Faces never leave this class except in the answer: nothing is logged, stored or sent.
/// </summary>
public sealed class FaceAnalyser : IFaceAnalyser, IDisposable
{
    private readonly FaceAnalyserOptions _o;
    private readonly FacePipeline _pipeline;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Timer _idle;
    private readonly CancellationTokenSource _shutdown = new();
    private int _disposed;

    public FaceAnalyser(FaceAnalyserOptions options)
    {
        _o = options ?? throw new ArgumentNullException(nameof(options));
        _pipeline = new FacePipeline(options.Runner);
        _idle = new Timer(_ => IdleStop(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public string? Blocker
    {
        get
        {
            if (!_o.RunnerPresent() || !_o.Decoder.Available)
            {
                return ErrorCodes.EngineMissing;
            }

            var models = _o.Models.List();
            return models.Any(m => m.Id == VisionModelRegistry.DetectorId) && models.Any(m => m.Task == VisionTasks.Face)
                ? null
                : ErrorCodes.ModelNotInstalled;
        }
    }

    public IReadOnlyList<VisionModelInfo> ListModels() => [.. _o.Models.List().Select(m => m.ToInfo())];

    public async Task<FaceAnalyseResponse> AnalyseAsync(string imagePath, string? modelId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(imagePath);
        if (!_o.RunnerPresent())
        {
            throw new ApiException(ErrorCodes.EngineMissing, "The vision helper is not installed on this PC.");
        }

        var models = _o.Models.List();
        var detector = models.FirstOrDefault(m => m.Id == VisionModelRegistry.DetectorId)
            ?? throw new ApiException(ErrorCodes.ModelNotInstalled, "The face detection model is not installed on this PC.");
        var id = string.IsNullOrWhiteSpace(modelId) ? VisionModelRegistry.DefaultFaceId : modelId.Trim();
        var face = models.FirstOrDefault(m => m.Id == id && m.Task == VisionTasks.Face)
            ?? throw new ApiException(ErrorCodes.ModelNotInstalled, "No face model with that id is installed on this PC.", "model");

        ThrowIfDisposed();
        using var link = CancellationTokenSource.CreateLinkedTokenSource(ct, _shutdown.Token);
        ct = link.Token;
        try
        {
            await _one.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_disposed != 0)
        {
            throw Stopping();
        }

        if (_disposed != 0)
        {
            _one.Release();
            throw Stopping();
        }

        try
        {
            try
            {
                _idle.Change(Timeout.Infinite, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
                throw Stopping();
            }

            try
            {
                _o.Models.Verify(detector);
                _o.Models.Verify(face);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                _o.Log?.Invoke("A vision model file failed its check; fetch it again.");
                throw new ApiException(ErrorCodes.ModelNotInstalled, "A face model file on this PC is damaged. Fetch it again.");
            }

            var picture = await _o.Decoder.DecodeAsync(imagePath, _o.DecodeEdge, ct).ConfigureAwait(false);
            List<FaceInfo> faces;
            try
            {
                faces = await _pipeline.RunAsync(picture, detector, face, ct).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                _pipeline.Reset(); // The helper may have restarted: load again next time.
                if (_disposed != 0 && e is OperationCanceledException or EngineException)
                {
                    throw Stopping();
                }

                throw;
            }

            return new FaceAnalyseResponse
            {
                Model = new FaceModelRef { Id = face.Id, Version = face.Version, Dim = face.Dim ?? 0 },
                Faces = faces,
                Width = picture.SourceWidth,
                Height = picture.SourceHeight,
            };
        }
        finally
        {
            if (_o.IdleUnload > TimeSpan.Zero && _disposed == 0)
            {
                try
                {
                    _idle.Change(_o.IdleUnload, Timeout.InfiniteTimeSpan);
                }
                catch (ObjectDisposedException)
                {
                    // Disposed meanwhile.
                }
            }

            _one.Release();
        }
    }

    private static ApiException Stopping() => new(ErrorCodes.HostStopping, "Face analysis is shutting down.");

    private void ThrowIfDisposed()
    {
        if (_disposed != 0)
        {
            throw Stopping();
        }
    }

    private void IdleStop()
    {
        if (_disposed != 0 || !_one.Wait(0))
        {
            return; // Busy: the timer is set again when the work ends.
        }

        try
        {
            _o.StopRunner?.Invoke();
            _pipeline.Reset();
            _o.Log?.Invoke("Vision helper stopped after being idle.");
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// Never waits for a call in flight: it cancels them, ends the helper process and disposes the runner. Later calls
    /// fail with host_stopping.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _shutdown.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already gone.
        }

        _idle.Dispose();
        try
        {
            _o.StopRunner?.Invoke();
        }
        finally
        {
            if (_o.Runner is IAsyncDisposable d)
            {
                _ = d.DisposeAsync().AsTask(); // Ends the process and returns at once.
            }
            else if (_o.Runner is IDisposable sync)
            {
                sync.Dispose();
            }
        }
    }
}
