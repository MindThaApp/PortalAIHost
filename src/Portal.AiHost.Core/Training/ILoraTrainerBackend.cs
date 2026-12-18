namespace Portal.AiHost.Core.Training;

/// <summary>Availability and hardware support snapshot for a local LoRA trainer backend.</summary>
public sealed record TrainerEnvironmentStatus(
    bool IsAvailable,
    bool IsGpuSupported,
    string BackendKind,
    string TrainerId,
    string? Reason = null);

/// <summary>Execution configuration passed to an <see cref="ILoraTrainerBackend"/>.</summary>
public sealed record TrainerRunConfig(
    string JobId,
    string WorkspaceDatasetDir,
    string WorkspaceOutputDir,
    string WorkspacePreviewsDir,
    string WorkspaceCheckpointsDir,
    string BaseModelFamily,
    string BaseModelId,
    LoraTrainingPreset Preset,
    string? TriggerWord,
    int Steps,
    int Rank,
    int Alpha,
    bool ResumeFromCheckpoint,
    IReadOnlyDictionary<string, string> EnvironmentVariables);

/// <summary>Outcome returned by <see cref="ILoraTrainerBackend.RunAsync"/>.</summary>
public sealed record TrainerRunResult(
    bool Succeeded,
    string? OutputSafetensorsPath = null,
    double? FinalLoss = null,
    long PeakVramBytes = 0,
    string? ErrorCode = null,
    string? ErrorMessage = null);

/// <summary>Abstraction over an external local LoRA trainer process (e.g. pinned <c>ostris/ai-toolkit</c>).</summary>
public interface ILoraTrainerBackend
{
    string TrainerId { get; }

    Task<TrainerEnvironmentStatus> CheckEnvironmentAsync(CancellationToken ct = default);

    Task<TrainerRunResult> RunAsync(
        TrainerRunConfig config,
        IProgress<LoraTrainingProgress>? progress,
        CancellationToken ct = default);
}
