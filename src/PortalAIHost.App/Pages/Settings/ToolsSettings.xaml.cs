using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Tool access: the switch, the tokens other tools on this PC may use, and making or revoking them.</summary>
public sealed partial class ToolsSettings : UserControl, ISettingsTopic
{
    public ToolsSettings(ToolAccessViewModel tools)
    {
        Tools = tools;
        Mcp = new McpCardViewModel(AppServices.Strings, McpCardViewModel.FindExe(AppContext.BaseDirectory), CopyText,
            () => tools.CreateForAsync("MCP", McpCardViewModel.Scopes));
        InitializeComponent();
        tools.PropertyChanged += OnToolsChanged;
        Unloaded += (_, _) => tools.PropertyChanged -= OnToolsChanged;
        ShowSeverity();
    }

    public ToolAccessViewModel Tools { get; }

    /// <summary>The MCP card (personal build only).</summary>
    public McpCardViewModel Mcp { get; }

    /// <summary>False in the Store build: the MCP card is never created there.</summary>
    public bool ShowMcp => !BuildFlavour.IsStoreBuild;

    public Uri GuideUri { get; } = new(Links.UserGuideUrl);

    public void ShowAnchor(string? anchor)
    {
        // A link to the MCP card does nothing in the Store build.
        if (!ShowMcp && string.Equals(anchor, "mcp", StringComparison.OrdinalIgnoreCase)) return;
        SettingsAnchors.Show(this, anchor);
    }

    private static void CopyText(string text)
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The clipboard can be busy; the user can press Copy config again.
        }
    }

    private void OnToolsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ToolAccessViewModel.MessageIsError) or nameof(ToolAccessViewModel.IsStateStatusError)) ShowSeverity();
    }

    private void ShowSeverity()
    {
        ToolsResultBar.Severity = Tools.MessageIsError ? Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error : Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success;
        ToolsStateBar.Severity = Tools.IsStateStatusError ? Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error : Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational;
    }

    // A panel hands the focus back to the control that opened it when still on this page, so a keyboard user carries on where they were.
    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        await Tools.CreateCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (Anchor_create.IsLoaded && Anchor_create.XamlRoot is not null)
            {
                Anchor_create.Focus(FocusState.Programmatic);
            }
        });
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
