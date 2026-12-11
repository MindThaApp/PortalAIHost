namespace Portal.AppDirectory;

/// <summary>UI density levels mirrored without a WinUI dependency so placement rules are unit-testable.</summary>
public enum AppDiscoveryDensity
{
    Compact,
    Standard,
    Comfortable,
}

/// <summary>Density-aware placement limits so companion cards and contextual suggestions never feel cluttered.</summary>
public static class AppDiscoveryPolicy
{
    /// <summary>Maximum number of companion apps shown in the Home/Dashboard card.</summary>
    public static int MaxHomeCompanionApps(AppDiscoveryDensity density) => density switch
    {
        AppDiscoveryDensity.Compact => 2,
        AppDiscoveryDensity.Comfortable => 4,
        _ => 3,
    };

    /// <summary>Maximum number of contextual suggestion cards shown on a page.</summary>
    public static int MaxContextualSuggestions(AppDiscoveryDensity density) => density switch
    {
        AppDiscoveryDensity.Compact => 1,
        AppDiscoveryDensity.Comfortable => 2,
        _ => 1,
    };

    /// <summary>Whether contextual suggestions show their secondary tagline inline (false in Compact; shown in tooltip).</summary>
    public static bool ShowContextualDescription(AppDiscoveryDensity density) => density != AppDiscoveryDensity.Compact;
}
