using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Portal.Shell.Flyouts;

/// <summary>
/// Shared DWM, backdrop, foreground-activation, popup-dismissal, and Win32 teardown helpers so hidden flyouts
/// and closed windows never leave lingering transparent HWNDs or DWM drop shadows.
/// </summary>
internal static class FlyoutWindowTeardown
{
    public const int DwmCornerDoNotRound = 1;
    public const int DwmCornerRound = 2;
    public const int DwmCornerRoundSmall = 3;

    private const int DwmwaNcRenderingPolicy = 2;
    private const int DwmncrpUseWindowStyle = 0;
    private const int DwmncrpDisabled = 1;
    private const int DwmwaCloak = 13;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaColorNone = unchecked((int)0xFFFFFFFE);

    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80;
    private const long WsExNoActivate = 0x08000000;

    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;
    private const int SwShow = 5;
    private const int SwRestore = 9;
    private const uint WmClose = 0x0010;
    private const uint SwpNosize = 0x0001;
    private const uint SwpNomove = 0x0002;
    private const uint SwpNozorder = 0x0004;
    private const uint SwpNoactivate = 0x0010;
    private const uint SwpHidewindow = 0x0080;
    private const uint GwOwner = 4;
    private const uint GaRootOwner = 3;
    private const uint AsfwAny = unchecked((uint)-1);

    private sealed class BackdropSuspendState
    {
        public bool Suspended;
    }

    private static readonly ConditionalWeakTable<Window, BackdropSuspendState> BackdropStates = new();

    public static void SetBackdropSuspended(Window window, bool suspended)
    {
        var state = BackdropStates.GetOrCreateValue(window);
        state.Suspended = suspended;
    }

    public static bool IsBackdropSuspended(Window window) =>
        BackdropStates.TryGetValue(window, out var state) && state.Suspended;

    /// <summary>
    /// Guards timer and Win32 subclass callbacks so exceptions never escape into native WndProc frames.
    /// </summary>
    public static void RunSafe(string scope, Action body)
    {
        try
        {
            body();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine($"[{scope}] {ex}");
        }
    }

    /// <summary>
    /// Guards <see cref="AppWindow.IsShownInSwitchers"/> against environments where it throws.
    /// </summary>
    public static void TrySetShownInSwitchers(Window window, bool shown)
    {
        try
        {
            window.AppWindow.IsShownInSwitchers = shown;
        }
        catch (Exception ex) when (ex is NotImplementedException or COMException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine($"IsShownInSwitchers({shown}): {ex.Message}");
        }
    }

