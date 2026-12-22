using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace PortalAIHost.App.Services;

/// <summary>
/// Applies <see cref="MaterialChoice"/> to a WinUI <see cref="Window.SystemBackdrop"/> only when the
/// effective material kind changes, keeping existing Mica/Acrylic backdrops across theme and colour changes.
/// </summary>
internal static class WindowBackdrop
{
    public static MaterialChoice CurrentKind(SystemBackdrop? backdrop) => backdrop switch
    {
        DesktopAcrylicBackdrop => MaterialChoice.Acrylic,
        MicaBackdrop => MaterialChoice.Mica,
        _ => MaterialChoice.Solid,
    };

    public static bool ApplyIfChanged(Window window, MaterialChoice material, bool highContrast, bool isClosed)
    {
        if (isClosed || Portal.Shell.Flyouts.FlyoutWindowTeardown.IsBackdropSuspended(window))
        {
            return false;
        }

        var current = CurrentKind(window.SystemBackdrop);
        var desired = AppearanceMath.EffectiveMaterial(material, highContrast);
        if (!AppearanceMath.NeedsBackdropSwap(current, material, highContrast))
        {
            return false;
        }

        window.SystemBackdrop = desired switch
        {
            MaterialChoice.Acrylic => new DesktopAcrylicBackdrop(),
            MaterialChoice.Mica => new MicaBackdrop(),
            _ => null,
        };
        return true;
    }

    public static ElementTheme ToElementTheme(ThemeChoice theme) => theme switch
    {
        ThemeChoice.Light => ElementTheme.Light,
        ThemeChoice.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };
}
