using System.Text.Json;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Discovery;

/// <summary>
/// Parses Ollama manifest files (<c>%USERPROFILE%\.ollama\models\manifests\...</c>) to map
/// <c>sha256</c> blob files (<c>blobs\sha256-*</c>) to friendly model names and tags.
/// Strictly read-only: never writes, modifies, moves, or deletes any file.
/// </summary>
public static class OllamaManifestParser
{
    private const string ModelMediaType = "application/vnd.ollama.image.model";
    private const int MaxManifestBytes = 2 * 1024 * 1024;

    /// <summary>
    /// Reads all valid manifests under <paramref name="ollamaModelsRoot"/> and maps each model blob
    /// to its <c>name:tag</c> display name. Stops cleanly when <paramref name="ct"/> is cancelled,
    /// returning whatever was parsed so far.
    /// </summary>
    public static IReadOnlyList<DiscoveredModelEntry> Scan(string ollamaModelsRoot, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ollamaModelsRoot))
        {
            return [];
        }

        var manifestsDir = Path.Combine(ollamaModelsRoot, "manifests");
        var blobsDir = Path.Combine(ollamaModelsRoot, "blobs");
        if (!Directory.Exists(manifestsDir) || !Directory.Exists(blobsDir))
        {
            return [];
        }

        var results = new List<DiscoveredModelEntry>();
        var seenBlobs = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var stack = new Stack<string>();
        stack.Push(manifestsDir);

        while (stack.Count > 0 && !ct.IsCancellationRequested)
        {
            var dir = stack.Pop();
            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var sub in subDirs)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    var di = new DirectoryInfo(sub);
                    if (!ModelDiscoveryScanner.IsCloudOrLink(di.Attributes))
                    {
                        stack.Push(sub);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var manifestPath in files)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                if (TryParseManifestFile(manifestsDir, blobsDir, manifestPath) is { } entry
                    && seenBlobs.Add(entry.FilePath))
                {
                    results.Add(entry);
                }
            }
        }

        return results;
    }

    internal static DiscoveredModelEntry? TryParseManifestFile(string manifestsDir, string blobsDir, string manifestPath)
    {
        try
        {
            var manifestInfo = new FileInfo(manifestPath);
            if (!manifestInfo.Exists
                || ModelDiscoveryScanner.IsCloudOrLink(manifestInfo.Attributes)
                || manifestInfo.Length is <= 0 or > MaxManifestBytes)
            {
                return null;
            }

            using var fs = new FileStream(manifestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            var digest = FindModelDigest(doc.RootElement);
            if (digest is null)
            {
                return null;
            }

            var blobPath = Path.GetFullPath(Path.Combine(blobsDir, "sha256-" + digest));
            var blobInfo = new FileInfo(blobPath);
            if (!blobInfo.Exists || ModelDiscoveryScanner.IsCloudOrLink(blobInfo.Attributes))
            {
                return null;
            }

            var rel = Path.GetRelativePath(manifestsDir, manifestPath);
            var displayName = FormatModelName(rel);
            return ModelDiscoveryScanner.InspectModelFile(blobPath, blobInfo.Length, DiscoverySources.Ollama, displayNameOverride: displayName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    internal static string? FindModelDigest(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("layers", out var layers)
            || layers.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var layer in layers.EnumerateArray())
        {
            if (layer.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!layer.TryGetProperty("mediaType", out var mediaTypeEl)
                || !string.Equals(mediaTypeEl.GetString(), ModelMediaType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!layer.TryGetProperty("digest", out var digestEl)
                || digestEl.GetString() is not { } raw)
            {
                continue;
            }

            if (TryExtractSha256Hex(raw) is { } hex)
            {
                return hex;
            }
        }

        return null;
    }

    internal static string? TryExtractSha256Hex(string digest)
    {
        const string prefix = "sha256:";
        if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var hex = digest[prefix.Length..].Trim();
        if (hex.Length != 64)
        {
            return null;
        }

        foreach (var c in hex)
        {
            if (!Uri.IsHexDigit(c))
            {
                return null;
            }
        }

        return hex.ToLowerInvariant();
    }

    /// <summary>
    /// Converts a relative manifest path such as <c>registry.ollama.ai\library\llama3.2\latest</c>
    /// to <c>llama3.2:latest</c>, or <c>registry.ollama.ai\myuser\mymodel\q4</c> to <c>myuser/mymodel:q4</c>.
    /// </summary>
    internal static string FormatModelName(string relativeManifestPath)
    {
        var parts = relativeManifestPath.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        return parts.Length switch
        {
            >= 4 => string.Equals(parts[1], "library", StringComparison.OrdinalIgnoreCase)
                ? $"{string.Join('/', parts[2..^1])}:{parts[^1]}"
                : $"{string.Join('/', parts[1..^1])}:{parts[^1]}",
            3 => string.Equals(parts[0], "library", StringComparison.OrdinalIgnoreCase)
                ? $"{parts[1]}:{parts[2]}"
                : $"{parts[0]}/{parts[1]}:{parts[2]}",
            2 => $"{parts[0]}:{parts[1]}",
            1 => parts[0],
            _ => "ollama-model",
        };
    }
}
