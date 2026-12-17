using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Routing;

namespace PortalAIHost.App.Views;

/// <summary>
/// Router Manager page for Portal AI Host (Ledger 293):
/// shows backends, health (/aimax/health), loaded models (/aimax/models), route reason,
/// and failover state, driven by <see cref="LlmRouterManager.EvaluateState"/>.
/// </summary>
public sealed class RouterPage : Page
{
    private readonly TextBlock _statusText = new() { TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly Button _primaryAction = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _backendsSummary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _healthSummary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _failoverSummary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _routeReasonText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _modelsList = new() { Spacing = 4 };

    public event EventHandler<RouterManagerState>? PrimaryActionRequested;

    private RouterManagerState _currentState = RouterManagerState.NoEndpoint;

    public RouterPage()
    {
        var title = new TextBlock { Text = "Router", Style = (Style)Application.Current.Resources["TitleTextBlockStyle"] };
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);

        _primaryAction.Click += (_, _) => PrimaryActionRequested?.Invoke(this, _currentState);
        AutomationProperties.SetAutomationId(_primaryAction, "RouterPrimaryAction");
        AutomationProperties.SetAutomationId(_statusText, "RouterStatusText");

        var root = new StackPanel { Spacing = 14, Padding = new Thickness(24, 16, 24, 24), MaxWidth = 920 };
        root.Children.Add(title);
        root.Children.Add(_statusText);
        root.Children.Add(_primaryAction);

        root.Children.Add(SectionHeading("Backends & failover"));
        root.Children.Add(_backendsSummary);
        root.Children.Add(_failoverSummary);

        root.Children.Add(SectionHeading("Health (/aimax/health)"));
        root.Children.Add(_healthSummary);

        root.Children.Add(SectionHeading("Loaded models (/aimax/models)"));
        root.Children.Add(_modelsList);

        root.Children.Add(SectionHeading("Last route decision"));
        root.Children.Add(_routeReasonText);

        Content = new ScrollViewer { Content = root };

        ApplySnapshot(
            LlmRouterManager.EvaluateState(
                isEnabled: true,
                hasEndpoint: false,
                health: MainProbeOutcomeKind.ConnectionRefused,
                loadedModelCount: 0,
                usedVramGb: 0,
                budgetVramGb: 0,
                headroomGb: 8),
            primaryEndpoint: null,
            backupEndpoint: null,
            healthLabel: "Not connected",
            failoverLabel: "Standby",
            loadedModels: [],
            lastRouteReason: "No requests routed yet.");
    }

    public void ApplySnapshot(
        RouterManagerSnapshot snapshot,
        string? primaryEndpoint,
        string? backupEndpoint,
        string healthLabel,
        string failoverLabel,
        IReadOnlyList<RouterModelEntry> loadedModels,
        string? lastRouteReason)
    {
        _currentState = snapshot.State;
        _statusText.Text = snapshot.StatusText;

        _primaryAction.Content = snapshot.PrimaryActionLabel ?? string.Empty;
        _primaryAction.Visibility = snapshot.PrimaryActionLabel is null ? Visibility.Collapsed : Visibility.Visible;
        if (snapshot.PrimaryActionLabel is not null)
        {
            ToolTipService.SetToolTip(_primaryAction, snapshot.PrimaryActionLabel);
            AutomationProperties.SetHelpText(_primaryAction, snapshot.PrimaryActionLabel);
        }

        _backendsSummary.Text = $"Primary: {primaryEndpoint ?? "Not configured"} · Backup: {backupEndpoint ?? "None"}";
        _healthSummary.Text = healthLabel;
        _failoverSummary.Text = $"Failover: {failoverLabel}";
        _routeReasonText.Text = string.IsNullOrWhiteSpace(lastRouteReason) ? "No requests routed yet." : lastRouteReason;

        _modelsList.Children.Clear();
        if (loadedModels.Count == 0)
        {
            _modelsList.Children.Add(new TextBlock { Text = "No models currently loaded.", Opacity = 0.75 });
        }
        else
        {
            foreach (var model in loadedModels)
            {
                _modelsList.Children.Add(new TextBlock
                {
                    Text = $"{model.DisplayName} ({model.ModelId}) · {model.EstimatedVramGb:0.0} GB · ctx {model.ContextWindowTokens:N0}",
                    TextWrapping = TextWrapping.Wrap,
                });
            }
        }
    }

    private static TextBlock SectionHeading(string text)
    {
        var tb = new TextBlock { Text = text, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 15 };
        AutomationProperties.SetHeadingLevel(tb, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        return tb;
    }
}
