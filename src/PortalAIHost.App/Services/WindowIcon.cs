using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;

namespace PortalAIHost.App.Services;

internal static class WindowIcon
{
    private const uint WmSetIcon = 0x0080;
    private const nint IconSmall = 0;
    private const nint IconBig = 1;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x0010;
    private const uint LrDefaultSize = 0x0040;

    private static nint _smallIcon;
    private static nint _bigIcon;

    public static void Apply(AppWindow window)
    {
        try
        {
            var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "portalaihost.ico");
            if (!System.IO.File.Exists(iconPath)) return;
            window.SetIcon(iconPath);
            ApplyNativeIcons(Win32Interop.GetWindowFromWindowId(window.Id), iconPath);
        }
        catch (Exception)
        {
            // A missing or unreadable icon must not prevent the window from opening.
        }
    }

    private static void ApplyNativeIcons(nint hwnd, string iconPath)
    {
        if (hwnd == 0) return;
        if (_smallIcon == 0)
            _smallIcon = LoadImage(0, iconPath, ImageIcon, 16, 16, LrLoadFromFile);
        if (_bigIcon == 0)
            _bigIcon = LoadImage(0, iconPath, ImageIcon, 32, 32, LrLoadFromFile | LrDefaultSize);
        if (_smallIcon != 0) SendMessage(hwnd, WmSetIcon, IconSmall, _smallIcon);
        if (_bigIcon != 0) SendMessage(hwnd, WmSetIcon, IconBig, _bigIcon);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImage(nint hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern nint SendMessage(nint hWnd, uint msg, nint wParam, nint lParam);
}
