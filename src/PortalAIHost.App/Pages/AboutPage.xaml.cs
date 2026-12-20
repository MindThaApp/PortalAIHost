using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        ViewModel = new AboutViewModel(
            AppServices.Strings,
            CopyText,
            dataFolderExists: () => Directory.Exists(DataFolder),
            isPortableMode: Portal.AiHost.Platform.Windows.Portable.PortableMode.IsPortable,
            openDataFolder: OpenDataFolder,
            personalCommit: Portal.AiHost.Core.BuildFlavor.IsPersonalBuild ? Portal.AiHost.Core.BuildFlavor.Commit : "",
            personalBuildDate: Portal.AiHost.Core.BuildFlavor.BuildDate);
        InitializeComponent();
        DensityMenu.Attach(HeaderBar, AppServices.Strings);
        // The addresses live in Links only.
        FeedbackLink.NavigateUri = new Uri(Links.FeedbackUrl);
        PrivacyLink.NavigateUri = new Uri(Links.PrivacyUrl);
        LlamaLink.NavigateUri = new Uri(Links.LlamaCppUrl);
    }

    public AboutViewModel ViewModel { get; }

    private static string DataFolder => Portal.AiHost.Platform.Windows.Portable.PortableMode.IsPortable
        ? Portal.AiHost.Platform.Windows.Portable.PortableMode.DataRoot
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortalAIHost");

    private static void CopyText(string text)
    {
        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        package.SetText(text);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
    }

    private void OnWhatsNew(object sender, RoutedEventArgs e) => AppServices.NavigateTo?.Invoke("whatsnew");

    /// <summary>Opens the folder in Explorer. Nothing is created, changed or removed.</summary>
    private void OnOpenDataFolder(object sender, RoutedEventArgs e) => OpenDataFolder();

    private void OpenDataFolder()
    {
        if (!Directory.Exists(DataFolder))
        {
            ViewModel.RefreshAboutState();
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{DataFolder}\"") { UseShellExecute = true });
    }
}
