using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Portal.AiHost.Contracts;
using Portal.Shell.Flyouts;
using PortalAIHost.App.Controls;
using PortalAIHost.App.Pages;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using WinRT.Interop;

namespace PortalAIHost.App;

public sealed partial class MainWindow : Window, IAppearanceApplier
{
    private readonly ShellViewModel _shell = AppServices.Shell;
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private readonly Windows.UI.ViewManagement.AccessibilitySettings _access = new();
    private readonly IntPtr _hwnd;
    private WindowLifecycleSubclass? _lifecycle;
    private bool _firstRunShown;
    private readonly CancellationTokenSource _updateCts = new();
    private bool _updateStarted;
    private string? _updateVersion;
    private bool _closed;
    private bool _allowClose;
    private bool _initializing = true;
    private AppearancePrefs _prefs = AppearancePrefs.Default;

    public CommandPaletteViewModel Palette { get; }

    public MainWindow()
    {
        Palette = new CommandPaletteViewModel(AppServices.Strings, BuildPaletteItems);
        Palette.Closed += () => ContentFrame.Focus(FocusState.Programmatic);
        InitializeComponent();
        Bindings?.Initialize();
        _hwnd = WindowNative.GetWindowHandle(this);
        UiDirection.Apply(this);
        WindowIcon.Apply(AppWindow);
        Title = AppServices.Strings.Get("Vm_AppTitle");
        TitleText.Text = Title;
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(AppMenuButton, AppServices.Strings.Get("Vm_AppMenuTip"));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarArea);
        Root.ActualThemeChanged += (_, _) => ApplyTitleBarColours();
        Root.Loaded += (_, _) => { ApplyTitleBarColours(); UpdateTitleBarLayout(); UpdateCaptionRegions(); };
        Root.SizeChanged += (_, _) => { UpdateTitleBarLayout(); UpdateCaptionRegions(); };
        if (AppOptions.OffScreen && AppOptions.ContrastCheck)
        {
            var contrastFolder = AppOptions.StateFolder ?? Environment.GetEnvironmentVariable(Services.SingleInstanceKey.TestRootVariable);
            if (contrastFolder is { Length: > 0 })
            {
                Root.Loaded += async (_, _) =>
                {
                    await Task.Delay(3000);
                    try
                    {
                        await new ContrastCheck(this, Root, _shell).RunAsync(contrastFolder);
                    }
                    finally
                    {
                        AllowCloseAndClose();
                    }
                };
            }
        }
        TitleBarArea.SizeChanged += (_, _) => { UpdateTitleBarLayout(); UpdateCaptionRegions(); };
        AppMenuButton.SizeChanged += (_, _) => UpdateCaptionRegions();
        PaletteButton.SizeChanged += (_, _) => UpdateCaptionRegions();
        DensityMenu.Attach(TitleBarArea, AppServices.Strings);
        DensityMenu.Attach(AppMenuButton, AppServices.Strings);
        DensityMenu.Attach(PaletteButton, AppServices.Strings);
        foreach (var navItem in Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<FrameworkElement>())
        {
            DensityMenu.Attach(navItem, AppServices.Strings);
        }
        DensityMenu.WireSubMenu(AppMenuFlyout, DensitySubMenu, AppServices.Strings);
        DensityPreference.ChangeRequested += OnDensityRequested;
        AppServices.Appearance = this;
        VisibilityChanged += (_, e) =>
        {
            AppServices.MainVisibilityChanged?.Invoke(e.Visible);
            if (e.Visible) StartUpdateCheck();
        };
        Apply(AppOptions.WithOverrides(_shell.State.Appearance));
        // Windows high contrast can change while the window is open: switch materials and caption colours with it.
        // (AccessibilitySettings.HighContrastChanged cannot be subscribed to in an unpackaged run; UISettings can.)
        try { _uiSettings.ColorValuesChanged += (_, _) => AppServices.Ui.Post(() => Apply(_prefs)); }
        catch (System.Runtime.InteropServices.COMException) { }
        _lifecycle = new WindowLifecycleSubclass(_hwnd, subclassId: 100);
        _lifecycle.ActivateChanged += (active, otherHwnd) => FlyoutWindowTeardown.RunSafe("main-wm-activate", () =>
        {
            if (active || _closed) return;
            var fg = otherHwnd != IntPtr.Zero ? otherHwnd : FlyoutWindowTeardown.GetForegroundNative();
            if (!FlyoutWindowTeardown.IsOwnedPopup(fg, _hwnd) && fg != _hwnd)
            {
                DismissMainTransientPopups(dismissTrayFlyouts: false, FlyoutDismissReason.Deactivated);
            }
        });
        _lifecycle.SystemLifecycleEvent += reason => FlyoutWindowTeardown.RunSafe("main-sys-event", () =>
        {
            if (!_closed)
            {
                DismissMainTransientPopups(dismissTrayFlyouts: true, reason);
            }
        });
        AppWindow.Closing += (_, e) =>
        {
            if (ShouldHideOnClose())
            {
                e.Cancel = true;
                AppServices.Ui.Post(HideToTray);
            }
        };
        AddShortcuts();
        Root.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(OnRootPointerPressedForNonModal), handledEventsToo: true);
        Closed += (_, _) =>
        {
            _closed = true;
            DismissAll();
            AppServices.Dialogs.NonModalHost = null;
            AppServices.Dialogs.Root = null;
            DismissMainTransientPopups(dismissTrayFlyouts: false, FlyoutDismissReason.WindowClosing);
            FlyoutWindowTeardown.ClearBackdropAndShadow(this, _hwnd);
            _lifecycle?.Dispose();
            _lifecycle = null;
            DensityPreference.ChangeRequested -= OnDensityRequested;
            // A removal of app access still waiting out its undo time is sent now, so it is never lost.
            try { Task.Run(_shell.FlushAsync).Wait(TimeSpan.FromSeconds(3)); }
            catch (AggregateException) { }
            _updateCts.Cancel();
            _shell.Dispose();
        };
        AppWindow.Resize(new Windows.Graphics.SizeInt32(
            AppOptions.WindowWidth ?? 1100,
            AppOptions.WindowHeight ?? 760));
        if (AppOptions.OffScreen)
            AppWindow.Move(new Windows.Graphics.PointInt32(-3000, 100));
        if (AppOptions.ShotDir is { Length: > 0 } shotDir) StartShotWatcher(shotDir);
        _shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.ShowFirstRun)) ApplyFirstRun();
        };
    }

    /// <summary>
    /// After the window was first shown, waits a few seconds, then asks the Store for an update off the UI thread. Once per session,
    /// and a no-op outside a packaged install (see UpdateNudgeGate).
    /// </summary>
    private void StartUpdateCheck()
    {
        if (_updateStarted || _shell.ShowFirstRun) return;
        _updateStarted = true;
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(8), _updateCts.Token).ConfigureAwait(false);
                var version = await AppServices.UpdateNudge.CheckAsync(_updateCts.Token).ConfigureAwait(false);
                if (version is null) return;
                AppServices.Ui.Post(() =>
                {
                    _updateVersion = version;
                    UpdateBar.IsOpen = true;
                });
            }
            catch (OperationCanceledException)
            {
            }
        }).Observe("app.update_check");
    }

    private void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        StoreUpdateSource.OpenStorePage();
        UpdateBar.IsOpen = false;
    }

    /// <summary>Closing the bar (the X or Update) keeps this version quiet; a newer version shows again.</summary>
    private void OnUpdateBarClosed(Microsoft.UI.Xaml.Controls.InfoBar sender, Microsoft.UI.Xaml.Controls.InfoBarClosedEventArgs args)
    {
        if (_updateVersion is not { } version) return;
        _updateVersion = null;
        Task.Run(() => AppServices.UpdateNudge.Dismiss(version)).Observe("app.update_dismiss");
    }

    /// <summary>Makes the caption buttons match the app theme (and follow it when it changes).</summary>
    private void ApplyTitleBarColours()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var tb = AppWindow.TitleBar;
        if (_access.HighContrast)
        {
            // High contrast: leave the caption buttons to the system colours.
            tb.ButtonBackgroundColor = null;
            tb.ButtonInactiveBackgroundColor = null;
            tb.ButtonForegroundColor = null;
            tb.ButtonInactiveForegroundColor = null;
            tb.ButtonHoverBackgroundColor = null;
            tb.ButtonHoverForegroundColor = null;
            tb.ButtonPressedBackgroundColor = null;
            tb.ButtonPressedForegroundColor = null;
            return;
        }
        var dark = Root.ActualTheme == ElementTheme.Dark;
        var fg = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        var hover = dark ? Windows.UI.Color.FromArgb(0x20, 255, 255, 255) : Windows.UI.Color.FromArgb(0x18, 0, 0, 0);
        var press = dark ? Windows.UI.Color.FromArgb(0x38, 255, 255, 255) : Windows.UI.Color.FromArgb(0x30, 0, 0, 0);
        var inactive = dark ? Windows.UI.Color.FromArgb(0xFF, 0x9A, 0x9A, 0x9A) : Windows.UI.Color.FromArgb(0xFF, 0x70, 0x70, 0x70);
        tb.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        tb.ButtonForegroundColor = fg;
        tb.ButtonInactiveForegroundColor = inactive;
        tb.ButtonHoverBackgroundColor = hover;
        tb.ButtonHoverForegroundColor = fg;
        tb.ButtonPressedBackgroundColor = press;
        tb.ButtonPressedForegroundColor = fg;
    }

    private void DismissMainTransientPopups(bool dismissTrayFlyouts, FlyoutDismissReason reason)
    {
        if (dismissTrayFlyouts)
        {
            FlyoutInstanceRegistry.Shared.DismissAll(reason);
        }

        if (Palette.IsOpen)
        {
            Palette.Close();
        }

        DismissTransientFlyouts();
        FlyoutWindowTeardown.DismissOpenLightDismissPopups(Content?.XamlRoot);
    }

    /// <summary>Applies theme, material, corners, density, text size and motion to the window. Called live from Settings.</summary>
    public void Apply(AppearancePrefs prefs)
    {
        _prefs = prefs;
        if (_closed || FlyoutWindowTeardown.IsBackdropSuspended(this)) return;
        Root.RequestedTheme = prefs.Theme switch
        {
            ThemeChoice.Light => ElementTheme.Light,
            ThemeChoice.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        // High contrast and the solid choice use a plain system background, never a see-through material.
        var plain = _access.HighContrast || prefs.Material == MaterialChoice.Solid;
        SystemBackdrop = plain ? null : prefs.Material == MaterialChoice.Acrylic
            ? new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop()
            : new Microsoft.UI.Xaml.Media.MicaBackdrop();
        Root.Background = plain ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"] : null;
        PaletteCard.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[plain ? "SolidBackgroundFillColorBaseBrush" : "AcrylicBackgroundFillColorDefaultBrush"];
        AppearanceMetrics.Instance.Set(prefs);
        DensityPreference.Set(prefs.Density);
        ContentFrame.FontSize = AppearanceMath.BodyFontSize(prefs.TextStep);
        ApplyTitleBarColours();
        DispatcherQueue?.TryEnqueue(UpdateCaptionRegions);
    }

    private void OnDensityRequested(object? sender, DensityChoice choice)
    {
        var updated = _shell.State.Appearance with
        {
            Density = choice,
            DensityVersion = AppearancePrefs.CurrentDensityVersion,
        };
        _shell.State.SaveAppearance(updated);
        Apply(AppOptions.WithOverrides(updated));
    }

    private void UpdateTitleBarLayout()
    {
        var width = Root.ActualWidth;
        if (width <= 0) return;
        UpdateNonModalLayout(width);

        // Compact the title bar search pill at narrow widths so it never collides with TitleText or caption buttons.
        PaletteShortcutBadge.Visibility = width >= 580 ? Visibility.Visible : Visibility.Collapsed;
        PaletteTriggerLabel.Visibility = width >= 440 ? Visibility.Visible : Visibility.Collapsed;
        PaletteTriggerLabel.MaxWidth = width < 580 ? 110 : 180;
        TitleText.Visibility = width >= 400 ? Visibility.Visible : Visibility.Collapsed;

        if (AppWindowTitleBar.IsCustomizationSupported() && Root.XamlRoot is { } xr)
        {
            var scale = Math.Max(1.0, xr.RasterizationScale);
            var leftDip = AppWindow.TitleBar.LeftInset / scale;
            var rightDip = AppWindow.TitleBar.RightInset / scale;
            var rtl = Root.FlowDirection == FlowDirection.RightToLeft;
            TitleLeadingInset.Width = new GridLength(rtl ? rightDip : leftDip);
            TitleTrailingInset.Width = new GridLength(rtl ? leftDip : rightDip);
        }
    }

    private void OnAppMenuFlyoutOpening(object? sender, object e)
    {
        UiDirection.ApplyToFlyout(sender as Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase);
    }

    private void OnPaletteContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is CommandPaletteItem item && args.ItemContainer is not null)
        {
            var label = item.HasShortcut ? $"{item.Title}, {item.Group}, {item.Shortcut}" : $"{item.Title}, {item.Group}";
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(args.ItemContainer, label);
        }
    }

    private bool ReducedMotion => AppearanceMath.ReducedMotion(_prefs.Motion, _uiSettings.AnimationsEnabled);

    /// <summary>The app-menu button and palette pill must stay clickable inside the draggable title strip.</summary>
    private void UpdateCaptionRegions()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported() || AppMenuButton.XamlRoot is null) return;
        var scale = AppMenuButton.XamlRoot.RasterizationScale;
        var rects = new List<Windows.Graphics.RectInt32>(2);
        foreach (var btn in new FrameworkElement[] { AppMenuButton, PaletteButton })
        {
            if (btn.ActualWidth <= 0 || btn.ActualHeight <= 0) continue;
            var p = btn.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
            rects.Add(new Windows.Graphics.RectInt32((int)(p.X * scale), (int)(p.Y * scale),
                (int)(btn.ActualWidth * scale), (int)(btn.ActualHeight * scale)));
        }

        if (rects.Count > 0)
        {
            Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(AppWindow.Id)
                .SetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Passthrough, rects.ToArray());
        }
    }

    /// <summary>Ctrl+1 to Ctrl+5 pick a page (including Devices), Ctrl+K opens Command Palette, Ctrl+comma opens Settings, F1 opens About.</summary>
    private void AddShortcuts()
    {
        void Add(Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers mods, string page)
        {
            var a = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = mods };
            a.Invoked += (_, e) => { e.Handled = true; if (!_shell.ShowFirstRun) { Palette.Close(); SelectPage(page); } };
            Root.KeyboardAccelerators.Add(a);
        }

        var ctrl = Windows.System.VirtualKeyModifiers.Control;
        foreach (var binding in ShellShortcuts.NavigationPages)
        {
            var key = (Windows.System.VirtualKey)((int)Windows.System.VirtualKey.Number0 + binding.Number);
            Add(key, ctrl, binding.PageTag);
        }

        Add((Windows.System.VirtualKey)188, ctrl, ShellShortcuts.SettingsPageTag); // comma
        Add(Windows.System.VirtualKey.F1, Windows.System.VirtualKeyModifiers.None, ShellShortcuts.AboutPageTag);

        void AddPalette(Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers mods)
        {
            var a = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = mods };
            a.Invoked += (_, e) =>
            {
                e.Handled = true;
                if (!_shell.ShowFirstRun) TogglePalette();
            };
            Root.KeyboardAccelerators.Add(a);
        }

        AddPalette(Windows.System.VirtualKey.K, ctrl);
        AddPalette(Windows.System.VirtualKey.P, ctrl | Windows.System.VirtualKeyModifiers.Shift);
    }

    private IReadOnlyList<CommandPaletteItem> BuildPaletteItems() =>
        CommandPaletteViewModel.BuildDefaultItems(
            AppServices.Strings,
            _shell.State,
            _shell.Host,
            tag => AppServices.Ui.Post(() => SelectPage(tag)),
            ShowShortcutsDialogAsync);

    private void TogglePalette()
    {
        FlyoutWindowTeardown.DismissOpenLightDismissPopups(Content?.XamlRoot);
        Palette.Toggle();
        if (Palette.IsOpen)
        {
            AppServices.Ui.Post(() => PaletteInput.Focus(FocusState.Programmatic));
        }
    }

    private void OnMenuPalette(object sender, RoutedEventArgs e)
    {
        if (!_shell.ShowFirstRun) TogglePalette();
    }

    private void OnPaletteScrimPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => Palette.Close();

    private void OnPaletteCardPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => e.Handled = true;

    private async void OnPaletteKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Escape:
                e.Handled = true;
                Palette.Close();
                break;
            case Windows.System.VirtualKey.Down:
                e.Handled = true;
                Palette.MoveSelection(1);
                break;
            case Windows.System.VirtualKey.Up:
                e.Handled = true;
                Palette.MoveSelection(-1);
                break;
            case Windows.System.VirtualKey.Enter:
                e.Handled = true;
                await Palette.RunSelectedAsync();
                break;
        }
    }

    private async void OnPaletteItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CommandPaletteItem item)
        {
            await Palette.RunItemAsync(item);
        }
    }

    private void OnMenuPage(object sender, RoutedEventArgs e)
    {
        if (!_shell.ShowFirstRun && sender is FrameworkElement { Tag: string tag }) SelectPage(tag);
    }

    private async void OnMenuShortcuts(object sender, RoutedEventArgs e) => await ShowShortcutsDialogAsync();

    private Task ShowShortcutsDialogAsync() =>
        AppServices.Dialogs.ShowInfoAsync(AppServices.Strings.Get("Vm_ShortcutsTitle"), AppServices.Strings.Get("Vm_ShortcutsBody"), AppServices.Strings.Get("Vm_Close"));

    /// <summary>
    /// Check support: saves a picture of the window (or the open dialog) whenever a new take-NAME.txt appears in the folder.
    /// It only writes NAME.png there and never deletes or changes anything.
    /// </summary>
    private void StartShotWatcher(string dir)
    {
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(400);
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "take-*.txt"))
                {
                    if (!done.Add(f)) continue;
                    var name = Path.GetFileNameWithoutExtension(f)["take-".Length..];
                    var target0 = Path.Combine(dir, name + ".png");
                    if (File.Exists(target0)) continue; // never overwrite an existing file
                    FrameworkElement target = AppServices.Dialogs.Current ?? (FrameworkElement)Root;
                    FrameworkElement? preview = null;
                    if (name.StartsWith("cloudconfirm-", StringComparison.OrdinalIgnoreCase))
                    {
                        // The confirm dialog's own content, light or dark, in a frame laid over the window for the picture.
                        preview = AppServices.Dialogs.BuildCloudConfirmPreview(
                            new Portal.AiHost.Contracts.Control.CloudConfirmRequest { JobId = "demo", AppId = "Demo app", Backend = "cloud:runpod", EstimateUsd = 0.42, MaxCostUsd = 2 },
                            name.EndsWith("dark", StringComparison.OrdinalIgnoreCase) ? ElementTheme.Dark : ElementTheme.Light);
                        Grid.SetRowSpan(preview, 10);
                        Grid.SetColumnSpan(preview, 10);
                        Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(preview, 1000);
                        Root.Children.Add(preview);
                        await Task.Delay(500);
                        target = preview;
                    }

                    var rtb = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
                    await rtb.RenderAsync(target);
                    var pixels = await rtb.GetPixelsAsync();
                    using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                    var enc = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
                    enc.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                        (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(pixels));
                    await enc.FlushAsync();
                    var bytes = new byte[stream.Size];
                    stream.Seek(0);
                    await stream.ReadAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bytes), (uint)bytes.Length, Windows.Storage.Streams.InputStreamOptions.None);
                    await File.WriteAllBytesAsync(target0, bytes);
                    if (preview is not null) Root.Children.Remove(preview);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
            }
            timer.Start();
        };
        Closed += (_, _) => timer.Stop();
        timer.Start();
    }

    /// <summary>Connects to the host (starting it if needed) and shows the first page.</summary>
    public async Task StartAsync()
    {
        while (Root.XamlRoot is null) await Task.Delay(20);
        AppServices.Dialogs.Root = Root.XamlRoot;
        AppServices.Dialogs.NonModalHost = this;
        AppServices.FilePicker.WindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _shell.ApprovalPresenter = AppServices.Dialogs.ShowApprovalAsync;
        _shell.CloudConfirm.Presenter = AppServices.Dialogs.ShowCloudConfirmAsync;
        _shell.CloudConfirm.ConfirmFailed += reason => _ = AppServices.Dialogs.ShowInfoAsync(
            AppServices.Strings.Get("Vm_CloudConfirmFailedTitle"), AppServices.Strings.Format("Vm_CloudConfirmFailedBody", reason), AppServices.Strings.Get("Vm_Close"));
        _shell.CloudConfirm.ConfirmUncertain += () => _ = AppServices.Dialogs.ShowInfoAsync(
            AppServices.Strings.Get("Vm_CloudConfirmUncertainTitle"), AppServices.Strings.Get("Vm_CloudConfirmUncertainBody"), AppServices.Strings.Get("Vm_Close"));
        _ = _shell.CloudConfirm.PumpAsync();
        _shell.ClientLink.FallbackPromptRequested += () => ClientFlows.ShowFallbackPromptAsync().Observe("app.fallback_prompt");
#if DEBUG
        if (AppOptions.FallbackPrompt && AppServices.Host is FakeHostControl fake)
        {
            fake.ClientMode = true;
            fake.SavedPairing = true;
            fake.ClientLinkState = "unreachable";
            fake.FallbackPromptPending = true;
        }
#endif
        Nav.SelectedItem = Nav.MenuItems[0];
        AppServices.NavigateTo = SelectPage;
        try
        {
            await _shell.InitializeAsync();
#if DEBUG
            if (AppOptions.FallbackPrompt)
            {
                await _shell.ClientLink.RefreshAsync();
            }

            if (AppOptions.CloudConfirmDemo && AppServices.Host is FakeHostControl demo)
            {
                demo.RaiseCloudConfirm("demo-job", 0.42);
            }
#endif
        }
        finally
        {
            _initializing = false;
        }
        AppServices.Ui.Post(ApplyFirstRun);
        AppServices.Ui.Post(() => OpenStartPage());
        AppServices.Ui.Post(() =>
        {
            if (!_shell.PairOnStart || _shell.ShowFirstRun) return;
            _shell.PairOnStart = false;
            ClientFlows.PairHomePcAsync().Observe("app.pair_home_pc");
        });
        await _shell.PumpApprovalsAsync();
    }

    internal void ShowPageForCheck(string tag) => SelectPage(tag);

    /// <summary>Menus and dialogs the contrast check opens: each entry opens one and returns how to close it.</summary>
    internal IEnumerable<(string Name, Func<Action> Open)> PopupsForCheck()
    {
        yield return ("app-menu", () => { AppMenuFlyout.ShowAt(AppMenuButton); return AppMenuFlyout.Hide; });
        yield return ("palette", () => { if (!Palette.IsOpen) TogglePalette(); return () => Palette.Close(); });
        yield return ("shortcuts", () => { _ = ShowShortcutsDialogAsync(); return DismissTransientFlyouts; });
        yield return ("confirm-dialog", () => { _ = AppServices.Dialogs.ConfirmAsync(AppServices.Strings.Get("Vm_ShortcutsTitle"), AppServices.Strings.Get("Vm_ShortcutsBody"), AppServices.Strings.Get("Vm_Close"), AppServices.Strings.Get("Vm_Cancel")); return CloseDialogs; });
    }

    /// <summary>In-window overlays (command palette or info flyout) that do not live in the popup layer.</summary>
    internal FrameworkElement? OverlayForCheck =>
        Palette.IsOpen ? PaletteCard : InfoFlyoutHost.Visibility == Visibility.Visible ? InfoFlyoutHost : null;

    private void CloseDialogs()
    {
        if (Root.XamlRoot is null) return;
        foreach (var popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot))
        {
            if (popup.Child is ContentDialog dialog) dialog.Hide();
        }
    }

    private void SelectPage(string fullTag)
    {
        var (tag, section) = PageArgs.Split(fullTag);
        AppServices.PendingSettingsSection = tag == "settings" ? section : null;
        AppServices.PendingModelsCategory = tag == "models" ? section : null;
        var item = Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);
        if (item is not null) Nav.SelectedItem = item;
        else
        {
            Nav.SelectedItem = null; // pages outside the menu (What's new) leave no menu row selected
            Navigate(tag);
        }

        // Already on Settings: the page does not reload, so ask it to scroll to the section.
        if (ContentFrame.Content is SettingsPage settings) settings.ShowPendingSection();

        // Already on Models: the page does not reload, so filter it now.
        if (tag == "models" && AppServices.PendingModelsCategory is { } pendingCat && ContentFrame.Content is ModelsPage models)
        {
            models.ViewModel.ApplyCategoryLink(pendingCat);
            AppServices.PendingModelsCategory = null;
        }
    }

    private void OpenStartPage()
    {
        if (_shell.ShowFirstRun) return;
        var tag = AppOptions.StartPage;
        if (tag is null)
        {
            // One screen at launch: What's new opens once after an update, never together with the welcome.
            if (_shell.State.LastSeenVersion == Links.WhatsNewVersion) return;
            _shell.State.MarkVersionSeen(Links.WhatsNewVersion);
            tag = "whatsnew";
        }
        SelectPage(tag);
    }

    private void ApplyFirstRun()
    {
        if (_closed || _allowClose) return;
        if (_shell.ShowFirstRun && !_firstRunShown)
        {
            // The welcome is its own window; the main window stays out of sight until it closes.
            _firstRunShown = true;
            HideForWelcome();
            var welcome = new WelcomeWindow();
            AppServices.WelcomeWindowOpened?.Invoke(welcome);
            WindowShow.Open(welcome);
        }
        else if (!_shell.ShowFirstRun && _firstRunShown)
        {
            _firstRunShown = false;
            _shell.State.MarkVersionSeen(Links.WhatsNewVersion);
            Nav.SelectedItem = Nav.MenuItems[0];
            ContentFrame.Navigate(typeof(HomePage));
            ShowAgain();
        }
        else if (!_shell.ShowFirstRun)
        {
            ShowAgain();
        }
    }

    private bool _hidden;

    /// <summary>True while the main window is hidden in the tray (or hidden for welcome).</summary>
    public bool IsHiddenToTray => _hidden && !_closed;

    private bool ShouldHideOnClose() => !_allowClose && !_closed && (_shell.Connected || _shell.Starting || _initializing);

    /// <summary>Hides the main window to the tray while keeping the host and tray icon alive.</summary>
    public void HideToTray()
    {
        if (_closed || _hidden) return;
        AppServices.Dialogs.Current?.Hide();
        HideWindowCore(clearBackdrop: false);
    }

    /// <summary>Hides the main window while the welcome is open (also used at launch on a new install, so it never flashes).</summary>
    public void HideForWelcome() => HideWindowCore(clearBackdrop: true);

    private void HideWindowCore(bool clearBackdrop)
    {
        _hidden = true;
        DismissMainTransientPopups(dismissTrayFlyouts: false, FlyoutDismissReason.ProgrammaticHide);
        FlyoutWindowTeardown.SafeHide(this, _hwnd, clearBackdrop: clearBackdrop);
    }

    /// <summary>Shows and restores the main window from the tray or minimized state.</summary>
    public void ShowFromTray(bool activate = true)
    {
        if (_closed) return;
        if (_hidden)
        {
            _hidden = false;
            FlyoutWindowTeardown.PrepareShow(this, _hwnd);
            Apply(_prefs);
        }

        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        var shouldActivate = activate && !AppOptions.NoActivate;
        FlyoutWindowTeardown.RestoreAndShow(_hwnd, shouldActivate);
        if (!shouldActivate)
        {
            AppWindow.Show(false);
        }
        else
        {
            AppWindow.Show();
            Activate();
            _ = FlyoutWindowTeardown.TryForceForeground(_hwnd);
        }
    }

    /// <summary>Permits closing (bypasses close-to-tray) and closes the window cleanly for full app exit.</summary>
    public void AllowCloseAndClose()
    {
        if (_closed) return;
        _allowClose = true;
        AppServices.Dialogs.Current?.Hide();
        DismissAll();
        if (_hidden)
        {
            FlyoutWindowTeardown.PrepareShow(this, _hwnd);
        }
        try { SystemBackdrop = null; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        if (!FlyoutWindowTeardown.PostCloseNative(_hwnd))
        {
            Close();
        }
    }

    private void ShowAgain()
    {
        if (!_hidden) return;
        ShowFromTray(activate: !AppOptions.NoActivate);
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_shell.ShowFirstRun) return;
        if (args.SelectedItem is not NavigationViewItem item) return;
        Navigate((string)item.Tag);
    }

    /// <summary>Opens a page by name: home, models, apps, tryit, settings, about or whatsnew.</summary>
    public void Navigate(string tag)
    {
        var page = tag switch
        {
            "models" => typeof(ModelsPage),
            "apps" => typeof(AppsPage),
            "homelab" => typeof(HomeLabPage),
            "suiteapps" => typeof(SuiteAppsPage),
            "devices" => typeof(DevicesPage),
            "tryit" => typeof(TryItPage),
            "settings" => typeof(SettingsPage),
            "about" => typeof(AboutPage),
            "whatsnew" => typeof(WhatsNewPage),
            _ => typeof(HomePage),
        };
        if (ContentFrame.CurrentSourcePageType == page) return;
        DismissTransientFlyouts();
        FlyoutWindowTeardown.DismissOpenLightDismissPopups(Content?.XamlRoot);
        // Slides are skipped when Windows animations are off or the user chose reduced motion.
        Microsoft.UI.Xaml.Media.Animation.NavigationTransitionInfo info = ReducedMotion
            ? new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo()
            : new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo();
        ContentFrame.Navigate(page, null, info);
    }
}
