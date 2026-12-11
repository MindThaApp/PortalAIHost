using Microsoft.UI.Xaml;

namespace Portal.Shell.Flyouts;

/// <summary>
/// Base window for light-dismiss flyouts and floating popups managed by <see cref="LightDismissFlyoutController"/>.
/// </summary>
public class LightDismissWindow : Window
{
    private LightDismissFlyoutController? _flyout;

    public LightDismissFlyoutController Flyout =>
        _flyout ?? throw new InvalidOperationException("Call InitializeFlyout after InitializeComponent.");

    public bool IsFlyoutOpen => _flyout?.IsOpen ?? false;

    public bool JustDeactivated => _flyout?.JustDeactivated ?? false;

    protected LightDismissFlyoutController InitializeFlyout(
        FrameworkElement root,
        int cornerPreference = FlyoutWindowTeardown.DwmCornerRound)
    {
        _flyout ??= new LightDismissFlyoutController(this, root, cornerPreference);
        return _flyout;
    }

    public TrayClickAction HandleTrayClick() => _flyout?.HandleTrayClick() ?? TrayClickAction.Show;

    public void HideFlyout(FlyoutDismissReason reason = FlyoutDismissReason.ProgrammaticHide) => _flyout?.Hide(reason);

    public void QuitFlyout() => _flyout?.Quit();
}
