using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Portal.AiHost.Contracts;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Services;

/// <summary>The two non-modal tool token panels: create (the approval) and the one-time token display.</summary>
public sealed partial class WinUiDialogService : IToolTokenDialogs
{
    /// <summary>
    /// Non-modal side pane to create a tool token. Its Create button is the approval, enabled once the draft is valid.
    /// </summary>
    public Task<bool> ShowCreateAsync(ToolTokenDraft draft) => RunOnUiAsync(async () =>
    {
        if (!TryGetLiveRoot(out _)) return false;

        var name = new TextBox
        {
            Header = _s.Get("Vm_ToolFieldName"),
            PlaceholderText = _s.Get("Vm_ToolFieldNameHint"),
            MaxLength = ToolTokenDraft.MaxNameLength,
            Text = draft.Name,
        };
        AutomationProperties.SetAutomationId(name, "ToolTokenNameBox");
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

        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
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
        var problem = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
        };

        var panel = new StackPanel { Spacing = 12, FlowDirection = UiDirection.Current };
        foreach (var child in new UIElement[] { name, scopes, rate, concurrent, days, never, summaryCard, problem })
            panel.Children.Add(child);

        ISidePaneSession? session = null;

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
            session?.RefreshButtons();
        }

        name.TextChanged += (_, _) => Read();
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && draft.Problem(_s) is null)
            {
                e.Handled = true;
                session?.Close(true);
            }
        };
        rate.ValueChanged += (_, _) => Read();
        concurrent.ValueChanged += (_, _) => Read();
        days.ValueChanged += (_, _) => Read();
        never.Click += (_, _) => Read();
        foreach (var b in boxes) b.Click += (_, _) => Read();
        Read();

        var accepted = await ShowNonModalSidePaneAsync(new SidePaneSpec
        {
            Title = _s.Get("Vm_ToolCreateTitle"),
            Content = panel,
            PrimaryText = _s.Get("Vm_ToolCreateConfirm"),
            CloseText = _s.Get("Vm_Cancel"),
            AutomationId = "ToolCreateSidePane",
            CanPrimary = () => draft.Problem(_s) is null,
            BindSession = s => session = s,
            GetInitialFocus = () => name,
            OnPrimaryAsync = () => Task.FromResult(draft.Problem(_s) is null),
        });
        return accepted && draft.Problem(_s) is null;
    });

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
    /// Shows the new token once in a non-modal panel. The text box is cleared when the panel is dismissed;
    /// Copy uses non-blocking SafeClipboard and keeps the panel open until explicitly dismissed.
    /// </summary>
    public Task ShowTokenOnceAsync(string name, string token) => RunOnUiAsync<bool>(async () =>
    {
        if (!TryGetLiveRoot(out _)) return false;

        var note = new TextBlock { Text = _s.Get("Vm_ToolTokenOnce"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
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
        AutomationProperties.SetAutomationId(box, "ToolTokenOnceBox");
        AutomationProperties.SetName(box, _s.Get("Vm_ToolTokenBoxName"));

        var copied = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorSuccessBrush"],
        };
        AutomationProperties.SetAutomationId(copied, "ToolTokenCopiedStatus");
        AutomationProperties.SetLiveSetting(copied, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        var panel = new StackPanel { Spacing = 12, FlowDirection = UiDirection.Current };
        foreach (var child in new UIElement[]
        {
            new TextBlock { Text = _s.Format("Vm_ToolTokenFor", name), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            box,
            note,
            copied,
        })
        {
            panel.Children.Add(child);
        }

        try
        {
            await ShowNonModalSidePaneAsync(new SidePaneSpec
            {
                Title = _s.Get("Vm_ToolTokenTitle"),
                Content = panel,
                PrimaryText = _s.Get("Vm_ToolTokenCopy"),
                CloseText = _s.Get("Vm_ToolTokenDone"),
                AutomationId = "ToolTokenOnceSidePane",
                GetInitialFocus = () => box,
                OnPrimaryAsync = async () =>
                {
                    var ok = await SafeClipboard.TrySetSecretTextAsync(box.Text);
                    copied.Foreground = (Brush)Application.Current.Resources[ok ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush"];
                    copied.Text = ok ? _s.Get("Vm_ToolTokenCopied") : _s.Get("Vm_ToolTokenCopyFailed");
                    return false; // stays open until explicitly dismissed
                },
            });
            return true;
        }
        finally
        {
            box.Text = "";
        }
    });
}
