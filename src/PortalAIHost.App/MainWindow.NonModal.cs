using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using PortalAIHost.App.Services;

namespace PortalAIHost.App;

public sealed partial class MainWindow : INonModalDialogHost
{
    private TaskCompletionSource<bool>? _fallbackTcs;
    private TaskCompletionSource<bool>? _infoFlyoutTcs;
    private TaskCompletionSource<bool>? _sidePaneTcs;
    private SidePaneSpec? _activeSidePane;
    private bool _sidePaneBusy;
    private Storyboard? _sidePaneBoard;
    private Control? _infoFlyoutOpener;
    private Control? _sidePaneOpener;

    public Task ShowInfoFlyoutAsync(string title, string body, string closeText)
    {
        var existingOpener = _infoFlyoutOpener;
        DismissInfoFlyout(false, restoreFocus: false);
        _infoFlyoutOpener = existingOpener ?? CaptureFocusOpener(InfoFlyoutHost);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _infoFlyoutTcs = tcs;

        InfoFlyoutTitle.Text = title;
        InfoFlyoutBody.Text = body;
        InfoFlyoutCloseButton.Content = closeText;
        AutomationProperties.SetName(InfoFlyoutHost, title);
        SetButtonA11y(InfoFlyoutCloseButton, closeText);
        SetButtonA11y(InfoFlyoutHeaderCloseButton, closeText);

        InfoFlyoutHost.Visibility = Visibility.Visible;
        UpdateNonModalLayout(Root.ActualWidth);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (InfoFlyoutHost.Visibility == Visibility.Visible)
            {
                InfoFlyoutCloseButton.Focus(FocusState.Programmatic);
            }
        });
        return tcs.Task;
    }

    public Task<bool> ShowFallbackBannerAsync(string title, string body, string primaryText, string secondaryText)
    {
        DismissFallbackBanner(false);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _fallbackTcs = tcs;

        FallbackPromptBar.Title = title;
        FallbackPromptBody.Text = body;
        FallbackPromptLocalBtn.Content = primaryText;
        FallbackPromptNoneBtn.Content = secondaryText;
        AutomationProperties.SetName(FallbackPromptBar, title);
        SetButtonA11y(FallbackPromptLocalBtn, primaryText);
        SetButtonA11y(FallbackPromptNoneBtn, secondaryText);

        UpdateNonModalLayout(Root.ActualWidth);
        FallbackPromptBar.IsOpen = true;
        return tcs.Task;
    }

    public async Task<bool> ShowSidePaneAsync(SidePaneSpec spec)
    {
        var existingOpener = _sidePaneOpener;
        CloseActiveSidePane(false, restoreFocus: false);
        _sidePaneOpener = existingOpener ?? CaptureFocusOpener(SidePaneHost);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _sidePaneTcs = tcs;
        _activeSidePane = spec;
        _sidePaneBusy = false;

        var session = new WindowSidePaneSession(this, spec);
        spec.BindSession?.Invoke(session);

        SidePaneTitle.Text = spec.Title;
        SidePaneBody.Content = spec.Content;
        SidePaneCancelButton.Content = spec.CloseText;
        SidePanePrimaryButton.Style = spec.AccentPrimary
            ? (Style)Application.Current.Resources["AccentButtonStyle"]
            : null;

        var closeLabel = AppServices.Strings.Get("Vm_Close");
        AutomationProperties.SetAutomationId(SidePaneHost, spec.AutomationId);
        AutomationProperties.SetName(SidePaneHost, spec.Title);
        SetButtonA11y(SidePaneCloseButton, closeLabel);
        SetButtonA11y(SidePaneCancelButton, spec.CloseText);

        RefreshSidePaneButtons();
        UpdateNonModalLayout(Root.ActualWidth);
        SidePaneHost.Visibility = Visibility.Visible;
        PlaySidePaneEntrance();

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_activeSidePane == spec && SidePaneHost.Visibility == Visibility.Visible)
            {
                var target = spec.GetInitialFocus?.Invoke() as Control ?? SidePaneCancelButton;
                target.Focus(FocusState.Programmatic);
            }
        });

        try
        {
            return await tcs.Task;
        }
        finally
        {
            if (ReferenceEquals(_activeSidePane, spec))
            {
                _activeSidePane = null;
                SidePaneBody.Content = null;
                SidePaneHost.Visibility = Visibility.Collapsed;
            }
            spec.OnClosed?.Invoke();
        }
    }

    public void DismissTransientFlyouts() => DismissInfoFlyout(false);

    public void DismissAll()
    {
        DismissInfoFlyout(false);
        DismissFallbackBanner(false);
        CloseActiveSidePane(false);
    }

    private void RefreshSidePaneButtons()
    {
        if (_activeSidePane is not { } spec) return;

        var primaryText = spec.GetPrimaryText?.Invoke() ?? spec.PrimaryText;
        var hasPrimary = !string.IsNullOrEmpty(primaryText);
        SidePanePrimaryButton.Content = primaryText ?? "";
        SidePanePrimaryButton.Visibility = hasPrimary ? Visibility.Visible : Visibility.Collapsed;
        SidePanePrimaryButton.IsEnabled = hasPrimary && !_sidePaneBusy && (spec.CanPrimary?.Invoke() ?? true);
        if (hasPrimary && primaryText is not null)
        {
            SetButtonA11y(SidePanePrimaryButton, primaryText);
        }

        var secondaryText = spec.GetSecondaryText?.Invoke() ?? spec.SecondaryText;
        var hasSecondary = !string.IsNullOrEmpty(secondaryText);
        SidePaneSecondaryButton.Content = secondaryText ?? "";
        SidePaneSecondaryButton.Visibility = hasSecondary ? Visibility.Visible : Visibility.Collapsed;
        SidePaneSecondaryButton.IsEnabled = hasSecondary && !_sidePaneBusy && (spec.CanSecondary?.Invoke() ?? true);
        if (hasSecondary && secondaryText is not null)
        {
            SetButtonA11y(SidePaneSecondaryButton, secondaryText);
        }

        // Keep button grid strictly symmetric with equal widths and single 8 px gaps.
        if (hasPrimary && hasSecondary)
        {
            SidePanePrimaryCol.Width = new GridLength(1, GridUnitType.Star);
            SidePaneSecondaryCol.Width = new GridLength(1, GridUnitType.Star);
            SidePaneCancelCol.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(SidePanePrimaryButton, 0);
            Grid.SetColumn(SidePaneSecondaryButton, 1);
            Grid.SetColumn(SidePaneCancelButton, 2);
        }
        else if (hasPrimary)
        {
            SidePanePrimaryCol.Width = new GridLength(1, GridUnitType.Star);
            SidePaneSecondaryCol.Width = new GridLength(1, GridUnitType.Star);
            SidePaneCancelCol.Width = new GridLength(0);
            Grid.SetColumn(SidePanePrimaryButton, 0);
            Grid.SetColumn(SidePaneCancelButton, 1);
        }
        else
        {
            SidePanePrimaryCol.Width = new GridLength(1, GridUnitType.Star);
            SidePaneSecondaryCol.Width = new GridLength(0);
            SidePaneCancelCol.Width = new GridLength(0);
            Grid.SetColumn(SidePaneCancelButton, 0);
        }
    }

    private void UpdateNonModalLayout(double rootWidth)
    {
        if (rootWidth <= 0) return;
        InlineBannerStack.MaxWidth = Math.Max(260, rootWidth - 32);
        SidePaneHost.Width = Math.Min(400, Math.Max(260, rootWidth - 24));
        InfoFlyoutHost.MaxWidth = Math.Min(440, Math.Max(260, rootWidth - 24));
    }

    private void PlaySidePaneEntrance()
    {
        if (_sidePaneBoard is not null)
        {
            _sidePaneBoard.Stop();
            _sidePaneBoard = null;
        }

        if (ReducedMotion)
        {
            SidePaneHost.Opacity = 1;
            if (SidePaneHost.RenderTransform is TranslateTransform t) t.X = 0;
            return;
        }

        var slide = SidePaneHost.RenderTransform as TranslateTransform;
        if (slide is null) SidePaneHost.RenderTransform = slide = new TranslateTransform();
        var from = Root.FlowDirection == FlowDirection.RightToLeft ? -24 : 24;
        var spline = new KeySpline
        {
            ControlPoint1 = new Windows.Foundation.Point(Services.Motion.CurveX1, Services.Motion.CurveY1),
            ControlPoint2 = new Windows.Foundation.Point(Services.Motion.CurveX2, Services.Motion.CurveY2),
        };
        var tx = new DoubleAnimationUsingKeyFrames();
        Storyboard.SetTarget(tx, slide);
        Storyboard.SetTargetProperty(tx, "X");
        tx.KeyFrames.Add(new LinearDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = from });
        tx.KeyFrames.Add(new SplineDoubleKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), Value = 0, KeySpline = spline });

        var board = new Storyboard();
        board.Children.Add(tx);
        board.Completed += (_, _) =>
        {
            slide.X = 0;
            if (ReferenceEquals(_sidePaneBoard, board)) _sidePaneBoard = null;
        };
        _sidePaneBoard = board;
        board.Begin();
    }

    private void CloseActiveSidePane(bool primaryAccepted, bool restoreFocus = true)
    {
        var tcs = _sidePaneTcs;
        _sidePaneTcs = null;
        _activeSidePane = null;
        _sidePaneBusy = false;
        if (_sidePaneBoard is not null)
        {
            _sidePaneBoard.Stop();
            _sidePaneBoard = null;
        }
        SidePaneBody.Content = null;
        SidePaneHost.Visibility = Visibility.Collapsed;
        if (restoreFocus) RestoreFocusOpener(ref _sidePaneOpener);
        else _sidePaneOpener = null;
        tcs?.TrySetResult(primaryAccepted);
    }

    private void DismissFallbackBanner(bool useLaptop)
    {
        var tcs = _fallbackTcs;
        _fallbackTcs = null;
        if (FallbackPromptBar.IsOpen)
        {
            FallbackPromptBar.IsOpen = false;
        }
        tcs?.TrySetResult(useLaptop);
    }

    private void DismissInfoFlyout(bool accepted, bool restoreFocus = true)
    {
        var tcs = _infoFlyoutTcs;
        _infoFlyoutTcs = null;
        InfoFlyoutHost.Visibility = Visibility.Collapsed;
        if (restoreFocus) RestoreFocusOpener(ref _infoFlyoutOpener);
        else _infoFlyoutOpener = null;
        tcs?.TrySetResult(accepted);
    }

    private void OnRootPointerPressedForNonModal(object sender, PointerRoutedEventArgs e)
    {
        if (InfoFlyoutHost.Visibility != Visibility.Visible) return;
        if (e.OriginalSource is DependencyObject source && IsDescendantOf(source, InfoFlyoutHost)) return;
        DismissInfoFlyout(false, restoreFocus: false);
    }

    private Control? CaptureFocusOpener(DependencyObject overlay)
    {
        if (Root.XamlRoot is null) return null;
        return FocusManager.GetFocusedElement(Root.XamlRoot) is Control focused
            && !IsDescendantOf(focused, overlay)
            ? focused
            : null;
    }

    private void RestoreFocusOpener(ref Control? opener, bool fallbackToContent = false)
    {
        var target = opener;
        opener = null;
        if (_closed || Root.XamlRoot is null) return;
        if (target is { IsLoaded: true, IsEnabled: true, Visibility: Visibility.Visible })
        {
            target.Focus(FocusState.Programmatic);
            return;
        }

        if (fallbackToContent)
        {
            ContentFrame.Focus(FocusState.Programmatic);
        }
    }

    private static void SetButtonA11y(Button button, string text) => WindowShow.SetButtonA11y(button, text);

    private static bool IsDescendantOf(DependencyObject node, DependencyObject ancestor)
    {
        var cur = node;
        while (cur is not null)
        {
            if (ReferenceEquals(cur, ancestor)) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void OnFallbackLocalClick(object sender, RoutedEventArgs e) => DismissFallbackBanner(true);

    private void OnFallbackNoneClick(object sender, RoutedEventArgs e) => DismissFallbackBanner(false);

    private void OnFallbackBarClosed(InfoBar sender, InfoBarClosedEventArgs args) => DismissFallbackBanner(false);

    private async void OnSidePanePrimaryClick(object sender, RoutedEventArgs e)
    {
        if (_activeSidePane is not { } spec || _sidePaneBusy) return;
        if (spec.CanPrimary is not null && !spec.CanPrimary()) return;
        if (spec.OnPrimaryAsync is null)
        {
            CloseActiveSidePane(true);
            return;
        }

        _sidePaneBusy = true;
        RefreshSidePaneButtons();
        bool shouldClose;
        try
        {
            shouldClose = await spec.OnPrimaryAsync();
        }
        finally
        {
            _sidePaneBusy = false;
        }

        if (shouldClose)
        {
            CloseActiveSidePane(true);
        }
        else if (ReferenceEquals(_activeSidePane, spec))
        {
            RefreshSidePaneButtons();
        }
    }

    private void OnSidePaneSecondaryClick(object sender, RoutedEventArgs e)
    {
        if (_activeSidePane is not { } spec || _sidePaneBusy) return;
        if (spec.OnSecondary?.Invoke() == true)
        {
            CloseActiveSidePane(false);
        }
        else if (ReferenceEquals(_activeSidePane, spec))
        {
            RefreshSidePaneButtons();
        }
    }

    private void OnSidePaneCancelClick(object sender, RoutedEventArgs e) => CloseActiveSidePane(false);

    private void OnSidePaneCloseClick(object sender, RoutedEventArgs e) => CloseActiveSidePane(false);

    private void OnSidePaneKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            CloseActiveSidePane(false);
        }
    }

    private void OnInfoFlyoutCloseClick(object sender, RoutedEventArgs e) => DismissInfoFlyout(false);

    private void OnInfoFlyoutKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            DismissInfoFlyout(false);
        }
    }

    private sealed class WindowSidePaneSession(MainWindow owner, SidePaneSpec spec) : ISidePaneSession
    {
        public void RefreshButtons()
        {
            if (ReferenceEquals(owner._activeSidePane, spec))
            {
                owner.RefreshSidePaneButtons();
            }
        }

        public void Close(bool primaryAccepted)
        {
            if (ReferenceEquals(owner._activeSidePane, spec))
            {
                owner.CloseActiveSidePane(primaryAccepted);
            }
        }
    }
}
