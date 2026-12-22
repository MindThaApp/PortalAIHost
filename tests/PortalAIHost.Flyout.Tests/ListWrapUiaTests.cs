using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Xunit;

namespace PortalAIHost.Flyout.Tests;

public sealed class ListWrapUiaTests
{
    private const string UiSmokeLockName = @"Global\PortalMarathonUiSmokeLock";
    private static readonly TimeSpan PerTestTimeout = TimeSpan.FromSeconds(120);

    private const uint WmClose = 0x0010;
    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const ushort VkShift = 0x10;
    private const ushort VkLeft = 0x25;
    private const ushort VkUp = 0x26;
    private const ushort VkRight = 0x27;
    private const ushort VkDown = 0x28;

    [Fact]
    public void ModelsPage_DownloadsList_And_CategoryChips_KeyboardWrapAndEdgeStop_NoCrash()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindDebugAppExe();
            using var sandbox = new AppSandbox(exe);
            using var proc = LaunchApp(
                sandbox.ExePath,
                sandbox.StateDir,
                "--offscreen",
                "--skip-first-run",
                "--fake=downloadsqueue",
                "--width=980",
                "--height=780",
                "--page=models");
            using var watchdog = StartWatchdog(proc, PerTestTimeout);

            try
            {
                var mainHwnd = WaitForVisibleWindow(proc, TimeSpan.FromSeconds(25));
                Assert.NotEqual(IntPtr.Zero, mainHwnd);

                var rootEl = AutomationElement.FromHandle(mainHwnd);

                // 1. Browse tab: ModelCategoryChips (ItemsRepeater + UniformGridLayout of ToggleButtons).
                var downloadsTab = WaitForChildByAutomationId(rootEl, "ModelsDownloadsTab", TimeSpan.FromSeconds(12));
                Assert.NotNull(downloadsTab);

                var chips = WaitForChipToggleButtons(rootEl, minCount: 2, TimeSpan.FromSeconds(8));
                Assert.True(chips.Count >= 2, $"Expected at least 2 category chips, found {chips.Count}.");

                var firstChipName = chips[0].Current.Name;
                var lastChipName = chips[^1].Current.Name;
                Assert.False(string.IsNullOrWhiteSpace(firstChipName));
                Assert.False(string.IsNullOrWhiteSpace(lastChipName));
                Assert.NotEqual(firstChipName, lastChipName);

                // Focus first chip and send fresh Left -> wraps to last chip; fresh Right on last chip -> wraps to first chip.
                FocusElement(mainHwnd, chips[0]);
                SendArrowKey(mainHwnd, VkLeft, isAutoRepeat: false);
                var afterWrapLeft = WaitForFocusedName(rootEl, proc.Id, lastChipName, TimeSpan.FromSeconds(4));
                Assert.Equal(lastChipName, afterWrapLeft);

                // Held Right on last chip (auto-repeat) -> stops at edge, never wraps.
                SendArrowKey(mainHwnd, VkRight, isAutoRepeat: true);
                Thread.Sleep(250);
                var afterHeldRight = GetFocusedName(rootEl, proc.Id);
                Assert.Equal(lastChipName, afterHeldRight);

                // Fresh Right on last chip -> wraps back to first chip.
                SendArrowKey(mainHwnd, VkRight, isAutoRepeat: false);
                var afterWrapRight = WaitForFocusedName(rootEl, proc.Id, firstChipName, TimeSpan.FromSeconds(4));
                Assert.Equal(firstChipName, afterWrapRight);

                // 2. Switch to Downloads tab: DownloadsQueueList (ListView).
                InvokeButton(downloadsTab!);
                Thread.Sleep(250);

                // Pause active downloads so FakeHostControl's 700ms timer stops mutating the queue mid-test.
                var pauseAllBtn = WaitForChildByAutomationId(rootEl, "ModelsPauseAllBtn", TimeSpan.FromSeconds(5));
                if (pauseAllBtn is not null && pauseAllBtn.Current.IsEnabled)
                {
                    InvokeButton(pauseAllBtn);
                    Thread.Sleep(250);
                }

                var queueList = WaitForChildByAutomationId(rootEl, "DownloadsQueueList", TimeSpan.FromSeconds(8));
                Assert.NotNull(queueList);

                var listItems = WaitForChildListItems(queueList!, minCount: 2, TimeSpan.FromSeconds(6));
                Assert.True(listItems.Count >= 2, $"Expected >= 2 download queue items, found {listItems.Count}.");

                var firstRowControls = FindFocusableControls(listItems[0]);
                var lastRowControls = FindFocusableControls(listItems[^1]);
                Assert.NotEmpty(firstRowControls);
                Assert.NotEmpty(lastRowControls);

                // Focus an enabled control inside row 0 (e.g. Resume/Cancel) and confirm focus is inside row 0.
                var row0Target = firstRowControls[^1];
                if (row0Target.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var si) && si is ScrollItemPattern scrollItem)
                {
                    scrollItem.ScrollIntoView();
                    Thread.Sleep(100);
                }

