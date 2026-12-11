using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Windows.System;
using Windows.UI.Core;

namespace PortalAIHost.App.Pages;

/// <summary>The HomeLab tab: a read-only status board. It never starts, stops or changes anything on the services.</summary>
public sealed partial class HomeLabPage : Page
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(15);
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _timer;

    public HomeLabPage()
    {
        ViewModel = new HomeLabViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs);
        InitializeComponent();
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = RefreshEvery;
        _timer.Tick += async (_, _) => await ViewModel.LoadAsync();
    }

    public HomeLabViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        _timer.Start();
        await ViewModel.LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => _timer.Stop();

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        ViewModel.BeginAdd();
        DeleteButton.Visibility = Visibility.Collapsed;
        EditFlyout.ShowAt(AddButton);
    }

    private void OnCardClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not HomeLabCardViewModel card || !ViewModel.BeginEdit(card.Id)) return;
        DeleteButton.Visibility = Visibility.Visible;
        // Anchor the flyout to the card that was chosen; fall back to the Add button when it cannot be found.
        var target = (sender as GridView)?.ContainerFromItem(card) as FrameworkElement ?? AddButton;
        EditFlyout.ShowAt(target);
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (await ViewModel.SaveDraftAsync()) EditFlyout.Hide();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => EditFlyout.Hide();

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        EditFlyout.Hide();
        await ViewModel.DeleteDraftAsync();
    }

    // Delete asks before it removes; Alt+Up and Alt+Down move a service one place.
    private async void OnCardKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not HomeLabCardViewModel card) return;
        var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Delete)
        {
            e.Handled = true;
            await ViewModel.RemoveAsync(card.Id);
        }
        else if (alt && e.Key is VirtualKey.Up or VirtualKey.Down)
        {
            e.Handled = true;
            await ViewModel.MoveAsync(card.Id, e.Key == VirtualKey.Up ? -1 : 1);
        }
    }
}
