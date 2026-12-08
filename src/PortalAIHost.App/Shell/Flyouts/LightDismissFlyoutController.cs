using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace Portal.Shell.Flyouts;

/// <summary>
/// Controls light-dismiss activation, Escape handling, single-instance guarding, system lifecycle dismissal,
/// and ghost-free DWM/backdrop teardown for WinUI 3 flyout windows.
/// </summary>
public sealed class LightDismissFlyoutController : ILightDismissFlyoutInstance, IDisposable
{
    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNosize = 0x1;
    private const uint SwpNomove = 0x2;
    private const uint SwpShowwindow = 0x40;

    private readonly Window _window;
    private readonly FrameworkElement _root;
    private readonly IntPtr _hwnd;
    private readonly int _cornerPreference;
    private readonly LightDismissFlyoutState _state = new();
    private readonly WindowLifecycleSubclass _lifecycle;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _watch;
    private SystemBackdrop? _initialBackdrop;
    private IntPtr _foregroundAtOpen;
    private bool _allowClose;
    private bool _disposed;

    public LightDismissFlyoutController(
        Window window,
        FrameworkElement root,
        int cornerPreference = FlyoutWindowTeardown.DwmCornerRound)
    {
        _window = window;
        _root = root;
        _hwnd = WindowNative.GetWindowHandle(window);
        _cornerPreference = cornerPreference;
        _initialBackdrop = window.SystemBackdrop;

        FlyoutWindowTeardown.ApplyCardChrome(window, _hwnd, cornerPreference, noActivate: false);

        _lifecycle = new WindowLifecycleSubclass(_hwnd, subclassId: 101);
        _lifecycle.ActivateChanged += (active, otherHwnd) => FlyoutWindowTeardown.RunSafe("flyout-wm-activate", () =>
        {
            if (active)
            {
                _state.MarkActivated();
                _watch?.Stop();
            }
            else
            {
                HandleDeactivation(otherHwnd);
            }
        });
        _lifecycle.EscapeKeyPressed += () => FlyoutWindowTeardown.RunSafe("flyout-wm-esc", HandleEscape);
        _lifecycle.CloseRequested += () =>
        {
            if (_allowClose)
            {
                return false;
            }

            FlyoutWindowTeardown.RunSafe("flyout-wm-close", () => Hide(FlyoutDismissReason.WindowClosing));
            return true;
        };
        _lifecycle.SystemLifecycleEvent += reason => FlyoutWindowTeardown.RunSafe("flyout-sys-event", () => OnSystemLifecycleEvent(reason));

        window.Activated += (_, e) => FlyoutWindowTeardown.RunSafe("flyout-activated", () => OnWindowActivated(e.WindowActivationState));
        window.AppWindow.Closing += (_, e) =>
        {
            if (_allowClose)
            {
                return;
            }

            e.Cancel = true;
            FlyoutWindowTeardown.RunSafe("flyout-closing", () => Hide(FlyoutDismissReason.WindowClosing));
        };
        window.Closed += (_, _) => Dispose();
        root.PreviewKeyDown += OnRootPreviewKeyDown;
    }

    public IntPtr Hwnd => _hwnd;

    public bool IsOpen => _state.IsOpenOrShowing;

    public bool JustDeactivated => _state.WasJustDismissedByDeactivation(Environment.TickCount64);

    public LightDismissFlyoutState State => _state;

    public Func<bool>? EscapeIntercept { get; set; }

    public Func<bool>? KeepOnFocusLoss { get; set; }

    public Action? CancelAnimations { get; set; }

    public IntPtr CompanionHwnd { get; set; }

    public Func<bool>? CompanionInteracting { get; set; }

    public Func<long>? CompanionReleaseTick { get; set; }

    public event Action<FlyoutDismissReason>? Dismissed;

    private bool Interacting => CompanionInteracting?.Invoke() ?? false;

    private long SinceRelease => CompanionReleaseTick is { } f ? Environment.TickCount64 - f() : long.MaxValue;

    public TrayClickAction HandleTrayClick() => _state.HandleTrayClick(Environment.TickCount64);

