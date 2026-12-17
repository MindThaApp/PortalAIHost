using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages;

public sealed partial class TryItPage : Page
{
    public TryItPage()
    {
        ViewModel = new TryItViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.SuiteApps, AppServices.NavigateTo);
        InitializeComponent();
        ViewModel.PropertyChanged += (_, e) =>
        {
            // Keep the newest words in view while an answer streams in.
            if (e.PropertyName == nameof(TryItViewModel.Reply) && ViewModel.IsBusy)
                Scroller.ChangeView(null, Scroller.ScrollableHeight, null, true);
        };
    }

    public TryItViewModel ViewModel { get; }

    private void OnSuggestion(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && (btn.Tag as string ?? btn.Content as string ?? btn.DataContext as string) is { Length: > 0 } text)
            ViewModel.UseSuggestionCommand.Execute(text);
    }

    private async void OnReplyFeedback(object sender, RoutedEventArgs e)
    {
        try { await AppServices.UriLauncher(new Uri(Links.ReplyFeedbackUrl)); }
        catch (Exception) { /* no mail program: the About page still lists the address */ }
    }

    private void OnSendAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.SendCommand.CanExecute(null)) ViewModel.SendCommand.Execute(null);
    }

    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e) => ViewModel.Dispose();
}
