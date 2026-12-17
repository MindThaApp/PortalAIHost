using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>Speed and memory: performance, graphics cards, engines and their downloads.</summary>
public sealed partial class SpeedSettings : UserControl, ISettingsTopic
{
    public SpeedSettings(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        viewModel.PropertyChanged += OnViewModelChanged;
        Unloaded += (_, _) => viewModel.PropertyChanged -= OnViewModelChanged;
        ShowPerformanceSeverity();
        ShowSpeedStateSeverity();
    }

    public SettingsViewModel ViewModel { get; }

    public void ShowAnchor(string? anchor) => SettingsAnchors.Show(this, anchor);

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.PerformanceMessageKind)) ShowPerformanceSeverity();
        if (e.PropertyName is nameof(SettingsViewModel.IsSpeedStateStatusError) or nameof(SettingsViewModel.IsSpeedStateStatusWarning)) ShowSpeedStateSeverity();
    }

    private void ShowSpeedStateSeverity() => SpeedStateBar.Severity = ViewModel.IsSpeedStateStatusError
        ? InfoBarSeverity.Error
        : ViewModel.IsSpeedStateStatusWarning
            ? InfoBarSeverity.Warning
            : InfoBarSeverity.Informational;

    private void ShowPerformanceSeverity() => PerformanceResultBar.Severity = ViewModel.PerformanceMessageKind switch
    {
        SettingsViewModel.MessageSuccess => InfoBarSeverity.Success,
        SettingsViewModel.MessageWarning => InfoBarSeverity.Warning,
        SettingsViewModel.MessageError => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    private void OnFlavourAction(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) ViewModel.ActOnFlavourCommand.Execute(id);
    }

    private void OnNvidiaTipClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton) ViewModel.DismissNvidiaTip();
    }

    private void OnNvidiaTipShow(object sender, RoutedEventArgs e) => EnginesCard.StartBringIntoView();

    private void OnDownloadEngine(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: EngineRowViewModel row }) ViewModel.DownloadEngineCommand.Execute(row);
    }
}
