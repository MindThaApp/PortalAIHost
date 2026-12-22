using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace PortalAIHost.App.Services;

/// <summary>Live session handle for an open non-modal side pane.</summary>
public interface ISidePaneSession
{
    /// <summary>Re-evaluates primary/secondary button labels and enabled states.</summary>
    void RefreshButtons();

    /// <summary>Closes the pane programmatically (for example after async pairing finishes).</summary>
    void Close(bool primaryAccepted);
}

/// <summary>Descriptor for a non-modal side pane rendered without dimming or blocking the app.</summary>
public sealed class SidePaneSpec
{
    public required string Title { get; init; }
    public required UIElement Content { get; init; }
    public string? PrimaryText { get; init; }
    public string? SecondaryText { get; init; }
    public required string CloseText { get; init; }
    public string AutomationId { get; init; } = "SidePaneHost";
    public bool AccentPrimary { get; init; } = true;
    public Func<bool>? CanPrimary { get; init; }
    public Func<bool>? CanSecondary { get; init; }
    public Func<string>? GetPrimaryText { get; init; }
    public Func<string?>? GetSecondaryText { get; init; }
    public Func<Task<bool>>? OnPrimaryAsync { get; init; }
    public Func<bool>? OnSecondary { get; init; }
    public Action<ISidePaneSession>? BindSession { get; init; }
    public Func<FrameworkElement?>? GetInitialFocus { get; init; }
    public Action? OnClosed { get; init; }
}

/// <summary>Window-hosted non-modal surfaces (side panes, light-dismiss info flyout, inline InfoBars).</summary>
public interface INonModalDialogHost
{
    Task ShowInfoFlyoutAsync(string title, string body, string closeText);
    Task<bool> ShowFallbackBannerAsync(string title, string body, string primaryText, string secondaryText);
    Task<bool> ShowSidePaneAsync(SidePaneSpec spec);
    void DismissTransientFlyouts();
    void DismissAll();
}

public sealed partial class WinUiDialogService
{
    /// <summary>Optional window host that renders non-modal side panes, light-dismiss flyouts, and inline InfoBars inside Root.</summary>
    public INonModalDialogHost? NonModalHost { get; set; }

    private Popup? _fallbackPopup;

    internal Task ShowNonModalInfoAsync(string title, string body, string closeText) =>
        RunOnUiAsync<bool>(async () =>
        {
            if (NonModalHost is { } host)
            {
                await host.ShowInfoFlyoutAsync(title, body, closeText);
                return true;
            }

            if (!TryGetLiveRoot(out var liveRoot)) return false;
            return await ShowPopupCardAsync(liveRoot, tcs =>
            {
                var closeButton = new Button
                {
                    Content = closeText,
                    HorizontalAlignment = HorizontalAlignment.Right,
                };
                WindowShow.SetButtonA11y(closeButton, closeText);
                closeButton.Click += (_, _) => tcs.TrySetResult(false);

                var panel = new StackPanel { Spacing = 12, MaxWidth = 420 };
                panel.Children.Add(new TextBlock
                {
                    Text = title,
                    Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
                    TextWrapping = TextWrapping.Wrap,
                });
                panel.Children.Add(new ScrollViewer
                {
                    IsTabStop = false,
                    MaxHeight = 380,
                    Content = new TextBlock
                    {
                        Text = body,
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                    },
                });
                panel.Children.Add(closeButton);
                return panel;
            }, lightDismiss: true);
        });

    internal Task<bool> ShowNonModalFallbackAsync(string title, string body, string primaryText, string secondaryText) =>
        RunOnUiAsync(() =>
        {
            if (NonModalHost is { } host)
            {
                return host.ShowFallbackBannerAsync(title, body, primaryText, secondaryText);
            }

            if (!TryGetLiveRoot(out var liveRoot)) return Task.FromResult(false);
            return ShowPopupCardAsync(liveRoot, tcs =>
            {
                var primary = new Button
                {
                    Content = primaryText,
                    Style = (Style)Application.Current.Resources["AccentButtonStyle"],
                };
                WindowShow.SetButtonA11y(primary, primaryText);
                primary.Click += (_, _) => tcs.TrySetResult(true);

                var secondary = new Button { Content = secondaryText };
                WindowShow.SetButtonA11y(secondary, secondaryText);
                secondary.Click += (_, _) => tcs.TrySetResult(false);

                var actions = new Controls.ChipWrap { Spacing = 8 };
                actions.Children.Add(primary);
                actions.Children.Add(secondary);

                var bodyText = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
                AutomationProperties.SetLiveSetting(bodyText, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
                var content = new StackPanel { Spacing = 10 };
                content.Children.Add(bodyText);
                content.Children.Add(actions);

                var bar = new InfoBar
                {
                    Title = title,
                    Severity = InfoBarSeverity.Warning,
                    IsOpen = true,
                    IsClosable = true,
                    Content = content,
                    MaxWidth = 480,
                };
                AutomationProperties.SetName(bar, title);
                bar.Closed += (_, _) => tcs.TrySetResult(false);
                return bar;
            }, lightDismiss: false);
        });

    internal Task<bool> ShowNonModalSidePaneAsync(SidePaneSpec spec)
    {
        if (NonModalHost is { } host)
        {
            return host.ShowSidePaneAsync(spec);
        }

        if (!TryGetLiveRoot(out var liveRoot))
        {
            spec.OnClosed?.Invoke();
            return Task.FromResult(false);
        }

        return ShowPopupSidePaneFallbackAsync(liveRoot, spec);
    }

    private async Task<bool> ShowPopupCardAsync(XamlRoot liveRoot, Func<TaskCompletionSource<bool>, UIElement> buildContent, bool lightDismiss)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _fallbackPopup?.IsOpen = false;
            var card = new Border
            {
                FlowDirection = UiDirection.Current,
                RequestedTheme = ThemeOf(liveRoot),
                Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"],
                BorderBrush = (Brush)Application.Current.Resources["AppCardStrokeBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16),
                Child = buildContent(tcs),
            };
            var popup = new Popup
            {
                XamlRoot = liveRoot,
                IsLightDismissEnabled = lightDismiss,
                ShouldConstrainToRootBounds = true,
                Child = card,
                HorizontalOffset = 24,
                VerticalOffset = 56,
            };
            popup.Closed += (_, _) => tcs.TrySetResult(false);
            _fallbackPopup = popup;
            popup.IsOpen = true;
            return await tcs.Task;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (_fallbackPopup is { IsOpen: true } p)
            {
                p.IsOpen = false;
            }
            _fallbackPopup = null;
        }
    }

