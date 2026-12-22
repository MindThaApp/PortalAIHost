using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace PortalAIHost.App.Services;

/// <summary>Opens a window, activating it unless a test run asked for windows that never take the keyboard.</summary>
public static class WindowShow
{
    public static void Open(Window window)
    {
        if (AppOptions.NoActivate) window.AppWindow.Show(false);
        else window.Activate();
    }

    internal static void SetButtonA11y(Button button, string text)
    {
        AutomationProperties.SetName(button, text);
        AutomationProperties.SetHelpText(button, text);
        ToolTipService.SetToolTip(button, text);
    }

    /// <summary>Makes custom title-bar caption buttons match the app theme and keep &gt;= 4.5:1 inactive contrast.</summary>
    public static void ApplyTitleBarColours(AppWindow appWindow, ElementTheme actualTheme, bool highContrast)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var tb = appWindow.TitleBar;
        if (highContrast)
        {
            tb.ButtonBackgroundColor = null;
            tb.ButtonInactiveBackgroundColor = null;
            tb.ButtonForegroundColor = null;
            tb.ButtonInactiveForegroundColor = null;
            tb.ButtonHoverBackgroundColor = null;
            tb.ButtonHoverForegroundColor = null;
            tb.ButtonPressedBackgroundColor = null;
            tb.ButtonPressedForegroundColor = null;
            return;
        }

        var dark = actualTheme == ElementTheme.Dark;
        var fg = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        var hover = dark ? Windows.UI.Color.FromArgb(0x20, 255, 255, 255) : Windows.UI.Color.FromArgb(0x18, 0, 0, 0);
        var press = dark ? Windows.UI.Color.FromArgb(0x38, 255, 255, 255) : Windows.UI.Color.FromArgb(0x30, 0, 0, 0);
        var (r, g, b) = AppearanceMath.InactiveCaptionForegroundRgb(dark);
        var inactive = Windows.UI.Color.FromArgb(0xFF, r, g, b);
        tb.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        tb.ButtonForegroundColor = fg;
        tb.ButtonInactiveForegroundColor = inactive;
        tb.ButtonHoverBackgroundColor = hover;
        tb.ButtonHoverForegroundColor = fg;
        tb.ButtonPressedBackgroundColor = press;
        tb.ButtonPressedForegroundColor = fg;
    }
}