                FocusElement(mainHwnd, row0Target);
                var focusedRow0 = WaitForFocusedControlInContainer(listItems[0], TimeSpan.FromSeconds(3));
                var focusedBeforeUp = GetFocusedName(rootEl, proc.Id);
                Assert.True(
                    focusedRow0 is not null,
                    $"Expected focus inside row 0 before pressing Up, but focused='{focusedBeforeUp}' (target='{row0Target.Current.Name}').");

                // Fresh Up on row 0 -> wraps to last row.
                SendArrowKey(mainHwnd, VkUp, isAutoRepeat: false);
                var landedLast = WaitForFocusedControlInContainer(listItems[^1], TimeSpan.FromSeconds(4));
                var focusedAfterUp = GetFocusedName(rootEl, proc.Id);
                Assert.True(
                    landedLast is not null,
                    $"Expected focus in last row '{listItems[^1].Current.Name}' (target btn '{lastRowControls[0].Current.Name}'). BeforeUp='{focusedBeforeUp}', AfterUp='{focusedAfterUp}', FirstCtrl='{row0Target.Current.Name}', Rows={listItems.Count}.");

                // Held Down on last row -> stops at edge, never wraps.
                SendArrowKey(mainHwnd, VkDown, isAutoRepeat: true);
                Thread.Sleep(250);
                Assert.NotNull(WaitForFocusedControlInContainer(listItems[^1], TimeSpan.FromSeconds(2)));

                // Shift+Down on last row -> stops at edge, never wraps.
                SendShiftArrowKey(mainHwnd, VkDown);
                Thread.Sleep(250);
                Assert.NotNull(WaitForFocusedControlInContainer(listItems[^1], TimeSpan.FromSeconds(2)));

                // Fresh Down on last row -> wraps to first row.
                SendArrowKey(mainHwnd, VkDown, isAutoRepeat: false);
                Assert.NotNull(WaitForFocusedControlInContainer(listItems[0], TimeSpan.FromSeconds(4)));