    private async Task<bool> ShowPopupSidePaneFallbackAsync(XamlRoot liveRoot, SidePaneSpec spec)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _fallbackPopup?.IsOpen = false;
            var primaryBtn = new Button
            {
                Content = spec.GetPrimaryText?.Invoke() ?? spec.PrimaryText,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            if (spec.AccentPrimary)
            {
                primaryBtn.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            }
            var secondaryBtn = new Button { HorizontalAlignment = HorizontalAlignment.Stretch };
            var cancelBtn = new Button { Content = spec.CloseText, HorizontalAlignment = HorizontalAlignment.Stretch };
            WindowShow.SetButtonA11y(cancelBtn, spec.CloseText);

            void Refresh()
            {
                if (spec.GetPrimaryText is { } gp) primaryBtn.Content = gp();
                var primText = primaryBtn.Content as string;
                primaryBtn.Visibility = string.IsNullOrEmpty(primText) ? Visibility.Collapsed : Visibility.Visible;
                primaryBtn.IsEnabled = spec.CanPrimary?.Invoke() ?? true;
                if (!string.IsNullOrEmpty(primText)) WindowShow.SetButtonA11y(primaryBtn, primText);
                var secText = spec.GetSecondaryText?.Invoke() ?? spec.SecondaryText;
                secondaryBtn.Content = secText ?? "";
                secondaryBtn.Visibility = string.IsNullOrEmpty(secText) ? Visibility.Collapsed : Visibility.Visible;
                secondaryBtn.IsEnabled = spec.CanSecondary?.Invoke() ?? true;
                if (!string.IsNullOrEmpty(secText)) WindowShow.SetButtonA11y(secondaryBtn, secText);
            }

            var session = new FallbackPaneSession(Refresh, ok => tcs.TrySetResult(ok));
            spec.BindSession?.Invoke(session);
            primaryBtn.Click += async (_, _) =>
            {
                if (spec.OnPrimaryAsync is null || await spec.OnPrimaryAsync()) tcs.TrySetResult(true);
            };
            secondaryBtn.Click += (_, _) =>
            {
                if (spec.OnSecondary?.Invoke() == true) tcs.TrySetResult(false);
            };
            cancelBtn.Click += (_, _) => tcs.TrySetResult(false);

            var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            footer.Children.Add(primaryBtn);
            footer.Children.Add(secondaryBtn);
            footer.Children.Add(cancelBtn);

            var layout = new StackPanel { Spacing = 12, Width = 380 };
            layout.Children.Add(new TextBlock
            {
                Text = spec.Title,
                Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
                TextWrapping = TextWrapping.Wrap,
            });
            layout.Children.Add(new ScrollViewer { IsTabStop = false, MaxHeight = 460, Content = spec.Content });
            layout.Children.Add(footer);

            var card = new Border
            {
                FlowDirection = UiDirection.Current,
                RequestedTheme = ThemeOf(liveRoot),
                Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"],
                BorderBrush = (Brush)Application.Current.Resources["AppCardStrokeBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16),
                Child = layout,
            };
            var popup = new Popup
            {
                XamlRoot = liveRoot,
                IsLightDismissEnabled = false,
                ShouldConstrainToRootBounds = true,
                Child = card,
                HorizontalOffset = Math.Max(16, liveRoot.Size.Width - 428),
                VerticalOffset = 56,
            };
            popup.Closed += (_, _) => tcs.TrySetResult(false);
            _fallbackPopup = popup;
            Refresh();
            popup.IsOpen = true;
            spec.GetInitialFocus?.Invoke()?.Focus(FocusState.Programmatic);
            return await tcs.Task;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (_fallbackPopup is { IsOpen: true } p) p.IsOpen = false;
            _fallbackPopup = null;
            spec.OnClosed?.Invoke();
        }
    }

    private sealed class FallbackPaneSession(Action refresh, Action<bool> close) : ISidePaneSession
    {
        public void RefreshButtons() => refresh();
        public void Close(bool primaryAccepted) => close(primaryAccepted);
    }
}
