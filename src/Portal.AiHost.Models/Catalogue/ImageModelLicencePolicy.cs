namespace Portal.AiHost.Core.Catalogue;

/// <summary>Why an image or upscaler model entry was blocked by <see cref="ImageModelLicencePolicy"/>.</summary>
public enum ImageModelBlockReason
{
    None = 0,
    UkExcluded = 1,
    UncensoredInStore = 2,
    AdultModelsDisabled = 3,
    LicenceNotStoreAllowed = 4,
    CompanionLicenceNotStoreAllowed = 5,
}

/// <summary>Explicit evaluation outcome for one catalogue entry under the image model licence and safety policy.</summary>
public sealed record ImageModelPolicyDecision(bool Allowed, ImageModelBlockReason ReasonCode, string? Reason)
{
    public static ImageModelPolicyDecision Allow { get; } = new(true, ImageModelBlockReason.None, null);
}

/// <summary>
/// Enforces Store licence allow-list, UK territory exclusion, uncensored/adult model gating,
/// companion-file licence checks, and shared encoder deduplication for image and upscaler models.
/// </summary>
public static class ImageModelLicencePolicy
{
    private static readonly HashSet<string> StoreAllowList = new(StringComparer.OrdinalIgnoreCase)
    {
        "Apache-2.0",
        "MIT",
        "BSD-3-Clause",
        "CreativeML-OpenRAIL++-M",
    };

    /// <summary>SPDX identifiers permitted in Microsoft Store builds.</summary>
    public static IReadOnlySet<string> StoreAllowListedLicences => StoreAllowList;

    /// <summary>True when <paramref name="spdx"/> is an exact match on the Store licence allow-list.</summary>
    public static bool IsStoreAllowListedSpdx(string? spdx) =>
        !string.IsNullOrWhiteSpace(spdx) && StoreAllowList.Contains(spdx.Trim());

    /// <summary>
    /// True when the entry is excluded from UK use (e.g., Tencent Hunyuan Community License).
    /// UK-excluded models are blocked in both Store and Personal builds.
    /// </summary>
    public static bool IsUkExcluded(CatalogueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.UkExcluded)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(entry.Licence?.Spdx)
            && entry.Licence.Spdx.Contains("Hunyuan", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ContainsHunyuanImage(entry.Id) || ContainsHunyuanImage(entry.Family);
    }

    /// <summary>True when the entry is marked uncensored/adult-only or belongs to the Chroma family.</summary>
    public static bool IsUncensoredOrAdult(CatalogueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Uncensored)
        {
            return true;
        }

        if (string.Equals(entry.Family?.Trim(), "chroma", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var id = entry.Id?.Trim() ?? "";
        return string.Equals(id, "chroma", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("chroma-", StringComparison.OrdinalIgnoreCase)
            || id.StartsWith("chroma1", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Evaluates whether <paramref name="entry"/> is permitted in the given build flavour and settings.</summary>
    public static ImageModelPolicyDecision Evaluate(CatalogueEntry entry, bool isStoreBuild, bool adultModelsEnabled = false)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (IsUkExcluded(entry))
        {
            return new ImageModelPolicyDecision(false, ImageModelBlockReason.UkExcluded, "Not licensed for UK use.");
        }

        if (IsUncensoredOrAdult(entry))
        {
            if (isStoreBuild)
            {
                return new ImageModelPolicyDecision(false, ImageModelBlockReason.UncensoredInStore, "Uncensored models are not permitted in Store builds.");
            }

            if (!adultModelsEnabled)
            {
                return new ImageModelPolicyDecision(false, ImageModelBlockReason.AdultModelsDisabled, "Enable adult / uncensored models in Settings to use this model.");
            }
        }

        if (isStoreBuild)
        {
            var spdx = entry.Licence?.Spdx?.Trim() ?? "";
            if (entry.Licence is not { CommercialOk: true } || !IsStoreAllowListedSpdx(spdx))
            {
                return new ImageModelPolicyDecision(
                    false,
                    ImageModelBlockReason.LicenceNotStoreAllowed,
                    string.IsNullOrEmpty(spdx)
                        ? "Model licence is missing and cannot be used in Store builds."
                        : $"Licence '{spdx}' is not on the Store allow-list.");
            }

            foreach (var file in entry.Files)
            {
                if (!string.IsNullOrWhiteSpace(file.LicenceSpdx) && !IsStoreAllowListedSpdx(file.LicenceSpdx))
                {
                    return new ImageModelPolicyDecision(
                        false,
                        ImageModelBlockReason.CompanionLicenceNotStoreAllowed,
                        $"Companion file '{file.Name}' licence '{file.LicenceSpdx}' is not on the Store allow-list.");
                }
            }
        }

        return ImageModelPolicyDecision.Allow;
    }

    /// <summary>Returns only the entries permitted under the given build flavour and adult-model setting.</summary>
    public static IReadOnlyList<CatalogueEntry> Filter(IEnumerable<CatalogueEntry> entries, bool isStoreBuild, bool adultModelsEnabled = false)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Where(e => Evaluate(e, isStoreBuild, adultModelsEnabled).Allowed).ToList();
    }

    /// <summary>True when the entry's minimum VRAM requirement fits within <paramref name="availableVramGb"/>.</summary>
    public static bool FitsVramProfile(CatalogueEntry entry, double availableVramGb)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return (entry.MinVramGb ?? 0) <= availableVramGb;
    }

    /// <summary>
    /// Deduplicates shared companion files (such as Qwen3-4B or Qwen2.5-VL text encoders) across multiple catalogue entries.
    /// Files with a verified SHA-256 are keyed by hash; otherwise they are keyed by (repo, commit, name).
    /// </summary>
    public static IReadOnlyList<CatalogueFile> DeduplicateSharedFiles(IEnumerable<CatalogueEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<CatalogueFile>();

        foreach (var entry in entries)
        {
            foreach (var file in entry.Files)
            {
                var key = file.HasVerifiedHash
                    ? "sha256:" + file.Sha256
                    : $"ref:{file.HfRepo ?? entry.HfRepo}|{file.HfCommit ?? entry.HfCommit}|{file.Name}";

                if (seen.Add(key))
                {
                    result.Add(file);
                }
            }
        }

        return result;
    }

    private static bool ContainsHunyuanImage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal);
        return normalized.Contains("hunyuanimage", StringComparison.OrdinalIgnoreCase);
    }
}
