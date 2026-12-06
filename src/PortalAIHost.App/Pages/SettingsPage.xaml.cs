using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using PortalAIHost.App.Pages.Settings;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Pages;

/// <summary>
/// Settings: a home with eight topics, and one topic page at a time (a content swap inside this page, so the main
/// navigation never changes). Every topic page is bound to the one <see cref="SettingsViewModel"/> this page owns.
/// </summary>
public sealed partial class SettingsPage : Page
{
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private string? _currentPage;

    public SettingsPage()
    {
        ViewModel = new SettingsViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs, AppServices.Startup, AppServices.Appearance, AppServices.EngineTip);
        AppModels = new AppModelsViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings);
        Tools = new ToolAccessViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs, AppServices.Dialogs);
        WorksWith = new WorksWithViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs, AppServices.Dialogs);
        InitializeComponent();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.MessageKind)) ShowSeverity();
        };
        ViewModel.PairRequested += () => _ = ClientFlows.PairHomePcAsync();
        ShowSeverity();
    }

    public SettingsViewModel ViewModel { get; }

    public AppModelsViewModel AppModels { get; }

    public ToolAccessViewModel Tools { get; }

    public WorksWithViewModel WorksWith { get; }

    private void ShowSeverity() => ResultBar.Severity = ViewModel.MessageKind switch
    {
        SettingsViewModel.MessageSuccess => InfoBarSeverity.Success,
        SettingsViewModel.MessageWarning => InfoBarSeverity.Warning,
        SettingsViewModel.MessageError => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };

    private UserControl CreateTopic(string page) => page switch
    {
        SettingsSections.Ai => new AiSettings(ViewModel),
        SettingsSections.Speed => new SpeedSettings(ViewModel),
        SettingsSections.Models => new ModelsSettings(ViewModel, AppModels),
        SettingsSections.Devices => new DevicesSettings(ViewModel),
        SettingsSections.Look => new LookSettings(ViewModel),
        SettingsSections.Tools => new ToolsSettings(Tools),
        SettingsSections.WorksWith => new WorksWithSettings(WorksWith),
        _ => new PrivacySettings(ViewModel),
    };

    private (Button Button, TextBlock Title) HomeEntry(string page) => page switch
    {
        SettingsSections.Ai => (AiButton, AiTitle),
        SettingsSections.Speed => (SpeedButton, SpeedTitle),
        SettingsSections.Models => (ModelsButton, ModelsTitle),
        SettingsSections.Devices => (DevicesButton, DevicesTitle),
        SettingsSections.Look => (LookButton, LookTitle),
        SettingsSections.Tools => (ToolsButton, ToolsTitle),
        SettingsSections.WorksWith => (WorksWithButton, WorksWithTitle),
        _ => (PrivacyButton, PrivacyTitle),
    };

    private bool ReducedMotion => AppearanceMath.ReducedMotion(AppServices.Shell.State.Appearance.Motion, _uiSettings.AnimationsEnabled);

    /// <summary>Opens a topic page and brings the anchored part into view. The page is drawn first; the slide runs after.</summary>
    public void ShowTopic(string page, string? anchor = null)
    {
        var topic = CreateTopic(page);
        TopicHost.Content = topic;
        _currentPage = page;
        HomeList.Visibility = Visibility.Collapsed;
        TopicHost.Visibility = Visibility.Visible;
        HomeTitle.Visibility = Visibility.Collapsed;
        BackButton.Visibility = CrumbRoot.Visibility = CrumbChevron.Visibility = TopicTitle.Visibility = Visibility.Visible;
        TopicTitle.Text = HomeEntry(page).Title.Text;
        Scroller.ChangeView(null, 0, null, true);
        PlayDrillIn();
        DispatcherQueue.TryEnqueue(() =>
        {
            BackButton.Focus(FocusState.Programmatic);
            if (topic is ISettingsTopic t) t.ShowAnchor(anchor);
        });
    }

    /// <summary>Goes back to the topics and puts the focus on the topic just left.</summary>
    public void ShowHome()
    {
        var left = _currentPage;
        _currentPage = null;
        TopicHost.Content = null;
        TopicHost.Visibility = Visibility.Collapsed;
        HomeList.Visibility = Visibility.Visible;
        HomeTitle.Visibility = Visibility.Visible;
        BackButton.Visibility = CrumbRoot.Visibility = CrumbChevron.Visibility = TopicTitle.Visibility = Visibility.Collapsed;
        if (left is not null) DispatcherQueue.TryEnqueue(() => HomeEntry(left).Button.Focus(FocusState.Programmatic));
    }

    private void PlayDrillIn()
    {
        // The shared motion token; skipped when Windows animations are off or the user chose reduced motion.
        if (ReducedMotion)
        {
            TopicHost.Opacity = 1;
            return;
        }

        var slide = TopicHost.RenderTransform as TranslateTransform;
        if (slide is null) TopicHost.RenderTransform = slide = new TranslateTransform();
        var from = FlowDirection == FlowDirection.RightToLeft ? -24 : 24;
        var board = new Storyboard();
        board.Children.Add(Animate(TopicHost, "Opacity", 0, 1));
        board.Children.Add(Animate(slide, "X", from, 0));
        board.Begin();
    }

    private static DoubleAnimationUsingKeyFrames Animate(DependencyObject target, string property, double from, double to)
    {
        // Each key frame needs its own KeySpline: one instance cannot be attached to two frames.
        var spline = new KeySpline
        {
            ControlPoint1 = new Windows.Foundation.Point(Motion.CurveX1, Motion.CurveY1),
            ControlPoint2 = new Windows.Foundation.Point(Motion.CurveX2, Motion.CurveY2),
        };
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = from });
        a.KeyFrames.Add(new SplineDoubleKeyFrame { KeyTime = Motion.Base, Value = to, KeySpline = spline });
        Storyboard.SetTarget(a, target);
        Storyboard.SetTargetProperty(a, property);
        return a;
    }

    private void OnOpenTopic(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string page }) ShowTopic(page);
    }

    private void OnBack(object sender, RoutedEventArgs e) => ShowHome();

    private void OnBackAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_currentPage is null) return;
        args.Handled = true;
        ShowHome();
    }

    // Backspace goes back too, but never while the user is typing.
    private void OnPageKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Back || _currentPage is null || e.Handled) return;
        if (e.OriginalSource is TextBox or PasswordBox or RichEditBox or AutoSuggestBox) return;
        e.Handled = true;
        ShowHome();
    }

    // The mouse back button.
    private void OnPagePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_currentPage is null || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        if (!e.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
        e.Handled = true;
        ShowHome();
    }

    /// <summary>Opens the topic a link asked for ("speed", "speed/easeoff", or an old name such as "performance").</summary>
    public void ShowPendingSection()
    {
        var section = AppServices.PendingSettingsSection;
        AppServices.PendingSettingsSection = null;
        var (page, anchor) = SettingsSections.Parse(section);
        if (page is null) return;
        if (_currentPage == page)
        {
            if (TopicHost.Content is ISettingsTopic same) DispatcherQueue.TryEnqueue(() => same.ShowAnchor(anchor));
            return;
        }

        ShowTopic(page, anchor);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        _ = AppModels.LoadAsync();
        _ = Tools.LoadAsync();
        _ = WorksWith.LoadAsync();
        await ViewModel.LoadAsync();
        ShowPendingSection();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        AppModels.Dispose();
        ViewModel.Dispose();
    }
}
