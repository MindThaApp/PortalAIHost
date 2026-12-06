using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Privacy: crash reports and what is sent.</summary>
public sealed partial class PrivacySettings : UserControl, ISettingsTopic
{
    public PrivacySettings(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        CrashWhatsSent.NavigateUri = new Uri(Links.PrivacyUrl);
    }

    public SettingsViewModel ViewModel { get; }

    public void ShowAnchor(string? anchor) => SettingsAnchors.Show(this, anchor);
}