    public void Show(Action layoutBeforeShow, Action? afterShow = null, bool noActivate = false)
    {
        if (_disposed || !_state.BeginShow())
        {
            return;
        }

        var generation = _state.Generation;

        if (_window.SystemBackdrop is { } activeBackdrop)
        {
            _initialBackdrop = activeBackdrop;
        }

        FlyoutInstanceRegistry.Shared.RegisterOpen(this);
        CancelAnimations?.Invoke();
        FlyoutWindowTeardown.PrepareShow(
            _window,
            _hwnd,
            applyCardChrome: true,
            cornerPreference: _cornerPreference,
            fallbackBackdrop: _initialBackdrop);

        RunWithSuppressedDpiDismiss(layoutBeforeShow);

        if (noActivate)
        {
            _window.AppWindow.Show(false);
        }
        else
        {
            _window.AppWindow.Show(true);
            _ = SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, SwpNomove | SwpNosize | SwpShowwindow);

            RunWithSuppressedDpiDismiss(layoutBeforeShow);

            _window.Activate();
            var forced = FlyoutWindowTeardown.TryForceForeground(_hwnd);
            if (forced || FlyoutWindowTeardown.GetForegroundNative() == _hwnd)
            {
                _state.MarkActivated();
            }
        }

        _foregroundAtOpen = FlyoutWindowTeardown.GetForegroundNative();
        _state.CompleteShow(generation);

        if (!noActivate && !_state.ActivatedOnce && IsOpen)
        {
            StartWatch();
        }

