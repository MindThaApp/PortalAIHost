using System.Text.Json.Serialization;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Training;

/// <summary>Training preset controlling default hyperparameters and consent requirements.</summary>
public enum LoraTrainingPreset
{
    Style,
    Object,
    Character,
}

/// <summary>Lifecycle phase of a local LoRA training job.</summary>
public enum LoraTrainingPhase
{
    Queued,
    PreparingWorkspace,
    Captioning,
    Training,
    Exporting,
    Completed,
    Paused,
    Cancelled,
    Failed,
}

/// <summary>Canonical error codes returned by local LoRA training validation and execution.</summary>
public static class LoraTrainingErrorCodes
{
    public const string StoreBuildUnsupported = "store_build_unsupported";
    public const string ConsentRequired = "consent_required";
    public const string DatasetFolderMissing = "dataset_folder_missing";
    public const string DatasetTooSmall = "dataset_too_small";
    public const string DatasetTooLarge = "dataset_too_large";
    public const string InvalidTriggerWord = "invalid_trigger_word";
    public const string InvalidBaseFamily = "invalid_base_family";
    public const string TrainerHashMismatch = "trainer_hash_mismatch";
    public const string UnsupportedGpu = "unsupported_gpu";
    public const string JobNotFound = "job_not_found";
    public const string ExportFailed = "export_failed";
}

/// <summary>Default hyperparameters and policy flags for a <see cref="LoraTrainingPreset"/>.</summary>
public sealed record LoraTrainingPresetDefaults(
    LoraTrainingPreset Preset,
    int DefaultSteps,
    int DefaultRank,
    int DefaultAlpha,
    double RecommendedStrength,
    bool TriggerWordRequired)
{
    public static LoraTrainingPresetDefaults For(LoraTrainingPreset preset) => preset switch
    {
        LoraTrainingPreset.Style => new(LoraTrainingPreset.Style, 1000, 16, 16, 0.80, TriggerWordRequired: false),
        LoraTrainingPreset.Object => new(LoraTrainingPreset.Object, 900, 16, 16, 0.80, TriggerWordRequired: false),
        LoraTrainingPreset.Character => new(LoraTrainingPreset.Character, 1200, 16, 16, 0.85, TriggerWordRequired: true),
        _ => new(LoraTrainingPreset.Style, 1000, 16, 16, 0.80, TriggerWordRequired: false),
    };
}

/// <summary>
/// Explicit non-skippable consent confirmation required before copying source images or starting training.
/// </summary>
public sealed record ConsentConfirmation(
    bool RightsConfirmed,
    bool LocalOnlyAcknowledged,
    bool CharacterRulesConfirmed = false,
    int ConsentVersion = 1)
{
    public bool IsValidFor(LoraTrainingPreset preset)
    {
        if (!RightsConfirmed || !LocalOnlyAcknowledged)
        {
            return false;
        }

        if (preset == LoraTrainingPreset.Character && !CharacterRulesConfirmed)
        {
            return false;
        }

        return true;
    }
}

/// <summary>Input request for starting or queueing a local LoRA training job.</summary>
public sealed record LoraTrainingRequest(
    string DisplayName,
    string BaseModelFamily,
    string BaseModelId,
    LoraTrainingPreset Preset,
    string? TriggerWord,
    string SourceFolder,
    ConsentConfirmation Consent,
    bool AutoCaption = false,
    bool AutoDeleteDataset = true,
    bool QueueForOvernight = false,
    int? Steps = null,
    int? Rank = null,
    int? Alpha = null,
    double? RecommendedStrength = null);

/// <summary>Live progress snapshot reported for an active or completed LoRA training job.</summary>
public sealed record LoraTrainingProgress(
    string JobId,
    LoraTrainingPhase Phase,
    int CurrentStep = 0,
    int TotalSteps = 0,
    int CurrentEpoch = 0,
    double? LatestLoss = null,
    TimeSpan Elapsed = default,
    TimeSpan? EstimatedRemaining = null,
    long GpuVramBytes = 0,
    IReadOnlyList<string>? PreviewPaths = null,
    string? Message = null,
    string? ErrorCode = null,
    string? ExportedLoraPath = null);

