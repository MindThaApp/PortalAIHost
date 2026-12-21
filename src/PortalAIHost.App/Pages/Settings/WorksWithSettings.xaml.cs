using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Works with: the switch, the apps found on this PC, and the apps added with their models and keys.</summary>
public sealed partial class WorksWithSettings : UserControl, ISettingsTopic
{
    public WorksWithSettings(WorksWithViewModel worksWith)
    {
        WorksWith = worksWith;
        InitializeComponent();
        worksWith.PropertyChanged += OnChanged;
        worksWith.Cloud.PropertyChanged += OnCloudChanged;
        worksWith.Cloud.FocusRequested += OnCloudFocusRequested;
        Unloaded += (_, _) =>
        {
            worksWith.PropertyChanged -= OnChanged;
            worksWith.Cloud.PropertyChanged -= OnCloudChanged;
            worksWith.Cloud.FocusRequested -= OnCloudFocusRequested;
        };
        ShowSeverity();
        ShowCloudSeverity();
    }

    public WorksWithViewModel WorksWith { get; }

    public void ShowAnchor(string? anchor) => SettingsAnchors.Show(this, anchor);

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorksWithViewModel.MessageIsError)) ShowSeverity();
    }

    private void ShowSeverity() => ResultBar.Severity = WorksWith.MessageIsError ? InfoBarSeverity.Error : InfoBarSeverity.Success;

    public CloudRenderCardViewModel Cloud => WorksWith.Cloud;

    private void ShowCloudSeverity() => CloudResultBar.Severity = Cloud.MessageIsError ? InfoBarSeverity.Error : InfoBarSeverity.Success;

    private void OnCloudChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CloudRenderCardViewModel.MessageIsError)) ShowCloudSeverity();
    }

    private void OnCloudFocusRequested(CloudCardFocus where)
    {
        Control? target = where switch
        {
            CloudCardFocus.Key => CloudKeyBox,
            CloudCardFocus.Endpoint => CloudEndpointBox,
            CloudCardFocus.MaxMonth => CloudMaxMonthBox,
            _ => CloudMaxDayBox,
        };
        DispatcherQueue.TryEnqueue(() =>
        {
            if (target.IsLoaded && target.IsEnabled) target.Focus(FocusState.Programmatic);
        });
    }

    private async void OnCloudPrimary(object sender, RoutedEventArgs e) => await Cloud.RunPrimaryCommand.ExecuteAsync(null);

    private async void OnCloudTest(object sender, RoutedEventArgs e) => await Cloud.TestCommand.ExecuteAsync(null);

    private async void OnCloudSaveEndpoint(object sender, RoutedEventArgs e) => await Cloud.SaveEndpointCommand.ExecuteAsync(null);

    private async void OnCloudSaveCaps(object sender, RoutedEventArgs e) => await Cloud.SaveCapsCommand.ExecuteAsync(null);

    private async void OnCloudClearKey(object sender, RoutedEventArgs e)
    {
        await Cloud.ClearKeyCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (CloudKeyBox.IsLoaded && CloudKeyBox.IsEnabled) CloudKeyBox.Focus(FocusState.Programmatic);
        });
    }

    private void OnCloudKeyChanged(object sender, RoutedEventArgs e) => Cloud.KeyHasText = CloudKeyBox.Password.Length > 0;

    private async void OnCloudSaveKey(object sender, RoutedEventArgs e) => await SaveCloudKeyFromBoxAsync();

    private async void OnCloudKeyKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        await SaveCloudKeyFromBoxAsync();
    }

    // The key goes from the box to the host in one step and the box is emptied at once: no property keeps it.
    private async Task SaveCloudKeyFromBoxAsync()
    {
        if (CloudKeyBox.Password.Length == 0 || !Cloud.CanSaveKey) return;
        var key = CloudKeyBox.Password;
        CloudKeyBox.Password = "";
        await Cloud.SaveKeyCommand.ExecuteAsync(key);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (CloudKeyBox.IsLoaded && CloudKeyBox.IsEnabled) CloudKeyBox.Focus(FocusState.Programmatic);
        });
    }

    // Each action hands the focus back to where the user was, so a keyboard user carries on from the same place.
    private async void OnLook(object sender, RoutedEventArgs e)
    {
        await WorksWith.ProbeCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() => LookButton.Focus(FocusState.Programmatic));
    }

    private async void OnAddManual(object sender, RoutedEventArgs e)
    {
        await WorksWith.AddManualCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (AddManualButton.IsLoaded && AddManualButton.XamlRoot is not null)
            {
                AddManualButton.Focus(FocusState.Programmatic);
            }
        });
    }

    private async void OnPairPeer(object sender, RoutedEventArgs e)
    {
        await WorksWith.PairPeerHostCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (PairPeerButton.IsLoaded && PairPeerButton.XamlRoot is not null)
            {
                PairPeerButton.Focus(FocusState.Programmatic);
            }
        });
    }

    private async void OnRemovePeer(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: PeerHostRowViewModel row }) return;
        await row.RemoveCommand.ExecuteAsync(null);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (sender is Control { IsLoaded: true, IsEnabled: true } c && c.Focus(FocusState.Programmatic)) return;
            if (!PairPeerButton.Focus(FocusState.Programmatic)) Anchor_enable.Focus(FocusState.Programmatic);
        });
    }

    private async void OnComfySave(object sender, RoutedEventArgs e) =>
        await WorksWith.ComfyUi.SaveCommand.ExecuteAsync(null);

    private async void OnComfyTest(object sender, RoutedEventArgs e) =>
        await WorksWith.ComfyUi.TestConnectionCommand.ExecuteAsync(null);

    private async void OnComfyImport(object sender, RoutedEventArgs e) =>
        await WorksWith.ComfyUi.ImportWorkflowCommand.ExecuteAsync(null);

    private async void OnComfyRemoveWorkflow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            await WorksWith.ComfyUi.RemoveWorkflowCommand.ExecuteAsync(id);
        }
    }

    private async void OnA1111Save(object sender, RoutedEventArgs e) =>
        await WorksWith.A1111.SaveCommand.ExecuteAsync(null);

    private async void OnA1111Test(object sender, RoutedEventArgs e) =>
        await WorksWith.A1111.TestConnectionCommand.ExecuteAsync(null);

    private async void OnAddDetected(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string address }) return;
        await WorksWith.AddDetectedCommand.ExecuteAsync(address);
        // The chip changes to "Added" and its button goes away, so the focus moves to Look again.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (LookButton.IsLoaded && LookButton.XamlRoot is not null)
            {
                LookButton.Focus(FocusState.Programmatic);
            }
        });
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: BackendRowViewModel row }) return;
        await row.RemoveCommand.ExecuteAsync(null);
        // The card is gone when the removal worked; the Add button is the next stop then.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (sender is Control { IsLoaded: true, IsEnabled: true } c && c.Focus(FocusState.Programmatic)) return;
            if (!AddManualButton.Focus(FocusState.Programmatic)) Anchor_enable.Focus(FocusState.Programmatic);
        });
    }

    private async void OnSaveKey(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: BackendRowViewModel row } button) return;
        await SaveKeyFromBoxAsync(row, FindKeyBox(button));
    }

    private async void OnKeyBoxKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter || sender is not PasswordBox { Tag: BackendRowViewModel row } box) return;
        e.Handled = true;
        await SaveKeyFromBoxAsync(row, box);
    }

    // The key goes from the box to the host in one step and the box is emptied at once: no property keeps it.
    private static async Task SaveKeyFromBoxAsync(BackendRowViewModel row, PasswordBox? box)
    {
        if (box is null || box.Password.Length == 0) return;
        var key = box.Password;
        box.Password = "";
        await row.SaveKeyCommand.ExecuteAsync(key);
        box.Focus(FocusState.Programmatic);
    }

    private static PasswordBox? FindKeyBox(DependencyObject start)
    {
        var node = VisualTreeHelper.GetParent(start);
        for (var depth = 0; node is not null && depth < 4; depth++, node = VisualTreeHelper.GetParent(node))
        {
            if (Find(node) is { } box) return box;
        }

        return null;

        static PasswordBox? Find(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is PasswordBox box) return box;
                if (child is Button) continue;
                if (Find(child) is { } inner) return inner;
            }

            return null;
        }
    }
}
