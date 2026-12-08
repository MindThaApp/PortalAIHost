using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Portal.AiHost.Contracts;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Services;

/// <summary>The two tool token dialogs: create (the approval) and the one-time token display.</summary>
public sealed partial class WinUiDialogService : IToolTokenDialogs
{
    /// <summary>
    /// The create dialog. Its Create button is the approval, so it only enables once the draft is valid and the
    /// summary above it says in words what the token will allow. Enter creates (when valid), Escape cancels.
    /// </summary>
    public async Task<bool> ShowCreateAsync(ToolTokenDraft draft)
    {
        if (Root is null) return false;
        await _one.WaitAsync();
        try
        {
            var name = new TextBox { Header = _s.Get("Vm_ToolFieldName"), PlaceholderText = _s.Get("Vm_ToolFieldNameHint"), MaxLength = ToolTokenDraft.MaxNameLength, Text = draft.Name };
            AutomationProperties.SetName(name, _s.Get("Vm_ToolFieldName"));

            var scopes = new StackPanel { Spacing = 0 };
            scopes.Children.Add(new TextBlock { Text = _s.Get("Vm_ToolFieldScopes"), Margin = new Thickness(0, 0, 0, 4) });
            var boxes = new List<CheckBox>();
            foreach (var scope in ToolScopes.All)
            {
                var box = new CheckBox { Content = _s.Get("Vm_ToolScope_" + scope), IsChecked = draft.Scopes.Contains(scope), Tag = scope };
                var help = _s.Get("Vm_ToolScopeHelp_" + scope);
                ToolTipService.SetToolTip(box, help);
                AutomationProperties.SetHelpText(box, help);
                boxes.Add(box);
                scopes.Children.Add(box);
            }

            var rate = Number(_s.Get("Vm_ToolFieldRate"), draft.RequestsPerMinute, ToolTokenDraft.MinRate, ToolTokenDraft.MaxRate);
            var concurrent = Number(_s.Get("Vm_ToolFieldConcurrent"), draft.MaxConcurrent, ToolTokenDraft.MinConcurrent, ToolTokenDraft.MaxConcurrentLimit);
            var days = Number(_s.Get("Vm_ToolFieldDays"), draft.ExpiryDays, ToolTokenDraft.MinDays, ToolTokenDraft.MaxDays);
            var never = new CheckBox { Content = _s.Get("Vm_ToolFieldNever"), IsChecked = draft.NeverExpires };
            ToolTipService.SetToolTip(never, _s.Get("Vm_ToolFieldNeverHelp"));
            AutomationProperties.SetHelpText(never, _s.Get("Vm_ToolFieldNeverHelp"));

            var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = false };
            AutomationProperties.SetLiveSetting(summary, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            AutomationProperties.SetName(summary, _s.Get("Vm_ToolSummaryName"));
            var summaryCard = new Border
            {
                Padding = new Thickness(12),
                CornerRadius = new CornerRadius(6),
                Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(1),
                Child = summary,
            };
            var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"] };

            var panel = new StackPanel { Spacing = 12, MinWidth = 280 };
            foreach (var child in new UIElement[] { name, scopes, rate, concurrent, days, never, summaryCard, problem })
                panel.Children.Add(child);

            var dialog = new ContentDialog
            {
                XamlRoot = Root,
                FlowDirection = UiDirection.Current,
                RequestedTheme = ThemeOf(),
                Title = _s.Get("Vm_ToolCreateTitle"),
                Content = new ScrollViewer { Content = panel, IsTabStop = false },
                PrimaryButtonText = _s.Get("Vm_ToolCreateConfirm"),
                CloseButtonText = _s.Get("Vm_Cancel"),
                DefaultButton = ContentDialogButton.Primary,
            };
            AutomationProperties.SetName(dialog, _s.Get("Vm_ToolCreateTitle"));

            void Read()
            {
                draft.Name = name.Text;
                draft.RequestsPerMinute = rate.Value;
                draft.MaxConcurrent = concurrent.Value;
                draft.ExpiryDays = days.Value;
                draft.NeverExpires = never.IsChecked == true;
                draft.Scopes.Clear();
                foreach (var b in boxes.Where(b => b.IsChecked == true)) draft.Scopes.Add((string)b.Tag);
                days.IsEnabled = !draft.NeverExpires;
                var now = DateTimeOffset.Now;
                summary.Text = draft.Summary(_s, now);
                var first = draft.Problem(_s);
                // A blank name is the starting state: the Create button just stays off, no red text yet.
                problem.Text = draft.Name.Length == 0 ? "" : first ?? "";
                dialog.IsPrimaryButtonEnabled = first is null;
            }

            name.TextChanged += (_, _) => Read();
            rate.ValueChanged += (_, _) => Read();
            concurrent.ValueChanged += (_, _) => Read();
            days.ValueChanged += (_, _) => Read();
            never.Click += (_, _) => Read();
            foreach (var b in boxes) b.Click += (_, _) => Read();
            dialog.Opened += (_, _) => name.Focus(FocusState.Programmatic);
            Read();

            Current = dialog;
            return await dialog.ShowAsync() == ContentDialogResult.Primary && draft.Problem(_s) is null;
        }
        finally
        {
            Current = null;
            _one.Release();
        }
    }

