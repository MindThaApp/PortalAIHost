using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Portal.Shell.Flyouts;
using PortalAIHost.App.Controls;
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
    private readonly SettingsHome _homeControl;
    private Storyboard? _drillInBoard;
    private string? _currentPage;

    public SettingsPage()
    {
        ViewModel = new SettingsViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs, AppServices.Startup, AppServices.Appearance, AppServices.EngineTip, AppServices.FilePicker, AppServices.NetworkMonitor);
        AppModels = new AppModelsViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings);
        Tools = new ToolAccessViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs, AppServices.Dialogs);
        WorksWith = new WorksWithViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, AppServices.Dialogs, AppServices.Dialogs);
        Home = new SettingsHomeViewModel(AppServices.Shell, AppServices.Ui, AppServices.Strings, ViewModel);
        InitializeComponent();
        DensityMenu.Attach(HeaderBar, AppServices.Strings);
        _homeControl = new SettingsHome(ViewModel, Home);
        _homeControl.OpenRequested += OpenLink;
        HomeHost.Content = _homeControl;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.MessageKind)) ShowSeverity();
        };
        ViewModel.PairRequested += () => _ = ClientFlows.PairHomePcAsync();
        ShowSeverity();
    }

    public SettingsViewModel ViewModel { get; }

    public AppModelsViewModel AppModels { get; }

    /// <summary>The live cards of the Settings home.</summary>
    public SettingsHomeViewModel Home { get; }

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

    private bool ReducedMotion => AppearanceMath.ReducedMotion(AppServices.Shell.State.Appearance.Motion, _uiSettings.AnimationsEnabled);

    /// <summary>Opens a topic page and brings the anchored part into view. The page is drawn first; the slide runs after.</summary>
    public void ShowTopic(string page, string? anchor = null)
    {
        FlyoutWindowTeardown.DismissOpenLightDismissPopups(XamlRoot);
        var topic = CreateTopic(page);
        TopicHost.Content = topic;
        _currentPage = page;
        HomeHost.Visibility = Visibility.Collapsed;
        TopicHost.Visibility = Visibility.Visible;
        HomeTitle.Visibility = Visibility.Collapsed;
        BackButton.Visibility = CrumbRoot.Visibility = CrumbChevron.Visibility = TopicTitle.Visibility = Visibility.Visible;
        TopicTitle.Text = Home.Card(page).Title;
        TopicNew.Since = NewBadgeRule.SinceForPage(page);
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
        FlyoutWindowTeardown.DismissOpenLightDismissPopups(XamlRoot);
        StopDrillInAnimation();
        var left = _currentPage;
        _currentPage = null;
        TopicHost.Content = null;
        TopicHost.Visibility = Visibility.Collapsed;
        HomeHost.Visibility = Visibility.Visible;
        HomeTitle.Visibility = Visibility.Visible;
        BackButton.Visibility = CrumbRoot.Visibility = CrumbChevron.Visibility = TopicTitle.Visibility = Visibility.Collapsed;
        TopicNew.Since = null;
        _ = Home.RefreshAsync();
        if (left is not null) DispatcherQueue.TryEnqueue(() => _homeControl.FocusCard(left));
    }

    private void PlayDrillIn()
    {
        StopDrillInAnimation();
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
        board.Completed += (_, _) =>
        {
            TopicHost.Opacity = 1;
            slide.X = 0;
            if (ReferenceEquals(_drillInBoard, board)) _drillInBoard = null;
        };
        _drillInBoard = board;
        board.Begin();
    }

    private void StopDrillInAnimation()
    {
        if (_drillInBoard is not null)
        {
            _drillInBoard.Stop();
            _drillInBoard = null;
        }

        TopicHost.Opacity = 1;
        if (TopicHost.RenderTransform is TranslateTransform slide) slide.X = 0;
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

    /// <summary>Opens a link such as "speed", "speed/memory" or "devices/pair"; on the page it names, only the setting is shown.</summary>
    private void OpenLink(string link)
    {
        var (page, anchor) = SettingsSections.Parse(link);
        if (page is null) return;
        if (_currentPage == page)
        {
            if (TopicHost.Content is ISettingsTopic same) DispatcherQueue.TryEnqueue(() => same.ShowAnchor(anchor));
            return;
        }

        ShowTopic(page, anchor);
    }

    private void FocusSearch()
    {
        SearchBox.Focus(FocusState.Programmatic);
        if (SearchBox.Text.Length > 0 && FindTextBox(SearchBox) is { } box) box.SelectAll();
    }

    private static TextBox? FindTextBox(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox box) return box;
            if (FindTextBox(child) is { } found) return found;
        }

        return null;
    }

    private void OnFindAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        FocusSearch();
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var results = Home.Search(sender.Text);
        sender.ItemsSource = results.Count == 0 ? null : results;
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var chosen = args.ChosenSuggestion as SettingsSearchResult ?? Home.Search(args.QueryText).FirstOrDefault();
        if (chosen is null) return;
        sender.Text = "";
        sender.ItemsSource = null;
        Home.Announcement = "";
        OpenLink(chosen.Hit.Link);
    }

    // Esc clears the search; a second Esc hands the focus on to the page.
    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape || e.Handled) return;
        e.Handled = true;
        if (SearchBox.Text.Length > 0)
        {
            SearchBox.Text = "";
            SearchBox.ItemsSource = null;
            Home.Announcement = "";
        }
        else
        {
            FocusManager.TryMoveFocus(FocusNavigationDirection.Down);
        }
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
        // "/" jumps to the search box, as in most apps, but never while the person is typing.
        if (e.Key is Windows.System.VirtualKey.Divide or (Windows.System.VirtualKey)191 && !e.Handled
            && e.OriginalSource is not (TextBox or PasswordBox or RichEditBox or AutoSuggestBox or ComboBox))
        {
            e.Handled = true;
            FocusSearch();
            return;
        }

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
        // The home reads the Host on its own, off the window thread; the cards show placeholders until it answers.
        var refresh = Home.RefreshAsync();
        await ViewModel.LoadAsync();
        ShowPendingSection();
        await refresh;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        Home.Dispose();
        AppModels.Dispose();
        ViewModel.Dispose();
    }
}
