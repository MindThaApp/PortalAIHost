using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>
/// The Settings home, "Your AI at a glance": task chips and one live card per topic. A click or Enter on a card opens its
/// topic; a chip opens the right page at the right setting. The sentences come from <see cref="SettingsHomeViewModel"/>.
/// </summary>
public sealed partial class SettingsHome : UserControl
{
    public SettingsHome(SettingsViewModel viewModel, SettingsHomeViewModel home)
    {
        ViewModel = viewModel;
        Home = home;
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }

    public SettingsHomeViewModel Home { get; }

    /// <summary>Asks the Settings page to open a link such as "speed" or "devices/pair".</summary>
    public event Action<string>? OpenRequested;

    private void OnCard(string page) => OpenRequested?.Invoke(page);

    private void OnChip(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string link }) OpenRequested?.Invoke(link);
    }

    // The quick Pair button does what the Pair button on the Devices page does, then shows that page at the pairing code.
    private void OnPair(object sender, RoutedEventArgs e)
    {
        ViewModel.PairDeviceCommand.Execute(null);
        OpenRequested?.Invoke("devices/pair");
    }

    private void OnAbout(object sender, RoutedEventArgs e) => AppServices.NavigateTo?.Invoke("about");

    private async void OnFeedback(object sender, RoutedEventArgs e)
    {
        if (AppServices.OpenFeedbackAsync is { } open) await open(null);
    }

    /// <summary>Puts the keyboard focus on the card that opened a topic, so Back lands where the person was.</summary>
    public void FocusCard(string page)
    {
        var card = page switch
        {
            SettingsSections.Ai => AiCard,
            SettingsSections.Speed => SpeedCard,
            SettingsSections.Models => ModelsCard,
            SettingsSections.WorksWith => WorksWithCard,
            SettingsSections.Devices => DevicesCard,
            SettingsSections.Look => LookCard,
            SettingsSections.Privacy => PrivacyCard,
            _ => ToolsCard,
        };
        card.FocusCard();
    }
}
