namespace PortalAIHost.App.Services;

/// <summary>Decides the layout direction and effective language tag for a UI language. Only Arabic is shipped as right-to-left.</summary>
public static class UiDirectionRule
{
    public static bool IsRightToLeft(string? language) =>
        !string.IsNullOrWhiteSpace(language)
        && (language.Equals("ar", StringComparison.OrdinalIgnoreCase)
            || language.StartsWith("ar-", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Picks the active UI language tag in priority order: explicit override, packaged primary override,
    /// system application language, then thread UI culture.
    /// </summary>
    public static string? ResolveLanguage(
        string? explicitOverride,
        string? primaryLanguageOverride,
        string? systemLanguage,
        string? uiCulture)
    {
        foreach (var candidate in new[] { explicitOverride, primaryLanguageOverride, systemLanguage, uiCulture })
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }
}
