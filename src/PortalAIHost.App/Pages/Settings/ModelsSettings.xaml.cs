using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Models and storage: the models folder, the model each app uses, and video output.</summary>
public sealed partial class ModelsSettings : UserControl, ISettingsTopic
{
    public ModelsSettings(SettingsViewModel viewModel, AppModelsViewModel appModels)
    {
        ViewModel = viewModel;
        AppModels = appModels;
        InitializeComponent();
    }

    public SettingsViewModel ViewModel { get; }

    public AppModelsViewModel AppModels { get; }

    public void ShowAnchor(string? anchor)
    {
        if (anchor == "media") DispatcherQueue.TryEnqueue(() => MediaHeader.StartBringIntoView());
    }

    // The folder applies when the box loses focus or Enter is pressed: checked first, then saved.
    private void OnFolderLostFocus(object sender, RoutedEventArgs e) => ViewModel.CommitFolderCommand.Execute(null);

    private void OnFolderKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        ViewModel.CommitFolderCommand.Execute(null);
    }
}