    private static NumberBox Number(string header, double value, int min, int max)
    {
        var box = new NumberBox
        {
            Header = header,
            Value = value,
            Minimum = min,
            Maximum = max,
            SmallChange = 1,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten,
        };
        AutomationProperties.SetName(box, header);
        return box;
    }

    /// <summary>
    /// Shows the new token once. The text box is cleared when the dialog closes; nothing else holds the text.
    /// Copy keeps the dialog open so the user can paste it elsewhere first, then press Done.
    /// </summary>
    public async Task ShowTokenOnceAsync(string name, string token)
    {
        if (Root is null) return;
        await _one.WaitAsync();
        try
        {
            var note = new TextBlock { Text = _s.Get("Vm_ToolTokenOnce"), TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var box = new TextBox
            {
                Text = token,
                IsReadOnly = true,
                IsTextPredictionEnabled = false,
                IsSpellCheckEnabled = false,
                FontFamily = new FontFamily("Consolas"),
                TextWrapping = TextWrapping.Wrap,
                FlowDirection = FlowDirection.LeftToRight,
            };
            AutomationProperties.SetName(box, _s.Get("Vm_ToolTokenBoxName"));
            var copied = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"] };
            AutomationProperties.SetLiveSetting(copied, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            var panel = new StackPanel { Spacing = 12, MinWidth = 280 };
            foreach (var child in new UIElement[] { new TextBlock { Text = _s.Format("Vm_ToolTokenFor", name), TextWrapping = TextWrapping.Wrap }, box, note, copied })
                panel.Children.Add(child);

            var dialog = new ContentDialog
            {
                XamlRoot = Root,
                FlowDirection = UiDirection.Current,
                RequestedTheme = ThemeOf(),
                Title = _s.Get("Vm_ToolTokenTitle"),
                Content = panel,
                PrimaryButtonText = _s.Get("Vm_ToolTokenCopy"),
                CloseButtonText = _s.Get("Vm_ToolTokenDone"),
                DefaultButton = ContentDialogButton.Primary,
            };
            AutomationProperties.SetName(dialog, _s.Get("Vm_ToolTokenTitle"));
            dialog.PrimaryButtonClick += (_, args) =>
            {
                args.Cancel = true; // stays open: the user may still need to paste it somewhere
                copied.Text = CopySecret(box.Text) ? _s.Get("Vm_ToolTokenCopied") : _s.Get("Vm_ToolTokenCopyFailed");
            };
            dialog.Opened += (_, _) => box.Focus(FocusState.Programmatic);
            Current = dialog;
            try
            {
                await dialog.ShowAsync();
            }
            finally
            {
                box.Text = "";
            }
        }
        finally
        {
            Current = null;
            _one.Release();
        }
    }

    /// <summary>Copies the text and keeps it out of clipboard history and cloud sync. A busy clipboard is retried, then reported.</summary>
    private static bool CopySecret(string text)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(text);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(package,
                    new Windows.ApplicationModel.DataTransfer.ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
                return true;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                System.Threading.Thread.Sleep(50);
            }
        }

        return false;
    }
}
