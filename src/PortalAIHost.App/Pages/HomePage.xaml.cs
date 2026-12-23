using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PortalAIHost.App.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages;

public sealed partial class HomePage : Page
{
    public HomePage()
    {
        ViewModel = new HomeViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, suiteApps: AppServices.SuiteApps, networkMonitor: AppServices.NetworkMonitor);
        ViewModel.Health.Navigate = tag => Go(tag, typeof(SettingsPage));
        ViewModel.Live.CopyToClipboard = CopyText;
        InitializeComponent();
        DensityMenu.Attach(HeaderBar, AppServices.Strings);
    }

    private static void CopyText(string text)
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }
    }

    public HomeViewModel ViewModel { get; }

    private void Go(string tag, System.Type page)
    {
        if (AppServices.NavigateTo is { } go) go(tag);
        else Frame.Navigate(page);
    }

    private void OnSeeModels(object sender, RoutedEventArgs e) => Go("models", typeof(ModelsPage));

    private void OnOpenDownloads(object sender, RoutedEventArgs e) => Go("models/downloads", typeof(ModelsPage));

    private void OnSeeApps(object sender, RoutedEventArgs e) => Go("apps", typeof(AppsPage));

    private void OnSeeSuiteApps(object sender, RoutedEventArgs e) => Go("suiteapps", typeof(SuiteAppsPage));

    private void OnTryIt(object sender, RoutedEventArgs e) => Go("tryit", typeof(TryItPage));

    private void OnOpenSettings(object sender, RoutedEventArgs e) => Go("settings", typeof(SettingsPage));

    private void OnDeviceNoticeClosed(InfoBar sender, object args) => ViewModel.Shell.DeviceNotice = "";

    private bool _active;
    private bool _windowVisible = true;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        _active = true;
        AppServices.MainVisibilityChanged += OnWindowVisible;
        AppServices.Shell.SnapshotChanged += OnShellSnapshot;
        if (AppServices.Shell.Snapshot.Connected)
        {
            ViewModel.Live.Start();
            await ViewModel.LoadAsync();
        }
    }

    private void OnShellSnapshot()
    {
        if (_active && _windowVisible && AppServices.Shell.Snapshot.Connected) ViewModel.Live.Start();
        else if (!AppServices.Shell.Snapshot.Connected) ViewModel.Live.Stop();
    }

    private void OnWindowVisible(bool visible)
    {
        _windowVisible = visible;
        if (visible && _active && AppServices.Shell.Snapshot.Connected) ViewModel.Live.Start();
        else ViewModel.Live.Stop();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _active = false;
        AppServices.MainVisibilityChanged -= OnWindowVisible;
        AppServices.Shell.SnapshotChanged -= OnShellSnapshot;
        ViewModel.Dispose();
    }
}
