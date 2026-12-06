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

            var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
            foreach (var child in new UIElement[] { name, address, key, note, problem }) panel.Children.Add(child);

            var dialog = new ContentDialog
            {
                XamlRoot = Root,
                FlowDirection = UiDirection.Current,
                RequestedTheme = ThemeOf(),
                Title = _s.Get("Vm_WwAddTitle"),
                Content = new ScrollViewer { Content = panel },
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
}
