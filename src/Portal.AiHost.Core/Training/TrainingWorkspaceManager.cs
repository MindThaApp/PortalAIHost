using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Training;

/// <summary>Result of validating a user-selected source image folder (strictly read-only).</summary>
public sealed record DatasetValidationResult(
    bool IsValid,
    IReadOnlyList<string> ValidImagePaths,
    string? ErrorCode = null,
    string? ErrorMessage = null);

/// <summary>Paths created inside an isolated private training workspace for a single job.</summary>
public sealed record PreparedTrainingWorkspace(
    string JobId,
    string WorkspaceRoot,
    string DatasetDir,
    string OutputDir,
    string PreviewsDir,
    string CheckpointsDir,
    int CopiedImageCount);

/// <summary>Paths written when exporting a trained LoRA and its sidecar into <c>&lt;hostModelsFolder&gt;\loras\&lt;family&gt;\</c>.</summary>
public sealed record ExportedLoraResult(
    string SafetensorsPath,
    string SidecarPath);

/// <summary>
/// Manages read-only source validation, isolated training workspaces, local caption writing,
/// collision-safe LoRA export with <c>.lora.json</c> sidecars, and safe workspace cleanup.
/// Never writes, renames, or deletes anything inside the user's source folder.
/// </summary>
public sealed partial class TrainingWorkspaceManager
{
    public const int MinImages = 10;
    public const int MaxImages = 50;

    private static readonly string[] SupportedImageExtensions = [".png", ".jpg", ".jpeg", ".webp"];
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _workspacesRoot;

    public TrainingWorkspaceManager(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _workspacesRoot = Path.GetFullPath(Path.Combine(dataRoot, "training", "workspaces"));
    }

    public string WorkspacesRoot => _workspacesRoot;

