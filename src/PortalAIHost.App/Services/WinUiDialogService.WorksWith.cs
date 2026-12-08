using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Services;

/// <summary>The add dialog of the Works with page.</summary>
public sealed partial class WinUiDialogService : IBackendDialogs
{
    /// <summary>
    /// Name, address and optional key. The Add button is the approval and only enables once the address has the right
    /// shape. The host's own words from a failed attempt show inside the dialog. The key is read when the dialog
    /// closes and the box is cleared; nothing else holds it.
    /// </summary>
    public async Task<bool> ShowAddAsync(BackendDraft draft)
    {
        if (Root is null) return false;
        await _one.WaitAsync();
        try
        {
            var name = new TextBox { Header = _s.Get("Vm_WwFieldName"), PlaceholderText = _s.Get("Vm_WwFieldNameHint"), MaxLength = BackendDraft.MaxNameLength, Text = draft.Name };
            AutomationProperties.SetName(name, _s.Get("Vm_WwFieldName"));
            var address = new TextBox
            {
                Header = _s.Get("Vm_WwFieldAddress"),
                PlaceholderText = _s.Get("Vm_WwFieldAddressHint"),
                Text = draft.Address,
                IsSpellCheckEnabled = false,
                IsTextPredictionEnabled = false,
                InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Url) } },
                // Addresses are read left to right even in a right-to-left language.
                FlowDirection = FlowDirection.LeftToRight,
            };
            AutomationProperties.SetName(address, _s.Get("Vm_WwFieldAddress"));
            var key = new PasswordBox { Header = _s.Get("Vm_WwFieldKey") };
            AutomationProperties.SetName(key, _s.Get("Vm_WwFieldKey"));
            AutomationProperties.SetHelpText(key, _s.Get("Vm_WwKeyHelp"));
            ToolTipService.SetToolTip(key, _s.Get("Vm_WwKeyHelp"));

            var note = new TextBlock
            {
                Text = _s.Get("Vm_WwAddPrivacy"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            };
            var problem = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"] };
            AutomationProperties.SetLiveSetting(problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
            AutomationProperties.SetName(problem, _s.Get("Vm_WwProblemName"));

            var panel = new StackPanel { Spacing = 12, MinWidth = 280 };
            foreach (var child in new UIElement[] { name, address, key, note, problem }) panel.Children.Add(child);

            var dialog = new ContentDialog
            {
                XamlRoot = Root,
                FlowDirection = UiDirection.Current,
                RequestedTheme = ThemeOf(),
                Title = _s.Get("Vm_WwAddTitle"),
                Content = new ScrollViewer { Content = panel, IsTabStop = false },
                PrimaryButtonText = _s.Get("Vm_WwAddConfirm"),
                CloseButtonText = _s.Get("Vm_Cancel"),
                DefaultButton = ContentDialogButton.Primary,
            };
            AutomationProperties.SetName(dialog, _s.Get("Vm_WwAddTitle"));

            void Read()
            {
                draft.Name = name.Text;
                draft.Address = address.Text;
                var first = draft.Problem(_s);
                // An empty address is the starting state: the Add button stays off, no red text yet.
                problem.Text = draft.Address.Trim().Length == 0 ? draft.Error ?? "" : first ?? draft.Error ?? "";
                dialog.IsPrimaryButtonEnabled = first is null;
            }

            name.TextChanged += (_, _) => { draft.Error = null; Read(); };
            address.TextChanged += (_, _) => { draft.Error = null; Read(); };
            dialog.Opened += (_, _) => (address.Text.Length == 0 || draft.Error is not null ? address : name).Focus(FocusState.Programmatic);
            Read();

            Current = dialog;
            try
            {
                var result = await dialog.ShowAsync() == ContentDialogResult.Primary;
                draft.Key = result ? key.Password : "";
                return result && draft.Problem(_s) is null;
            }
            finally
            {
                key.Password = "";
            }
        }
        finally
        {
            Current = null;
            _one.Release();
        }
    }

    public async Task<bool> ShowPairPeerAsync(PeerHostDraft draft)
    {
        if (Root is null) return false;
        await _one.WaitAsync();
        try
        {
            var link = new TextBox
            {
                Header = _s.Get("Vm_WwPeerFieldLink"),
                PlaceholderText = _s.Get("Vm_WwPeerFieldLinkHint"),
                Text = draft.Link,
                IsSpellCheckEnabled = false,
                IsTextPredictionEnabled = false,
                FlowDirection = FlowDirection.LeftToRight,
            };
            AutomationProperties.SetName(link, _s.Get("Vm_WwPeerFieldLink"));

            var address = new TextBox
            {
                Header = _s.Get("Vm_WwPeerFieldAddress"),
                PlaceholderText = _s.Get("Vm_WwPeerFieldAddressHint"),
                Text = draft.Address,
                IsSpellCheckEnabled = false,
                IsTextPredictionEnabled = false,
                FlowDirection = FlowDirection.LeftToRight,
            };
            AutomationProperties.SetName(address, _s.Get("Vm_WwPeerFieldAddress"));

            var port = new TextBox
            {
                Header = _s.Get("Vm_WwPeerFieldPort"),
                Text = draft.PortText,
                IsSpellCheckEnabled = false,
                FlowDirection = FlowDirection.LeftToRight,
            };
            AutomationProperties.SetName(port, _s.Get("Vm_WwPeerFieldPort"));

            var code = new TextBox
            {
                Header = _s.Get("Vm_WwPeerFieldCode"),
                PlaceholderText = _s.Get("Vm_WwPeerFieldCodeHint"),
                Text = draft.Code,
                IsSpellCheckEnabled = false,
                IsTextPredictionEnabled = false,
                FlowDirection = FlowDirection.LeftToRight,
            };
            AutomationProperties.SetName(code, _s.Get("Vm_WwPeerFieldCode"));

            var name = new TextBox
            {
                Header = _s.Get("Vm_WwPeerFieldName"),
                PlaceholderText = _s.Get("Vm_WwPeerFieldNameHint"),
                MaxLength = BackendDraft.MaxNameLength,
                Text = draft.Name,
            };
            AutomationProperties.SetName(name, _s.Get("Vm_WwPeerFieldName"));

            var problem = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            };
            AutomationProperties.SetLiveSetting(problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
            AutomationProperties.SetName(problem, _s.Get("Vm_WwProblemName"));

            var panel = new StackPanel { Spacing = 12, MinWidth = 280 };
            foreach (var child in new UIElement[] { link, address, port, code, name, problem }) panel.Children.Add(child);

            var dialog = new ContentDialog
            {
                XamlRoot = Root,
                FlowDirection = UiDirection.Current,
                RequestedTheme = ThemeOf(),
                Title = _s.Get("Vm_WwPeerPairTitle"),
                Content = new ScrollViewer { Content = panel, IsTabStop = false },
                PrimaryButtonText = _s.Get("Vm_WwPeerPairConfirm"),
                CloseButtonText = _s.Get("Vm_Cancel"),
                DefaultButton = ContentDialogButton.Primary,
            };
            AutomationProperties.SetName(dialog, _s.Get("Vm_WwPeerPairTitle"));

            void Read()
            {
                draft.Link = link.Text;
                draft.Address = address.Text;
                draft.PortText = port.Text;
                draft.Code = code.Text;
                draft.Name = name.Text;
                var first = draft.Problem(_s);
                var empty = string.IsNullOrWhiteSpace(draft.Link) && string.IsNullOrWhiteSpace(draft.Address) && string.IsNullOrWhiteSpace(draft.Code);
                problem.Text = empty ? draft.Error ?? "" : first ?? draft.Error ?? "";
                dialog.IsPrimaryButtonEnabled = first is null;
            }

            link.TextChanged += (_, _) => { draft.Error = null; Read(); };
            address.TextChanged += (_, _) => { draft.Error = null; Read(); };
            port.TextChanged += (_, _) => { draft.Error = null; Read(); };
            code.TextChanged += (_, _) => { draft.Error = null; Read(); };
            name.TextChanged += (_, _) => { draft.Error = null; Read(); };
            dialog.Opened += (_, _) => link.Focus(FocusState.Programmatic);
            Read();

            Current = dialog;
            return await dialog.ShowAsync() == ContentDialogResult.Primary && draft.Problem(_s) is null;
        }
        finally
        {
            Current = null;
            _one.Release();
        }
    }
}
