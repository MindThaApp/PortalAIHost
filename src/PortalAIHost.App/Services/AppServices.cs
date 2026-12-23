using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.CrashReports;
using Portal.AppDirectory;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Services;

/// <summary>Builds and holds the few shared services. The window and pages read from here.</summary>
public static class AppServices
{
    public static IUiDispatcher Ui { get; private set; } = null!;
    public static IStrings Strings { get; private set; } = null!;
    public static WinUiDialogService Dialogs { get; private set; } = null!;
    public static IHostControl Host { get; private set; } = null!;
    public static IFolderOpener Folders { get; } = new ExplorerFolderOpener();
    public static ISystemDriveSpaceProbe SystemDriveSpace { get; set; } = new WindowsSystemDriveSpaceProbe();
    public static WinUiModelFilePicker FilePicker { get; } = new();
    public static ShellViewModel Shell { get; private set; } = null!;
    /// <summary>Decides whether the "update available" bar shows. A no-op outside a packaged install.</summary>
    public static UpdateNudgeService UpdateNudge { get; private set; } = new(new NoUpdateSource(), new NoDismissState(), enabled: false);
    /// <summary>Remembers the hardware fingerprint the "NVIDIA card found" tip was dismissed for.</summary>
    public static IEngineTipState EngineTip { get; private set; } = new MemoryEngineTip();
    /// <summary>Opens a page by name (home, models, apps, tryit, settings) and moves the menu selection. Set by the window.</summary>
    public static Action<string>? NavigateTo { get; set; }

    /// <summary>Category id the Models page should filter to when it opens (from a portal-ai-host:models?category= link), or null.</summary>
    public static string? PendingModelsCategory { get; set; }

    /// <summary>Section of the Settings page to bring into view when it opens (for example "performance"), or null.</summary>
    public static string? PendingSettingsSection { get; set; }

    /// <summary>Raised when the main window is shown or hidden (minimized). Live pages stop reading while hidden.</summary>
    public static Action<bool>? MainVisibilityChanged { get; set; }
    /// <summary>Notifies the app that a welcome window was created so Exit and activation can track it.</summary>
    public static Action<WelcomeWindow>? WelcomeWindowOpened { get; set; }
    /// <summary>Refreshes localized tray menu labels on the running host.</summary>
    public static Action? TrayLabelsChanged { get; set; }
    public static IStartupControl Startup { get; private set; } = new UnavailableStartupControl();
    /// <summary>Launches safe system settings URIs (such as ms-settings:network-wifi / network-ethernet).</summary>
    public static Func<Uri, Task<bool>> UriLauncher { get; set; } = static async uri =>
        await Windows.System.Launcher.LaunchUriAsync(uri);
    /// <summary>Watches NetworkInformation.NetworkStatusChanged to re-evaluate LAN Public-network warnings.</summary>
    public static LanNetworkMonitor NetworkMonitor { get; private set; } = new(subscribe: false);
    /// <summary>Applies appearance choices to the open window. Set by the window.</summary>
    public static IAppearanceApplier? Appearance { get; set; }
    public static SuiteAppService SuiteApps { get; private set; } = SuiteAppService.CreateNoOp();
    private static string? _deferredCrashStateFolder;

