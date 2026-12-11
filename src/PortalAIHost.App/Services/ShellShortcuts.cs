namespace PortalAIHost.App.Services;

/// <summary>
/// Canonical keyboard navigation shortcuts for the main window. Kept in one place so the
/// accelerators, shortcut cheat sheet, and command palette always agree (Ctrl+1..5 cover
/// every top-level nav item including Devices).
/// </summary>
public static class ShellShortcuts
{
    public sealed record PageShortcut(int Number, string PageTag, string KeyLabel);

    /// <summary>Ordered Ctrl+1..Ctrl+6 navigation bindings matching MainWindow's NavigationView menu.</summary>
    public static IReadOnlyList<PageShortcut> NavigationPages { get; } =
    [
        new(1, "home", "Ctrl+1"),
        new(2, "models", "Ctrl+2"),
        new(3, "apps", "Ctrl+3"),
        new(4, "devices", "Ctrl+4"),
        new(5, "tryit", "Ctrl+5"),
        new(6, "suiteapps", "Ctrl+6"),
    ];

    public const string SettingsPageTag = "settings";
    public const string AboutPageTag = "about";

    public const string SettingsKeyLabel = "Ctrl+,";
    public const string AboutKeyLabel = "F1";
    public const string PaletteKeyLabel = "Ctrl+K";

    /// <summary>Jumps to the search box on the Settings pages ("/" does the same). Ctrl+K stays the command palette.</summary>
    public const string SettingsSearchKeyLabel = "Ctrl+F";

    /// <summary>Page tag for Ctrl+1..5, or null when out of range.</summary>
    public static string? PageForNumber(int number) =>
        NavigationPages.FirstOrDefault(p => p.Number == number)?.PageTag;
}
