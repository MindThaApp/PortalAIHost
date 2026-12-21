using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Portal.Shell.Flyouts;
using PortalAIHost.App.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Windows.Graphics;
using WinRT.Interop;

namespace PortalAIHost.App;

/// <summary>
/// The tray pop-up (design guide 4.4): borderless, always on top, not in Alt+Tab. Esc, outside click, deactivation,
/// or a second tray click closes it immediately with ghost-free DWM/backdrop teardown; clicks inside keep it open.
/// </summary>
public sealed partial class TrayPopupWindow : LightDismissWindow
{
    private const int MarginDip = 8;
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    private readonly Windows.UI.ViewManagement.UISettings _ui = new();
    private readonly Windows.UI.ViewManagement.AccessibilitySettings _access = new();
    private readonly IntPtr _hwnd;
    private Storyboard? _openBoard;
    private bool _closed;

    public TrayPopupWindow()
    {
        ViewModel = new TrayPopupViewModel(AppServices.Host, AppServices.Ui, AppServices.Strings, link: AppServices.Shell.ClientLink);
        ViewModel.OpenApp = () =>
        {
            Hide();
            OpenAppRequested?.Invoke();
        };
        ViewModel.Live.CopyToClipboard = CopyText;
        InitializeComponent();
        Bindings?.Initialize();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "portalaihost.ico"));
        Title = AppServices.Strings.Get("TrayWindowTitle");
        _hwnd = WindowNative.GetWindowHandle(this);
        UiDirection.Apply(Root);

        var flyout = InitializeFlyout(Root, FlyoutWindowTeardown.DwmCornerRound);
        flyout.CancelAnimations = StopOpenAnimation;
        flyout.Dismissed += _ =>
        {
            ViewModel.Hide();
            Hidden?.Invoke();
        };

        ApplyAppearance(AppOptions.WithOverrides(AppServices.Shell.State.Appearance));
        try
        {
            _ui.ColorValuesChanged += OnColorValuesChanged;
        }
        catch (COMException)
        {
        }

        Closed += OnClosed;
    }

    private void OnColorValuesChanged(Windows.UI.ViewManagement.UISettings sender, object args)
    {
        if (_closed)
        {
            return;
        }

        AppServices.Ui.Post(() =>
        {
            if (!_closed && !FlyoutWindowTeardown.IsBackdropSuspended(this))
            {
                ApplyAppearance(AppOptions.WithOverrides(AppServices.Shell.State.Appearance));
            }
        });
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        StopOpenAnimation();
        try
        {
            _ui.ColorValuesChanged -= OnColorValuesChanged;
        }
        catch (COMException)
        {
        }

        ViewModel.Hide();
        ViewModel.Dispose();
    }

    private static void CopyText(string text)
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
        catch (COMException)
        {
        }
    }

    /// <summary>Syncs requested theme, backdrop material, and High Contrast with the user's Appearance settings.</summary>
    public void ApplyAppearance(AppearancePrefs prefs)
    {
        if (_closed || FlyoutWindowTeardown.IsBackdropSuspended(this))
        {
            return;
        }

        Root.RequestedTheme = prefs.Theme switch
        {
            ThemeChoice.Light => ElementTheme.Light,
            ThemeChoice.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        var plain = _access.HighContrast || prefs.Material == MaterialChoice.Solid;
        if (plain)
        {
            SystemBackdrop = null;
        }
        else if (prefs.Material == MaterialChoice.Mica)
        {
            if (SystemBackdrop is not MicaBackdrop)
            {
                SystemBackdrop = new MicaBackdrop();
            }
        }
        else if (SystemBackdrop is not DesktopAcrylicBackdrop)
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }

        if (plain)
        {
            ThemeBrush.Bind(Root, Microsoft.UI.Xaml.Controls.Panel.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        }
        else
        {
            ThemeBrush.Unbind(Root, Microsoft.UI.Xaml.Controls.Panel.BackgroundProperty);
            Root.Background = null;
        }
    }

    public TrayPopupViewModel ViewModel { get; }

    /// <summary>Raised when the user chose Open app; the owner of this window shows the main window.</summary>
    public event Action? OpenAppRequested;

    /// <summary>Raised after the pop-up hid itself.</summary>
    public event Action? Hidden;

    /// <summary>True while the pop-up is on screen.</summary>
    public bool IsShown => IsFlyoutOpen;

    /// <summary>Shows the pop-up next to the icon at (x, y) in screen pixels, on that monitor.</summary>
    public void ShowAt(int x, int y)
    {
        if (_closed)
        {
            return;
        }

        DebugLog.Write("ShowAt begin");
        Flyout.Show(
            layoutBeforeShow: () =>
            {
                ApplyAppearance(AppOptions.WithOverrides(AppServices.Shell.State.Appearance));
                var display = DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.Nearest);
                var scale = TargetDpiScale(x, y);
                var work = ToBox(display.WorkArea);
                Root.Measure(new Windows.Foundation.Size(TrayPlacement.DefaultWidthDip, double.PositiveInfinity));
                var (width, height, margin) = TrayPlacement.ComputeSize(
                    Root.DesiredSize.Height, scale, work, TrayPlacement.DefaultWidthDip,
                    TrayPlacement.DefaultMinHeightDip, TrayPlacement.DefaultMaxHeightDip, MarginDip);
                var (px, py) = TrayPlacement.Place((x, y), ToBox(display.OuterBounds), work, width, height, margin);
                DebugLog.Write("measured");
                AppWindow.MoveAndResize(new RectInt32(px, py, width, height));
                DebugLog.Write("moved");
            },
            afterShow: () =>
            {
                ViewModel.Show(); // reading the host starts only now
                DebugLog.Write("window shown");
                PlayOpen();
                DebugLog.Write("opened");
                PopupTiming.Shown();
            },
            noActivate: AppOptions.NoActivate);
    }

    /// <summary>Hides the pop-up and stops reading the host.</summary>
    public void Hide() => HideFlyout(FlyoutDismissReason.ProgrammaticHide);

    private double TargetDpiScale(int x, int y)
    {
        var mon = MonitorFromPoint(new NativePoint { X = x, Y = y }, MonitorDefaultToNearest);
        if (mon != IntPtr.Zero && GetDpiForMonitor(mon, MdtEffectiveDpi, out var dpiX, out _) == 0 && dpiX >= 96)
        {
            return dpiX / 96.0;
        }

        return Math.Max(1.0, GetDpiForWindow(_hwnd) / 96.0);
    }

    private void PlayOpen()
    {
        StopOpenAnimation();

        // The shared motion token; skipped when Windows animations are off or the user chose reduced motion.
        if (AppearanceMath.ReducedMotion(AppServices.Shell.State.Appearance.Motion, _ui.AnimationsEnabled))
        {
            Root.Opacity = 1;
            Slide.Y = 0;
            return;
        }

        var board = new Storyboard();
        board.Children.Add(Animate(Root, "Opacity", 0, 1));
        board.Children.Add(Animate(Slide, "Y", 8, 0));
        board.Completed += (_, _) =>
        {
            Root.Opacity = 1;
            Slide.Y = 0;
            if (ReferenceEquals(_openBoard, board))
            {
                _openBoard = null;
            }
        };
        _openBoard = board;
        board.Begin();
    }

    private void StopOpenAnimation()
    {
        if (_openBoard is not null)
        {
            _openBoard.Stop();
            _openBoard = null;
        }

        Root.Opacity = 1;
        Slide.Y = 0;
    }

    private static DoubleAnimationUsingKeyFrames Animate(DependencyObject target, string property, double from, double to)
    {
        // Each key frame needs its own KeySpline: one instance cannot be attached to two frames (E_INVALIDARG).
        var spline = new KeySpline
        {
            ControlPoint1 = new Windows.Foundation.Point(Motion.CurveX1, Motion.CurveY1),
            ControlPoint2 = new Windows.Foundation.Point(Motion.CurveX2, Motion.CurveY2),
        };
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = from });
        a.KeyFrames.Add(new SplineDoubleKeyFrame { KeyTime = Motion.Base, Value = to, KeySpline = spline });
        Storyboard.SetTarget(a, target);
        Storyboard.SetTargetProperty(a, property);
        return a;
    }

    private static Box ToBox(RectInt32 r) => new(r.X, r.Y, r.Width, r.Height);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}

/// <summary>
/// Measures the time from process start to the pop-up being visible (cold start). Debug builds append one line to a
/// file in the temp folder; release builds do nothing. The number comes from a test run, never a live check.
/// </summary>
public static class PopupTiming
{
#if DEBUG
    private static bool _reported;
#endif

    /// <summary>True when this process was started by a tray click rather than by opening the main window.</summary>
    public static bool ColdPopup { get; set; }

    public static void Shown()
    {
#if DEBUG
        if (_reported || !ColdPopup)
        {
            return;
        }

        _reported = true;
        try
        {
            var ms = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "PortalAIHost-popup-timing.log"),
                $"{DateTime.Now:O} cold start to pop-up visible: {ms:0} ms{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
#endif
    }
}

/// <summary>Debug builds append timestamped steps to a log in the temp folder; release builds do nothing.</summary>
public static class DebugLog
{
    [Conditional("DEBUG")]
    public static void Write(string text)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "PortalAIHost-crash.log"),
                $"{DateTime.Now:O} {text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