    public static void Build()
    {
        _deferredCrashStateFolder = null;
        Ui = new WinUiDispatcher(DispatcherQueue.GetForCurrentThread());
        Strings = new ResourceStrings(AppOptions.PseudoLoc);
        Dialogs = new WinUiDialogService(Strings);
        IHostLauncher launcher;
        string stateFolder;
        var testRoot = TestDataRootIfMarked();
        if (AppOptions.Fake is { } scenario)
        {
            var fake = new FakeHostControl(scenario);
            Host = fake;
            launcher = new FakeHostLauncher(fake, succeeds: false);
            // A fake run never reads or writes the real app folder.
            stateFolder = AppOptions.StateFolder is { Length: > 0 } customFake
                ? customFake
                : Path.Combine(Path.GetTempPath(), "PortalAIHost.fake-" + Environment.ProcessId);
        }
        else
        {
            var pipe = new PipeHostControl(new PipeControlChannelFactory());
            Host = pipe;
            launcher = new ProcessHostLauncher(
                async ct => (await pipe.GetStatusAsync(ct).ConfigureAwait(false)).Connected,
                protocolStart: StartByProtocolAsync);
            Startup = new WindowsStartupControl();
            stateFolder = testRoot is not null
                ? Path.Combine(testRoot, "app")
                : Portal.AiHost.Platform.Windows.Portable.PortableMode.IsPortable
                    ? Path.Combine(Portal.AiHost.Platform.Windows.Portable.PortableMode.DataRoot, "app")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortalAIHost", "app");
            if (AppOptions.StateFolder is { Length: > 0 } custom) stateFolder = custom;
        }
        EngineTip = new EngineTipStore(stateFolder);
        IAppState state = AppOptions.SkipFirstRun ? new FixedAppState(true) : new AppStateStore(stateFolder);
        if (AppOptions.LanguageOverride is { Length: > 0 } langOverride)
        {
            Controls.LanguagePicker.ApplyStored(langOverride);
        }
        else if (state is AppStateStore appStore)
        {
            Controls.LanguagePicker.ApplyStored(appStore.Language);
            Controls.LanguagePicker.Persist = appStore.SaveLanguage;
        }
        var embeddedCatalog = AppDirectoryCatalog.LoadEmbedded();
        var useRealSuitePlatform = AppOptions.Fake is null && !AppOptions.OffScreen && AppOptions.ShotDir is null;
        ISuiteAppPlatform suitePlatform = useRealSuitePlatform
            ? new WindowsSuiteAppPlatform()
            : new FakeSuiteAppPlatform("ai-portal");
        IAppSuggestionDismissalStore dismissalStore = new FileAppSuggestionDismissalStore(stateFolder, (path, bytes) => AtomicFile.WriteAllBytes(path, bytes));
        SuiteApps = new SuiteAppService(
            embeddedCatalog,
            suitePlatform,
            dismissalStore,
            useRealSuitePlatform ? new AppDirectoryRefreshService() : null,
            enableBackgroundRefresh: useRealSuitePlatform);
        UpdateNudge = new UpdateNudgeService(new StoreUpdateSource(), new UpdateNudgeStore(stateFolder),
            UpdateNudgeGate.IsEnabled(IsPackaged(), AppOptions.Fake is not null, AppOptions.SkipFirstRun, AppOptions.StateFolder is { Length: > 0 } || testRoot is not null, AppOptions.OffScreen || AppOptions.ShotDir is { Length: > 0 }));
        Shell = new ShellViewModel(Host, launcher, Ui, Strings, state)
        {
            CrashReportsApplier = CrashReporting.SetEnabled,
        };
        NetworkMonitor.Dispose();
        NetworkMonitor = new LanNetworkMonitor(subscribe: AppOptions.Fake is null);
        // Not for fake, check, off-screen, or test-root runs, which never send anything to Sentry.
        if (AppOptions.Fake is null
            && !AppOptions.SkipFirstRun
            && !AppOptions.OffScreen
            && AppOptions.ShotDir is null
            && AppOptions.StateFolder is null
            && testRoot is null)
        {
            _deferredCrashStateFolder = stateFolder;
        }
    }

    /// <summary>Starts crash reporting off the UI thread after first paint.</summary>
    public static void StartDeferredBackground()
    {
        if (_deferredCrashStateFolder is not { } stateFolder)
        {
            return;
        }

        var version = typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        CrashReporting.Start("app", version, Shell.EffectiveSendCrashReports, stateFolder);
    }

    private static string? TestDataRootIfMarked()
    {
        var root = Environment.GetEnvironmentVariable(HostPipeName.TestRootVariable);
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return null;
        var full = Path.GetFullPath(root);
        return Directory.Exists(full) && File.Exists(Path.Combine(full, HostPipeName.TestRootMarker)) ? full : null;
    }

