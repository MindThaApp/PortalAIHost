using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>This PC's AI: start with Windows, memory when idle, notifications and the home PC.</summary>
public sealed partial class AiSettings : UserControl, ISettingsTopic
{
    public AiSettings(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }

    public void ShowAnchor(string? anchor) => SettingsAnchors.Show(this, anchor);
}