        afterShow?.Invoke();
    }

    public void Relayout(Action layoutAction)
    {
        if (_disposed)
        {
            return;
        }

        RunWithSuppressedDpiDismiss(layoutAction);
    }

    public void Dismiss(FlyoutDismissReason reason) => Hide(reason);

    public void Hide(FlyoutDismissReason reason = FlyoutDismissReason.ProgrammaticHide)
    {
        _watch?.Stop();
        if (_disposed || !_state.BeginHide(reason, Environment.TickCount64, out var generation))
        {
            return;
        }

        FlyoutInstanceRegistry.Shared.Unregister(this);
        FlyoutWindowTeardown.SafeHide(_window, _hwnd, CancelAnimations, clearBackdrop: true);
        _state.CompleteHide(generation);
        Dismissed?.Invoke(reason);
    }

    public void Quit()
    {
        if (_disposed)
        {
            return;
        }

        _allowClose = true;
        Hide(FlyoutDismissReason.ProgrammaticHide);
        _state.MarkClosed();
        FlyoutWindowTeardown.SafeHide(_window, _hwnd, CancelAnimations, clearBackdrop: true);
        _lifecycle.Dispose();
        _disposed = true;
        try
        {
            _window.Close();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _allowClose = true;
        _watch?.Stop();
        _root.PreviewKeyDown -= OnRootPreviewKeyDown;
        FlyoutInstanceRegistry.Shared.Unregister(this);
        _state.MarkClosed();
        _lifecycle.Dispose();
        _disposed = true;
    }

    private void RunWithSuppressedDpiDismiss(Action action)
    {
        _state.SuppressDpiDismiss = true;
        try
        {
            action();
        }
        finally
        {
            _state.SuppressDpiDismiss = false;
        }
    }

    private void OnWindowActivated(WindowActivationState state)
    {
        if (state != WindowActivationState.Deactivated)
        {
            _state.MarkActivated();
            _watch?.Stop();
            return;
        }

        HandleDeactivation(IntPtr.Zero);
    }

    private void HandleDeactivation(IntPtr otherHwnd, bool forceCheck = false)
    {
        if (!IsOpen)
        {
            return;
        }

        if (!forceCheck && _state.State == FlyoutLifecycleState.Showing)
        {
            return;
        }

        if (KeepOnFocusLoss?.Invoke() == true)
        {
            return;
        }

        var fg = otherHwnd != IntPtr.Zero ? otherHwnd : FlyoutWindowTeardown.GetForegroundNative();
        var isOwned = FlyoutWindowTeardown.IsOwnedPopup(fg, _hwnd);

        if (isOwned || FlyoutWindowTeardown.HasOpenLightDismissPopup(_root.XamlRoot))
        {
            StartWatch();
            return;
        }

        if (CompanionHwnd != IntPtr.Zero && (fg == CompanionHwnd || Interacting || SinceRelease < LightDismissFlyoutState.DefaultCompanionSettleMs))
        {
            StartWatch();
            return;
        }

        if (_state.ShouldDismissOnDeactivation(
            fg,
            _hwnd,
            CompanionHwnd,
            Interacting,
            SinceRelease,
            keepOnFocusLoss: false,
            isOwnedPopup: false,
            requirePriorActivation: !forceCheck))
        {
            Hide(FlyoutDismissReason.Deactivated);
            return;
        }

        if (!_state.ActivatedOnce && fg != IntPtr.Zero && fg != _foregroundAtOpen && fg != _hwnd && fg != CompanionHwnd)
        {
            Hide(FlyoutDismissReason.OutsideClick);
        }
    }

    private void StartWatch()
    {
        _watch ??= CreateWatch();
        if (!_watch.IsRunning)
        {
            _watch.Start();
        }
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateWatch()
    {
        var t = _window.DispatcherQueue.CreateTimer();
        t.Interval = TimeSpan.FromMilliseconds(100);
        t.Tick += (_, _) => FlyoutWindowTeardown.RunSafe("flyout-watch", WatchTick);
        return t;
    }

    private void WatchTick()
    {
        if (!IsOpen)
        {
            _watch?.Stop();
            return;
        }

        var fg = FlyoutWindowTeardown.GetForegroundNative();
        if (fg == _hwnd && !FlyoutWindowTeardown.HasOpenLightDismissPopup(_root.XamlRoot))
        {
            _state.MarkActivated();
            _watch?.Stop();
            return;
        }

        if (KeepOnFocusLoss?.Invoke() == true)
        {
            return;
        }

        if (FlyoutWindowTeardown.IsOwnedPopup(fg, _hwnd) || FlyoutWindowTeardown.HasOpenLightDismissPopup(_root.XamlRoot))
        {
            return;
        }

        if (_state.ActivatedOnce)
        {
            if (_state.ShouldDismissOnDeactivation(fg, _hwnd, CompanionHwnd, Interacting, SinceRelease, false, false, requirePriorActivation: true))
            {
                Hide(FlyoutDismissReason.Deactivated);
            }
            else if (CompanionHwnd != IntPtr.Zero && fg == CompanionHwnd && !Interacting && SinceRelease >= LightDismissFlyoutState.DefaultCompanionSettleMs)
            {
                _ = FlyoutWindowTeardown.TryForceForeground(_hwnd);
            }

            return;
        }

        if (fg != IntPtr.Zero && fg != _foregroundAtOpen && fg != CompanionHwnd && !Interacting)
        {
            Hide(FlyoutDismissReason.OutsideClick);
        }
    }

    private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape)
        {
            return;
        }

        if (e.OriginalSource is ComboBox { IsDropDownOpen: true } || FlyoutWindowTeardown.HasOpenLightDismissPopup(_root.XamlRoot))
        {
            return;
        }

        e.Handled = true;
        FlyoutWindowTeardown.RunSafe("flyout-esc", HandleEscape);
    }

    private void HandleEscape()
    {
        if (!IsOpen)
        {
            return;
        }

        if (FlyoutWindowTeardown.HasOpenLightDismissPopup(_root.XamlRoot))
        {
            FlyoutWindowTeardown.DismissOpenLightDismissPopups(_root.XamlRoot);
            return;
        }

        var intercepted = EscapeIntercept?.Invoke() == true;
        if (!_state.ShouldDismissOnEscape(intercepted))
        {
            return;
        }

        Hide(FlyoutDismissReason.EscapeKey);
    }

    private void OnSystemLifecycleEvent(FlyoutDismissReason reason)
    {
        if (!_state.ShouldDismissOnSystemEvent(reason))
        {
            return;
        }

        Hide(reason);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
