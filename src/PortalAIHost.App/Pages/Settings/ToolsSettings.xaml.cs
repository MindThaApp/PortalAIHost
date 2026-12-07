using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Tool access: the switch, the tokens other tools on this PC may use, and making or revoking them.</summary>
public sealed partial class ToolsSettings : UserControl, ISettingsTopic
{
    public ToolsSettings(ToolAccessViewModel tools)
    {
        Tools = tools;
        InitializeComponent();
        tools.PropertyChanged += OnToolsChanged;
        Unloaded += (_, _) => tools.PropertyChanged -= OnToolsChanged;
        ShowSeverity();
    }

    public ToolAccessViewModel Tools { get; }

    public void ShowAnchor(string? anchor) => SettingsAnchors.Show(this, anchor);

    private void OnToolsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToolAccessViewModel.MessageIsError)) ShowSeverity();
    }

    private void ShowSeverity() => ToolsResultBar.Severity = Tools.MessageIsError ? Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error : Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success;

    // A dialog hands the focus back to the control that opened it, so a keyboard user carries on where they were.
    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        await Tools.CreateCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() => Anchor_create.Focus(FocusState.Programmatic));
    }

    private async void OnRevoke(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id } opener) return;
        await Tools.RevokeCommand.ExecuteAsync(id);
        // The row is rebuilt, so the button that opened the dialog may be gone: fall back to the Create button.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (opener.XamlRoot is not null && opener is Control { IsEnabled: true, Visibility: Visibility.Visible } c && c.Focus(FocusState.Programmatic)) return;
            if (!Anchor_create.Focus(FocusState.Programmatic)) Anchor_enable.Focus(FocusState.Programmatic);
        });
    }
}
