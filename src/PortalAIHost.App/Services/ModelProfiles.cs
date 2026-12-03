using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace PortalAIHost.App.Services;

/// <summary>Quality/speed preference per AI capability (Fast, Balanced, Best).</summary>
public enum ModelProfileTier
{
    Fast = 0,
    Balanced = 1,
    Best = 2,
}

/// <summary>
/// Task-aware model profile definitions and routing rules. Picks the best matching installed (or recommended)
/// model for a capability based on the user's chosen tier (Fast, Balanced, Best).
/// </summary>
public static class ModelProfiles
{
    public sealed record CapabilitySpec(string Id, string Glyph, string LabelKey, string TooltipKey);

    public const string Chat = ModelCategories.Chat;
    public const string Coding = ModelCategories.Coding;
    public const string Vision = ModelCategories.Vision;
    public const string Search = ModelCategories.Search;

    public static IReadOnlyList<CapabilitySpec> Capabilities { get; } =
    [
        new(Chat, "\uE8BD", "Vm_ProfileCapChat", "Vm_ProfileCapChatTip"),
        new(Coding, "\uE943", "Vm_ProfileCapCoding", "Vm_ProfileCapCodingTip"),
        new(Vision, "\uEB9F", "Vm_ProfileCapVision", "Vm_ProfileCapVisionTip"),
        new(Search, "\uE721", "Vm_ProfileCapSearch", "Vm_ProfileCapSearchTip"),
    ];

    public static bool IsKnownCapability(string? id) =>
        !string.IsNullOrWhiteSpace(id) && Capabilities.Any(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    public static string NormalizeCapability(string? id) =>
        Capabilities.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))?.Id ?? Chat;

    public static ModelProfileTier GetTier(IReadOnlyDictionary<string, ModelProfileTier>? saved, string capability)
    {
        if (saved is not null && saved.TryGetValue(capability, out var tier) && Enum.IsDefined(tier))
        {
            return tier;
        }

        return ModelProfileTier.Balanced;
    }

    /// <summary>
    /// Selects the model matching <paramref name="capability"/> and <paramref name="tier"/>.
    /// Prefers installed models that fit this PC; falls back to all installed models of the capability
    /// (or chat models for coding/vision when none are tagged specifically), then active chat model.
    /// </summary>
    public static CatalogueModelSummary? PickModel(
        string capability,
        ModelProfileTier tier,
        IReadOnlyList<CatalogueModelSummary> models)
    {
        if (models.Count == 0)
        {
            return null;
        }

        var installed = models.Where(m => m.Installed && m.StoreFolder is null && !m.Damaged).ToList();
        if (installed.Count == 0)
        {
            return null;
        }

        var matching = installed.Where(m => MatchesCapability(m, capability)).ToList();
        if (matching.Count == 0 && capability is Coding or Vision)
        {
            // Fall back to general installed chat models when no dedicated coding/vision model is installed.
            matching = installed.Where(m => string.Equals(m.Kind, ModelKinds.Chat, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (matching.Count == 0)
        {
            return null;
        }

        var fitting = matching.Where(m => m.FitsThisPc || m.UserAdded).ToList();
        var pool = fitting.Count > 0 ? fitting : matching;

        return tier switch
        {
            ModelProfileTier.Fast => pool
                .OrderBy(m => m.SizeBytes > 0 ? m.SizeBytes : long.MaxValue)
                .ThenByDescending(m => m.Quality)
                .First(),
            ModelProfileTier.Best => pool
                .OrderByDescending(m => m.Quality)
                .ThenByDescending(m => m.SizeBytes)
                .First(),
            _ => PickBalanced(pool),
        };
    }

    private static CatalogueModelSummary PickBalanced(List<CatalogueModelSummary> pool)
    {
        var recommended = pool.FirstOrDefault(m => m.Recommended);
        if (recommended is not null)
        {
            return recommended;
        }

        var ordered = pool.OrderBy(m => m.SizeBytes > 0 ? m.SizeBytes : long.MaxValue)
            .ThenBy(m => m.Quality)
            .ToList();
        return ordered[ordered.Count / 2];
    }

    private static bool MatchesCapability(CatalogueModelSummary model, string capability)
    {
        var cat = ModelCategories.Resolve(model.Category, model.Kind);
        if (string.Equals(cat, capability, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return capability == Chat && string.Equals(model.Kind, ModelKinds.Chat, StringComparison.OrdinalIgnoreCase) && cat == ModelCategories.Reasoning;
    }

    public static string TierLabelKey(ModelProfileTier tier) => tier switch
    {
        ModelProfileTier.Fast => "Vm_ProfileFast",
        ModelProfileTier.Best => "Vm_ProfileBest",
        _ => "Vm_ProfileBalanced",
    };
}
