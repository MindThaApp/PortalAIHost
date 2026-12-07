namespace PortalAIHost.App.Services;

/// <summary>
/// When a "New" tag shows. A feature carries the release it arrived in; the tag shows while that release is the one the
/// What's new page covers (<see cref="Links.WhatsNewVersion"/>), so it goes away by itself in the next release.
/// </summary>
public static class NewBadgeRule
{
    /// <summary>The release that introduced the features tagged New in this build.</summary>
    public const string Release = "1.0.11";

    public static bool IsNew(string? introducedIn) =>
        !string.IsNullOrEmpty(introducedIn) && string.Equals(introducedIn, Links.WhatsNewVersion, StringComparison.Ordinal);

    /// <summary>The release a Settings topic arrived in, or null for a topic that is not new.</summary>
    public static string? SinceForPage(string page) =>
        page is SettingsSections.WorksWith or SettingsSections.Tools ? Release : null;
}
