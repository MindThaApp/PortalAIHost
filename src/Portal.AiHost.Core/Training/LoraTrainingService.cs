using System.Collections.Concurrent;
using System.Diagnostics;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Scheduling;

namespace Portal.AiHost.Core.Training;

/// <summary>
/// Coordinates local LoRA training jobs: enforces Store-build exclusion, mandatory consent,
/// read-only source copying, <see cref="BatchSchedulePolicy"/> gaming/battery/overnight ease-off,
/// cancellation cleanliness, and atomic export into <c>Models &gt; LoRAs</c>.
/// </summary>
public sealed class LoraTrainingService
{
    private readonly ILoraTrainerBackend _backend;
    private readonly TrainingWorkspaceManager _workspaceManager;
    private readonly ConsentAuditLog _consentAuditLog;
    private readonly string _hostModelsFolder;
    private readonly bool _isStoreBuild;
    private readonly Func<BatchScheduleSettings> _scheduleSettingsProvider;
    private readonly Func<BatchRuntimeSignals> _runtimeSignalsProvider;
    private readonly Func<string, CancellationToken, Task<string?>>? _localCaptioner;
    private readonly Action<ExportedLoraResult>? _onLoraExported;

    private readonly ConcurrentDictionary<string, JobRecord> _jobs = new(StringComparer.Ordinal);
    private readonly List<LoraTrainingRunSummary> _runHistory = [];
    private readonly Lock _historyGate = new();

    public LoraTrainingService(
        ILoraTrainerBackend backend,
        string dataRoot,
        string hostModelsFolder,
        bool isStoreBuild = false,
        Func<BatchScheduleSettings>? scheduleSettingsProvider = null,
        Func<BatchRuntimeSignals>? runtimeSignalsProvider = null,
        Func<string, CancellationToken, Task<string?>>? localCaptioner = null,
        Action<ExportedLoraResult>? onLoraExported = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostModelsFolder);

