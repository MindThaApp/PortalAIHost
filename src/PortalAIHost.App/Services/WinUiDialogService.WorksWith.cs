using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Services;

/// <summary>The non-modal side panes of the Works with page.</summary>
public sealed partial class WinUiDialogService : IBackendDialogs
{
    /// <summary>
    /// Name, address and optional key in a non-modal side pane. The Add button only enables once the
    /// address has the right shape. The key is read when submitted and cleared immediately; nothing else holds it.
    /// </summary>
    public Task<bool> ShowAddAsync(BackendDraft draft) => RunOnUiAsync(async () =>
    {
        if (!TryGetLiveRoot(out _)) return false;

        var name = new TextBox
        {
            Header = _s.Get("Vm_WwFieldName"),
            PlaceholderText = _s.Get("Vm_WwFieldNameHint"),
            MaxLength = BackendDraft.MaxNameLength,
            Text = draft.Name,
        };
        AutomationProperties.SetAutomationId(name, "BackendNameBox");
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
        AutomationProperties.SetAutomationId(address, "BackendAddressBox");
        AutomationProperties.SetName(address, _s.Get("Vm_WwFieldAddress"));

        var key = new PasswordBox { Header = _s.Get("Vm_WwFieldKey") };
        AutomationProperties.SetAutomationId(key, "BackendKeyBox");
        AutomationProperties.SetName(key, _s.Get("Vm_WwFieldKey"));
        AutomationProperties.SetHelpText(key, _s.Get("Vm_WwKeyHelp"));
        ToolTipService.SetToolTip(key, _s.Get("Vm_WwKeyHelp"));

        var note = new TextBlock
        {
            Text = _s.Get("Vm_WwAddPrivacy"),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        };
        var problem = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
        };
        AutomationProperties.SetLiveSetting(problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        AutomationProperties.SetName(problem, _s.Get("Vm_WwProblemName"));

        var panel = new StackPanel { Spacing = 12, FlowDirection = UiDirection.Current };
        foreach (var child in new UIElement[] { name, address, key, note, problem })
            panel.Children.Add(child);

        ISidePaneSession? session = null;

        void Read()
        {
            draft.Name = name.Text;
            draft.Address = address.Text;
            var first = draft.Problem(_s);
            // An empty address is the starting state: the Add button stays off, no red text yet.
            problem.Text = draft.Address.Trim().Length == 0 ? draft.Error ?? "" : first ?? draft.Error ?? "";
            session?.RefreshButtons();
        }

        name.TextChanged += (_, _) => { draft.Error = null; Read(); };
        address.TextChanged += (_, _) => { draft.Error = null; Read(); };
        address.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && draft.Problem(_s) is null)
            {
                e.Handled = true;
                session?.Close(true);
            }
        };
        Read();

        try
        {
            var result = await ShowNonModalSidePaneAsync(new SidePaneSpec
            {
                Title = _s.Get("Vm_WwAddTitle"),
                Content = panel,
                PrimaryText = _s.Get("Vm_WwAddConfirm"),
                CloseText = _s.Get("Vm_Cancel"),
                AutomationId = "AddBackendSidePane",
                CanPrimary = () => draft.Problem(_s) is null,
                BindSession = s => session = s,
                GetInitialFocus = () => address.Text.Length == 0 || draft.Error is not null ? address : name,
                OnPrimaryAsync = () => Task.FromResult(draft.Problem(_s) is null),
            });
            draft.Key = result ? key.Password : "";
            return result && draft.Problem(_s) is null;
        }
        finally
        {
            key.Password = "";
        }
    });

    public Task<bool> ShowPairPeerAsync(PeerHostDraft draft) => RunOnUiAsync(async () =>
    {
        if (!TryGetLiveRoot(out _)) return false;

        var link = new TextBox
        {
            Header = _s.Get("Vm_WwPeerFieldLink"),
            PlaceholderText = _s.Get("Vm_WwPeerFieldLinkHint"),
            Text = draft.Link,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
            FlowDirection = FlowDirection.LeftToRight,
        };
        AutomationProperties.SetAutomationId(link, "PeerLinkBox");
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
        AutomationProperties.SetAutomationId(address, "PeerAddressBox");
        AutomationProperties.SetName(address, _s.Get("Vm_WwPeerFieldAddress"));

        var port = new TextBox
        {
            Header = _s.Get("Vm_WwPeerFieldPort"),
            Text = draft.PortText,
            IsSpellCheckEnabled = false,
            FlowDirection = FlowDirection.LeftToRight,
        };
        AutomationProperties.SetAutomationId(port, "PeerPortBox");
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
        AutomationProperties.SetAutomationId(code, "PeerCodeBox");
        AutomationProperties.SetName(code, _s.Get("Vm_WwPeerFieldCode"));

        var name = new TextBox
        {
            Header = _s.Get("Vm_WwPeerFieldName"),
            PlaceholderText = _s.Get("Vm_WwPeerFieldNameHint"),
            MaxLength = BackendDraft.MaxNameLength,
            Text = draft.Name,
        };
        AutomationProperties.SetAutomationId(name, "PeerNameBox");
        AutomationProperties.SetName(name, _s.Get("Vm_WwPeerFieldName"));

        var problem = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
        };
        AutomationProperties.SetLiveSetting(problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        AutomationProperties.SetName(problem, _s.Get("Vm_WwProblemName"));

        var panel = new StackPanel { Spacing = 12, FlowDirection = UiDirection.Current };
        foreach (var child in new UIElement[] { link, address, port, code, name, problem })
            panel.Children.Add(child);

        ISidePaneSession? session = null;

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
            session?.RefreshButtons();
        }

        link.TextChanged += (_, _) => { draft.Error = null; Read(); };
        address.TextChanged += (_, _) => { draft.Error = null; Read(); };
        port.TextChanged += (_, _) => { draft.Error = null; Read(); };
        code.TextChanged += (_, _) => { draft.Error = null; Read(); };
        name.TextChanged += (_, _) => { draft.Error = null; Read(); };
        Read();

        var accepted = await ShowNonModalSidePaneAsync(new SidePaneSpec
        {
            Title = _s.Get("Vm_WwPeerPairTitle"),
            Content = panel,
            PrimaryText = _s.Get("Vm_WwPeerPairConfirm"),
            CloseText = _s.Get("Vm_Cancel"),
            AutomationId = "PairPeerSidePane",
            CanPrimary = () => draft.Problem(_s) is null,
            BindSession = s => session = s,
            GetInitialFocus = () => link,
            OnPrimaryAsync = () => Task.FromResult(draft.Problem(_s) is null),
        });
        return accepted && draft.Problem(_s) is null;
    });
}