/// <summary>Result of requesting a new local LoRA training job.</summary>
public sealed record LoraTrainingStartResult(
    bool Accepted,
    string? JobId = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);

/// <summary>
/// Privacy-safe metadata sidecar written alongside an exported <c>.safetensors</c> LoRA (<c>&lt;filename&gt;.lora.json</c>).
/// Intentionally omits source folder paths, original filenames, and dataset captions.
/// </summary>
public sealed record LoraSidecarMetadata
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; } = 1;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("baseModelFamily")]
    public string BaseModelFamily { get; init; } = LoraBaseFamilies.Sdxl;

    [JsonPropertyName("baseModelId")]
    public string BaseModelId { get; init; } = string.Empty;

    [JsonPropertyName("licence")]
    public string Licence { get; init; } = "User-trained";

    [JsonPropertyName("triggerWord")]
    public string? TriggerWord { get; init; }

    [JsonPropertyName("recommendedStrength")]
    public double RecommendedStrength { get; init; } = 0.80;

    [JsonPropertyName("preset")]
    public string Preset { get; init; } = "style";

    [JsonPropertyName("createdUtc")]
    public string CreatedUtc { get; init; } = string.Empty;

    [JsonPropertyName("steps")]
    public int Steps { get; init; }

    [JsonPropertyName("rank")]
    public int Rank { get; init; }

    [JsonPropertyName("trainerId")]
    public string TrainerId { get; init; } = "ai-toolkit";
}

/// <summary>Non-PII consent audit record appended to local <c>consent-audit.jsonl</c>.</summary>
public sealed record ConsentAuditEntry
{
    [JsonPropertyName("jobId")]
    public string JobId { get; init; } = string.Empty;

    [JsonPropertyName("timestampUtc")]
    public string TimestampUtc { get; init; } = string.Empty;

    [JsonPropertyName("consentVersion")]
    public int ConsentVersion { get; init; } = 1;

    [JsonPropertyName("preset")]
    public string Preset { get; init; } = "style";

    [JsonPropertyName("imageCount")]
    public int ImageCount { get; init; }

    [JsonPropertyName("accepted")]
    public bool Accepted { get; init; }
}

/// <summary>Lightweight non-PII local run summary for comparing training runs and one-click retraining.</summary>
public sealed record LoraTrainingRunSummary
{
    [JsonPropertyName("jobId")]
    public string JobId { get; init; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; init; } = string.Empty;

    [JsonPropertyName("baseModelFamily")]
    public string BaseModelFamily { get; init; } = string.Empty;

    [JsonPropertyName("preset")]
    public string Preset { get; init; } = "style";

    [JsonPropertyName("triggerWord")]
    public string? TriggerWord { get; init; }

    [JsonPropertyName("imageCount")]
    public int ImageCount { get; init; }

    [JsonPropertyName("finalLoss")]
    public double? FinalLoss { get; init; }

    [JsonPropertyName("durationSeconds")]
    public double DurationSeconds { get; init; }

    [JsonPropertyName("peakVramBytes")]
    public long PeakVramBytes { get; init; }

    [JsonPropertyName("exportedFileName")]
    public string ExportedFileName { get; init; } = string.Empty;

    [JsonPropertyName("completedUtc")]
    public string CompletedUtc { get; init; } = string.Empty;
}

/// <summary>Source-generated JSON serialization context for AOT-compatible training metadata and logs.</summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(LoraSidecarMetadata))]
[JsonSerializable(typeof(ConsentAuditEntry))]
[JsonSerializable(typeof(LoraTrainingRunSummary))]
internal sealed partial class TrainingJsonContext : JsonSerializerContext
{
}
