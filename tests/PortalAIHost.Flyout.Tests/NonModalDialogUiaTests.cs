using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Xunit;

namespace PortalAIHost.Flyout.Tests;

public sealed class NonModalDialogUiaTests
{
    private const string UiSmokeLockName = @"Global\PortalMarathonUiSmokeLock";
    private static readonly TimeSpan PerTestTimeout = TimeSpan.FromSeconds(120);
    private const uint WmClose = 0x0010;

    [Fact]
    public void All_Seven_Converted_Flows_Are_NonModal_Zero_ContentDialogs()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            var shotDir = Environment.GetEnvironmentVariable("PORTALAIHOST_VISUAL_QA_SHOT_DIR");
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                Directory.CreateDirectory(shotDir);
            }

            // 1-6: InfoFlyout (shortcuts), Pairing side pane, Tool create + token-once panel, Add backend + Pair peer side panes.
            using (var sandbox = new AppSandbox(exe))
            {
                var args = new List<string>
                {
                    "--offscreen",
                    "--skip-first-run",
                    "--no-activate",
                    "--fake=loaded",
                    "--width=1100",
                    "--height=760",
                    "--page=home",
                };
                if (!string.IsNullOrWhiteSpace(shotDir))
                {
                    args.Add($"--shot-dir={shotDir}");
                }

                using var proc = LaunchApp(sandbox.ExePath, sandbox.StateDir, [.. args]);
                using var watchdog = StartWatchdog(proc, PerTestTimeout);

                try
                {
                    var mainHwnd = WaitForVisibleWindow(proc, TimeSpan.FromSeconds(25));
                    Assert.NotEqual(IntPtr.Zero, mainHwnd);
                    var root = AutomationElement.FromHandle(mainHwnd);

                    // Flow 1: ShowInfoAsync -> light-dismiss selectable-text flyout (Keyboard shortcuts)
                    var menuBtn = WaitByAutomationId(root, "AppMenuButton", TimeSpan.FromSeconds(10));
                    Assert.NotNull(menuBtn);
                    Invoke(menuBtn!);

                    var shortcutsItem = WaitByNameAcrossProcess(proc.Id, "Keyboard shortcuts", TimeSpan.FromSeconds(8));
                    Assert.NotNull(shortcutsItem);
                    Invoke(shortcutsItem!);

                    var infoFlyout = WaitByAutomationId(root, "InfoFlyoutHost", TimeSpan.FromSeconds(8));
                    Assert.NotNull(infoFlyout);
                    AssertZeroContentDialogs(root, "ShowInfoAsync");

                    var infoBody = WaitByAutomationId(root, "InfoFlyoutBody", TimeSpan.FromSeconds(4));
                    Assert.NotNull(infoBody);
                    CaptureShotIfConfigured(shotDir, "01-info-shortcuts");

                    var infoClose = WaitByAutomationId(root, "InfoFlyoutCloseButton", TimeSpan.FromSeconds(4));
                    Assert.NotNull(infoClose);
                    Invoke(infoClose!);
                    Assert.True(WaitGoneByAutomationId(root, "InfoFlyoutHost", TimeSpan.FromSeconds(6)), "InfoFlyoutHost did not dismiss.");

                    // Flow 3: ShowPairingAsync -> non-modal side pane wizard (Settings > AI > Pair PC)
                    RedirectPage(sandbox.ExePath, sandbox.StateDir, "settings/ai/homepc");
                    var pairPcBtn = WaitByName(root, "Pair PC", TimeSpan.FromSeconds(10), allowOffscreen: true);
                    Assert.NotNull(pairPcBtn);
                    Invoke(pairPcBtn!);

                    var pairingPane = WaitByAutomationId(root, "PairingSidePane", TimeSpan.FromSeconds(8));
                    Assert.NotNull(pairingPane);
                    AssertZeroContentDialogs(root, "ShowPairingAsync");

                    var linkBox = WaitByAutomationId(root, "PairingLinkBox", TimeSpan.FromSeconds(4));
                    Assert.NotNull(linkBox);
                    SetValue(linkBox!, "portalai://pair?v=1&h=192.168.1.25&p=41890&c=ABC123&f=0123456789abcdef&n=Studio");
                    CaptureShotIfConfigured(shotDir, "03-pairing-sidepane");

                    // Verify non-modal: side pane primary advances to confirm step cleanly, then cancel closes.
                    var primaryBtn = WaitByAutomationId(root, "SidePanePrimaryButton", TimeSpan.FromSeconds(4));
                    Assert.NotNull(primaryBtn);
                    Invoke(primaryBtn!);
                    var deviceNameBox = WaitByAutomationId(root, "PairingDeviceNameBox", TimeSpan.FromSeconds(6));
                    Assert.NotNull(deviceNameBox);
                    AssertZeroContentDialogs(root, "ShowPairingAsync confirm step");

                    var cancelBtn = WaitByAutomationId(root, "SidePaneCancelButton", TimeSpan.FromSeconds(4));
                    Assert.NotNull(cancelBtn);
                    Invoke(cancelBtn!);
                    Assert.True(WaitGoneByAutomationId(root, "PairingSidePane", TimeSpan.FromSeconds(6)), "PairingSidePane did not close.");

                    // Flow 4 & 5: ShowCreateAsync + ShowTokenOnceAsync -> non-modal side panes
                    RedirectPage(sandbox.ExePath, sandbox.StateDir, "settings/tools");
                    var toolsToggle = WaitByAutomationId(root, "Anchor_enable", TimeSpan.FromSeconds(10));
                    Assert.NotNull(toolsToggle);
                    EnsureToggledOn(toolsToggle!);

                    var createBtn = WaitByAutomationId(root, "Anchor_create", TimeSpan.FromSeconds(8));
                    Assert.NotNull(createBtn);
                    WaitEnabled(createBtn!, TimeSpan.FromSeconds(6));
                    Invoke(createBtn!);

                    var createPane = WaitByAutomationId(root, "ToolCreateSidePane", TimeSpan.FromSeconds(8));
                    Assert.NotNull(createPane);
                    AssertZeroContentDialogs(root, "ShowCreateAsync");

                    var tokenNameBox = WaitByAutomationId(root, "ToolTokenNameBox", TimeSpan.FromSeconds(4));
                    Assert.NotNull(tokenNameBox);
                    SetValue(tokenNameBox!, "CI Runner");
                    CaptureShotIfConfigured(shotDir, "04-tool-create-sidepane");

                    var createPrimary = WaitByAutomationId(root, "SidePanePrimaryButton", TimeSpan.FromSeconds(4));
                    Assert.NotNull(createPrimary);
                    WaitEnabled(createPrimary!, TimeSpan.FromSeconds(4));
                    Invoke(createPrimary!);

                    var tokenOncePane = WaitByAutomationId(root, "ToolTokenOnceSidePane", TimeSpan.FromSeconds(8));
                    Assert.NotNull(tokenOncePane);
                    AssertZeroContentDialogs(root, "ShowTokenOnceAsync");

                    var tokenBox = WaitByAutomationId(root, "ToolTokenOnceBox", TimeSpan.FromSeconds(4));
                    Assert.NotNull(tokenBox);
                    var tokenValue = GetValue(tokenBox!);
                    Assert.StartsWith("pah_", tokenValue, StringComparison.Ordinal);

                    // Copy must keep the panel open until explicitly dismissed.
                    var copyBtn = WaitByAutomationId(root, "SidePanePrimaryButton", TimeSpan.FromSeconds(4));
                    Assert.NotNull(copyBtn);
                    Invoke(copyBtn!);
                    Thread.Sleep(250);
                    Assert.NotNull(WaitByAutomationId(root, "ToolTokenOnceSidePane", TimeSpan.FromSeconds(2)));
                    Assert.NotNull(WaitByAutomationId(root, "ToolTokenOnceBox", TimeSpan.FromSeconds(2)));
                    CaptureShotIfConfigured(shotDir, "05-tool-token-once");

                    var doneBtn = WaitByAutomationId(root, "SidePaneCancelButton", TimeSpan.FromSeconds(4));
                    Assert.NotNull(doneBtn);
                    Invoke(doneBtn!);
                    Assert.True(WaitGoneByAutomationId(root, "ToolTokenOnceSidePane", TimeSpan.FromSeconds(6)), "ToolTokenOnceSidePane did not dismiss.");

                    // Flow 6 & 7: ShowAddAsync + ShowPairPeerAsync -> non-modal side panes
                    RedirectPage(sandbox.ExePath, sandbox.StateDir, "settings/works-with/list");
                    var addManualBtn = WaitByAutomationId(root, "AddManualButton", TimeSpan.FromSeconds(10), allowOffscreen: true);
                    Assert.NotNull(addManualBtn);
                    Invoke(addManualBtn!);

                    var addPane = WaitByAutomationId(root, "AddBackendSidePane", TimeSpan.FromSeconds(8));
                    Assert.NotNull(addPane);
                    AssertZeroContentDialogs(root, "ShowAddAsync");
                    Assert.NotNull(WaitByAutomationId(root, "BackendAddressBox", TimeSpan.FromSeconds(4)));
                    Assert.NotNull(WaitByAutomationId(root, "BackendKeyBox", TimeSpan.FromSeconds(4)));
                    CaptureShotIfConfigured(shotDir, "06-add-backend-sidepane");

                    var addCancel = WaitByAutomationId(root, "SidePaneCancelButton", TimeSpan.FromSeconds(4));
                    Assert.NotNull(addCancel);
                    Invoke(addCancel!);
                    Assert.True(WaitGoneByAutomationId(root, "AddBackendSidePane", TimeSpan.FromSeconds(6)), "AddBackendSidePane did not close.");

                    var pairPeerBtn = WaitByAutomationId(root, "PairPeerButton", TimeSpan.FromSeconds(8), allowOffscreen: true);
                    Assert.NotNull(pairPeerBtn);
                    Invoke(pairPeerBtn!);

                    var pairPeerPane = WaitByAutomationId(root, "PairPeerSidePane", TimeSpan.FromSeconds(8));
                    Assert.NotNull(pairPeerPane);
                    AssertZeroContentDialogs(root, "ShowPairPeerAsync");
                    Assert.NotNull(WaitByAutomationId(root, "PeerLinkBox", TimeSpan.FromSeconds(4)));
                    Assert.NotNull(WaitByAutomationId(root, "PeerAddressBox", TimeSpan.FromSeconds(4)));
                    Assert.NotNull(WaitByAutomationId(root, "PeerCodeBox", TimeSpan.FromSeconds(4)));
                    CaptureShotIfConfigured(shotDir, "07-pair-peer-sidepane");

                    var peerCancel = WaitByAutomationId(root, "SidePaneCancelButton", TimeSpan.FromSeconds(4));
                    Assert.NotNull(peerCancel);
                    Invoke(peerCancel!);
                    Assert.True(WaitGoneByAutomationId(root, "PairPeerSidePane", TimeSpan.FromSeconds(6)), "PairPeerSidePane did not close.");
                }
                finally
                {
                    StopProcessCleanly(proc);
                    _ = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                }
            }

            // Flow 2: ShowFallbackPromptAsync -> inline actionable InfoBar with buttons
            using (var fbSandbox = new AppSandbox(exe))
            {
                var fbArgs = new List<string>
                {
                    "--offscreen",
                    "--skip-first-run",
                    "--no-activate",
                    "--fake=loaded",
                    "--fallback-prompt",
                    "--width=1100",
                    "--height=760",
                    "--page=home",
                };
                if (!string.IsNullOrWhiteSpace(shotDir))
                {
                    fbArgs.Add($"--shot-dir={shotDir}");
                }

                using var proc = LaunchApp(fbSandbox.ExePath, fbSandbox.StateDir, [.. fbArgs]);
                using var watchdog = StartWatchdog(proc, PerTestTimeout);
                try
                {
                    var mainHwnd = WaitForVisibleWindow(proc, TimeSpan.FromSeconds(25));
                    Assert.NotEqual(IntPtr.Zero, mainHwnd);
                    var root = AutomationElement.FromHandle(mainHwnd);

                    var fallbackBar = WaitByAutomationId(root, "FallbackPromptBar", TimeSpan.FromSeconds(12));
                    Assert.NotNull(fallbackBar);
                    AssertZeroContentDialogs(root, "ShowFallbackPromptAsync");

                    var localBtn = WaitByAutomationId(root, "FallbackPromptLocalBtn", TimeSpan.FromSeconds(4));
                    var noneBtn = WaitByAutomationId(root, "FallbackPromptNoneBtn", TimeSpan.FromSeconds(4));
                    Assert.NotNull(localBtn);
                    Assert.NotNull(noneBtn);
                    CaptureShotIfConfigured(shotDir, "02-fallback-infobar");

                    Invoke(localBtn!);
                    Assert.True(WaitGoneByAutomationId(root, "FallbackPromptBar", TimeSpan.FromSeconds(6)), "FallbackPromptBar did not close.");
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
    public void SidePane_ArabicRtl_DarkTheme_Narrow460_ZeroClippedControls()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            var shotDir = Environment.GetEnvironmentVariable("PORTALAIHOST_VISUAL_QA_SHOT_DIR");
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                Directory.CreateDirectory(shotDir);
            }

            using var sandbox = new AppSandbox(exe);
            var args = new List<string>
            {
                "--offscreen",
                "--skip-first-run",
                "--no-activate",
                "--fake=loaded",
                "--theme=dark",
                "--lang=ar-SA",
                "--width=460",
                "--height=760",
                "--page=settings/works-with/list",
            };
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                args.Add($"--shot-dir={shotDir}");
            }

            using var proc = LaunchApp(sandbox.ExePath, sandbox.StateDir, [.. args]);
            using var watchdog = StartWatchdog(proc, PerTestTimeout);
            try
            {
                var mainHwnd = WaitForVisibleWindow(proc, TimeSpan.FromSeconds(25));
                Assert.NotEqual(IntPtr.Zero, mainHwnd);
                var root = AutomationElement.FromHandle(mainHwnd);

                var addManualBtn = WaitByAutomationId(root, "AddManualButton", TimeSpan.FromSeconds(12), allowOffscreen: true);
                Assert.NotNull(addManualBtn);
                Invoke(addManualBtn!);

                var addPane = WaitByAutomationId(root, "AddBackendSidePane", TimeSpan.FromSeconds(8));
                Assert.NotNull(addPane);
                AssertZeroContentDialogs(root, "RTL narrow AddBackendSidePane");

                var winRect = root.Current.BoundingRectangle;
                var paneRect = addPane!.Current.BoundingRectangle;
                Assert.False(paneRect.IsEmpty);
                Assert.True(paneRect.Left >= winRect.Left - 4 && paneRect.Right <= winRect.Right + 4,
                    $"SidePane clipped horizontally in 460px RTL: pane={paneRect}, win={winRect}");

                CaptureShotIfConfigured(shotDir, "08-rtl-dark-narrow-sidepane");

                var cancelBtn = WaitByAutomationId(root, "SidePaneCancelButton", TimeSpan.FromSeconds(4));
                Assert.NotNull(cancelBtn);
                Invoke(cancelBtn!);
                Assert.True(WaitGoneByAutomationId(root, "AddBackendSidePane", TimeSpan.FromSeconds(6)));
            }
            finally
            {
                StopProcessCleanly(proc);
                _ = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
            }
        });
    }

    private static void CaptureShotIfConfigured(string? shotDir, string name)
    {
        if (string.IsNullOrWhiteSpace(shotDir)) return;
        Thread.Sleep(250);
        var trigger = Path.Combine(shotDir, $"take-{name}.txt");
        var png = Path.Combine(shotDir, $"{name}.png");
        File.WriteAllText(trigger, name);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && !File.Exists(png))
        {
            Thread.Sleep(100);
        }
    }

    private static void RedirectPage(string exePath, string stateDir, string page)
    {
        using var nav = LaunchApp(exePath, stateDir, "--no-activate", $"--page={page}");
        Assert.True(nav.WaitForExit(10_000), $"Page redirect --page={page} did not exit promptly.");
        Thread.Sleep(350);
    }

    private static void AssertZeroContentDialogs(AutomationElement root, string context)
    {
        var dialog = root.FindFirst(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ClassNameProperty, "ContentDialog"));
        Assert.True(dialog is null, $"Unexpected modal ContentDialog found during {context}.");
    }

    private static AutomationElement? WaitByAutomationId(AutomationElement root, string id, TimeSpan timeout, bool allowOffscreen = false)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var found = root.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, id));
                if (found is not null && (allowOffscreen || !found.Current.IsOffscreen))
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

    private static bool WaitGoneByAutomationId(AutomationElement root, string id, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var found = root.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, id));
                if (found is null || found.Current.IsOffscreen)
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    private static AutomationElement? WaitByNameAcrossProcess(int pid, string name, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var windows = AutomationElement.RootElement.FindAll(
                    TreeScope.Children,
                    new PropertyCondition(AutomationElement.ProcessIdProperty, pid));
                for (var i = 0; i < windows.Count; i++)
                {
                    var found = windows[i].FindFirst(
                        TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.NameProperty, name));
                    if (found is not null && !found.Current.IsOffscreen)
                    {
                        return found;
                    }
                }
            }
            catch
            {
            }

            Thread.Sleep(100);
        }

        return null;
    }

    private static AutomationElement? WaitByName(AutomationElement root, string name, TimeSpan timeout, bool allowOffscreen = false)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var found = root.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, name));
                if (found is not null && (allowOffscreen || !found.Current.IsOffscreen))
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

    private static void WaitEnabled(AutomationElement element, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (element.Current.IsEnabled) return;
            }
            catch
            {
            }

            Thread.Sleep(100);
        }

        Assert.True(element.Current.IsEnabled, $"Element '{element.Current.AutomationId}' remained disabled.");
    }

    private static void EnsureToggledOn(AutomationElement toggle)
    {
        if (toggle.TryGetCurrentPattern(TogglePattern.Pattern, out var obj) && obj is TogglePattern pattern)
        {
            if (pattern.Current.ToggleState != ToggleState.On)
            {
                pattern.Toggle();
                Thread.Sleep(250);
            }
            return;
        }

        Invoke(toggle);
    }

    private static void Invoke(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var scrollObj) && scrollObj is ScrollItemPattern scrollItem)
        {
            try { scrollItem.ScrollIntoView(); Thread.Sleep(150); }
            catch { }
        }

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

    private static void SetValue(AutomationElement element, string value)
    {
        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var patObj) && patObj is ValuePattern vp)
        {
            vp.SetValue(value);
            return;
        }

        throw new InvalidOperationException($"Element '{element.Current.AutomationId}' does not support ValuePattern.");
    }

    private static string GetValue(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var patObj) && patObj is ValuePattern vp)
        {
            return vp.Current.Value ?? "";
        }

        throw new InvalidOperationException($"Element '{element.Current.AutomationId}' does not support ValuePattern.");
    }

    private static IDisposable StartWatchdog(Process proc, TimeSpan timeout) =>
        new Timer(_ => StopProcessCleanly(proc), null, timeout, Timeout.InfiniteTimeSpan);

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
                try { mutex.ReleaseMutex(); }
                catch { }
            }
        }
    }

    private static bool OwnerAwayFlagExists()
    {
        var flag = Environment.GetEnvironmentVariable("PORTAL_OWNER_AWAY_FLAG");
        if (!string.IsNullOrWhiteSpace(flag) && File.Exists(flag)) return true;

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
                catch { }
            }

            dir = dir.Parent;
        }

        return false;
    }

    private static string FindAppExe()
    {
        var overrideExe = Environment.GetEnvironmentVariable("PORTALAIHOST_APP_EXE");
        if (!string.IsNullOrWhiteSpace(overrideExe) && File.Exists(overrideExe)) return overrideExe;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var repoAppBin = Path.Combine(dir.FullName, "src", "PortalAIHost.App", "bin");
            if (Directory.Exists(repoAppBin))
            {
                var candidates = Directory
                    .EnumerateFiles(repoAppBin, "PortalAIHost.App.exe", SearchOption.AllDirectories)
                    .OrderByDescending(p => p.Contains("\\Debug\\", StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(File.GetLastWriteTimeUtc)
                    .ToList();
                if (candidates.Count > 0) return candidates[0];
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
        foreach (var arg in extraArgs) psi.ArgumentList.Add(arg);
        return Process.Start(psi) ?? throw new InvalidOperationException("Failed to start PortalAIHost.App.exe");
    }

    private static void StopProcessCleanly(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                foreach (var hwnd in GetVisibleTopLevelWindows(proc.Id))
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
        catch { }
    }

    private static IntPtr WaitForVisibleWindow(Process proc, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited) throw new InvalidOperationException($"PortalAIHost.App exited early with code {proc.ExitCode}.");

            foreach (var hwnd in GetVisibleTopLevelWindows(proc.Id))
            {
                try
                {
                    var el = AutomationElement.FromHandle(hwnd);
                    var btn = el.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    if (btn is not null) return hwnd;
                }
                catch { }
            }

            Thread.Sleep(150);
        }

        return IntPtr.Zero;
    }

    private static List<IntPtr> WaitForZeroVisibleTopLevelWindows(int pid, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        List<IntPtr> last = [];
        while (DateTime.UtcNow < deadline)
        {
            last = GetVisibleTopLevelWindows(pid);
            if (last.Count == 0) return [];
            Thread.Sleep(100);
        }

        return last;
    }

    private static bool IsOsInputHelperClass(string cls) =>
        cls is "IME" or "MSCTFIME UI" or "UAC_InputIndicatorOverlayWnd" or "UAC Input Indicator"
        || cls.StartsWith("IME", StringComparison.OrdinalIgnoreCase)
        || cls.Contains("MSCTFIME", StringComparison.OrdinalIgnoreCase)
        || cls.Contains("Cicero", StringComparison.OrdinalIgnoreCase);

    private static List<IntPtr> GetVisibleTopLevelWindows(int pid)
    {
        var list = new List<IntPtr>();
        _ = EnumWindows((hwnd, lParam) =>
        {
            _ = GetWindowThreadProcessId(hwnd, out var windowPid);
            if (windowPid == pid && IsWindowVisible(hwnd))
            {
                var sb = new StringBuilder(128);
                _ = GetClassNameW(hwnd, sb, sb.Capacity);
                if (!IsOsInputHelperClass(sb.ToString())) list.Add(hwnd);
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private sealed class AppSandbox : IDisposable
    {
        private readonly string _rootDir;
        public string ExePath { get; }
        public string StateDir { get; }

        public AppSandbox(string sourceExe)
        {
            _rootDir = Path.Combine(Path.GetTempPath(), "pah-nonmodal-uia-" + Guid.NewGuid().ToString("N"));
            var appDir = Path.Combine(_rootDir, "app");
            StateDir = Path.Combine(_rootDir, "state");
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(StateDir);
            CopyDirectory(Path.GetDirectoryName(sourceExe)!, appDir);
            ExePath = Path.Combine(appDir, Path.GetFileName(sourceExe));
            File.WriteAllText(Path.Combine(StateDir, "app-state.json"), """{"FirstRunDone":true,"SendCrashReports":false}""");
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source))
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
            foreach (var subDir in Directory.GetDirectories(source))
                CopyDirectory(subDir, Path.Combine(destination, Path.GetFileName(subDir)));
        }

        public void Dispose()
        {
            try { Directory.Delete(_rootDir, recursive: true); }
            catch { }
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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
