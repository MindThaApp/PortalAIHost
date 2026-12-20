using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Portal.Shell.Flyouts;
using PortalAIHost.App.Controls;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages;

public sealed partial class ModelsPage : Page
{
    public ModelsPage()
    {
        ViewModel = new ModelsViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs, AppServices.Folders, picker: AppServices.FilePicker, suiteApps: AppServices.SuiteApps, systemDriveSpace: AppServices.SystemDriveSpace);
        ViewModel.CopyToClipboard = CopyText;
        Remote = new RemoteModelsViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings);
        Budget = new MemoryBudgetViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings);
        InitializeComponent();
        DensityMenu.Attach(HeaderBar, AppServices.Strings);
        DensityMenu.Attach(ActionsBar, AppServices.Strings);
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ModelsViewModel.IsBrowseTab) or nameof(ModelsViewModel.IsDownloadsTab))
            {
                UpdateTabStyles();
            }
        };
        UpdateTabStyles();
    }

    private void UpdateTabStyles()
    {
        var accent = Application.Current?.Resources["AccentButtonStyle"] as Microsoft.UI.Xaml.Style;
        ModelsBrowseTab.Style = ViewModel.IsBrowseTab ? accent : null;
        ModelsDownloadsTab.Style = ViewModel.IsDownloadsTab ? accent : null;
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

    public ModelsViewModel ViewModel { get; }

    public RemoteModelsViewModel Remote { get; }

    public MemoryBudgetViewModel Budget { get; }

    public ClientLinkViewModel Link => AppServices.Shell.ClientLink;

    private void OnDownloadQueueDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.DropResult == Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move
            && args.Items.Count > 0
            && args.Items[0] is DownloadQueueItemViewModel moved)
        {
            var idx = ViewModel.DownloadQueue.IndexOf(moved);
            if (idx >= 0)
            {
                _ = ViewModel.ReorderDownloadAsync(moved, idx);
            }
        }
    }

    private void OnDownloadQueueContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is DownloadQueueItemViewModel item && args.ItemContainer is not null)
        {
            AutomationProperties.SetName(args.ItemContainer, item.Name);
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        ViewModel.ApplyCategoryLink(AppServices.PendingModelsCategory);
        AppServices.PendingModelsCategory = null;
        _ = Remote.LoadAsync();
        await ViewModel.LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        FlyoutWindowTeardown.DismissOpenLightDismissPopups(XamlRoot);
        Remote.Dispose();
        Budget.Dispose();
        ViewModel.Dispose();
    }
}
