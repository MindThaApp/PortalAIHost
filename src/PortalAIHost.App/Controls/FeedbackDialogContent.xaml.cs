using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Controls;

public sealed partial class FeedbackDialogContent : UserControl
{
    public FeedbackDialogContent(FeedbackDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public FeedbackDialogViewModel ViewModel { get; }

    private async void OnScreenshotClick(object sender, RoutedEventArgs e)
    {
        var want = ShotCheck.IsChecked == true;
        await ViewModel.SetIncludeScreenshotAsync(want);
        ShotCheck.IsChecked = ViewModel.IncludeScreenshot;
    }
}
