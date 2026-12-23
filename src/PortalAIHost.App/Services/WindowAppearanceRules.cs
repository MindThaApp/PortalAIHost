namespace PortalAIHost.App.Services;

/// <summary>Which see-through material a window shows.</summary>
public enum BackdropKind { None, Mica, Acrylic }

/// <summary>The theme a window asks for; Default follows Windows.</summary>
public enum ThemeMode { Default, Light, Dark }

/// <summary>
/// The pure decisions every window makes about theme and backdrop. High contrast always wins: the system colours and
/// a plain background are used and no material or forced Light/Dark theme is applied on top.
/// </summary>
public static class WindowAppearanceRules
{
    public static BackdropKind BackdropFor(bool highContrast, MaterialChoice material) =>
        highContrast || material == MaterialChoice.Solid ? BackdropKind.None
        : material == MaterialChoice.Acrylic ? BackdropKind.Acrylic
        : BackdropKind.Mica;

    public static ThemeMode ThemeFor(bool highContrast, ThemeChoice theme) =>
        highContrast ? ThemeMode.Default
        : theme switch
        {
            ThemeChoice.Light => ThemeMode.Light,
            ThemeChoice.Dark => ThemeMode.Dark,
            _ => ThemeMode.Default,
        };
}
