using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Training;

namespace Portal.AiHost.Core.Generation;

/// <summary>One read-only in-place discovered LoRA file from a watched or ComfyUI folder.</summary>
public sealed record DiscoveredLoraFile(
    string Id,
    string DisplayName,
    string FullPath,
    long SizeBytes,
    string? BaseModelFamily,
    string SourceFolder,
    string? Licence = null,
    string? TriggerWord = null,
    double? RecommendedStrength = null);

/// <summary>
/// Read-only in-place scanner for external LoRA folders (for example ComfyUI <c>models/loras</c> or user watched folders).
/// Never copies, moves, writes, or deletes any external file.
/// </summary>
public static class LoraFolderScanner
{
    private static readonly string[] Extensions = [".safetensors", ".ckpt", ".pt"];

    /// <summary>Maximum directory depth walked below each watched root to avoid runaway recursion.</summary>
    public const int MaxDepth = 4;

    /// <summary>Maximum LoRA files returned per scan.</summary>
    public const int MaxFiles = 500;

    /// <summary>
    /// Scans the supplied folders read-only and returns discovered LoRA files sorted by display name.
    /// Missing or unreadable folders are skipped without throwing.
    /// </summary>
    public static IReadOnlyList<DiscoveredLoraFile> Scan(IEnumerable<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var results = new List<DiscoveredLoraFile>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawFolder in folders)
        {
            if (string.IsNullOrWhiteSpace(rawFolder) || !Path.IsPathFullyQualified(rawFolder))
            {
                continue;
            }

            string root;
            try
            {
                root = Path.GetFullPath(rawFolder);
                if (!Directory.Exists(root))
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                continue;
            }

            Walk(root, root, depth: 0, seenPaths, results);
            if (results.Count >= MaxFiles)
            {
                break;
            }
        }

        results.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        return results;
    }

    /// <summary>
    /// Finds a matching Lightning LoRA file in the supplied folders for a verified <see cref="LightningPreset"/>.
    /// Read-only; returns null when no matching file is present.
    /// </summary>
    public static DiscoveredLoraFile? FindLightningLora(IEnumerable<string> folders, LightningPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var files = Scan(folders);
        var exact = files.FirstOrDefault(f =>
            string.Equals(Path.GetFileName(f.FullPath), preset.DefaultFileName, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        return files.FirstOrDefault(f =>
            LoraValidation.AreCompatible(preset.BaseFamily, f.BaseModelFamily)
            && f.DisplayName.Contains("lightning", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns common local LoRA folder locations (ComfyUI, Automatic1111/Forge, Portal AI Host) that currently exist on disk.
    /// Purely read-only; never creates directories.
    /// </summary>
    public static IReadOnlyList<string> DefaultCandidateFolders(string? hostModelsFolder = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(hostModelsFolder))
        {
            candidates.Add(Path.Combine(hostModelsFolder, "loras"));
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrEmpty(userProfile))
        {
            candidates.Add(Path.Combine(userProfile, "ComfyUI", "models", "loras"));
            candidates.Add(Path.Combine(userProfile, "Documents", "ComfyUI", "models", "loras"));
        }

        if (!string.IsNullOrEmpty(docs))
        {
            candidates.Add(Path.Combine(docs, "ComfyUI", "models", "loras"));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existing = new List<string>();
        foreach (var path in candidates)
        {
            if (seen.Add(path) && Directory.Exists(path))
            {
                existing.Add(path);
            }
        }

        return existing;
    }

    private static void Walk(string root, string current, int depth, HashSet<string> seenPaths, List<DiscoveredLoraFile> results)
    {
        if (depth > MaxDepth || results.Count >= MaxFiles)
        {
            return;
        }

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var file in files)
        {
            if (results.Count >= MaxFiles)
            {
                return;
            }

            if (!IsLoraFile(file) || !seenPaths.Add(file))
            {
                continue;
            }

            long size;
            try
            {
                var info = new FileInfo(file);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length <= 0)
                {
                    continue;
                }

                size = info.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var rel = Path.GetRelativePath(root, file);
            var family = LoraBaseFamilies.Normalize(null, rel);
            var name = Path.GetFileNameWithoutExtension(file);
            var sidecar = TryReadSidecar(file);
            if (sidecar is not null)
            {
                if (!string.IsNullOrWhiteSpace(sidecar.Name))
                {
                    name = sidecar.Name;
                }

                var sidecarFamily = LoraBaseFamilies.Normalize(sidecar.BaseModelFamily);
                if (!string.IsNullOrEmpty(sidecarFamily))
                {
                    family = sidecarFamily;
                }
            }

            results.Add(new DiscoveredLoraFile(
                Id: StableId(file),
                DisplayName: name,
                FullPath: file,
                SizeBytes: size,
                BaseModelFamily: family,
                SourceFolder: root,
                Licence: sidecar?.Licence,
                TriggerWord: sidecar?.TriggerWord,
                RecommendedStrength: sidecar?.RecommendedStrength));
        }

        if (depth == MaxDepth)
        {
            return;
        }

        IEnumerable<string> subdirs;
        try
        {
            subdirs = Directory.EnumerateDirectories(current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var sub in subdirs)
        {
            try
            {
                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            Walk(root, sub, depth + 1, seenPaths, results);
        }
    }

    private static bool IsLoraFile(string path)
    {
        var ext = Path.GetExtension(path);
        return Extensions.Any(e => string.Equals(ext, e, StringComparison.OrdinalIgnoreCase));
    }

    private static LoraSidecarMetadata? TryReadSidecar(string loraFilePath)
    {
        var sidecarPath = loraFilePath + ".lora.json";
        if (!File.Exists(sidecarPath))
        {
            var dir = Path.GetDirectoryName(loraFilePath);
            var stem = Path.GetFileNameWithoutExtension(loraFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                sidecarPath = Path.Combine(dir, stem + ".lora.json");
            }
        }

        if (!File.Exists(sidecarPath))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(sidecarPath);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length <= 0 || info.Length > 64 * 1024)
            {
                return null;
            }

            using var stream = new FileStream(sidecarPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return JsonSerializer.Deserialize(stream, TrainingJsonContext.Default.LoraSidecarMetadata);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string StableId(string fullPath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToLowerInvariant()));
        return "lora:" + Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }
}
