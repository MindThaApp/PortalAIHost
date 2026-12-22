using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using Xunit;

namespace PortalAIHost.Flyout.Tests;

public sealed class FlyoutAuditTests
{
    private const string UiSmokeLockName = @"Global\PortalMarathonUiSmokeLock";
    private static readonly TimeSpan PerTestTimeout = TimeSpan.FromSeconds(60);

    private const uint WmClose = 0x0010;
    private const uint WmActivate = 0x0006;
    private const uint WmKeyDown = 0x0100;
    private const uint WmWtsSessionChange = 0x02B1;
    private const int WaInactive = 0;
    private const int WaActive = 1;
    private const int VkEscape = 0x1B;
    private const int WtsSessionLock = 0x7;

    [Fact]
    public void TrayPopup_InsideClickPreserved_OutsideActivationDismisses_ZeroGhostWindows()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            using var sandbox = new AppSandbox(exe);
            using var proc = LaunchApp(sandbox.ExePath, sandbox.StateDir, "--fake=loaded", "--tray-popup=400,400");
            using var watchdog = StartWatchdog(proc, PerTestTimeout);
            using var outsideWindow = new OutsideActivatorWindow("PortalAIHostFlyoutOutsideActivator");

            try
            {
                var popupHwnd = WaitForVisibleWindow(proc, requireInteractiveButton: true, TimeSpan.FromSeconds(20));
                Assert.NotEqual(IntPtr.Zero, popupHwnd);

                // Click/invoke TrayUnloadBtn inside the flyout -> flyout must stay open and transition to TrayLoadBtn.
                var rootEl = AutomationElement.FromHandle(popupHwnd);
                var unloadBtn = WaitForChildByAutomationId(rootEl, "TrayUnloadBtn", TimeSpan.FromSeconds(6));
                Assert.NotNull(unloadBtn);
                InvokeElement(unloadBtn!);
                Thread.Sleep(350);
                Assert.True(IsWindowVisible(popupHwnd), "TrayPopupWindow closed on inside control click.");

                var loadBtn = WaitForChildByAutomationId(rootEl, "TrayLoadBtn", TimeSpan.FromSeconds(5));
                Assert.NotNull(loadBtn);
                Assert.True(IsWindowVisible(popupHwnd), "TrayPopupWindow closed after inside state transition.");

                // Activate another window -> TrayPopupWindow must light-dismiss and leave zero visible top-level HWNDs.
                var outsideHwnd = outsideWindow.ShowAndGetHandle();
                Assert.NotEqual(IntPtr.Zero, outsideHwnd);
                ForceActivate(outsideHwnd);
                if (GetForegroundWindow() != outsideHwnd)
                {
                    // When the host workstation is locked (LogonUI active), Windows blocks SetForegroundWindow;
                    // deliver the equivalent Win32 WM_ACTIVATE activation/deactivation transition directly to the HWND.
                    PostMessageW(popupHwnd, WmActivate, new IntPtr(WaActive), IntPtr.Zero);
                    Thread.Sleep(50);
                    PostMessageW(popupHwnd, WmActivate, new IntPtr(WaInactive), outsideHwnd);
                }

                var remaining = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                Assert.Empty(remaining);
                Assert.Empty(FindUiaTopLevelWindows(proc.Id));
            }
            finally
            {
                outsideWindow.Dispose();
                StopProcessCleanly(proc);
            }
        });
    }

    [Fact]
    public void TrayPopup_InsideClickPreserved_EscapeDismisses_ZeroGhostWindows()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            using var sandbox = new AppSandbox(exe);
            using var proc = LaunchApp(sandbox.ExePath, sandbox.StateDir, "--fake=loaded", "--tray-popup=400,400");
            using var watchdog = StartWatchdog(proc, PerTestTimeout);

            try
            {
                var popupHwnd = WaitForVisibleWindow(proc, requireInteractiveButton: true, TimeSpan.FromSeconds(20));
                Assert.NotEqual(IntPtr.Zero, popupHwnd);

                var rootEl = AutomationElement.FromHandle(popupHwnd);
                var unloadBtn = WaitForChildByAutomationId(rootEl, "TrayUnloadBtn", TimeSpan.FromSeconds(6));
                Assert.NotNull(unloadBtn);
                InvokeElement(unloadBtn!);
                Thread.Sleep(300);
                Assert.True(IsWindowVisible(popupHwnd), "TrayPopupWindow closed on inside control click.");

                ForceActivate(popupHwnd);
                Thread.Sleep(100);
                if (GetForegroundWindow() == popupHwnd)
                {
                    SendEscapeKey();
                }
                else
                {
                    PostMessageW(popupHwnd, WmKeyDown, new IntPtr(VkEscape), IntPtr.Zero);
                }

                var remaining = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                Assert.Empty(remaining);
                Assert.Empty(FindUiaTopLevelWindows(proc.Id));
            }
            finally
            {
                StopProcessCleanly(proc);
            }
        });
    }

    [Fact]
    public void TrayPopup_SecondTrayClick_TogglesClosed_ZeroGhostWindows()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            using var sandbox = new AppSandbox(exe);
            using var proc = LaunchApp(sandbox.ExePath, sandbox.StateDir, "--fake=loaded", "--tray-popup=400,400");
            using var watchdog = StartWatchdog(proc, PerTestTimeout);

            try
            {
                var popupHwnd = WaitForVisibleWindow(proc, requireInteractiveButton: true, TimeSpan.FromSeconds(20));
                Assert.NotEqual(IntPtr.Zero, popupHwnd);

                // Second tray click launches with the same --state-dir and --tray-popup -> redirects to toggle closed.
                using var secondClick = LaunchApp(sandbox.ExePath, sandbox.StateDir, "--fake=loaded", "--tray-popup=400,400");
                Assert.True(secondClick.WaitForExit(10_000), "Second tray click redirect process did not exit promptly.");

                var remaining = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                Assert.Empty(remaining);
                Assert.Empty(FindUiaTopLevelWindows(proc.Id));
            }
            finally
            {
                StopProcessCleanly(proc);
            }
        });
    }

    [Fact]
    public void TrayPopup_SessionLock_DismissesWithZeroGhostWindows()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            using var sandbox = new AppSandbox(exe);
            using var proc = LaunchApp(sandbox.ExePath, sandbox.StateDir, "--fake=loaded", "--tray-popup=400,400");
            using var watchdog = StartWatchdog(proc, PerTestTimeout);

            try
            {
                var popupHwnd = WaitForVisibleWindow(proc, requireInteractiveButton: true, TimeSpan.FromSeconds(20));
                Assert.NotEqual(IntPtr.Zero, popupHwnd);

                PostMessageW(popupHwnd, WmWtsSessionChange, new IntPtr(WtsSessionLock), IntPtr.Zero);

                var remaining = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                Assert.Empty(remaining);
                Assert.Empty(FindUiaTopLevelWindows(proc.Id));
            }
            finally
            {
                StopProcessCleanly(proc);
            }
        });
    }

    [Fact]
    public void MainWindow_Close_LeavesZeroGhostWindows()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            using var sandbox = new AppSandbox(exe);
            using var proc = LaunchApp(sandbox.ExePath, sandbox.StateDir, "--offscreen", "--skip-first-run", "--fake=loaded");
            using var watchdog = StartWatchdog(proc, PerTestTimeout);

            try
            {
                var mainHwnd = WaitForVisibleWindow(proc, requireInteractiveButton: true, TimeSpan.FromSeconds(20));
                Assert.NotEqual(IntPtr.Zero, mainHwnd);

                Thread.Sleep(400);
                var windows = GetVisibleTopLevelWindows(proc.Id);
                Assert.NotEmpty(windows);

                foreach (var (hwnd, _) in windows)
                {
                    PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                }

                var remaining = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(8));
                Assert.Empty(remaining);
                Assert.Empty(FindUiaTopLevelWindows(proc.Id));
            }
            finally
            {
                StopProcessCleanly(proc);
            }
        });
    }

    [Fact]
    public void MainWindow_Narrow_Dark_DeDe_RuRu_ZeroClippedOrUnnamedControls()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            var cases = new (string Lang, int Width, string ExpectedSettingsCard)[]
            {
                ("de-DE", 460, "KI auf diesem PC"),
                ("ru-RU", 600, "ИИ на этом ПК"),
            };

            foreach (var (lang, width, expectedSettingsCard) in cases)
            {
                using var sandbox = new AppSandbox(exe);
                using var proc = LaunchApp(
                    sandbox.ExePath,
                    sandbox.StateDir,
                    "--offscreen",
                    "--skip-first-run",
                    "--no-activate",
                    "--fake=loaded",
                    "--theme=dark",
                    "--text-scale=1.5",
                    $"--lang={lang}",
                    $"--width={width}",
                    "--height=760",
                    "--page=settings");
                using var watchdog = StartWatchdog(proc, TimeSpan.FromSeconds(60));

                try
                {
                    var mainHwnd = WaitForVisibleWindow(proc, requireInteractiveButton: true, TimeSpan.FromSeconds(20));
                    Assert.NotEqual(IntPtr.Zero, mainHwnd);

                    var rootEl = AutomationElement.FromHandle(mainHwnd);
                    var card = WaitForNamedElement(rootEl, expectedSettingsCard, TimeSpan.FromSeconds(10));
                    Assert.NotNull(card);

                    var (unnamedSettings, clippedSettings) = AuditInteractiveNamesAndBounds(rootEl);
                    Assert.True(unnamedSettings.Count == 0, $"{lang} {width}px page=settings unnamed: {string.Join(", ", unnamedSettings)}");
                    Assert.True(clippedSettings.Count == 0, $"{lang} {width}px page=settings clipped: {string.Join(", ", clippedSettings)}");

                    foreach (var page in new[] { "models", "apps", "devices", "tryit", "home" })
                    {
                        using var nav = LaunchApp(sandbox.ExePath, sandbox.StateDir, "--no-activate", $"--page={page}");
                        Assert.True(nav.WaitForExit(10_000), $"Page redirect --page={page} did not exit promptly.");
                        Thread.Sleep(400);

                        var (unnamed, clipped) = AuditInteractiveNamesAndBounds(rootEl);
                        Assert.True(unnamed.Count == 0, $"{lang} {width}px page={page} unnamed: {string.Join(", ", unnamed)}");
                        Assert.True(clipped.Count == 0, $"{lang} {width}px page={page} clipped: {string.Join(", ", clipped)}");
                    }
                }
                finally
                {
                    StopProcessCleanly(proc);
                    _ = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                }
            }
        });
    }

    [Fact]
    public void MainWindow_And_TrayPopup_ArabicRtl_MirrorsLayout_ZeroGhostWindows()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();

            // 1. Verify MainWindow mirrors in ar-SA (AppMenuButton moves to the right half of the title bar).
            using (var sandbox = new AppSandbox(exe))
            using (var proc = LaunchApp(
                sandbox.ExePath,
                sandbox.StateDir,
                "--offscreen",
                "--skip-first-run",
                "--no-activate",
                "--fake=loaded",
                "--lang=ar-SA",
                "--width=800",
                "--height=760",
                "--page=settings"))
            using (var watchdog = StartWatchdog(proc, TimeSpan.FromSeconds(60)))
            {
                try
                {
                    var mainHwnd = WaitForVisibleWindow(proc, requireInteractiveButton: true, TimeSpan.FromSeconds(20));
                    Assert.NotEqual(IntPtr.Zero, mainHwnd);

                    var rootEl = AutomationElement.FromHandle(mainHwnd);
                    Assert.NotNull(WaitForNamedElement(rootEl, "الذكاء الاصطناعي على هذا الكمبيوتر", TimeSpan.FromSeconds(10)));

                    var menuBtn = WaitForChildByAutomationId(rootEl, "AppMenuButton", TimeSpan.FromSeconds(6));
                    Assert.NotNull(menuBtn);
                    var winRect = rootEl.Current.BoundingRectangle;
                    var menuRect = menuBtn!.Current.BoundingRectangle;
                    Assert.False(menuRect.IsEmpty);
                    Assert.True(
                        menuRect.Left + menuRect.Width / 2.0 > winRect.Left + winRect.Width / 2.0,
                        $"Expected AppMenuButton on right half in ar-SA RTL (menu={menuRect}, win={winRect}).");

                    var (unnamed, clipped) = AuditInteractiveNamesAndBounds(rootEl);
                    Assert.True(unnamed.Count == 0, $"ar-SA MainWindow unnamed controls: {string.Join(", ", unnamed)}");
                    Assert.True(clipped.Count == 0, $"ar-SA MainWindow clipped controls: {string.Join(", ", clipped)}");
                }
                finally
                {
                    StopProcessCleanly(proc);
                    _ = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                }
            }

            // 2. Verify TrayPopupWindow mirrors in ar-SA and leaves zero ghost windows on close.
            using (var traySandbox = new AppSandbox(exe))
            using (var trayProc = LaunchApp(
                traySandbox.ExePath,
                traySandbox.StateDir,
                "--fake=loaded",
                "--no-activate",
                "--lang=ar-SA",
                "--tray-popup=400,400"))
            using (var trayWatchdog = StartWatchdog(trayProc, TimeSpan.FromSeconds(60)))
            {
                try
                {
                    var popupHwnd = WaitForVisibleWindow(trayProc, requireInteractiveButton: true, TimeSpan.FromSeconds(20));
                    Assert.NotEqual(IntPtr.Zero, popupHwnd);
                    Thread.Sleep(350);

                    var rootEl = AutomationElement.FromHandle(popupHwnd);
                    var openBtn = WaitForChildByAutomationId(rootEl, "TrayOpenBtn", TimeSpan.FromSeconds(6));
                    var unloadBtn = WaitForChildByAutomationId(rootEl, "TrayUnloadBtn", TimeSpan.FromSeconds(6));
                    Assert.NotNull(openBtn);
                    Assert.NotNull(unloadBtn);

                    var openRect = openBtn!.Current.BoundingRectangle;
                    var unloadRect = unloadBtn!.Current.BoundingRectangle;
                    Assert.True(
                        openRect.Left > unloadRect.Left,
                        $"Expected TrayOpenBtn to sit to the right of TrayUnloadBtn in ar-SA RTL (open={openRect}, unload={unloadRect}).");

                    var (unnamed, clipped) = AuditInteractiveNamesAndBounds(rootEl);
                    Assert.True(unnamed.Count == 0, $"ar-SA TrayPopup unnamed controls: {string.Join(", ", unnamed)}");
                    Assert.True(clipped.Count == 0, $"ar-SA TrayPopup clipped controls: {string.Join(", ", clipped)}");

                    PostMessageW(popupHwnd, WmKeyDown, new IntPtr(VkEscape), IntPtr.Zero);
                    Assert.Empty(WaitForZeroVisibleTopLevelWindows(trayProc.Id, TimeSpan.FromSeconds(5)));
                    Assert.Empty(FindUiaTopLevelWindows(trayProc.Id));
                }
                finally
                {
                    StopProcessCleanly(trayProc);
                }
            }
        });
    }

    private static AutomationElement? WaitForNamedElement(AutomationElement root, string name, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var found = root.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, name));
                if (found is not null)
                {
                    return found;
                }
            }
            catch
            {
            }

            Thread.Sleep(100);
        }

        return null;
    }

    private static (List<string> Unnamed, List<string> Clipped) AuditInteractiveNamesAndBounds(AutomationElement root)
    {
        var unnamed = new List<string>();
        var clipped = new List<string>();
        var winRect = root.Current.BoundingRectangle;
        if (winRect.IsEmpty || double.IsInfinity(winRect.Width) || winRect.Width <= 0)
        {
            return (unnamed, clipped);
        }

        var interactive = new HashSet<ControlType>
        {
            ControlType.Button,
            ControlType.CheckBox,
            ControlType.ComboBox,
            ControlType.Edit,
            ControlType.Hyperlink,
            ControlType.Slider,
            ControlType.MenuItem,
        };

        var all = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
        for (var i = 0; i < all.Count; i++)
        {
            try
            {
                var el = all[i];
                var ct = el.Current.ControlType;
                if (!interactive.Contains(ct) || el.Current.IsOffscreen)
                {
                    continue;
                }

                var rect = el.Current.BoundingRectangle;
                if (rect.IsEmpty || double.IsInfinity(rect.Width) || rect.Width <= 0 || rect.Height <= 0)
                {
                    continue;
                }

                var name = el.Current.Name;
                if (string.IsNullOrWhiteSpace(name))
                {
                    unnamed.Add($"{ct.ProgrammaticName}(id='{el.Current.AutomationId}')");
                }

                // Check visible controls sitting vertically inside the window viewport do not overflow horizontally.
                if (rect.Top >= winRect.Top - 2 && rect.Bottom <= winRect.Bottom + 2
                    && (rect.Left < winRect.Left - 4 || rect.Right > winRect.Right + 4))
                {
                    clipped.Add($"{ct.ProgrammaticName}('{name}', id='{el.Current.AutomationId}', rect={rect}, win={winRect})");
                }
            }
            catch
            {
            }
        }

        return (unnamed, clipped);
    }

    private static IDisposable StartWatchdog(Process proc, TimeSpan timeout) =>
        new Timer(_ => StopProcessCleanly(proc), null, timeout, Timeout.InfiniteTimeSpan);

    private sealed class OutsideActivatorWindow : IDisposable
    {
        private readonly string _title;
        private readonly ManualResetEventSlim _ready = new(false);
        private Thread? _thread;
        private Dispatcher? _dispatcher;
        private Window? _window;
        private IntPtr _hwnd;
        private bool _disposed;

        public OutsideActivatorWindow(string title) => _title = title;

        public IntPtr ShowAndGetHandle()
        {
            _thread = new Thread(() =>
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                _window = new Window
                {
                    Title = _title,
                    Width = 200,
                    Height = 120,
                    Left = -3200,
                    Top = 100,
                    ShowActivated = true,
                };
                _window.Show();
                _hwnd = new WindowInteropHelper(_window).Handle;
                _ready.Set();
                Dispatcher.Run();
            });
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.IsBackground = true;
            _thread.Start();
            _ready.Wait(TimeSpan.FromSeconds(5));
            return _hwnd;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                _dispatcher?.BeginInvoke(() =>
                {
                    try
                    {
                        _window?.Close();
                    }
                    catch
                    {
                    }

                    Dispatcher.ExitAllFrames();
                });
                _thread?.Join(2000);
            }
            catch
            {
            }

            _ready.Dispose();
        }
    }

    private static void RunIfOwnerAway(Action body)
    {
        Assert.SkipUnless(OwnerAwayFlagExists(), "Live UI test requires docs/owner-away.flag (opens windows; run only in the isolated test session).");

        using var mutex = new Mutex(false, UiSmokeLockName);
        var acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromMinutes(10));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                throw new TimeoutException($"Timed out waiting for {UiSmokeLockName}.");
            }

            body();
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    mutex.ReleaseMutex();
                }
                catch
                {
                }
            }
        }
    }

    private static bool OwnerAwayFlagExists()
    {
        var flag = Environment.GetEnvironmentVariable("PORTAL_OWNER_AWAY_FLAG");
        if (!string.IsNullOrWhiteSpace(flag) && File.Exists(flag))
        {
            return true;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var docs = Path.Combine(dir.FullName, "docs");
            if (Directory.Exists(docs))
            {
                try
                {
                    if (Directory.EnumerateFiles(docs, "owner-away.flag", SearchOption.AllDirectories).Any())
                    {
                        return true;
                    }
                }
                catch
                {
                }
            }

            dir = dir.Parent;
        }

        return false;
    }

    private static string FindAppExe()
    {
        var overrideExe = Environment.GetEnvironmentVariable("PORTALAIHOST_APP_EXE");
        if (!string.IsNullOrWhiteSpace(overrideExe) && File.Exists(overrideExe))
        {
            return overrideExe;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var repoAppBin = Path.Combine(dir.FullName, "src", "PortalAIHost.App", "bin");
            if (Directory.Exists(repoAppBin))
            {
                // Debug build enables --fake, --state-dir, --offscreen, and --skip-first-run.
                var candidates = Directory
                    .EnumerateFiles(repoAppBin, "PortalAIHost.App.exe", SearchOption.AllDirectories)
                    .OrderByDescending(p => p.Contains("\\Debug\\", StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(File.GetLastWriteTimeUtc)
                    .ToList();
                if (candidates.Count > 0)
                {
                    return candidates[0];
                }
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Built PortalAIHost.App.exe not found under src/PortalAIHost.App/bin.");
    }

    private static Process LaunchApp(string exePath, string stateDir, params string[] extraArgs)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
        };
        psi.ArgumentList.Add($"--state-dir={stateDir}");
        foreach (var arg in extraArgs)
        {
            psi.ArgumentList.Add(arg);
        }

        return Process.Start(psi) ?? throw new InvalidOperationException("Failed to start PortalAIHost.App.exe");
    }

    private static void StopProcessCleanly(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                foreach (var (hwnd, _) in GetVisibleTopLevelWindows(proc.Id))
                {
                    PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                }

                if (!proc.WaitForExit(3000))
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
            }
        }
        catch
        {
        }
    }

    private static IntPtr WaitForVisibleWindow(Process proc, bool requireInteractiveButton, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
            {
                throw new InvalidOperationException($"PortalAIHost.App exited early with code {proc.ExitCode}.");
            }

            var windows = GetVisibleTopLevelWindows(proc.Id);
            foreach (var (hwnd, cls) in windows)
            {
                if (IsOsInputHelperClass(cls))
                {
                    continue;
                }

                if (!requireInteractiveButton)
                {
                    return hwnd;
                }

                try
                {
                    var el = AutomationElement.FromHandle(hwnd);
                    var btn = el.FindFirst(
                        TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    if (btn is not null)
                    {
                        return hwnd;
                    }
                }
                catch
                {
                }
            }

            Thread.Sleep(150);
        }

        return IntPtr.Zero;
    }

    private static AutomationElement? WaitForChildByAutomationId(AutomationElement root, string automationId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var found = root.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
                if (found is not null)
                {
                    return found;
                }
            }
            catch
            {
            }

            Thread.Sleep(100);
        }

        return null;
    }

    private static void InvokeElement(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var patObj) && patObj is InvokePattern invoke)
        {
            invoke.Invoke();
            return;
        }

        if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var togObj) && togObj is TogglePattern toggle)
        {
            toggle.Toggle();
            return;
        }

        throw new InvalidOperationException($"Element '{element.Current.AutomationId}' supports neither Invoke nor Toggle.");
    }

    private static List<string> WaitForZeroVisibleTopLevelWindows(int pid, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        List<string> last = [];
        while (DateTime.UtcNow < deadline)
        {
            last = GetVisibleTopLevelWindows(pid).Select(w => $"{w.ClassName} (0x{w.Hwnd:X})").ToList();
            if (last.Count == 0 && FindUiaTopLevelWindows(pid).Count == 0)
            {
                return [];
            }

            Thread.Sleep(100);
        }

        return last;
    }

    private static bool IsOsInputHelperClass(string cls) =>
        cls is "IME" or "MSCTFIME UI" or "UAC_InputIndicatorOverlayWnd" or "UAC Input Indicator"
        || cls.StartsWith("IME", StringComparison.OrdinalIgnoreCase)
        || cls.Contains("MSCTFIME", StringComparison.OrdinalIgnoreCase)
        || cls.Contains("Cicero", StringComparison.OrdinalIgnoreCase);

    private static List<(IntPtr Hwnd, string ClassName)> GetVisibleTopLevelWindows(int pid)
    {
        var list = new List<(IntPtr, string)>();
        _ = EnumWindows((hwnd, lParam) =>
        {
            _ = GetWindowThreadProcessId(hwnd, out var windowPid);
            if (windowPid == pid && IsWindowVisible(hwnd))
            {
                var sb = new StringBuilder(128);
                _ = GetClassNameW(hwnd, sb, sb.Capacity);
                var cls = sb.ToString();
                if (!IsOsInputHelperClass(cls))
                {
                    list.Add((hwnd, cls));
                }
            }

            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static List<string> FindUiaTopLevelWindows(int pid)
    {
        var found = AutomationElement.RootElement.FindAll(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ProcessIdProperty, pid));
        var list = new List<string>();
        for (var i = 0; i < found.Count; i++)
        {
            try
            {
                var el = found[i];
                var cls = el.Current.ClassName;
                if (IsOsInputHelperClass(cls))
                {
                    continue;
                }

                var hwnd = new IntPtr(el.Current.NativeWindowHandle);
                if (hwnd == IntPtr.Zero || IsWindowVisible(hwnd))
                {
                    list.Add($"{cls} (0x{hwnd:X})");
                }
            }
            catch
            {
            }
        }

        return list;
    }

    private static void ForceActivate(IntPtr hwnd)
    {
        _ = AllowSetForegroundWindow(unchecked((uint)-1));
        _ = BringWindowToTop(hwnd);
        _ = SetForegroundWindow(hwnd);
    }

    private static void SendEscapeKey()
    {
        var inputs = new INPUT[2];
        inputs[0] = new INPUT
        {
            type = 1,
            u = new InputUnion { ki = new KEYBDINPUT { wVk = 0x1B, dwFlags = 0 } },
        };
        inputs[1] = new INPUT
        {
            type = 1,
            u = new InputUnion { ki = new KEYBDINPUT { wVk = 0x1B, dwFlags = 2 } },
        };
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private sealed class AppSandbox : IDisposable
    {
        private readonly string _rootDir;

        public string ExePath { get; }

        public string StateDir { get; }

        public AppSandbox(string sourceExe)
        {
            _rootDir = Path.Combine(Path.GetTempPath(), "pah-flyout-audit-" + Guid.NewGuid().ToString("N"));
            var appDir = Path.Combine(_rootDir, "app");
            StateDir = Path.Combine(_rootDir, "state");
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(StateDir);

            var srcDir = Path.GetDirectoryName(sourceExe)!;
            CopyDirectory(srcDir, appDir);
            ExePath = Path.Combine(appDir, Path.GetFileName(sourceExe));

            File.WriteAllText(
                Path.Combine(StateDir, "app-state.json"),
                """{"FirstRunDone":true,"SendCrashReports":false}""");
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
            }

            foreach (var subDir in Directory.GetDirectories(source))
            {
                CopyDirectory(subDir, Path.Combine(destination, Path.GetFileName(subDir)));
            }
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_rootDir, recursive: true);
            }
            catch
            {
            }
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;

        [FieldOffset(0)]
        public KEYBDINPUT ki;

        [FieldOffset(0)]
        public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
}
