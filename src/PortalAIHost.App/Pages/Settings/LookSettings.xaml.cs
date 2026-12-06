using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Look and feel: language and the appearance choices.</summary>
public sealed partial class LookSettings : UserControl, ISettingsTopic
{
    public LookSettings(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }

    public void ShowAnchor(string? anchor) => SettingsAnchors.Show(this, anchor);
}
