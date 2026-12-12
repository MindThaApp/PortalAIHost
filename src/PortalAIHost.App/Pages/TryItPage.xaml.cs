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
        ViewModel = new TryItViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings);
        InitializeComponent();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TryItViewModel.IsBusy))
            {
                AskButton.Visibility = ViewModel.IsBusy ? Visibility.Collapsed : Visibility.Visible;
                StopButton.Visibility = ViewModel.IsBusy ? Visibility.Visible : Visibility.Collapsed;
            }
            // Keep the newest words in view while an answer streams in, but only if the reader is at the bottom.
            if (e.PropertyName == nameof(TryItViewModel.Reply) && ViewModel.IsBusy
                && Scroller.VerticalOffset >= Scroller.ScrollableHeight - 48)
                Scroller.ChangeView(null, Scroller.ScrollableHeight, null, true);
        };
    }

    public TryItViewModel ViewModel { get; }

    private void OnSuggestion(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Content: string text }) ViewModel.UseSuggestionCommand.Execute(text);
    }

    private void OnSendAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.SendCommand.CanExecute(null)) ViewModel.SendCommand.Execute(null);
    }
}