    private static bool IsPackaged()
    {
        try
        {
            return Windows.ApplicationModel.Package.Current is not null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    /// <summary>Packaged installs register portal-ai-host:start; unpackaged runs have nothing to launch.</summary>
    private static async Task<bool> StartByProtocolAsync()
    {
        try
        {
            _ = Windows.ApplicationModel.Package.Current;
            return await Windows.System.Launcher.LaunchUriAsync(new Uri("portal-ai-host:start"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private sealed class NoUpdateSource : IUpdateSource
    {
        public Task<UpdateQueryResult> QueryAsync(CancellationToken ct) => Task.FromResult(UpdateQueryResult.NoUpdate);
    }

    private sealed class MemoryEngineTip : IEngineTipState
    {
        public string? DismissedFingerprint { get; private set; }

        public void SaveDismissed(string fingerprint) => DismissedFingerprint = fingerprint;
    }

    private sealed class NoDismissState : IUpdateNudgeState
    {
        public string? DismissedVersion => null;
        public void SaveDismissed(string version) { }
    }

    private sealed class FixedAppState : IAppState
    {
        private readonly Dictionary<string, ModelProfileTier> _profiles = new(StringComparer.Ordinal);
        public FixedAppState(bool done) => FirstRunDone = done;
        public bool FirstRunDone { get; private set; }
        public void MarkFirstRunDone() => FirstRunDone = true;
        public bool SendCrashReports { get; private set; } = true;
        public void SaveSendCrashReports(bool on) => SendCrashReports = on;
        public AppearancePrefs Appearance { get; private set; } = AppearancePrefs.Default;
        public void SaveAppearance(AppearancePrefs prefs) => Appearance = prefs;
        public string? LastSeenVersion { get; private set; } = Links.AppVersion; // dev runs never open What's new by themselves
        public void MarkVersionSeen(string version) => LastSeenVersion = version;
        public IReadOnlyDictionary<string, ModelProfileTier> ModelProfiles => _profiles;
        public event Action? ModelProfilesChanged;
        public void SaveModelProfile(string capability, ModelProfileTier tier)
        {
            _profiles[Services.ModelProfiles.NormalizeCapability(capability)] = tier;
            ModelProfilesChanged?.Invoke();
        }
    }
}

public sealed class WinUiDispatcher : IUiDispatcher
{
    private readonly DispatcherQueue _queue;

    public WinUiDispatcher(DispatcherQueue queue) => _queue = queue;

    public void Post(Action action)
    {
        if (_queue.HasThreadAccess) action();
        else _queue.TryEnqueue(() => action());
    }
}

/// <summary>Reads text from Strings resources via MRT Core (honoring unpackaged language overrides). With --pseudo-loc every value is made longer and accented.</summary>
public sealed class ResourceStrings : IStrings
{
    private readonly ResourceLoader _loader = new();
    private readonly ResourceManager? _manager;
    private readonly bool _pseudo;

    public ResourceStrings(bool pseudo)
    {
        _pseudo = pseudo;
        try { _manager = new ResourceManager(); }
        catch (Exception) { }
    }

    public string Get(string key)
    {
        var text = ReadString(key);
        if (string.IsNullOrEmpty(text)) return key;
        return _pseudo ? PseudoLoc.Convert(text) : text;
    }

    private string? ReadString(string key)
    {
        if (_manager is not null && UiDirection.LanguageOverride is { Length: > 0 } lang)
        {
            try
            {
                var ctx = _manager.CreateResourceContext();
                ctx.QualifierValues["Language"] = lang;
                var candidate = _manager.MainResourceMap.TryGetValue("Resources/" + key.Replace('.', '/'), ctx);
                if (candidate is not null && !string.IsNullOrEmpty(candidate.ValueAsString))
                {
                    return candidate.ValueAsString;
                }
            }
            catch (Exception)
            {
            }
        }

        try { return _loader.GetString(key); }
        catch (Exception) { return null; }
    }

    public string Format(string key, params object[] args)
    {
        try
        {
            return string.Format(Get(key), args);
        }
        catch (FormatException)
        {
            return Get(key);
        }
    }
}

/// <summary>Client-mode flows that need the dialogs and the shared services.</summary>
public static class ClientFlows
{
    /// <summary>Opens the pairing dialog. True when a PC was paired (the link view then refreshes).</summary>
    public static async Task<bool> PairHomePcAsync()
    {
        using var vm = new PairingViewModel(AppServices.Host, AppServices.Ui, AppServices.Strings, Environment.MachineName);
        var ok = await AppServices.Dialogs.ShowPairingAsync(vm);
        if (ok) AppServices.Shell.ClientLink.Poke();
        return ok;
    }

    /// <summary>The one calm prompt: saves the choice and tells the host it was shown, so it is never raised again.</summary>
    public static async Task ShowFallbackPromptAsync()
    {
        var link = AppServices.Shell.ClientLink;
        var useLaptop = await AppServices.Dialogs.ShowFallbackPromptAsync(link.PcName);
        await link.AnswerFallbackPromptAsync(useLaptop);
    }
}

/// <summary>Shows KEEP confirmation and approval modal dialogs one at a time, and hosts non-modal panes/flyouts/InfoBars.</summary>
public sealed partial class WinUiDialogService : IDialogService
{
    private readonly IStrings _s;
    private readonly DispatcherQueue? _uiQueue;
    private readonly SerializedDialogGate _modalGate = new();

    public WinUiDialogService(IStrings strings)
    {
        _s = strings;
        _uiQueue = DispatcherQueue.GetForCurrentThread();
    }

    /// <summary>The modal ContentDialog on screen right now, if any (lets automated checks capture it).</summary>
    public ContentDialog? Current { get; private set; }

    /// <summary>Set by the window once it has content.</summary>
    public XamlRoot? Root { get; set; }

    private bool TryGetLiveRoot(out XamlRoot liveRoot)
    {
        var candidate = Root;
        if (candidate is not null && candidate.Content is not null)
        {
            liveRoot = candidate;
            return true;
        }

        liveRoot = null!;
        return false;
    }

    /// <summary>
    /// Dialogs live in their own popup layer and do not inherit the window's chosen theme, so they would follow
    /// Windows instead of the app. Reading the theme from the root element keeps them in step with Settings.
    /// </summary>
    private static ElementTheme ThemeOf(XamlRoot root) =>
        new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast ? ElementTheme.Default
        : root.Content is FrameworkElement fe ? fe.RequestedTheme : ElementTheme.Default;

    private Task<T> RunOnUiAsync<T>(Func<Task<T>> action)
    {
        var queue = _uiQueue;
        if (queue is null || queue.HasThreadAccess)
        {
            return action();
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.TryEnqueue(async () =>
        {
            try
            {
                tcs.TrySetResult(await action());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
        {
            tcs.TrySetCanceled();
        }

        return tcs.Task;
    }

    private Task<T> ShowModalQueuedAsync<T>(
        Func<XamlRoot, ContentDialog> buildDialog,
        Func<ContentDialogResult, T> mapResult,
        T fallback) =>
        RunOnUiAsync(() => _modalGate.RunAsync(
            () => TryGetLiveRoot(out _),
            async () =>
            {
                if (!TryGetLiveRoot(out var liveRoot)) return fallback;
                var dialog = buildDialog(liveRoot);
                dialog.XamlRoot = liveRoot;
                dialog.FlowDirection = UiDirection.Current;
                dialog.RequestedTheme = ThemeOf(liveRoot);
                Current = dialog;
                try
                {
                    var result = await dialog.ShowAsync();
                    return mapResult(result);
                }
                finally
                {
                    Current = null;
                }
            },
            fallback));

    public Task<bool> ConfirmAsync(string title, string body, string confirmText, string cancelText) =>
        ConfirmAsync(title, body, confirmText, cancelText, defaultConfirm: false);

    public Task<bool> ConfirmAsync(string title, string body, string confirmText, string cancelText, bool defaultConfirm)
    {
        var safeTitle = string.IsNullOrWhiteSpace(title) ? _s.Get("Vm_AppTitle") : title;
        var safeConfirm = string.IsNullOrWhiteSpace(confirmText) ? _s.Get("Vm_Close") : confirmText;
        var safeCancel = string.IsNullOrWhiteSpace(cancelText) ? _s.Get("Vm_Cancel") : cancelText;
        return ShowModalQueuedAsync(
            _ =>
            {
                var dialog = new ContentDialog
                {
                    Title = safeTitle,
                    Content = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap },
                    PrimaryButtonText = safeConfirm,
                    CloseButtonText = safeCancel,
                    DefaultButton = defaultConfirm ? ContentDialogButton.Primary : ContentDialogButton.Close,
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dialog, safeTitle);
                if (!string.IsNullOrWhiteSpace(body))
                {
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(dialog, body);
                }
                return dialog;
            },
            result => result == ContentDialogResult.Primary,
            fallback: false);
    }

    /// <summary>Non-modal light-dismiss selectable-text information flyout with one Close button.</summary>
    public Task ShowInfoAsync(string title, string body, string closeText) =>
        ShowNonModalInfoAsync(title, body, closeText);

    /// <summary>
    /// The cloud price prompt: the app, the price shown in US dollars, what is uploaded, and "Send and pay" or "Don't send".
    /// Closing it without a choice leaves the job waiting (it expires on its own and costs nothing).
    /// </summary>
    private StackPanel BuildCloudConfirmPanel(CloudConfirmRequest r, string price)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = _s.Format("Vm_CloudConfirmBody", r.AppId, price), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(new TextBlock { Text = _s.Format("Vm_CloudConfirmProvider", r.Backend.EndsWith("runpod", StringComparison.Ordinal) ? "RunPod" : r.Backend.EndsWith("fake", StringComparison.Ordinal) ? _s.Get("Vm_CloudConfirmTestProvider") : r.Backend), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (r.MaxCostUsd is { } cap)
            panel.Children.Add(new TextBlock { Text = _s.Format("Vm_CloudConfirmCap", "$" + cap.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture)), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(new TextBlock { Text = _s.Get("Vm_CloudConfirmPrivacy"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        return panel;
    }

    /// <summary>Check support: the dialog's own content (title, text, the three buttons) in a plain frame, so its look can be rendered without opening a modal dialog.</summary>
    internal FrameworkElement BuildCloudConfirmPreview(CloudConfirmRequest r, ElementTheme theme)
    {
        var price = "$" + r.EstimateUsd.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture);
        var content = new StackPanel { Spacing = 16 };
        content.Children.Add(new TextBlock { Text = _s.Format("Vm_CloudConfirmTitle", price), Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"], TextWrapping = TextWrapping.Wrap });
        content.Children.Add(BuildCloudConfirmPanel(r, price));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(new Button { Content = _s.Get("Vm_CloudConfirmSend"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] });
        buttons.Children.Add(new Button { Content = _s.Get("Vm_CloudConfirmDecline") });
        buttons.Children.Add(new Button { Content = _s.Get("Vm_Later") });
        content.Children.Add(buttons);
        return new Border
        {
            Width = 520,
            Padding = new Thickness(24),
            RequestedTheme = theme,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(theme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 43, 43, 43) : Windows.UI.Color.FromArgb(255, 243, 243, 243)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        };
    }

    public Task<bool?> ShowCloudConfirmAsync(CloudConfirmRequest r) =>
        ShowModalQueuedAsync(
            _ =>
            {
                var price = "$" + r.EstimateUsd.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture);
                var panel = BuildCloudConfirmPanel(r, price);
                var title = _s.Format("Vm_CloudConfirmTitle", price);
                var dialog = new ContentDialog
                {
                    Title = title,
                    Content = panel,
                    PrimaryButtonText = _s.Get("Vm_CloudConfirmSend"),
                    SecondaryButtonText = _s.Get("Vm_CloudConfirmDecline"),
                    CloseButtonText = _s.Get("Vm_Later"),
                    DefaultButton = ContentDialogButton.Secondary,
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dialog, title);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(dialog, _s.Format("Vm_CloudConfirmBody", r.AppId, price));
                return dialog;
            },
            result => result switch
            {
                ContentDialogResult.Primary => (bool?)true,
                ContentDialogResult.Secondary => false,
                _ => null,
            },
            fallback: (bool?)null);

    /// <summary>The access prompt: app name, verified state, Allow or Deny. Closing it without a choice leaves the request waiting.</summary>
    public Task<bool?> ShowApprovalAsync(PendingApproval a) =>
        ShowModalQueuedAsync(
            _ =>
            {
                var panel = new StackPanel { Spacing = 10 };
                panel.Children.Add(new TextBlock { Text = _s.Format("Vm_ApprovalBody", ApprovalText.DisplayName(_s, a)), TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrWhiteSpace(a.Reason))
                    panel.Children.Add(new TextBlock { Text = _s.Format("Vm_ApprovalReason", a.Reason), TextWrapping = TextWrapping.Wrap });
                if (ApprovalText.PublisherLine(_s, a) is { Length: > 0 } publisher)
                    panel.Children.Add(new TextBlock { Text = publisher, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(new TextBlock
                {
                    Text = ApprovalText.IdentityShort(_s, a),
                    TextWrapping = TextWrapping.Wrap,
                    FontWeight = a.CallerVerified ? Microsoft.UI.Text.FontWeights.Normal : Microsoft.UI.Text.FontWeights.SemiBold,
                });
                if (ApprovalText.IsPortalApp(a) && !string.IsNullOrWhiteSpace(a.CallerIdentity))
                    panel.Children.Add(new Expander
                    {
                        Header = _s.Get("Vm_ApprovalDetails"),
                        Content = new TextBlock { Text = a.CallerIdentity, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                    });
                var title = _s.Format("Vm_ApprovalTitle", ApprovalText.DisplayName(_s, a));
                var dialog = new ContentDialog
                {
                    Title = title,
                    Content = panel,
                    PrimaryButtonText = _s.Get("Vm_Allow"),
                    SecondaryButtonText = _s.Get("Vm_Deny"),
                    CloseButtonText = _s.Get("Vm_Later"),
                    DefaultButton = ContentDialogButton.Secondary,
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dialog, title);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(dialog, _s.Format("Vm_ApprovalBody", ApprovalText.DisplayName(_s, a)));
                return dialog;
            },
            result => result switch
            {
                ContentDialogResult.Primary => (bool?)true,
                ContentDialogResult.Secondary => false,
                _ => null,
            },
            fallback: (bool?)null);
}
