using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Portal.AiHost.Contracts;
using Portal.AiHost.CrashReports;
using Portal.Shell.Flyouts;
using PortalAIHost.App.Services;

namespace PortalAIHost.App;

public partial class App : Application
{
    /// <summary>How long a pop-up-only process stays hidden before it exits, so a second tray click is instant.</summary>
    private static readonly TimeSpan PopupLinger = TimeSpan.FromSeconds(60);

    private MainWindow? _window;
    private WelcomeWindow? _welcomeWindow;
    private TrayPopupWindow? _popup;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _lingerTimer;
    private int _trayLabelsSynced;
    private bool _exiting;
    private bool _mainWindowClosed;

    public App()
    {
        InitializeComponent();
        // High Contrast fills and labels use paired system colours, so the text backplate box behind labels is not needed.
        HighContrastAdjustment = ApplicationHighContrastAdjustment.None;
        CrashLog.Configure(ResolveLogsDirectory());
        PortalAIHost.App.ViewModels.FriendlyError.Log = ex => DebugLog.Write("Handled: " + ex);
        BackgroundTasks.OnBreadcrumb = static op => CrashReporting.AddOperationBreadcrumb(op);
        TaskScheduler.UnobservedTaskException += static (_, e) =>
        {
            e.SetObserved();
            CrashReporting.HandleUnobservedTaskException(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += static (_, e) =>
        {
            DebugLog.Write("AppDomain.UnhandledException: " + e.ExceptionObject);
            CrashReporting.HandleAppDomainUnhandledException(e.ExceptionObject, e.IsTerminating);
        };
        UnhandledException += (_, e) =>
        {
            DebugLog.Write("UnhandledException: " + e.Message + Environment.NewLine + e.Exception);
            if (CrashReporting.HandleXamlUnhandledException(e.Exception, e.Message, isShuttingDown: _exiting || _mainWindowClosed))
            {
                e.Handled = true;
            }
        };
    }

    private static string? ResolveLogsDirectory()
    {
        if (AppOptions.Fake is not null || AppOptions.SkipFirstRun)
        {
            return null;
        }

        var testRoot = Environment.GetEnvironmentVariable(HostPipeName.TestRootVariable);
        if (!string.IsNullOrWhiteSpace(testRoot) && Path.IsPathFullyQualified(testRoot))
        {
            var full = Path.GetFullPath(testRoot);
            if (Directory.Exists(full) && File.Exists(Path.Combine(full, HostPipeName.TestRootMarker)))
            {
                return Path.Combine(full, "logs");
            }
        }

        if (AppOptions.StateFolder is { Length: > 0 } custom)
        {
            return Path.Combine(custom, "logs");
        }

        return Portal.AiHost.Platform.Windows.Portable.PortableMode.IsPortable
            ? Path.Combine(Portal.AiHost.Platform.Windows.Portable.PortableMode.DataRoot, "logs")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortalAIHost", "logs");
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppServices.Build();
        if (AppOptions.LanguageOverride is { Length: > 0 } langOverride)
        {
            Controls.LanguagePicker.ApplyStored(langOverride);
        }
        else if (AppServices.Shell.State is AppStateStore store)
        {
            Controls.LanguagePicker.ApplyStored(store.Language);
            Controls.LanguagePicker.Persist = store.SaveLanguage;
        }

        AppServices.WelcomeWindowOpened = w =>
        {
            _welcomeWindow = w;
            w.Closed += (_, _) =>
            {
                if (ReferenceEquals(_welcomeWindow, w)) _welcomeWindow = null;
            };
        };
        AppServices.TrayLabelsChanged = () =>
        {
            Interlocked.Exchange(ref _trayLabelsSynced, 0);
            if (AppServices.Shell.Connected) SyncTrayLabels();
        };

        AppServices.Host.TrayPopup += p => AppServices.Ui.Post(() => TogglePopup(p.X, p.Y));
        AppServices.Host.ShowWindowRequested += page => AppServices.Ui.Post(() =>
            ShowMainFromActivation(page, activate: !AppOptions.NoActivate));
        AppServices.Host.HostStopping += closeApp => AppServices.Ui.Post(() =>
        {
            if (closeApp) QuitAllFromHost();
            else KeepWindowOpenOnHostStop();
        });
        AppServices.Host.StatusChanged += s =>
        {
            if (!s.Connected) Interlocked.Exchange(ref _trayLabelsSynced, 0);
        };
        AppServices.Shell.SnapshotChanged += () =>
        {
            if (AppServices.Shell.Connected && Interlocked.CompareExchange(ref _trayLabelsSynced, 1, 0) == 0)
            {
                SyncTrayLabels();
            }
        };

        // A second launch is redirected here: a tray click shows the pop-up, anything else brings the window forward.
        AppInstance.GetCurrent().Activated += (_, e) => AppServices.Ui.Post(() => OnRedirected(e));
        if (AppOptions.TrayPopup is { } at)
        {
            // Started by a tray click: show only the pop-up. The main window is made when Open app is chosen.
            PopupTiming.ColdPopup = true;
            ShowPopup(at.X, at.Y);
            return;
        }

        EnsureMainWindow();
    }

    private void SyncTrayLabels()
    {
        if (AppOptions.Fake is not null) return;
        var strings = AppServices.Strings;
        var labels = new Portal.AiHost.Contracts.Control.TrayLabelsCommand
        {
            Open = strings.Get("TrayMenuOpen"),
            LoadModel = strings.Get("TrayMenuLoadModel"),
            UnloadModel = strings.Get("TrayMenuUnloadModel"),
            StopHost = strings.Get("TrayMenuStopHost"),
            Exit = strings.Get("TrayMenuExit"),
        };
        Task.Run(async () =>
        {
            try
            {
                await AppServices.Host.SetTrayLabelsAsync(labels).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or IOException or OperationCanceledException)
            {
                Interlocked.Exchange(ref _trayLabelsSynced, 0);
            }
        }).Observe("app.sync_tray_labels");
    }

    private void OnRedirected(AppActivationArguments e)
    {
        var text = e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch ? launch.Arguments : null;
        var activate = !AppOptions.NoActivate;
#if DEBUG
        if (!string.IsNullOrEmpty(text) && text.Contains("--no-activate", StringComparison.OrdinalIgnoreCase))
        {
            activate = false;
        }
#endif
        if (TrayPopupArgs.Find(text) is { } at) TogglePopup(at.X, at.Y);
        else if (PageArgs.Find(text) is { } page) ShowMainFromActivation(page, activate);
        else ShowMainFromActivation(null, activate);
    }

    private void ShowMainFromActivation(string? page, bool activate)
    {
        if (_exiting) return;
        _lingerTimer?.Stop();
        _popup?.Hide();

        if (AppServices.Shell.ShowFirstRun && _welcomeWindow is { } welcome)
        {
            if (activate)
            {
                welcome.Activate();
                _ = FlyoutWindowTeardown.TryForceForeground(WinRT.Interop.WindowNative.GetWindowHandle(welcome));
            }
            return;
        }

        var open = _window is not null;
        if (page is not null) AppOptions.SetStartPage(page);
        var window = EnsureMainWindow();
        window.ShowFromTray(activate);
        if (open && page is not null) AppServices.NavigateTo?.Invoke(page);
    }

    private void KeepWindowOpenOnHostStop()
    {
        if (_exiting) return;
        _lingerTimer?.Stop();
        _popup?.Hide();
        if (AppServices.Shell.ShowFirstRun && _welcomeWindow is { } welcome)
        {
            welcome.Activate();
            return;
        }

        var window = EnsureMainWindow();
        window.ShowFromTray(activate: true);
    }

    private void QuitAllFromHost()
    {
        if (_exiting) return;
        _exiting = true;
        _lingerTimer?.Stop();
        _popup?.QuitFlyout();
        _popup = null;
        _welcomeWindow?.Close();
        _welcomeWindow = null;
        if (_window is { } window)
        {
            window.AllowCloseAndClose();
        }
        else
        {
            Exit();
        }
    }

    private MainWindow EnsureMainWindow()
    {
        if (_window is { } existing) return existing;
        var window = new MainWindow();
        _window = window;
        _mainWindowClosed = false;
        window.Closed += (_, _) =>
        {
            _mainWindowClosed = true;
            _window = null;
            _popup?.QuitFlyout(); // the process ends with its last window
            _popup = null;
            _welcomeWindow?.Close();
            _welcomeWindow = null;
        };
        WindowShow.Open(window);
        // A new install opens the welcome first, so the main window stays hidden until that is decided.
        if (!AppServices.Shell.State.FirstRunDone) window.HideForWelcome();
        _ = StartWindowAsync(window);
        return window;
    }

    private static async Task StartWindowAsync(MainWindow window)
    {
        try
        {
            await window.StartAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DebugLog.Write("StartWindowAsync: " + ex);
            // The window kept running without its pages and nothing was reported: send this one handled error (the crash scrubber removes paths and names).
            CrashReporting.Report(ex);
        }
    }

    private void TogglePopup(int x, int y)
    {
        if (_popup is not null)
        {
            switch (_popup.HandleTrayClick())
            {
                case TrayClickAction.Hide:
                    _popup.HideFlyout(FlyoutDismissReason.SecondTrayClick);
                    return;
                case TrayClickAction.SuppressReopen:
                    return;
            }
        }

        ShowPopup(x, y);
    }

    private void ShowPopup(int x, int y)
    {
        _lingerTimer?.Stop();
        if (_popup is null)
        {
            _popup = new TrayPopupWindow();
            _popup.OpenAppRequested += () => ShowMainFromActivation(null, activate: !AppOptions.NoActivate);
            _popup.Hidden += OnPopupHidden;
            _popup.ViewModel.Live.Updated += () =>
            {
                if (_popup is { ViewModel.Live.Status: not null } && Interlocked.CompareExchange(ref _trayLabelsSynced, 1, 0) == 0)
                {
                    SyncTrayLabels();
                }
            };
        }

        _popup.ShowAt(x, y);
    }

    private void OnPopupHidden()
    {
        // With no main window this process exists only for the pop-up: leave after a short while.
        if (_window is not null) return;
        _lingerTimer ??= Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _lingerTimer.Interval = PopupLinger;
        _lingerTimer.IsRepeating = false;
        _lingerTimer.Tick -= OnLingerElapsed;
        _lingerTimer.Tick += OnLingerElapsed;
        _lingerTimer.Start();
    }

    private void OnLingerElapsed(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (_window is null && _popup is { IsFlyoutOpen: false })
        {
            _popup.QuitFlyout();
            _popup = null;
            Exit();
        }
    }
}