    /// <summary>
    /// Applies borderless floating card chrome (rounded DWM corners, no border line, tool window, hidden from switchers).
    /// </summary>
    public static void ApplyCardChrome(Window window, IntPtr hwnd, int cornerPreference = DwmCornerRound, bool noActivate = false)
    {
        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(true, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        window.AppWindow.SetPresenter(presenter);
        TrySetShownInSwitchers(window, false);

        if (hwnd != IntPtr.Zero)
        {
            var ex = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64() | WsExToolWindow;
            if (noActivate)
            {
                ex |= WsExNoActivate;
            }

            _ = SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(ex));
            var corner = cornerPreference;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
            var noBorder = DwmwaColorNone;
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref noBorder, sizeof(int));
        }
    }

    /// <summary>
    /// Restores DWM non-client shadow/corners, uncloaks the HWND, and unsuspends the backdrop before showing.
    /// </summary>
    public static void PrepareShow(
        Window window,
        IntPtr hwnd,
        bool applyCardChrome = false,
        int cornerPreference = DwmCornerRound,
        SystemBackdrop? fallbackBackdrop = null)
    {
        if (hwnd != IntPtr.Zero)
        {
            var cloak = 0;
            _ = DwmSetWindowAttribute(hwnd, DwmwaCloak, ref cloak, sizeof(int));
            var policy = DwmncrpUseWindowStyle;
            _ = DwmSetWindowAttribute(hwnd, DwmwaNcRenderingPolicy, ref policy, sizeof(int));
            if (applyCardChrome)
            {
                var corner = cornerPreference;
                _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
                var noBorder = DwmwaColorNone;
                _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref noBorder, sizeof(int));
            }
        }

        SetBackdropSuspended(window, false);
        if (fallbackBackdrop is not null && window.SystemBackdrop is null)
        {
            try
            {
                window.SystemBackdrop = fallbackBackdrop;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
            }
        }
    }

    /// <summary>
    /// Cancels animations/timers, closes open light-dismiss popups, clears SystemBackdrop and DWM shadow/composition state,
    /// and hides via both AppWindow.Hide and ShowWindow(SW_HIDE).
    /// </summary>
    public static void SafeHide(Window window, IntPtr hwnd, Action? cancelAnimations = null, bool clearBackdrop = true)
    {
        try
        {
            cancelAnimations?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }

        DismissOpenLightDismissPopups(window.Content?.XamlRoot);

        if (clearBackdrop)
        {
            SetBackdropSuspended(window, true);
            try
            {
                window.SystemBackdrop = null;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
            }
        }

        if (hwnd != IntPtr.Zero)
        {
            var policy = DwmncrpDisabled;
            _ = DwmSetWindowAttribute(hwnd, DwmwaNcRenderingPolicy, ref policy, sizeof(int));
            var cloak = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaCloak, ref cloak, sizeof(int));
        }

        try
        {
            window.AppWindow.Hide();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
        }

        if (hwnd != IntPtr.Zero)
        {
            _ = ShowWindow(hwnd, SwHide);
            _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpHidewindow | SwpNoactivate | SwpNomove | SwpNosize | SwpNozorder);
        }
    }

    /// <summary>
    /// Tears down animations, open light-dismiss popups, SystemBackdrop, and DWM shadow on a closing window.
    /// </summary>
    public static void ClearBackdropAndShadow(Window window, IntPtr hwnd, Action? cancelAnimations = null)
    {
        try
        {
            cancelAnimations?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }

        DismissOpenLightDismissPopups(window.Content?.XamlRoot);
        SetBackdropSuspended(window, true);
        try
        {
            window.SystemBackdrop = null;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
        }

        if (hwnd != IntPtr.Zero)
        {
            var policy = DwmncrpDisabled;
            _ = DwmSetWindowAttribute(hwnd, DwmwaNcRenderingPolicy, ref policy, sizeof(int));
            var cloak = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaCloak, ref cloak, sizeof(int));
        }
    }

    /// <summary>
    /// True when <paramref name="xamlRoot"/> currently has an open light-dismiss WinUI Popup (e.g. MenuFlyout, ComboBox, TeachingTip).
    /// </summary>
    public static bool HasOpenLightDismissPopup(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null)
        {
            return false;
        }

        try
        {
            var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
            for (var i = 0; i < popups.Count; i++)
            {
                if (popups[i].IsLightDismissEnabled && popups[i].IsOpen)
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
        }

        return false;
    }

    /// <summary>
    /// Closes open light-dismiss WinUI Popups (MenuFlyout, Flyout, ComboBox dropdown, TeachingTip) on <paramref name="xamlRoot"/>
    /// while preserving modal ContentDialogs (<c>IsLightDismissEnabled == false</c>).
    /// </summary>
    public static void DismissOpenLightDismissPopups(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null)
        {
            return;
        }

        try
        {
            var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
            for (var i = popups.Count - 1; i >= 0; i--)
            {
                var popup = popups[i];
                if (popup.IsLightDismissEnabled && popup.IsOpen)
                {
                    popup.IsOpen = false;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// Reliably moves foreground activation to <paramref name="hwnd"/> so subsequent deactivation transitions fire.
    /// </summary>
    public static bool TryForceForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (GetForegroundWindow() == hwnd)
        {
            return true;
        }

        _ = AllowSetForegroundWindow(AsfwAny);
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd)
        {
            return true;
        }

        var fg = GetForegroundWindow();
        var fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0u;
        var curThread = GetCurrentThreadId();
        if (fgThread != 0 && fgThread != curThread && AttachThreadInput(curThread, fgThread, true))
        {
            try
            {
                _ = BringWindowToTop(hwnd);
                _ = SetForegroundWindow(hwnd);
            }
            finally
            {
                _ = AttachThreadInput(curThread, fgThread, false);
            }
        }
        else
        {
            _ = BringWindowToTop(hwnd);
            _ = SetForegroundWindow(hwnd);
        }

        return GetForegroundWindow() == hwnd;
    }

    /// <summary>
    /// True when <paramref name="candidateHwnd"/> is a child or owned popup (e.g. MenuFlyout, ComboBox, ToolTip) of <paramref name="ownerHwnd"/>.
    /// </summary>
    public static bool IsOwnedPopup(IntPtr candidateHwnd, IntPtr ownerHwnd)
    {
        if (candidateHwnd == IntPtr.Zero || ownerHwnd == IntPtr.Zero || candidateHwnd == ownerHwnd)
        {
            return false;
        }

        if (IsChild(ownerHwnd, candidateHwnd))
        {
            return true;
        }

        if (GetAncestor(candidateHwnd, GaRootOwner) == ownerHwnd)
        {
            return true;
        }

        var cur = candidateHwnd;
        for (var i = 0; i < 8 && cur != IntPtr.Zero; i++)
        {
            var owner = GetWindow(cur, GwOwner);
            if (owner == IntPtr.Zero)
            {
                break;
            }

            if (owner == ownerHwnd)
            {
                return true;
            }

            cur = owner;
        }

        return false;
    }

    public static bool IsWindowVisibleNative(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindowVisible(hwnd);

    public static void RestoreAndShow(IntPtr hwnd, bool activate)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (IsIconic(hwnd))
        {
            _ = ShowWindow(hwnd, SwRestore);
        }
        else if (!IsWindowVisible(hwnd))
        {
            _ = ShowWindow(hwnd, activate ? SwShow : SwShowNoActivate);
        }
    }

    public static bool PostCloseNative(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);

    public static IntPtr GetForegroundNative() => GetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
