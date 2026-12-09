using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Runtime;

/// <summary>Tells the weights of a vision chat model from its picture projector.</summary>
public static class VisionFiles
{
    public static bool IsMmprojFileName(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
        {
            return false;
        }

        var name = Path.GetFileName(pathOrName);
        return name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)
            && name.Contains("mmproj", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Splits the files of an installed model into the weights and the picture projector (the catalogue file with role
    /// "mmproj", matched by file name, or a companion <c>*mmproj*.gguf</c> file alongside weights for imported/discovered
    /// models). When <paramref name="files"/> contains no projector, probes the primary weight's directory on disk for a
    /// safe companion <c>mmproj*.gguf</c> when unambiguous.
    /// </summary>
    public static (IReadOnlyList<string> Weights, string? Mmproj) Split(IReadOnlyList<string> files, CatalogueEntry? entry)
    {
        if (entry is not null && entry.IsVision)
        {
            var names = entry.Files.Where(f => f.Role == FileRoles.Mmproj).Select(f => f.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var mmproj = files.FirstOrDefault(f => names.Contains(Path.GetFileName(f)));
            if (mmproj is not null)
            {
                return ([.. files.Where(f => f != mmproj)], mmproj);
            }
        }

        if (entry is null || entry.IsVision)
        {
            var detected = files.FirstOrDefault(IsMmprojFileName);
            if (detected is not null)
            {
                var weights = files.Where(f => f != detected).ToList();
                if (weights.Count > 0)
                {
                    return (weights, detected);
                }
            }

            if (files.Count > 0 && FindCompanionMmprojOnDisk(files) is { } companion)
            {
                return (files, companion);
            }
        }

        return (files, null);
    }

    /// <summary>
    /// Looks in the primary weight file's folder for an unambiguous companion <c>*mmproj*.gguf</c> file on disk:
    /// either matching the primary weight's stem prefix or being the sole mmproj alongside a single model's GGUF(s).
    /// </summary>
    public static string? FindCompanionMmprojOnDisk(IReadOnlyList<string> weightFiles)
    {
        if (weightFiles.Count == 0)
        {
            return null;
        }

        var primary = weightFiles[0];
        if (string.IsNullOrWhiteSpace(primary))
        {
            return null;
        }

        try
        {
            var dir = Path.GetDirectoryName(primary);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                return null;
            }

            var candidates = Directory.EnumerateFiles(dir, "*.gguf", SearchOption.TopDirectoryOnly)
                .Where(IsMmprojFileName)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (candidates.Count == 0)
            {
                return null;
            }

            var primaryName = Path.GetFileNameWithoutExtension(primary);
            var weightNames = weightFiles.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var stemPrefix = primaryName.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(stemPrefix) && stemPrefix.Length >= 3)
            {
                var matched = candidates.FirstOrDefault(c =>
                    Path.GetFileName(c).StartsWith(stemPrefix, StringComparison.OrdinalIgnoreCase));
                if (matched is not null)
                {
                    return matched;
                }
            }

            // If this folder holds only this model's weight GGUFs plus a single mmproj*.gguf, pair it safely.
            if (candidates.Count == 1)
            {
                var otherNonMmproj = Directory.EnumerateFiles(dir, "*.gguf", SearchOption.TopDirectoryOnly)
                    .Where(p => !IsMmprojFileName(p) && !weightNames.Contains(Path.GetFileName(p)))
                    .Any();
                if (!otherNonMmproj)
                {
                    return candidates[0];
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }

        return null;
    }
}