                Assert.False(proc.HasExited, "PortalAIHost.App exited unexpectedly during list wrap UIA test.");
            }
            finally
            {
                StopProcessCleanly(proc);
                Assert.Empty(WaitForZeroProcessesUnder(sandbox.AppDir, TimeSpan.FromSeconds(5)));
            }
        });
    }

    [Fact]
    public void AppsPage_ClientsItemsControl_KeyboardWrap_NoCrash()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindDebugAppExe();
            using var sandbox = new AppSandbox(exe);
            using var proc = LaunchApp(
                sandbox.ExePath,
                sandbox.StateDir,
                "--offscreen",
                "--skip-first-run",
                "--fake=loaded",
                "--width=980",
                "--height=780",
                "--page=apps");
            using var watchdog = StartWatchdog(proc, PerTestTimeout);

            try
            {
                var mainHwnd = WaitForVisibleWindow(proc, TimeSpan.FromSeconds(25));
                Assert.NotEqual(IntPtr.Zero, mainHwnd);

                var rootEl = AutomationElement.FromHandle(mainHwnd);
                var voiceRevoke = WaitForNamedElement(rootEl, "Remove access for Voice Portal", TimeSpan.FromSeconds(12));
                var pdfRevoke = WaitForNamedElement(rootEl, "Remove access for PDF Portal Editor", TimeSpan.FromSeconds(8));
                Assert.NotNull(voiceRevoke);
                Assert.NotNull(pdfRevoke);

                // Focus first card's button, fresh Up -> wraps to second (last) card.
                FocusElement(mainHwnd, voiceRevoke!);
                SendArrowKey(mainHwnd, VkUp, isAutoRepeat: false);
                var afterWrapUp = WaitForFocusedNameContains(rootEl, proc.Id, "PDF Portal Editor", TimeSpan.FromSeconds(4));
                Assert.Contains("PDF Portal Editor", afterWrapUp, StringComparison.Ordinal);

                // Held Down at bottom card -> must remain in bottom card (never wraps) without crashing.
                SendArrowKey(mainHwnd, VkDown, isAutoRepeat: true);
                Thread.Sleep(250);
                Assert.Contains("PDF Portal Editor", GetFocusedName(rootEl, proc.Id), StringComparison.Ordinal);
                Assert.False(proc.HasExited);
            }
            finally
            {
                StopProcessCleanly(proc);
                Assert.Empty(WaitForZeroProcessesUnder(sandbox.AppDir, TimeSpan.FromSeconds(5)));
            }
        });
    }

    private static void FocusElement(IntPtr mainHwnd, AutomationElement element)
    {
        ForceActivate(mainHwnd);
        Thread.Sleep(80);
        if (GetForegroundWindow() != mainHwnd)
        {
            PostMessageW(mainHwnd, 0x0006 /* WM_ACTIVATE */, new IntPtr(1), IntPtr.Zero);
            var inputHwnd = FindWinUiInputHwnd(mainHwnd);
            PostMessageW(inputHwnd, 0x0007 /* WM_SETFOCUS */, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(80);
        }

        element.SetFocus();
        Thread.Sleep(150);
    }

    private static void SendArrowKey(IntPtr mainHwnd, ushort vk, bool isAutoRepeat)
    {
        var inputTarget = FindWinUiInputHwnd(mainHwnd);
        if (!isAutoRepeat && GetForegroundWindow() == mainHwnd)
        {
            var inputs = new INPUT[2];
            inputs[0] = new INPUT
            {
                type = 1,
                u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = 0 } },
            };
            inputs[1] = new INPUT
            {
                type = 1,
                u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = 2 } },
            };
            _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        }
        else
        {
            var scan = MapVirtualKeyW(vk, 0);
            var downLParam = (IntPtr)((isAutoRepeat ? 0x40000001u : 0x00000001u) | (scan << 16) | 0x01000000u);
            var upLParam = (IntPtr)(0xC0000001u | (scan << 16) | 0x01000000u);
            PostMessageW(inputTarget, WmKeyDown, new IntPtr(vk), downLParam);
            Thread.Sleep(30);
            PostMessageW(inputTarget, WmKeyUp, new IntPtr(vk), upLParam);
        }

        Thread.Sleep(180);
    }

    private static void SendShiftArrowKey(IntPtr mainHwnd, ushort vk)
    {
        if (GetForegroundWindow() == mainHwnd)
        {
            var inputs = new INPUT[4];
            inputs[0] = new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = VkShift, dwFlags = 0 } } };
            inputs[1] = new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = 0 } } };
            inputs[2] = new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = 2 } } };
            inputs[3] = new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = VkShift, dwFlags = 2 } } };
            _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
            Thread.Sleep(180);
        }
        else
        {
            SendArrowKey(mainHwnd, vk, isAutoRepeat: true);
        }
    }

    private static IntPtr FindWinUiInputHwnd(IntPtr mainHwnd)
    {
        IntPtr found = IntPtr.Zero;
        _ = EnumChildWindows(mainHwnd, (child, lParam) =>
        {
            var sb = new StringBuilder(128);
            _ = GetClassNameW(child, sb, sb.Capacity);
            var cls = sb.ToString();
            if (cls.Contains("InputSite", StringComparison.OrdinalIgnoreCase)
                || cls.Contains("DesktopChildSiteBridge", StringComparison.OrdinalIgnoreCase))
            {
                found = child;
                return false;
            }

            return true;
        }, IntPtr.Zero);
        return found != IntPtr.Zero ? found : mainHwnd;
    }

    private static string WaitForFocusedName(AutomationElement rootEl, int pid, string expectedName, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var last = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            last = GetFocusedName(rootEl, pid);
            if (string.Equals(last, expectedName, StringComparison.Ordinal))
            {
                return last;
            }

            Thread.Sleep(60);
        }

        return last;
    }

    private static string GetFocusedName(AutomationElement rootEl, int pid)
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is not null && focused.Current.ProcessId == pid)
            {
                return focused.Current.Name ?? string.Empty;
            }
        }
        catch
        {
        }

        try
        {
            var inner = rootEl.FindFirst(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true));
            if (inner is not null)
            {
                return inner.Current.Name ?? string.Empty;
            }
        }
        catch
        {
        }

        return string.Empty;
    }

    private static AutomationElement? WaitForFocusedControlInContainer(AutomationElement container, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (container.Current.HasKeyboardFocus)
                {
                    return container;
                }

                var inner = container.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true));
                if (inner is not null)
                {
                    return inner;
                }
            }
            catch
            {
            }

            Thread.Sleep(60);
        }

        return null;
    }

    private static string WaitForFocusedNameContains(AutomationElement rootEl, int pid, string expectedSubstring, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var last = string.Empty;
        while (DateTime.UtcNow < deadline)
        {
            last = GetFocusedName(rootEl, pid);
            if (last.Contains(expectedSubstring, StringComparison.Ordinal))
            {
                return last;
            }

            Thread.Sleep(60);
        }

        return last;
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

    private static List<AutomationElement> WaitForChipToggleButtons(AutomationElement root, int minCount, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var result = new List<AutomationElement>();
        while (DateTime.UtcNow < deadline)
        {
            result.Clear();
            try
            {
                var found = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                for (var i = 0; i < found.Count; i++)
                {
                    var el = found[i];
                    if (el.TryGetCurrentPattern(TogglePattern.Pattern, out _))
                    {
                        result.Add(el);
                    }
                }

                if (result.Count >= minCount)
                {
                    return result;
                }
            }
            catch
            {
            }

            Thread.Sleep(100);
        }

        return result;
    }

    private static List<AutomationElement> WaitForChildListItems(AutomationElement root, int minCount, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var result = new List<AutomationElement>();
        while (DateTime.UtcNow < deadline)
        {
            result.Clear();
            try
            {
                var found = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
                for (var i = 0; i < found.Count; i++)
                {
                    result.Add(found[i]);
                }

                if (result.Count >= minCount)
                {
                    return result;
                }
            }
            catch
            {
            }

            Thread.Sleep(100);
        }

        return result;
    }

    private static List<AutomationElement> FindFocusableControls(AutomationElement root)
    {
        var found = root.FindAll(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty, true));
        var result = new List<AutomationElement>();
        for (var i = 0; i < found.Count; i++)
        {
            if (found[i].Current.IsEnabled && found[i].Current.ControlType != ControlType.ListItem)
            {
                result.Add(found[i]);
            }
        }

        return result;
    }

    private static void InvokeButton(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var patObj) && patObj is InvokePattern invoke)
        {
            invoke.Invoke();
            return;
        }

        throw new InvalidOperationException($"Element '{element.Current.AutomationId}' does not support InvokePattern.");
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

    private static IntPtr WaitForVisibleWindow(Process proc, TimeSpan timeout)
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

    private static void ForceActivate(IntPtr hwnd)
    {
        _ = AllowSetForegroundWindow(unchecked((uint)-1));
        _ = BringWindowToTop(hwnd);
        _ = SetForegroundWindow(hwnd);
    }

    private static IDisposable StartWatchdog(Process proc, TimeSpan timeout) =>
        new Timer(_ => StopProcessCleanly(proc), null, timeout, Timeout.InfiniteTimeSpan);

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

    private static List<int> WaitForZeroProcessesUnder(string appDir, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var fullDir = Path.GetFullPath(appDir).TrimEnd('\\') + "\\";
        while (DateTime.UtcNow < deadline)
        {
            var remaining = new List<int>();
            foreach (var p in Process.GetProcessesByName("PortalAIHost.App"))
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (path is not null && path.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase))
                    {
                        remaining.Add(p.Id);
                    }
                }
                catch
                {
                }
                finally
                {
                    p.Dispose();
                }
            }

            if (remaining.Count == 0)
            {
                return remaining;
            }

            Thread.Sleep(100);
        }

        return [-1];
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

    private static string FindDebugAppExe()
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

    private sealed class AppSandbox : IDisposable
    {
        private readonly string _rootDir;

        public string AppDir { get; }
        public string ExePath { get; }
        public string StateDir { get; }

        public AppSandbox(string sourceExe)
        {
            _rootDir = Path.Combine(Path.GetTempPath(), "pah-listwrap-uia-" + Guid.NewGuid().ToString("N"));
            AppDir = Path.Combine(_rootDir, "app");
            StateDir = Path.Combine(_rootDir, "state");
            Directory.CreateDirectory(AppDir);
            Directory.CreateDirectory(StateDir);

            CopyDirectory(Path.GetDirectoryName(sourceExe)!, AppDir);
            ExePath = Path.Combine(AppDir, Path.GetFileName(sourceExe));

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
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc callback, IntPtr lParam);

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

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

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
