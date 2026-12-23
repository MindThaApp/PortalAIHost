using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace PortalAIHost.App.Services;

/// <summary>
/// The decisions every window makes about theme and backdrop, kept in one place so the main, tray and welcome windows
/// cannot drift apart. High contrast always wins: the system colours and a plain background are used and no material
/// or forced Light/Dark theme is applied on top.
/// </summary>
public static class WindowAppearance
{
    public static BackdropKind BackdropFor(bool highContrast, MaterialChoice material) =>
        WindowAppearanceRules.BackdropFor(highContrast, material);

    public static ElementTheme ThemeFor(bool highContrast, ThemeChoice theme) =>
        WindowAppearanceRules.ThemeFor(highContrast, theme) switch
        {
            ThemeMode.Light => ElementTheme.Light,
            ThemeMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

    public static BackdropKind KindOf(SystemBackdrop? backdrop) => backdrop switch
    {
        MicaBackdrop => BackdropKind.Mica,
        DesktopAcrylicBackdrop => BackdropKind.Acrylic,
        _ => BackdropKind.None,
    };

    /// <summary>Assigns the window's backdrop only when its kind actually changes (re-creating one on every colour change flickers and leaks).</summary>
    public static void ApplyBackdrop(Window window, BackdropKind wanted)
    {
        if (KindOf(window.SystemBackdrop) == wanted && (wanted != BackdropKind.None || window.SystemBackdrop is null)) return;
        window.SystemBackdrop = wanted switch
        {
            BackdropKind.Mica => new MicaBackdrop(),
            BackdropKind.Acrylic => new DesktopAcrylicBackdrop(),
            _ => null,
        };
    }
}
