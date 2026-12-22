using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Xunit;

namespace PortalAIHost.Flyout.Tests;

public sealed class TrayLifecycleTests
{
    private const string UiSmokeLockName = @"Global\PortalMarathonUiSmokeLock";
    private const string TestRootVar = "PORTALAIHOST_TEST_DATA_ROOT";
    private const string TestRootMarker = ".portal-ai-host-test-root";
    private const string TestTrayVar = "PORTALAIHOST_TEST_TRAY";

    private static readonly TimeSpan PerTestTimeout = TimeSpan.FromSeconds(120);

    private const uint WmApp = 0x8000;
    private const uint WmInvokeTrayCommand = WmApp + 3;
    private const uint WmClose = 0x0010;
    private const int CmdQuit = 2;
    private const int CmdStopHost = 3;

    [Fact]
    public void CloseToTray_Relaunch_StopHostKeepWindowOpen_And_CloseAfterStop()
    {
        RunIfOwnerAway(() =>
        {
            using var sandbox = new TwoProcessSandbox(FindAppExe(), FindServiceExe());
            using var appProc = sandbox.LaunchApp();
            using var watchdog = StartWatchdog(sandbox.AppDir, PerTestTimeout);

            try
            {
                var mainHwnd = WaitForVisibleWindow(appProc, requireInteractiveButton: true, TimeSpan.FromSeconds(30), "initial launch");
                Assert.NotEqual(IntPtr.Zero, mainHwnd);

                var svcProc = WaitForServiceProcess(sandbox.ServiceDir, TimeSpan.FromSeconds(20));
                Assert.NotNull(svcProc);
                var trayHwnd = WaitForTrayWindow(svcProc!, TimeSpan.FromSeconds(20));
                Assert.NotEqual(IntPtr.Zero, trayHwnd);
                Assert.True(WaitUntilElementAbsent(AutomationElement.FromHandle(mainHwnd), "Start Portal AI Host", TimeSpan.FromSeconds(15)));

                // 1. Closing MainWindow hides to tray while keeping both App and Service alive.
                PostMessageW(mainHwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                var remaining = WaitForZeroVisibleTopLevelWindows(appProc.Id, TimeSpan.FromSeconds(8));
                Assert.Empty(remaining);
                Assert.Empty(FindUiaTopLevelWindows(appProc.Id));
                Assert.False(appProc.HasExited, "App process exited instead of hiding to tray.");
                Assert.False(svcProc.HasExited, "Service process exited when MainWindow hid to tray.");
                Assert.True(IsWindow(trayHwnd), "Tray window disappeared when MainWindow hid to tray.");

                // 2. Re-launching executable while hidden in tray activates and shows MainWindow cleanly.
                using (var relaunch = sandbox.LaunchApp())
                {
                    Assert.True(relaunch.WaitForExit(15_000), "Single-instance relaunch process did not exit promptly.");
                    Assert.Equal(0, relaunch.ExitCode);
                }

                var shownHwnd = WaitForVisibleWindow(appProc, requireInteractiveButton: true, TimeSpan.FromSeconds(15), "after relaunch");
                Assert.NotEqual(IntPtr.Zero, shownHwnd);
                var rootEl = AutomationElement.FromHandle(shownHwnd);
                Assert.NotNull(WaitForInteractiveButton(rootEl, TimeSpan.FromSeconds(5)));

                // 3. Hide to tray again, then invoke "Stop host (keep window open)": Service stops, MainWindow opens and stays open.
                PostMessageW(shownHwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                Assert.Empty(WaitForZeroVisibleTopLevelWindows(appProc.Id, TimeSpan.FromSeconds(8)));

                Assert.True(PostMessageW(trayHwnd, WmInvokeTrayCommand, new IntPtr(CmdStopHost), IntPtr.Zero));
                Assert.True(svcProc.WaitForExit(20_000), "Service process did not exit after Stop host.");
                Assert.False(appProc.HasExited, "App process closed on 'Stop host (keep window open)'.");

                var keptOpenHwnd = WaitForVisibleWindow(appProc, requireInteractiveButton: true, TimeSpan.FromSeconds(15), "after Stop host");
                Assert.NotEqual(IntPtr.Zero, keptOpenHwnd);
                var keptRoot = AutomationElement.FromHandle(keptOpenHwnd);
                Assert.NotNull(WaitForNamedElement(keptRoot, "Start Portal AI Host", TimeSpan.FromSeconds(10)));

                // 4. Closing MainWindow now that host is stopped exits App cleanly (LEFTOVER_PROCS=0).
                PostMessageW(keptOpenHwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                Assert.True(appProc.WaitForExit(15_000), "App process did not exit after closing window with host stopped.");
                Assert.Equal(0, appProc.ExitCode);
                Assert.Empty(WaitForZeroProcessesUnder(sandbox.AppDir, TimeSpan.FromSeconds(5)));
            }
            finally
            {
                KillProcessesUnder(sandbox.AppDir);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrayExit_QuitsServiceTrayAndAppCleanly(bool hideWindowFirst)
    {
        RunIfOwnerAway(() =>
        {
            using var sandbox = new TwoProcessSandbox(FindAppExe(), FindServiceExe());
            using var appProc = sandbox.LaunchApp();
            using var watchdog = StartWatchdog(sandbox.AppDir, PerTestTimeout);

            try
            {
                var mainHwnd = WaitForVisibleWindow(appProc, requireInteractiveButton: true, TimeSpan.FromSeconds(30), "initial launch");
                Assert.NotEqual(IntPtr.Zero, mainHwnd);

                var svcProc = WaitForServiceProcess(sandbox.ServiceDir, TimeSpan.FromSeconds(20));
                Assert.NotNull(svcProc);
                var trayHwnd = WaitForTrayWindow(svcProc!, TimeSpan.FromSeconds(20));
                Assert.NotEqual(IntPtr.Zero, trayHwnd);
                Assert.True(WaitUntilElementAbsent(AutomationElement.FromHandle(mainHwnd), "Start Portal AI Host", TimeSpan.FromSeconds(15)));

                if (hideWindowFirst)
                {
                    PostMessageW(mainHwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                    Assert.Empty(WaitForZeroVisibleTopLevelWindows(appProc.Id, TimeSpan.FromSeconds(8)));
                    Assert.False(appProc.HasExited);
                }

                // Invoke Tray -> Exit: must stop Service, tear down tray, and exit App cleanly.
                Assert.True(PostMessageW(trayHwnd, WmInvokeTrayCommand, new IntPtr(CmdQuit), IntPtr.Zero));

                Assert.True(svcProc.WaitForExit(20_000), "Service process did not exit after Tray Exit.");
                Assert.True(appProc.WaitForExit(20_000), "App process did not exit after Tray Exit.");
                Assert.Equal(0, appProc.ExitCode);
                Assert.Empty(WaitForZeroProcessesUnder(sandbox.AppDir, TimeSpan.FromSeconds(5)));
            }
            finally
            {
                KillProcessesUnder(sandbox.AppDir);
            }
        });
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

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PortalAIHost.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("PortalAIHost.slnx not found above test output.");
    }

    private static bool PreferRelease => AppContext.BaseDirectory.Contains("\\Release\\", StringComparison.OrdinalIgnoreCase);

    private static string FindAppExe()
    {
        var overrideExe = Environment.GetEnvironmentVariable("PORTALAIHOST_APP_EXE");
        if (!string.IsNullOrWhiteSpace(overrideExe) && File.Exists(overrideExe))
        {
            return overrideExe;
        }

        var bin = Path.Combine(FindRepoRoot(), "src", "PortalAIHost.App", "bin");
        var prefer = PreferRelease ? "\\Release\\" : "\\Debug\\";
        var hit = Directory.EnumerateFiles(bin, "PortalAIHost.App.exe", SearchOption.AllDirectories)
            .OrderByDescending(p => p.Contains(prefer, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        return hit ?? throw new FileNotFoundException("Built PortalAIHost.App.exe not found under " + bin);
    }

    private static string FindServiceExe()
    {
        var overrideExe = Environment.GetEnvironmentVariable("PORTALAIHOST_SERVICE_EXE");
        if (!string.IsNullOrWhiteSpace(overrideExe) && File.Exists(overrideExe))
        {
            return overrideExe;
        }

        var bin = Path.Combine(FindRepoRoot(), "src", "PortalAIHost.Service", "bin");
        var prefer = PreferRelease ? "\\Release\\" : "\\Debug\\";
        var hit = Directory.EnumerateFiles(bin, "PortalAIHost.Service.exe", SearchOption.AllDirectories)
            .Where(p => !p.Contains("\\native\\", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Contains(prefer, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        return hit ?? throw new FileNotFoundException("Built PortalAIHost.Service.exe not found under " + bin);
    }

    private static Process? WaitForServiceProcess(string sandboxAppDir, TimeSpan timeout)
    {
        var expected = Path.GetFullPath(Path.Combine(sandboxAppDir, "PortalAIHost.Service.exe"));
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            foreach (var p in Process.GetProcessesByName("PortalAIHost.Service"))
            {
                try
                {
                    if (!p.HasExited && string.Equals(Path.GetFullPath(p.MainModule?.FileName ?? ""), expected, StringComparison.OrdinalIgnoreCase))
                    {
                        return p;
                    }
                }
                catch
                {
                }

                p.Dispose();
            }

            Thread.Sleep(200);
        }

        return null;
    }

    private static IntPtr WaitForTrayWindow(Process svcProc, TimeSpan timeout)
    {
        var className = "PortalAIHost.Tray." + svcProc.Id;
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (svcProc.HasExited)
            {
                throw new InvalidOperationException($"PortalAIHost.Service exited early with code {svcProc.ExitCode}.");
            }

            var hwnd = FindWindowW(className, null);
            if (hwnd != IntPtr.Zero)
            {
                return hwnd;
            }

            Thread.Sleep(150);
        }

        return IntPtr.Zero;
    }

    private static IntPtr WaitForVisibleWindow(Process proc, bool requireInteractiveButton, TimeSpan timeout, string phase = "")
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (proc.HasExited)
            {
                throw new InvalidOperationException($"PortalAIHost.App exited early during '{phase}' with code {proc.ExitCode}.");
            }

            foreach (var (hwnd, _) in GetVisibleTopLevelWindows(proc.Id))
            {
                if (!requireInteractiveButton)
                {
                    return hwnd;
                }

                try
                {
                    var el = AutomationElement.FromHandle(hwnd);
                    if (WaitForInteractiveButton(el, TimeSpan.FromMilliseconds(200)) is not null)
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

    private static AutomationElement? WaitForInteractiveButton(AutomationElement root, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var btn = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                if (btn is not null)
                {
                    return btn;
                }
            }
            catch
            {
            }

            Thread.Sleep(100);
        }

        return null;
    }

    private static bool WaitUntilElementAbsent(AutomationElement root, string name, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var found = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
                if (found is null)
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }

            Thread.Sleep(150);
        }

        return false;
    }

    private static AutomationElement? WaitForNamedElement(AutomationElement root, string name, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var found = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name));
                if (found is not null)
                {
                    return found;
                }
            }
            catch
            {
            }

            Thread.Sleep(150);
        }

        return null;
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

    private static List<int> WaitForZeroProcessesUnder(string dir, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var running = GetProcessesUnder(dir);
            if (running.Count == 0)
            {
                return [];
            }

            Thread.Sleep(150);
        }

        return GetProcessesUnder(dir);
    }

    private static List<int> GetProcessesUnder(string dir)
    {
        var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var pids = new List<int>();
        foreach (var name in new[] { "PortalAIHost.App", "PortalAIHost.Service" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (!p.HasExited && (p.MainModule?.FileName ?? "").StartsWith(full, StringComparison.OrdinalIgnoreCase))
                    {
                        pids.Add(p.Id);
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
        }

        return pids;
    }

    private static void KillProcessesUnder(string dir)
    {
        var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var name in new[] { "PortalAIHost.App", "PortalAIHost.Service" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (!p.HasExited && (p.MainModule?.FileName ?? "").StartsWith(full, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill(entireProcessTree: true);
                        p.WaitForExit(3000);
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
        }
    }

    private static IDisposable StartWatchdog(string sandboxAppDir, TimeSpan timeout)
    {
        var cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(timeout, cts.Token);
                KillProcessesUnder(sandboxAppDir);
            }
            catch (OperationCanceledException)
            {
            }
        });
        return new CallbackDisposable(() =>
        {
            cts.Cancel();
            cts.Dispose();
        });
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

    private sealed class TwoProcessSandbox : IDisposable
    {
        private readonly string _rootDir;
        public string AppDir { get; }
        public string ServiceDir { get; }
        public string AppExe { get; }
        public string DataRoot { get; }

        public TwoProcessSandbox(string appExeSource, string serviceExeSource)
        {
            _rootDir = Path.Combine(Path.GetTempPath(), "pah-tray-smoke-" + Guid.NewGuid().ToString("N"));
            AppDir = Path.Combine(_rootDir, "bin");
            ServiceDir = Path.Combine(AppDir, "host");
            DataRoot = Path.Combine(_rootDir, "data");
            Directory.CreateDirectory(AppDir);
            Directory.CreateDirectory(ServiceDir);
            Directory.CreateDirectory(DataRoot);
            File.WriteAllText(Path.Combine(DataRoot, TestRootMarker), "tray-lifecycle-smoke");

            CopyDirectory(Path.GetDirectoryName(appExeSource)!, AppDir);
            CopyDirectory(Path.GetDirectoryName(serviceExeSource)!, ServiceDir);
            AppExe = Path.Combine(AppDir, Path.GetFileName(appExeSource));

            var appStateDir = Path.Combine(DataRoot, "app");
            Directory.CreateDirectory(appStateDir);
            File.WriteAllText(
                Path.Combine(appStateDir, "app-state.json"),
                """{"FirstRunDone":true,"SendCrashReports":false,"LastSeenVersion":"1.0.11"}""");
        }

        public Process LaunchApp(params string[] args)
        {
            var psi = new ProcessStartInfo(AppExe)
            {
                UseShellExecute = false,
                WorkingDirectory = AppDir,
            };
            psi.Environment[TestRootVar] = DataRoot;
            psi.Environment[TestTrayVar] = "1";
            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            return Process.Start(psi) ?? throw new InvalidOperationException("Failed to start PortalAIHost.App.exe");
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

    private sealed class CallbackDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
