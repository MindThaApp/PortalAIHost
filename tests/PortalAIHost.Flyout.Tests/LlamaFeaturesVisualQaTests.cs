using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Xunit;

namespace PortalAIHost.Flyout.Tests;

public sealed class LlamaFeaturesVisualQaTests
{
    private const string UiSmokeLockName = @"Global\PortalMarathonUiSmokeLock";
    private static readonly TimeSpan PerTestTimeout = TimeSpan.FromSeconds(120);
    private const uint WmClose = 0x0010;

    [Fact]
    public void Settings_LlamaFeatures_Toggles_DraftPicker_And_RtlDark_VisualQa()
    {
        RunIfOwnerAway(() =>
        {
            var exe = FindAppExe();
            var shotDir = Environment.GetEnvironmentVariable("PORTALAIHOST_VISUAL_QA_SHOT_DIR");
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                Directory.CreateDirectory(shotDir);
            }

            // 1. Standard Light theme: Settings > Speed > Engine features + Speculative draft picker + Models page
            using (var sandbox = new AppSandbox(exe))
            {
                var args = new List<string>
                {
                    "--offscreen",
                    "--skip-first-run",
                    "--no-activate",
                    "--fake=loaded",
                    "--width=1100",
                    "--height=820",
                    "--page=settings/speed/llamafeatures",
                };
                if (!string.IsNullOrWhiteSpace(shotDir))
                {
                    args.Add($"--shot-dir={shotDir}");
                }

                using var proc = LaunchApp(sandbox.ExePath, sandbox.StateDir, sandbox.TestDataRoot, [.. args]);
                using var watchdog = StartWatchdog(proc, PerTestTimeout);
                try
                {
                    var mainHwnd = WaitForVisibleWindow(proc, TimeSpan.FromSeconds(25));
                    Assert.NotEqual(IntPtr.Zero, mainHwnd);
                    var root = AutomationElement.FromHandle(mainHwnd);

                    var visionToggle = WaitByAutomationId(root, "Anchor_llamavision", TimeSpan.FromSeconds(12), allowOffscreen: true);
                    var toolsToggle = WaitByAutomationId(root, "Anchor_llamatools", TimeSpan.FromSeconds(8), allowOffscreen: true);
                    var embToggle = WaitByAutomationId(root, "Anchor_llamaembeddings", TimeSpan.FromSeconds(8), allowOffscreen: true);
                    var routerToggle = WaitByAutomationId(root, "Anchor_llamarouter", TimeSpan.FromSeconds(8), allowOffscreen: true);
                    var specToggle = WaitByAutomationId(root, "Anchor_llamaspeculative", TimeSpan.FromSeconds(8), allowOffscreen: true);

                    Assert.NotNull(visionToggle);
                    Assert.NotNull(toolsToggle);
                    Assert.NotNull(embToggle);
                    Assert.NotNull(routerToggle);
                    Assert.NotNull(specToggle);

                    ScrollIntoView(visionToggle!);
                    Thread.Sleep(300);
                    CaptureShotIfConfigured(shotDir, "01-settings-llama-features");

                    // Toggle speculative decoding ON and verify draft model ComboBox appears
                    EnsureToggledOn(specToggle!);
                    var draftCombo = WaitByAutomationId(root, "Anchor_llamadraft", TimeSpan.FromSeconds(8), allowOffscreen: true);
                    Assert.NotNull(draftCombo);
                    ScrollIntoView(draftCombo!);
                    Thread.Sleep(300);
                    CaptureShotIfConfigured(shotDir, "02-settings-llama-speculative-draft");

                    // Navigate to Models page
                    RedirectPage(sandbox.ExePath, sandbox.StateDir, sandbox.TestDataRoot, "models");
                    var modelsTab = WaitByAutomationId(root, "ModelsBrowseTab", TimeSpan.FromSeconds(10), allowOffscreen: true);
                    Assert.NotNull(modelsTab);
                    Thread.Sleep(400);
                    CaptureShotIfConfigured(shotDir, "03-models-page");
                }
                finally
                {
                    StopProcessCleanly(proc);
                    _ = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                }
            }

            // 2. RTL (ar-SA) + Dark theme verification
            using (var rtlSandbox = new AppSandbox(exe))
            {
                var args = new List<string>
                {
                    "--offscreen",
                    "--skip-first-run",
                    "--no-activate",
                    "--fake=loaded",
                    "--lang=ar-SA",
                    "--theme=dark",
                    "--width=1100",
                    "--height=820",
                    "--page=settings/speed/llamafeatures",
                };
                if (!string.IsNullOrWhiteSpace(shotDir))
                {
                    args.Add($"--shot-dir={shotDir}");
                }

                using var proc = LaunchApp(rtlSandbox.ExePath, rtlSandbox.StateDir, rtlSandbox.TestDataRoot, [.. args]);
                using var watchdog = StartWatchdog(proc, PerTestTimeout);
                try
                {
                    var mainHwnd = WaitForVisibleWindow(proc, TimeSpan.FromSeconds(25));
                    Assert.NotEqual(IntPtr.Zero, mainHwnd);
                    var root = AutomationElement.FromHandle(mainHwnd);

                    var visionToggle = WaitByAutomationId(root, "Anchor_llamavision", TimeSpan.FromSeconds(12), allowOffscreen: true);
                    Assert.NotNull(visionToggle);
                    ScrollIntoView(visionToggle!);
                    Thread.Sleep(300);
                    CaptureShotIfConfigured(shotDir, "04-rtl-dark-llama-features");
                }
                finally
                {
                    StopProcessCleanly(proc);
                    _ = WaitForZeroVisibleTopLevelWindows(proc.Id, TimeSpan.FromSeconds(5));
                }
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

        Assert.True(File.Exists(png), $"Expected screenshot '{png}' to be written.");
    }

    private static void RedirectPage(string exePath, string stateDir, string testDataRoot, string page)
    {
        using var nav = LaunchApp(exePath, stateDir, testDataRoot, "--no-activate", $"--page={page}");
        Assert.True(nav.WaitForExit(10_000), $"Page redirect --page={page} did not exit promptly.");
        Thread.Sleep(400);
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

    private static void ScrollIntoView(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var obj) && obj is ScrollItemPattern scrollItem)
        {
            try { scrollItem.ScrollIntoView(); }
            catch { }
        }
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

        if (toggle.TryGetCurrentPattern(InvokePattern.Pattern, out var invObj) && invObj is InvokePattern invoke)
        {
            invoke.Invoke();
        }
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

    private static Process LaunchApp(string exePath, string stateDir, string testDataRoot, params string[] extraArgs)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
        };
        psi.Environment["PORTALAIHOST_TEST_DATA_ROOT"] = testDataRoot;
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
        public string TestDataRoot { get; }

        public AppSandbox(string sourceExe)
        {
            _rootDir = Path.Combine(Path.GetTempPath(), "pah-llama-visualqa-" + Guid.NewGuid().ToString("N"));
            var appDir = Path.Combine(_rootDir, "app");
            StateDir = Path.Combine(_rootDir, "state");
            TestDataRoot = Path.Combine(_rootDir, "data");
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(StateDir);
            Directory.CreateDirectory(TestDataRoot);
            File.WriteAllText(Path.Combine(TestDataRoot, ".portal-ai-host-test-root"), "test");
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
