using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Portal.Shell.Flyouts;
using PortalAIHost.App.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages;

public sealed partial class DevicesPage : Page
{
    public DevicesPage()
    {
        ViewModel = new DevicesViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs, AppServices.NetworkMonitor, AppServices.UriLauncher);
        InitializeComponent();
        DensityMenu.Attach(HeaderBar, AppServices.Strings);
    }

    public DevicesViewModel ViewModel { get; }

    // Reading the host happens off the UI thread; leaving the page cancels whatever is still being read.
    protected override void OnNavigatedTo(NavigationEventArgs e) => _ = Task.Run(ViewModel.LoadAsync);

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        FlyoutWindowTeardown.DismissOpenLightDismissPopups(XamlRoot);
        ViewModel.Dispose();
    }

    // Pairing lives in Settings, under Other devices.
    private void OnPair(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => AppServices.NavigateTo?.Invoke("settings/devices/pair");
}
