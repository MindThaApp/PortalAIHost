using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Services;

/// <summary>The two client-mode non-modal prompts: the inline "home PC unreachable" InfoBar and the pairing side pane.</summary>
public sealed partial class WinUiDialogService
{
    /// <summary>
    /// The one calm prompt shown as an inline actionable InfoBar.
    /// Returns true for "Use this laptop's model"; None, Close, or Escape is false.
    /// </summary>
    public Task<bool> ShowFallbackPromptAsync(string pcName) =>
        ShowNonModalFallbackAsync(
            _s.Get("Vm_FallbackTitle"),
            _s.Format("Vm_FallbackBody", pcName),
            _s.Get("Vm_FallbackLocal"),
            _s.Get("Vm_FallbackNone"));

    /// <summary>Shows the pairing wizard in a non-modal side pane for <paramref name="vm"/>. Returns true when a PC was paired.</summary>
    public Task<bool> ShowPairingAsync(PairingViewModel vm) => RunOnUiAsync(async () =>
    {
        if (!TryGetLiveRoot(out _)) return false;

        var paired = false;
        var intro = new TextBlock { Text = _s.Get("Vm_PairIntro"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var linkBox = new TextBox
        {
            PlaceholderText = _s.Get("Vm_PairLinkPlaceholder"),
            AcceptsReturn = false,
            FlowDirection = FlowDirection.LeftToRight,
        };
        AutomationProperties.SetAutomationId(linkBox, "PairingLinkBox");
        AutomationProperties.SetName(linkBox, _s.Get("Vm_PairLinkName"));

        var paste = PasteButton(vm);
        var pcText = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var fingerprint = new TextBlock { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
        var nameBox = new TextBox { Header = _s.Get("Vm_PairDeviceName"), MaxLength = 64 };
        AutomationProperties.SetAutomationId(nameBox, "PairingDeviceNameBox");
        AutomationProperties.SetName(nameBox, _s.Get("Vm_PairDeviceName"));

        var progress = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var ring = new ProgressRing { IsActive = true, Width = 20, Height = 20 };
        AutomationProperties.SetAccessibilityView(ring, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        progress.Children.Add(ring);
        progress.Children.Add(new TextBlock { Text = _s.Get("Vm_PairWorking"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });

        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
        };
        AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);

        var panel = new StackPanel { Spacing = 12, FlowDirection = UiDirection.Current };
        foreach (var child in new UIElement[] { intro, linkBox, paste, pcText, fingerprint, nameBox, progress, error })
            panel.Children.Add(child);

        ISidePaneSession? session = null;

        void Refresh()
        {
            intro.Visibility = linkBox.Visibility = paste.Visibility = vm.OnLink ? Visibility.Visible : Visibility.Collapsed;
            pcText.Visibility = fingerprint.Visibility = nameBox.Visibility = vm.OnConfirm ? Visibility.Visible : Visibility.Collapsed;
            progress.Visibility = vm.OnWorking ? Visibility.Visible : Visibility.Collapsed;
            pcText.Text = _s.Format("Vm_PairConfirmPc", vm.PcName);
            fingerprint.Text = _s.Format("Vm_PairFingerprint", vm.FingerprintText);
            error.Text = vm.Error;
            error.Visibility = vm.HasError ? Visibility.Visible : Visibility.Collapsed;
            paste.Style = vm.ClipboardHasLink ? (Style)Application.Current.Resources["AccentButtonStyle"] : null;
            session?.RefreshButtons();
        }

        void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PairingViewModel.LinkText) && linkBox.Text != vm.LinkText)
            {
                linkBox.Text = vm.LinkText;
            }
            Refresh();
        }

        void OnPaired(string _)
        {
            paired = true;
            session?.Close(true);
        }

        vm.PropertyChanged += OnVmPropertyChanged;
        vm.Paired += OnPaired;
        linkBox.TextChanged += (_, _) => { if (vm.LinkText != linkBox.Text) vm.LinkText = linkBox.Text; };
        linkBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && vm.OnLink && vm.CanCheck)
            {
                e.Handled = true;
                vm.CheckCommand.Execute(null);
            }
        };
        nameBox.Text = vm.DeviceName;
        nameBox.TextChanged += (_, _) => { if (vm.DeviceName != nameBox.Text) vm.DeviceName = nameBox.Text; };
        nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && vm.OnConfirm && vm.CanConfirm)
            {
                e.Handled = true;
                vm.ConfirmCommand.Execute(null);
            }
        };

        try
        {
            await ReadClipboardAsync(vm);
            Refresh();

            await ShowNonModalSidePaneAsync(new SidePaneSpec
            {
                Title = _s.Get("Vm_PairTitle"),
                Content = panel,
                PrimaryText = _s.Get("Vm_PairNext"),
                CloseText = _s.Get("Vm_PairCancel"),
                AutomationId = "PairingSidePane",
                GetPrimaryText = () => vm.OnConfirm ? _s.Get("Vm_PairConfirm") : _s.Get("Vm_PairNext"),
                CanPrimary = () => vm.OnLink ? vm.CanCheck : vm.CanConfirm,
                GetSecondaryText = () => vm.OnConfirm ? _s.Get("Vm_PairBack") : null,
                CanSecondary = () => vm.OnConfirm,
                BindSession = s => session = s,
                GetInitialFocus = () => linkBox,
                OnPrimaryAsync = () =>
                {
                    if (vm.OnLink) vm.CheckCommand.Execute(null);
                    else if (vm.OnConfirm) vm.ConfirmCommand.Execute(null);
                    return Task.FromResult(false);
                },
                OnSecondary = () =>
                {
                    vm.BackCommand.Execute(null);
                    return false;
                },
                OnClosed = () =>
                {
                    if (!paired) vm.CancelCommand.Execute(null);
                },
            });
            return paired;
        }
        finally
        {
            vm.PropertyChanged -= OnVmPropertyChanged;
            vm.Paired -= OnPaired;
        }
    });

    private Button PasteButton(PairingViewModel vm)
    {
        var button = new Button { HorizontalAlignment = HorizontalAlignment.Left };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var icon = new FontIcon { Glyph = "\uE77F", FontSize = 16 };
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = _s.Get("Vm_PairPaste") });
        button.Content = content;
        AutomationProperties.SetAutomationId(button, "PairingPasteButton");
        AutomationProperties.SetName(button, _s.Get("Vm_PairPaste"));
        AutomationProperties.SetHelpText(button, _s.Get("Vm_PairPasteTip"));
        ToolTipService.SetToolTip(button, _s.Get("Vm_PairPasteTip"));
        button.Click += async (_, _) =>
        {
            var text = await SafeClipboard.TryGetTextAsync();
            if (text is not null) vm.UseLink(text);
        };
        return button;
    }

    private static async Task ReadClipboardAsync(PairingViewModel vm) =>
        vm.NoteClipboard(await SafeClipboard.TryGetTextAsync());
}