        _backend = backend;
        _workspaceManager = new TrainingWorkspaceManager(dataRoot);
        _consentAuditLog = new ConsentAuditLog(dataRoot);
        _hostModelsFolder = hostModelsFolder;
        _isStoreBuild = isStoreBuild;
        _scheduleSettingsProvider = scheduleSettingsProvider ?? (() => new BatchScheduleSettings());
        _runtimeSignalsProvider = runtimeSignalsProvider ?? (() => new BatchRuntimeSignals(OnBattery: false, GpuLoadPercent: 0, LocalTime: TimeOnly.FromDateTime(DateTime.Now)));
        _localCaptioner = localCaptioner;
        _onLoraExported = onLoraExported;
    }

    public TrainingWorkspaceManager WorkspaceManager => _workspaceManager;
    public ConsentAuditLog ConsentAuditLog => _consentAuditLog;

    public IReadOnlyList<LoraTrainingRunSummary> GetRunHistory()
    {
        lock (_historyGate)
        {
            return [.. _runHistory];
        }
    }

    public LoraTrainingProgress? GetProgress(string jobId) =>
        _jobs.TryGetValue(jobId, out var job) ? job.LatestProgress : null;

    /// <summary>
    /// Validates build flavour, consent, trigger word, base family, and dataset folder, then starts (or pauses for
    /// schedule/overnight) a local LoRA training job.
    /// </summary>
    public async Task<LoraTrainingStartResult> StartAsync(
        LoraTrainingRequest request,
        IProgress<LoraTrainingProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_isStoreBuild)
        {
            return new LoraTrainingStartResult(
                Accepted: false,
                ErrorCode: LoraTrainingErrorCodes.StoreBuildUnsupported,
                ErrorMessage: "Local LoRA training is only available in Personal builds.");
        }

        if (request.Consent is null || !request.Consent.IsValidFor(request.Preset))
        {
            return new LoraTrainingStartResult(
                Accepted: false,
                ErrorCode: LoraTrainingErrorCodes.ConsentRequired,
                ErrorMessage: "Explicit rights, local-only processing, and preset consent confirmation is required.");
        }

        var defaults = LoraTrainingPresetDefaults.For(request.Preset);
        if (!TrainingWorkspaceManager.IsValidTriggerWord(request.TriggerWord, defaults.TriggerWordRequired))
        {
            return new LoraTrainingStartResult(
                Accepted: false,
                ErrorCode: LoraTrainingErrorCodes.InvalidTriggerWord,
                ErrorMessage: "Trigger word must be 3–32 ASCII letters, digits, '_' or '-'.");
        }

        var normalizedFamily = LoraBaseFamilies.Normalize(request.BaseModelFamily);
        if (string.IsNullOrEmpty(normalizedFamily))
        {
            return new LoraTrainingStartResult(
                Accepted: false,
                ErrorCode: LoraTrainingErrorCodes.InvalidBaseFamily,
                ErrorMessage: "Select a supported base model family.");
        }

        var datasetValidation = TrainingWorkspaceManager.ValidateSourceFolder(request.SourceFolder);
        if (!datasetValidation.IsValid)
        {
            return new LoraTrainingStartResult(
                Accepted: false,
                ErrorCode: datasetValidation.ErrorCode,
                ErrorMessage: datasetValidation.ErrorMessage);
        }

        var jobId = "trn_" + Guid.NewGuid().ToString("N")[..12];
        var steps = request.Steps ?? defaults.DefaultSteps;
        var rank = request.Rank ?? defaults.DefaultRank;
        var alpha = request.Alpha ?? defaults.DefaultAlpha;
        var strength = request.RecommendedStrength ?? defaults.RecommendedStrength;

        _consentAuditLog.Append(
            jobId,
            request.Preset,
            datasetValidation.ValidImagePaths.Count,
            request.Consent.ConsentVersion);

        var job = new JobRecord(
            jobId,
            request,
            normalizedFamily,
            datasetValidation.ValidImagePaths,
            steps,
            rank,
            alpha,
            strength,
            new CancellationTokenSource());

        _jobs[jobId] = job;
        UpdateProgress(job, new LoraTrainingProgress(jobId, LoraTrainingPhase.Queued, TotalSteps: steps), progress);

        var scheduleDecision = EvaluateSchedule(request.QueueForOvernight);
        if (scheduleDecision.ShouldPause)
        {
            UpdateProgress(
                job,
                new LoraTrainingProgress(
                    jobId,
                    LoraTrainingPhase.Paused,
                    TotalSteps: steps,
                    Message: scheduleDecision.Reason),
                progress);
            return new LoraTrainingStartResult(Accepted: true, JobId: jobId);
        }

        await ExecuteJobAsync(job, resumeFromCheckpoint: false, progress, ct).ConfigureAwait(false);
        return new LoraTrainingStartResult(Accepted: true, JobId: jobId);
    }

    /// <summary>
    /// Attempts to resume a paused training job once <see cref="BatchSchedulePolicy"/> signals clear.
    /// </summary>
    public async Task<bool> TryResumeAsync(
        string jobId,
        IProgress<LoraTrainingProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
        {
            return false;
        }

        if (job.LatestProgress.Phase != LoraTrainingPhase.Paused)
        {
            return false;
        }

        var scheduleDecision = EvaluateSchedule(job.Request.QueueForOvernight);
        if (scheduleDecision.ShouldPause)
        {
            UpdateProgress(
                job,
                job.LatestProgress with { Message = scheduleDecision.Reason },
                progress);
            return false;
        }

        await ExecuteJobAsync(job, resumeFromCheckpoint: true, progress, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Cancels an active or paused training job. Partial weights are never exported.</summary>
    public bool Cancel(string jobId)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
        {
            return false;
        }

        job.Cts.Cancel();
        job.LatestProgress = job.LatestProgress with
        {
            Phase = LoraTrainingPhase.Cancelled,
            Message = "Training cancelled.",
        };
        return true;
    }

    private BatchScheduleDecision EvaluateSchedule(bool queueForOvernight)
    {
        var baseSettings = _scheduleSettingsProvider();
        var effectiveSettings = queueForOvernight
            ? baseSettings with { OvernightOnly = true }
            : baseSettings;
        var signals = _runtimeSignalsProvider();
        return BatchSchedulePolicy.Evaluate(effectiveSettings, signals);
    }

    private async Task ExecuteJobAsync(
        JobRecord job,
        bool resumeFromCheckpoint,
        IProgress<LoraTrainingProgress>? progress,
        CancellationToken externalCt)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(job.Cts.Token, externalCt);
        var ct = linkedCts.Token;
        var sw = Stopwatch.StartNew();

        try
        {
            PreparedTrainingWorkspace workspace;
            if (job.Workspace is null)
            {
                UpdateProgress(
                    job,
                    new LoraTrainingProgress(
                        job.JobId,
                        job.Request.AutoCaption ? LoraTrainingPhase.Captioning : LoraTrainingPhase.PreparingWorkspace,
                        TotalSteps: job.Steps),
                    progress);

                workspace = await _workspaceManager.PrepareWorkspaceAsync(
                    job.JobId,
                    job.ValidImagePaths,
                    job.Request.TriggerWord,
                    job.Request.Preset,
                    job.Request.AutoCaption ? _localCaptioner : null,
                    ct).ConfigureAwait(false);

                job.Workspace = workspace;
            }
            else
            {
                workspace = job.Workspace;
            }

            UpdateProgress(
                job,
                new LoraTrainingProgress(job.JobId, LoraTrainingPhase.Training, TotalSteps: job.Steps),
                progress);

            var runConfig = new TrainerRunConfig(
                JobId: job.JobId,
                WorkspaceDatasetDir: workspace.DatasetDir,
                WorkspaceOutputDir: workspace.OutputDir,
                WorkspacePreviewsDir: workspace.PreviewsDir,
                WorkspaceCheckpointsDir: workspace.CheckpointsDir,
                BaseModelFamily: job.NormalizedFamily,
                BaseModelId: job.Request.BaseModelId,
                Preset: job.Request.Preset,
                TriggerWord: job.Request.TriggerWord,
                Steps: job.Steps,
                Rank: job.Rank,
                Alpha: job.Alpha,
                ResumeFromCheckpoint: resumeFromCheckpoint,
                EnvironmentVariables: TrainerManifestVerifier.OfflineEnvironmentVariables);

            var forwardProgress = new Progress<LoraTrainingProgress>(p =>
            {
                UpdateProgress(job, p with { JobId = job.JobId }, progress);
            });

            var runResult = await _backend.RunAsync(runConfig, forwardProgress, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (!runResult.Succeeded || string.IsNullOrWhiteSpace(runResult.OutputSafetensorsPath))
            {
                UpdateProgress(
                    job,
                    new LoraTrainingProgress(
                        job.JobId,
                        LoraTrainingPhase.Failed,
                        TotalSteps: job.Steps,
                        Elapsed: sw.Elapsed,
                        ErrorCode: runResult.ErrorCode ?? LoraTrainingErrorCodes.ExportFailed,
                        Message: TrainerManifestVerifier.ScrubTrainingSecrets(runResult.ErrorMessage, job.Request.SourceFolder, workspace.WorkspaceRoot)),
                    progress);
                return;
            }

            UpdateProgress(
                job,
                new LoraTrainingProgress(job.JobId, LoraTrainingPhase.Exporting, CurrentStep: job.Steps, TotalSteps: job.Steps, Elapsed: sw.Elapsed),
                progress);

            var sidecar = new LoraSidecarMetadata
            {
                SchemaVersion = 1,
                Name = string.IsNullOrWhiteSpace(job.Request.DisplayName) ? "Custom LoRA" : job.Request.DisplayName.Trim(),
                BaseModelFamily = job.NormalizedFamily,
                BaseModelId = job.Request.BaseModelId,
                Licence = "User-trained",
                TriggerWord = string.IsNullOrWhiteSpace(job.Request.TriggerWord) ? null : job.Request.TriggerWord.Trim(),
                RecommendedStrength = job.RecommendedStrength,
                Preset = job.Request.Preset.ToString().ToLowerInvariant(),
                CreatedUtc = DateTimeOffset.UtcNow.ToString("O"),
                Steps = job.Steps,
                Rank = job.Rank,
                TrainerId = _backend.TrainerId,
            };

            var exported = await _workspaceManager.ExportTrainedLoraAsync(
                runResult.OutputSafetensorsPath,
                _hostModelsFolder,
                sidecar,
                ct: ct).ConfigureAwait(false);

            if (job.Request.AutoDeleteDataset)
            {
                _workspaceManager.DeleteDatasetCopy(job.JobId);
            }

            var summary = new LoraTrainingRunSummary
            {
                JobId = job.JobId,
                DisplayName = sidecar.Name,
                BaseModelFamily = job.NormalizedFamily,
                Preset = sidecar.Preset,
                TriggerWord = sidecar.TriggerWord,
                ImageCount = job.ValidImagePaths.Count,
                FinalLoss = runResult.FinalLoss,
                DurationSeconds = sw.Elapsed.TotalSeconds,
                PeakVramBytes = runResult.PeakVramBytes,
                ExportedFileName = Path.GetFileName(exported.SafetensorsPath),
                CompletedUtc = DateTimeOffset.UtcNow.ToString("O"),
            };

            lock (_historyGate)
            {
                _runHistory.Add(summary);
            }

            _onLoraExported?.Invoke(exported);

            UpdateProgress(
                job,
                new LoraTrainingProgress(
                    job.JobId,
                    LoraTrainingPhase.Completed,
                    CurrentStep: job.Steps,
                    TotalSteps: job.Steps,
                    LatestLoss: runResult.FinalLoss,
                    Elapsed: sw.Elapsed,
                    GpuVramBytes: runResult.PeakVramBytes,
                    Message: "Training complete.",
                    ExportedLoraPath: exported.SafetensorsPath),
                progress);
        }
        catch (OperationCanceledException)
        {
            UpdateProgress(
                job,
                new LoraTrainingProgress(
                    job.JobId,
                    LoraTrainingPhase.Cancelled,
                    TotalSteps: job.Steps,
                    Elapsed: sw.Elapsed,
                    Message: "Training cancelled."),
                progress);
        }
        catch (Exception ex)
        {
            var scrubbed = TrainerManifestVerifier.ScrubTrainingSecrets(
                ex.Message,
                job.Request.SourceFolder,
                job.Workspace?.WorkspaceRoot);
            UpdateProgress(
                job,
                new LoraTrainingProgress(
                    job.JobId,
                    LoraTrainingPhase.Failed,
                    TotalSteps: job.Steps,
                    Elapsed: sw.Elapsed,
                    ErrorCode: LoraTrainingErrorCodes.ExportFailed,
                    Message: scrubbed),
                progress);
        }
    }

    private static void UpdateProgress(JobRecord job, LoraTrainingProgress next, IProgress<LoraTrainingProgress>? progress)
    {
        job.LatestProgress = next;
        progress?.Report(next);
    }

    private sealed class JobRecord(
        string jobId,
        LoraTrainingRequest request,
        string normalizedFamily,
        IReadOnlyList<string> validImagePaths,
        int steps,
        int rank,
        int alpha,
        double recommendedStrength,
        CancellationTokenSource cts)
    {
        public string JobId { get; } = jobId;
        public LoraTrainingRequest Request { get; } = request;
        public string NormalizedFamily { get; } = normalizedFamily;
        public IReadOnlyList<string> ValidImagePaths { get; } = validImagePaths;
        public int Steps { get; } = steps;
        public int Rank { get; } = rank;
        public int Alpha { get; } = alpha;
        public double RecommendedStrength { get; } = recommendedStrength;
        public CancellationTokenSource Cts { get; } = cts;
        public PreparedTrainingWorkspace? Workspace { get; set; }
        public LoraTrainingProgress LatestProgress { get; set; } = new(jobId, LoraTrainingPhase.Queued, TotalSteps: steps);
    }
}