    /// <summary>
    /// Validates a user-selected source folder read-only. Skips reparse points/symlinks and enforces 10–50 images.
    /// </summary>
    public static DatasetValidationResult ValidateSourceFolder(string? sourceFolder)
    {
        if (string.IsNullOrWhiteSpace(sourceFolder) || !Path.IsPathFullyQualified(sourceFolder))
        {
            return new DatasetValidationResult(false, [], LoraTrainingErrorCodes.DatasetFolderMissing, "Select a valid local folder containing 10 to 50 images.");
        }

        string fullRoot;
        try
        {
            fullRoot = Path.GetFullPath(sourceFolder);
            if (!Directory.Exists(fullRoot))
            {
                return new DatasetValidationResult(false, [], LoraTrainingErrorCodes.DatasetFolderMissing, "The selected dataset folder does not exist.");
            }

            if ((File.GetAttributes(fullRoot) & FileAttributes.ReparsePoint) != 0)
            {
                return new DatasetValidationResult(false, [], LoraTrainingErrorCodes.DatasetFolderMissing, "Reparse point folders are not supported as training datasets.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new DatasetValidationResult(false, [], LoraTrainingErrorCodes.DatasetFolderMissing, "Unable to read the selected dataset folder.");
        }

        var validImages = new List<string>();
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(fullRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new DatasetValidationResult(false, [], LoraTrainingErrorCodes.DatasetFolderMissing, "Unable to enumerate files in the selected dataset folder.");
        }

        foreach (var file in files)
        {
            if (!IsSupportedImage(file))
            {
                continue;
            }

            try
            {
                var info = new FileInfo(file);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length <= 0)
                {
                    continue;
                }

                validImages.Add(info.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
        }

        validImages.Sort(StringComparer.OrdinalIgnoreCase);

        if (validImages.Count < MinImages)
        {
            return new DatasetValidationResult(
                false,
                validImages,
                LoraTrainingErrorCodes.DatasetTooSmall,
                $"Select a folder with at least {MinImages} images ({validImages.Count} found).");
        }

        if (validImages.Count > MaxImages)
        {
            return new DatasetValidationResult(
                false,
                validImages,
                LoraTrainingErrorCodes.DatasetTooLarge,
                $"Select a folder with at most {MaxImages} images ({validImages.Count} found).");
        }

        return new DatasetValidationResult(true, validImages);
    }

    /// <summary>Validates a trigger word: ASCII alphanumeric plus '_' or '-', 3 to 32 characters.</summary>
    public static bool IsValidTriggerWord(string? triggerWord, bool required)
    {
        if (string.IsNullOrWhiteSpace(triggerWord))
        {
            return !required;
        }

        var trimmed = triggerWord.Trim();
        return trimmed.Length is >= 3 and <= 32 && TriggerWordRegex().IsMatch(trimmed);
    }

    /// <summary>
    /// Copies validated source images into an isolated private workspace and writes <c>.txt</c> captions exclusively
    /// inside <c>&lt;workspace&gt;\dataset\</c>. Never touches the source folder.
    /// </summary>
    public async Task<PreparedTrainingWorkspace> PrepareWorkspaceAsync(
        string jobId,
        IReadOnlyList<string> sourceImages,
        string? triggerWord,
        LoraTrainingPreset preset,
        Func<string, CancellationToken, Task<string?>>? localCaptioner = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentNullException.ThrowIfNull(sourceImages);

        var workspaceRoot = GetSafeWorkspacePath(jobId);
        var datasetDir = Path.Combine(workspaceRoot, "dataset");
        var outputDir = Path.Combine(workspaceRoot, "output");
        var previewsDir = Path.Combine(workspaceRoot, "previews");
        var checkpointsDir = Path.Combine(workspaceRoot, "checkpoints");

        Directory.CreateDirectory(datasetDir);
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(previewsDir);
        Directory.CreateDirectory(checkpointsDir);

        var normalizedTrigger = string.IsNullOrWhiteSpace(triggerWord) ? null : triggerWord.Trim();
        var copied = 0;

        for (var i = 0; i < sourceImages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var src = sourceImages[i];
            var ext = Path.GetExtension(src).ToLowerInvariant();
            var stem = $"img_{i + 1:D3}";
            var destImage = Path.Combine(datasetDir, stem + ext);
            var destCaption = Path.Combine(datasetDir, stem + ".txt");

            await using (var inStream = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
            await using (var outStream = new FileStream(destImage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                await inStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
            }

            string? generatedCaption = null;
            if (localCaptioner is not null)
            {
                generatedCaption = await localCaptioner(destImage, ct).ConfigureAwait(false);
            }

            var captionText = BuildCaption(normalizedTrigger, preset, generatedCaption);
            await File.WriteAllTextAsync(destCaption, captionText, Utf8NoBom, ct).ConfigureAwait(false);
            copied++;
        }

        return new PreparedTrainingWorkspace(jobId, workspaceRoot, datasetDir, outputDir, previewsDir, checkpointsDir, copied);
    }

    /// <summary>
    /// Exports a verified <c>.safetensors</c> file into <c>&lt;hostModelsFolder&gt;\loras\&lt;base-family&gt;\</c>
    /// using a collision-safe unique filename (never overwriting existing files) and writes the <c>.lora.json</c> sidecar.
    /// </summary>
    public async Task<ExportedLoraResult> ExportTrainedLoraAsync(
        string workspaceOutputSafetensors,
        string hostModelsFolder,
        LoraSidecarMetadata sidecar,
        DateTimeOffset? nowUtc = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceOutputSafetensors);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostModelsFolder);
        ArgumentNullException.ThrowIfNull(sidecar);

        if (!File.Exists(workspaceOutputSafetensors))
        {
            throw new FileNotFoundException("Trained LoRA output file was not found.", workspaceOutputSafetensors);
        }

        var family = LoraBaseFamilies.Normalize(sidecar.BaseModelFamily) ?? LoraBaseFamilies.Sdxl;
        var targetDir = Path.Combine(Path.GetFullPath(hostModelsFolder), "loras", family);
        Directory.CreateDirectory(targetDir);

        var slug = ToSafeSlug(sidecar.Name);
        var dateStamp = (nowUtc ?? DateTimeOffset.UtcNow).ToString("yyyyMMdd");
        var short8 = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        var baseStem = $"{slug}-{dateStamp}-{short8}";

        var destSafetensors = AllocateUniquePath(targetDir, baseStem, ".safetensors");
        var destSidecar = destSafetensors + ".lora.json";

        // Copy first (never overwrite), then verify length before returning.
        await using (var inStream = new FileStream(workspaceOutputSafetensors, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
        await using (var outStream = new FileStream(destSafetensors, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
        {
            await inStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
        }

        var srcLen = new FileInfo(workspaceOutputSafetensors).Length;
        var dstLen = new FileInfo(destSafetensors).Length;
        if (srcLen != dstLen)
        {
            throw new IOException("Exported LoRA file size verification failed.");
        }

        var normalizedSidecar = sidecar with { BaseModelFamily = family };
        var sidecarJson = JsonSerializer.Serialize(normalizedSidecar, TrainingJsonContext.Default.LoraSidecarMetadata);
        await using (var sidecarStream = new FileStream(destSidecar, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        await using (var writer = new StreamWriter(sidecarStream, Utf8NoBom))
        {
            await writer.WriteAsync(sidecarJson.AsMemory(), ct).ConfigureAwait(false);
        }

        return new ExportedLoraResult(destSafetensors, destSidecar);
    }

    /// <summary>Deletes only the copied dataset directory inside the job's private workspace.</summary>
    public bool DeleteDatasetCopy(string jobId)
    {
        var workspaceRoot = GetSafeWorkspacePath(jobId);
        var datasetDir = Path.GetFullPath(Path.Combine(workspaceRoot, "dataset"));
        if (!IsStrictlyUnderWorkspacesRoot(datasetDir) || !Directory.Exists(datasetDir))
        {
            return false;
        }

        Directory.Delete(datasetDir, recursive: true);
        return true;
    }

    /// <summary>Deletes the job's entire private training workspace (never touches source folder or exported LoRAs).</summary>
    public bool DeleteWorkspace(string jobId)
    {
        var workspaceRoot = GetSafeWorkspacePath(jobId);
        if (!IsStrictlyUnderWorkspacesRoot(workspaceRoot) || !Directory.Exists(workspaceRoot))
        {
            return false;
        }

        Directory.Delete(workspaceRoot, recursive: true);
        return true;
    }

    /// <summary>Deletes all private training workspaces created under <see cref="WorkspacesRoot"/>.</summary>
    public void DeleteAllWorkspaces()
    {
        if (!Directory.Exists(_workspacesRoot))
        {
            return;
        }

        foreach (var dir in Directory.EnumerateDirectories(_workspacesRoot))
        {
            var full = Path.GetFullPath(dir);
            if (IsStrictlyUnderWorkspacesRoot(full))
            {
                Directory.Delete(full, recursive: true);
            }
        }
    }

    public string GetSafeWorkspacePath(string jobId)
    {
        var safeJobId = SanitizeJobId(jobId);
        var full = Path.GetFullPath(Path.Combine(_workspacesRoot, safeJobId));
        if (!IsStrictlyUnderWorkspacesRoot(full))
        {
            throw new InvalidOperationException("Resolved workspace path escapes the training workspaces root.");
        }

        return full;
    }

    private bool IsStrictlyUnderWorkspacesRoot(string fullPath)
    {
        var prefix = _workspacesRoot.EndsWith(Path.DirectorySeparatorChar)
            ? _workspacesRoot
            : _workspacesRoot + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string AllocateUniquePath(string dir, string baseStem, string extension)
    {
        var candidate = Path.Combine(dir, baseStem + extension);
        if (!File.Exists(candidate) && !File.Exists(candidate + ".lora.json"))
        {
            return candidate;
        }

        for (var suffix = 2; suffix < 10_000; suffix++)
        {
            candidate = Path.Combine(dir, $"{baseStem}-{suffix}{extension}");
            if (!File.Exists(candidate) && !File.Exists(candidate + ".lora.json"))
            {
                return candidate;
            }
        }

        throw new IOException("Unable to allocate a unique LoRA export filename.");
    }

    private static string BuildCaption(string? triggerWord, LoraTrainingPreset preset, string? generatedCaption)
    {
        var classToken = preset switch
        {
            LoraTrainingPreset.Style => "style",
            LoraTrainingPreset.Object => "object",
            LoraTrainingPreset.Character => "character",
            _ => "style",
        };

        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(triggerWord))
        {
            parts.Add(triggerWord);
        }

        if (!string.IsNullOrWhiteSpace(generatedCaption))
        {
            parts.Add(generatedCaption.Trim());
        }
        else
        {
            parts.Add(classToken);
        }

        return string.Join(", ", parts);
    }

    private static bool IsSupportedImage(string path)
    {
        var ext = Path.GetExtension(path);
        return SupportedImageExtensions.Any(e => string.Equals(ext, e, StringComparison.OrdinalIgnoreCase));
    }

    private static string ToSafeSlug(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "custom-lora";
        }

        var lower = name.Trim().ToLowerInvariant();
        var slug = NonSlugCharsRegex().Replace(lower, "-").Trim('-');
        if (string.IsNullOrEmpty(slug))
        {
            return "custom-lora";
        }

        return slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
    }

    private static string SanitizeJobId(string jobId)
    {
        var clean = NonSlugCharsRegex().Replace(jobId.Trim(), "_");
        if (string.IsNullOrWhiteSpace(clean))
        {
            throw new ArgumentException("Invalid job ID.", nameof(jobId));
        }

        return clean;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]{3,32}$")]
    private static partial Regex TriggerWordRegex();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonSlugCharsRegex();
}
