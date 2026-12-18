using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Scheduling;
using Portal.AiHost.Core.Training;

namespace Portal.AiHost.Core.Tests;

public sealed class LoraTrainingTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _dataRoot;
    private readonly string _modelsRoot;

    public LoraTrainingTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "portal-lora-train-tests-" + Guid.NewGuid().ToString("N")[..10]);
        _dataRoot = Path.Combine(_tempRoot, "data");
        _modelsRoot = Path.Combine(_tempRoot, "models");
        Directory.CreateDirectory(_dataRoot);
        Directory.CreateDirectory(_modelsRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task ConsentGate_RejectsMissingConsentAndCreatesNoWorkspaceOrAudit()
    {
        var sourceDir = CreateSampleDataset("consent-gate", 12);
        var backend = new FakeTrainerBackend();
        var service = new LoraTrainingService(backend, _dataRoot, _modelsRoot);

        var r1 = await service.StartAsync(BuildRequest(sourceDir, consent: new ConsentConfirmation(RightsConfirmed: false, LocalOnlyAcknowledged: true)));
        Assert.False(r1.Accepted);
        Assert.Equal(LoraTrainingErrorCodes.ConsentRequired, r1.ErrorCode);

        var r2 = await service.StartAsync(BuildRequest(sourceDir, consent: new ConsentConfirmation(RightsConfirmed: true, LocalOnlyAcknowledged: false)));
        Assert.False(r2.Accepted);
        Assert.Equal(LoraTrainingErrorCodes.ConsentRequired, r2.ErrorCode);

        var r3 = await service.StartAsync(BuildRequest(
            sourceDir,
            preset: LoraTrainingPreset.Character,
            triggerWord: "char_hero",
            consent: new ConsentConfirmation(RightsConfirmed: true, LocalOnlyAcknowledged: true, CharacterRulesConfirmed: false)));
        Assert.False(r3.Accepted);
        Assert.Equal(LoraTrainingErrorCodes.ConsentRequired, r3.ErrorCode);

        Assert.False(Directory.Exists(service.WorkspaceManager.WorkspacesRoot));
        Assert.False(File.Exists(service.ConsentAuditLog.AuditFilePath));
        Assert.Equal(0, backend.RunCount);
    }

    [Fact]
    public async Task ConsentAudit_AppendsNonPiiJsonlLineWithoutPathsOrFilenames()
    {
        var sourceDir = CreateSampleDataset("my-private-family-photos", 12);
        var backend = new FakeTrainerBackend();
        var service = new LoraTrainingService(backend, _dataRoot, _modelsRoot);

        var result = await service.StartAsync(BuildRequest(sourceDir));
        Assert.True(result.Accepted);
        Assert.NotNull(result.JobId);

        Assert.True(File.Exists(service.ConsentAuditLog.AuditFilePath));
        var lines = await File.ReadAllLinesAsync(service.ConsentAuditLog.AuditFilePath);
        Assert.Single(lines);

        var line = lines[0];
        Assert.DoesNotContain("my-private-family-photos", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sample_01", line, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(line);
        Assert.Equal(result.JobId, doc.RootElement.GetProperty("jobId").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("consentVersion").GetInt32());
        Assert.Equal("style", doc.RootElement.GetProperty("preset").GetString());
        Assert.Equal(12, doc.RootElement.GetProperty("imageCount").GetInt32());
        Assert.True(doc.RootElement.GetProperty("accepted").GetBoolean());
    }

    [Fact]
    public async Task ReadOnlySource_LeavesSourceFolderByteForByteIdentical()
    {
        var sourceDir = CreateSampleDataset("readonly-src", 12);
        var before = SnapshotFolder(sourceDir);

        var backend = new FakeTrainerBackend();
        var service = new LoraTrainingService(
            backend,
            _dataRoot,
            _modelsRoot,
            localCaptioner: (_, _) => Task.FromResult<string?>("watercolor landscape"));

        var result = await service.StartAsync(BuildRequest(sourceDir, autoCaption: true, autoDeleteDataset: true));
        Assert.True(result.Accepted);
        Assert.NotNull(result.JobId);

        service.WorkspaceManager.DeleteWorkspace(result.JobId!);

        var after = SnapshotFolder(sourceDir);
        Assert.Equal(before.Count, after.Count);
        foreach (var (name, beforeInfo) in before)
        {
            Assert.True(after.TryGetValue(name, out var afterInfo));
            Assert.Equal(beforeInfo.Sha256, afterInfo.Sha256);
            Assert.Equal(beforeInfo.LastWriteTicks, afterInfo.LastWriteTicks);
        }

        Assert.Empty(Directory.GetFiles(sourceDir, "*.txt"));
    }

    [Fact]
    public void DatasetValidation_EnforcesBounds()
    {
        var tooSmall = CreateSampleDataset("small-9", 9);
        var smallResult = TrainingWorkspaceManager.ValidateSourceFolder(tooSmall);
        Assert.False(smallResult.IsValid);
        Assert.Equal(LoraTrainingErrorCodes.DatasetTooSmall, smallResult.ErrorCode);

        var tooLarge = CreateSampleDataset("large-51", 51);
        var largeResult = TrainingWorkspaceManager.ValidateSourceFolder(tooLarge);
        Assert.False(largeResult.IsValid);
        Assert.Equal(LoraTrainingErrorCodes.DatasetTooLarge, largeResult.ErrorCode);

        var valid = CreateSampleDataset("valid-10", 10);
        var validResult = TrainingWorkspaceManager.ValidateSourceFolder(valid);
        Assert.True(validResult.IsValid);
        Assert.Equal(10, validResult.ValidImagePaths.Count);
    }

    [Fact]
    public async Task UniqueExport_NeverOverwritesExistingLoraFiles()
    {
        var sourceDir = CreateSampleDataset("unique-export", 10);
        var backend = new FakeTrainerBackend();
        var service = new LoraTrainingService(backend, _dataRoot, _modelsRoot);

        var r1 = await service.StartAsync(BuildRequest(sourceDir, displayName: "My Style"));
        Assert.True(r1.Accepted);
        var p1 = service.GetProgress(r1.JobId!)!.ExportedLoraPath!;
        var firstBytes = await File.ReadAllBytesAsync(p1);
        var firstWriteTime = File.GetLastWriteTimeUtc(p1);

        var r2 = await service.StartAsync(BuildRequest(sourceDir, displayName: "My Style"));
        Assert.True(r2.Accepted);
        var p2 = service.GetProgress(r2.JobId!)!.ExportedLoraPath!;

        Assert.NotEqual(p1, p2);
        Assert.True(File.Exists(p1));
        Assert.True(File.Exists(p2));
        Assert.True(File.Exists(p1 + ".lora.json"));
        Assert.True(File.Exists(p2 + ".lora.json"));
        Assert.Equal(firstBytes, await File.ReadAllBytesAsync(p1));
        Assert.Equal(firstWriteTime, File.GetLastWriteTimeUtc(p1));
    }

    [Fact]
    public async Task CancelMidTraining_NeverExportsPartialWeights()
    {
        var sourceDir = CreateSampleDataset("cancel-src", 10);
        var backend = new FakeTrainerBackend(cancelImmediately: true);
        var service = new LoraTrainingService(backend, _dataRoot, _modelsRoot);

        var result = await service.StartAsync(BuildRequest(sourceDir));
        Assert.True(result.Accepted);

        var progress = service.GetProgress(result.JobId!);
        Assert.NotNull(progress);
        Assert.Equal(LoraTrainingPhase.Cancelled, progress!.Phase);

        var lorasDir = Path.Combine(_modelsRoot, "loras");
        if (Directory.Exists(lorasDir))
        {
            Assert.Empty(Directory.GetFiles(lorasDir, "*.safetensors", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public async Task LoraFolderScanner_ReadsExportedSidecarMetadata()
    {
        var sourceDir = CreateSampleDataset("scanner-src", 10);
        var backend = new FakeTrainerBackend();
        var service = new LoraTrainingService(backend, _dataRoot, _modelsRoot);

        var result = await service.StartAsync(BuildRequest(
            sourceDir,
            displayName: "Watercolor Sketch",
            triggerWord: "sks_watercolor"));
        Assert.True(result.Accepted);

        var discovered = LoraFolderScanner.Scan([Path.Combine(_modelsRoot, "loras")]);
        Assert.Single(discovered);

        var lora = discovered[0];
        Assert.Equal("Watercolor Sketch", lora.DisplayName);
        Assert.Equal(LoraBaseFamilies.Sdxl, lora.BaseModelFamily);
        Assert.Equal("User-trained", lora.Licence);
        Assert.Equal("sks_watercolor", lora.TriggerWord);
        Assert.Equal(0.80, lora.RecommendedStrength);
    }

    [Fact]
    public async Task StoreBuild_ExcludesServiceAndHidesUiEntry()
    {
        var sourceDir = CreateSampleDataset("store-src", 10);
        var backend = new FakeTrainerBackend();
        var service = new LoraTrainingService(backend, _dataRoot, _modelsRoot, isStoreBuild: true);

        var result = await service.StartAsync(BuildRequest(sourceDir));
        Assert.False(result.Accepted);
        Assert.Equal(LoraTrainingErrorCodes.StoreBuildUnsupported, result.ErrorCode);

        var ui = LoraTrainingStateModel.Evaluate(
            isStoreBuild: true,
            isGpuSupported: true,
            isTrainerInstalled: true,
            validImageCount: 15,
            consentConfirmed: true,
            hasLocalVisionModel: true);
        Assert.Equal(LoraTrainingUiState.StoreBuildExcluded, ui.State);
        Assert.False(ui.ShowEntry);
        Assert.False(ui.CanStart);
    }

    [Fact]
    public async Task SchedulePolicy_PausesOnBatteryGpuLoadOrOvernightAndResumesWhenClear()
    {
        var sourceDir = CreateSampleDataset("schedule-src", 10);
        var backend = new FakeTrainerBackend();
        var signals = new BatchRuntimeSignals(OnBattery: true, GpuLoadPercent: 85, LocalTime: new TimeOnly(14, 0));
        var service = new LoraTrainingService(
            backend,
            _dataRoot,
            _modelsRoot,
            scheduleSettingsProvider: () => new BatchScheduleSettings(PauseOnBattery: true, PauseDuringHighGpuLoad: true, OvernightOnly: true),
            runtimeSignalsProvider: () => signals);

        var result = await service.StartAsync(BuildRequest(sourceDir, queueForOvernight: true));
        Assert.True(result.Accepted);
        Assert.Equal(LoraTrainingPhase.Paused, service.GetProgress(result.JobId!)!.Phase);
        Assert.Equal(0, backend.RunCount);

        signals = new BatchRuntimeSignals(OnBattery: false, GpuLoadPercent: 12, LocalTime: new TimeOnly(23, 30));
        var resumed = await service.TryResumeAsync(result.JobId!);
        Assert.True(resumed);
        Assert.Equal(LoraTrainingPhase.Completed, service.GetProgress(result.JobId!)!.Phase);
        Assert.Equal(1, backend.RunCount);
    }

    [Fact]
    public async Task OfflineEnvVarsAndCrashScrub_AreEnforced()
    {
        var sourceDir = CreateSampleDataset("env-src", 10);
        var backend = new FakeTrainerBackend();
        var service = new LoraTrainingService(backend, _dataRoot, _modelsRoot);

        var result = await service.StartAsync(BuildRequest(sourceDir));
        Assert.True(result.Accepted);
        Assert.NotNull(backend.LastConfig);
        Assert.Equal("1", backend.LastConfig!.EnvironmentVariables["HF_HUB_OFFLINE"]);
        Assert.Equal("1", backend.LastConfig.EnvironmentVariables["TRANSFORMERS_OFFLINE"]);
        Assert.Equal("1", backend.LastConfig.EnvironmentVariables["DIFFUSERS_OFFLINE"]);
        Assert.Equal("disabled", backend.LastConfig.EnvironmentVariables["WANDB_MODE"]);
        Assert.Equal("1", backend.LastConfig.EnvironmentVariables["DO_NOT_TRACK"]);

        var rawError = $"Crash reading {sourceDir}\\sample_01.png\ncaption: private portrait of Jane Doe\nworkspace {service.WorkspaceManager.WorkspacesRoot}";
        var scrubbed = TrainerManifestVerifier.ScrubTrainingSecrets(rawError, sourceDir, service.WorkspaceManager.WorkspacesRoot);
        Assert.DoesNotContain(sourceDir, scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(service.WorkspaceManager.WorkspacesRoot, scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Jane Doe", scrubbed, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TrainerHashPinning_FailsClosedAndDeletesTamperedStagedFile()
    {
        var stagingDir = Path.Combine(_dataRoot, "training", "runtime", ".staging");
        Directory.CreateDirectory(stagingDir);
        var stagedPath = Path.Combine(stagingDir, "trainer.zip.part");
        var payload = Encoding.UTF8.GetBytes("verified-trainer-bytes");
        await File.WriteAllBytesAsync(stagedPath, payload);

        var goodHash = Convert.ToHexStringLower(SHA256.HashData(payload));
        var goodArtifact = new PinnedTrainerArtifact("ai-toolkit", "https://example.invalid/trainer.zip", payload.Length, goodHash);
        var okResult = await TrainerManifestVerifier.VerifyFileAsync(stagedPath, goodArtifact);
        Assert.True(okResult.Verified);
        Assert.True(File.Exists(stagedPath));

        var badArtifact = goodArtifact with { Sha256Hex = new string('0', 64) };
        var failResult = await TrainerManifestVerifier.VerifyFileAsync(stagedPath, badArtifact, deleteOnMismatch: true);
        Assert.False(failResult.Verified);
        Assert.Equal(LoraTrainingErrorCodes.TrainerHashMismatch, failResult.ErrorCode);
        Assert.False(File.Exists(stagedPath));
    }

    [Fact]
    public void StateModel_CoversEveryPrerequisiteAndRuntimeStateWithDistinctStatus()
    {
        var states = new[]
        {
            LoraTrainingStateModel.Evaluate(true, true, true, 12, true, true),
            LoraTrainingStateModel.Evaluate(false, false, true, 12, true, true),
            LoraTrainingStateModel.Evaluate(false, true, false, 12, true, true),
            LoraTrainingStateModel.Evaluate(false, true, true, 5, true, true),
            LoraTrainingStateModel.Evaluate(false, true, true, 12, false, true),
            LoraTrainingStateModel.Evaluate(false, true, true, 12, true, true, activePhase: LoraTrainingPhase.Training),
            LoraTrainingStateModel.Evaluate(false, true, true, 12, true, true, activePhase: LoraTrainingPhase.Paused, scheduleDecision: new BatchScheduleDecision(true, "Paused while GPU is busy", ForGpu: true)),
            LoraTrainingStateModel.Evaluate(false, true, true, 12, true, true, activePhase: LoraTrainingPhase.Completed),
            LoraTrainingStateModel.Evaluate(false, true, true, 12, true, true, activePhase: LoraTrainingPhase.Failed, failureReason: "Out of VRAM"),
            LoraTrainingStateModel.Evaluate(false, true, true, 12, true, false),
        };

        var distinctStates = states.Select(s => s.State).Distinct().ToList();
        Assert.Equal(states.Length, distinctStates.Count);

        var distinctTexts = states.Select(s => s.DefaultStatusText).Distinct(StringComparer.Ordinal).ToList();
        Assert.Equal(states.Length, distinctTexts.Count);

        var readyNoVision = states[^1];
        Assert.Equal(LoraTrainingUiState.ReadyToStart, readyNoVision.State);
        Assert.True(readyNoVision.CanStart);
        Assert.False(readyNoVision.AutoCaptionEnabled);
    }

    private string CreateSampleDataset(string folderName, int imageCount)
    {
        var dir = Path.Combine(_tempRoot, "datasets", folderName);
        Directory.CreateDirectory(dir);
        for (var i = 1; i <= imageCount; i++)
        {
            var path = Path.Combine(dir, $"sample_{i:D2}.png");
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes($"fake-png-content-{i}"));
        }

        return dir;
    }

    private static LoraTrainingRequest BuildRequest(
        string sourceFolder,
        string displayName = "Test Style",
        LoraTrainingPreset preset = LoraTrainingPreset.Style,
        string? triggerWord = "sks_test",
        ConsentConfirmation? consent = null,
        bool autoCaption = false,
        bool autoDeleteDataset = true,
        bool queueForOvernight = false) =>
        new(
            DisplayName: displayName,
            BaseModelFamily: LoraBaseFamilies.Sdxl,
            BaseModelId: "sdxl-base-1.0",
            Preset: preset,
            TriggerWord: triggerWord,
            SourceFolder: sourceFolder,
            Consent: consent ?? new ConsentConfirmation(RightsConfirmed: true, LocalOnlyAcknowledged: true, CharacterRulesConfirmed: true),
            AutoCaption: autoCaption,
            AutoDeleteDataset: autoDeleteDataset,
            QueueForOvernight: queueForOvernight,
            Steps: 100);

    private static Dictionary<string, (string Sha256, long LastWriteTicks)> SnapshotFolder(string dir)
    {
        var snapshot = new Dictionary<string, (string, long)>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(dir))
        {
            var bytes = File.ReadAllBytes(file);
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            snapshot[Path.GetFileName(file)] = (hash, File.GetLastWriteTimeUtc(file).Ticks);
        }

        return snapshot;
    }

    private sealed class FakeTrainerBackend(bool cancelImmediately = false) : ILoraTrainerBackend
    {
        public string TrainerId => "ai-toolkit-fake";
        public int RunCount { get; private set; }
        public TrainerRunConfig? LastConfig { get; private set; }

        public Task<TrainerEnvironmentStatus> CheckEnvironmentAsync(CancellationToken ct = default) =>
            Task.FromResult(new TrainerEnvironmentStatus(true, true, "cuda", TrainerId));

        public async Task<TrainerRunResult> RunAsync(
            TrainerRunConfig config,
            IProgress<LoraTrainingProgress>? progress,
            CancellationToken ct = default)
        {
            RunCount++;
            LastConfig = config;

            if (cancelImmediately)
            {
                throw new OperationCanceledException(ct);
            }

            ct.ThrowIfCancellationRequested();
            var outputPath = Path.Combine(config.WorkspaceOutputDir, "model.safetensors");
            await File.WriteAllBytesAsync(outputPath, Encoding.UTF8.GetBytes("fake-safetensors-weights-" + config.JobId), ct);

            progress?.Report(new LoraTrainingProgress(
                config.JobId,
                LoraTrainingPhase.Training,
                CurrentStep: config.Steps,
                TotalSteps: config.Steps,
                CurrentEpoch: 1,
                LatestLoss: 0.042));

            return new TrainerRunResult(
                Succeeded: true,
                OutputSafetensorsPath: outputPath,
                FinalLoss: 0.042,
                PeakVramBytes: 6L * 1024 * 1024 * 1024);
        }
    }
}
