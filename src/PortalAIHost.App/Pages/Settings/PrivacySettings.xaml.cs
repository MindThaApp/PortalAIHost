using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Privacy: crash reports, what is sent, and local feedback &amp; learning history.</summary>
public sealed partial class PrivacySettings : UserControl, ISettingsTopic
{
    public PrivacySettings(SettingsViewModel viewModel, LocalFeedbackViewModel localFeedback)
    {
        ViewModel = viewModel;
        LocalFeedback = localFeedback;
        InitializeComponent();
        CrashWhatsSent.NavigateUri = new Uri(Links.PrivacyUrl);
    }

    public SettingsViewModel ViewModel { get; }

    public LocalFeedbackViewModel LocalFeedback { get; }

    public void ShowAnchor(string? anchor) => SettingsAnchors.Show(this, anchor);

    private async void OnSendFeedback(object sender, RoutedEventArgs e)
    {
        if (AppServices.OpenFeedbackAsync is { } open) await open(null);
    }

    private async void OnShareFeedbackItem(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LocalFeedbackRow row } || AppServices.OpenFeedbackAsync is not { } open) return;
        var entry = row.Entry;
        var example = new FeedbackExampleContext(
            ResultKind: entry.ResultKind,
            ModelName: entry.ModelName,
            Prompt: null,
            Output: entry.Snippet,
            Rating: entry.Rating.ToString(),
            Reason: entry.Reason);
        await open(example);
    }

    private void OnRemoveFeedbackItem(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            LocalFeedback.RemoveItemCommand.Execute(id);
        }
    }
}
