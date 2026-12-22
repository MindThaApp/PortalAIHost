using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace PortalAIHost.App;

/// <summary>Single instance: a second launch hands its activation to the running window and exits.</summary>
public static class Program
{
    public const string InstanceKey = "main";
    private const uint AsfwAny = unchecked((uint)-1);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    [STAThread]
    private static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        AppOptions.Parse(args);
        if (AppOptions.LanguageOverride is { Length: > 0 } langOverride)
        {
            Services.UiDirection.SetLanguageOverride(langOverride);
        }
        if (RedirectToRunningInstance())
            return 0;

        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }

    internal static string ComputeInstanceKey(string? testDataRoot = null, string? stateFolder = null)
    {
#if DEBUG
        return Services.SingleInstanceKey.Compute(testDataRoot, stateFolder ?? AppOptions.StateFolder);
#else
        return Services.SingleInstanceKey.Compute(testDataRoot, null);
#endif
    }

    private static bool RedirectToRunningInstance()
    {
        var instanceKey = ComputeInstanceKey();
        var keyInstance = AppInstance.FindOrRegisterForKey(instanceKey);
        if (keyInstance.IsCurrent)
            return false;

        _ = AllowSetForegroundWindow(AsfwAny);
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        // Redirect off the STA thread; the wait keeps pumping COM so the call can complete.
        try
        {
            Task.Run(() => keyInstance.RedirectActivationToAsync(activation).AsTask()).Wait(TimeSpan.FromSeconds(10));
        }
        catch (AggregateException)
        {
        }
        return true;
    }
}

/// <summary>Command-line switches. Only used for development and checks.</summary>
public static class AppOptions
{
    /// <summary>Use the scripted fake host instead of the real one: --fake or --fake=loaded.</summary>
    public static Services.FakeScenario? Fake { get; private set; }

    /// <summary>Show accented, longer text so missing or clipped strings are easy to spot.</summary>
    public static bool PseudoLoc { get; private set; }

    /// <summary>Move the window off the visible screen (used by automated checks).</summary>
    public static bool OffScreen { get; private set; }

    /// <summary>Open this page first: home, models, apps, tryit, settings.</summary>
    public static string? StartPage { get; private set; }

    /// <summary>Sets the page the next window opens on (a link or a second launch asked for it).</summary>
    public static void SetStartPage(string? page) => StartPage = page;

    /// <summary>Where the tray icon was clicked (screen pixels) when the host started this window for the pop-up.</summary>
    public static (int X, int Y)? TrayPopup { get; private set; }

    /// <summary>Folder watched for take-NAME.txt files; each one makes the window save NAME.png (used by automated checks).</summary>
    public static string? ShotDir { get; private set; }

    /// <summary>Check-only: force the theme (light or dark) for this run without saving it.</summary>
    public static string? ThemeOverride { get; private set; }

    /// <summary>Check-only: scale the welcome text (for example 2 for a 200 % text-size look) without changing Windows settings.</summary>
    public static double? TextScale { get; private set; }

    /// <summary>Applies the check-only theme override to the saved choices.</summary>
    public static Services.AppearancePrefs WithOverrides(Services.AppearancePrefs prefs) => ThemeOverride switch
    {
        "light" => prefs with { Theme = Services.ThemeChoice.Light },
        "dark" => prefs with { Theme = Services.ThemeChoice.Dark },
        _ => prefs,
    };

    /// <summary>Check-only: keep the window's own state (welcome done, appearance) in this folder instead of the per-user one.</summary>
    public static string? StateFolder { get; private set; }

    /// <summary>Treat first-run setup as already done.</summary>
    public static bool SkipFirstRun { get; private set; }

    /// <summary>Test runs: show windows without activating them, so a check never takes the keyboard (debug builds only).</summary>
    public static bool NoActivate { get; private set; }

    /// <summary>Check-only: force a UI language tag (e.g. ar-SA, de-DE, ru-RU) without saving it (debug builds only).</summary>
    public static string? LanguageOverride { get; private set; }

    /// <summary>Check-only: initial MainWindow width in DIPs/pixels (debug builds only).</summary>
    public static int? WindowWidth { get; private set; }

    /// <summary>Check-only: initial MainWindow height in DIPs/pixels (debug builds only).</summary>
    public static int? WindowHeight { get; private set; }

    /// <summary>Check-only: trigger the client-mode fallback prompt InfoBar in fake host mode (debug builds only).</summary>
    public static bool FallbackPrompt { get; private set; }

    /// <summary>Check-only: raise one cloud price confirmation in fake host mode (debug builds only).</summary>
    public static bool CloudConfirmDemo { get; private set; }

    /// <summary>Check-only: draws every page and writes contrast.txt into the state folder (debug builds only, requires an isolated state folder).</summary>
    public static bool ContrastCheck { get; private set; }

    /// <summary>Check-only: start as if Windows used light or dark theme (debug builds only, requires an isolated state folder).</summary>
    public static Microsoft.UI.Xaml.ApplicationTheme? WindowsTheme { get; private set; }

    public static void Parse(string[] args)
    {
        foreach (var a in args)
        {
            if (a.StartsWith(Services.PageArgs.Switch, StringComparison.OrdinalIgnoreCase)) StartPage = a[Services.PageArgs.Switch.Length..];
            else if (Services.TrayPopupArgs.Find(a) is { } popupAt) TrayPopup = popupAt;
            else if (a.Equals("--offscreen", StringComparison.OrdinalIgnoreCase)) OffScreen = true;
            else if (a.Equals("--no-activate", StringComparison.OrdinalIgnoreCase)) NoActivate = true;
#if DEBUG
            // Development and automated-check switches; Release builds ignore them.
            else if (a.StartsWith("--fake", StringComparison.OrdinalIgnoreCase))
            {
                var name = a.Length > 7 && a[6] == '=' ? a[7..] : "loaded";
                Fake = Enum.TryParse<Services.FakeScenario>(name, true, out var s) ? s : Services.FakeScenario.Loaded;
            }
            else if (a.Equals("--pseudo-loc", StringComparison.OrdinalIgnoreCase)) PseudoLoc = true;
            else if (a.Equals("--skip-first-run", StringComparison.OrdinalIgnoreCase)) SkipFirstRun = true;
            else if (a.Equals("--fallback-prompt", StringComparison.OrdinalIgnoreCase)) FallbackPrompt = true;
            else if (a.Equals("--cloud-confirm", StringComparison.OrdinalIgnoreCase)) CloudConfirmDemo = true;
            else if (a.Equals("--no-activate", StringComparison.OrdinalIgnoreCase)) NoActivate = true;
            else if (a.Equals("--contrast-check", StringComparison.OrdinalIgnoreCase)) ContrastCheck = true;
            else if (a.StartsWith("--windows-theme=", StringComparison.OrdinalIgnoreCase))
                WindowsTheme = a[16..].Equals("dark", StringComparison.OrdinalIgnoreCase)
                    ? Microsoft.UI.Xaml.ApplicationTheme.Dark
                    : Microsoft.UI.Xaml.ApplicationTheme.Light;
            else if (a.StartsWith("--state-dir=", StringComparison.OrdinalIgnoreCase)) StateFolder = a[12..];
            else if (a.StartsWith("--data-root=", StringComparison.OrdinalIgnoreCase)) StateFolder = a[12..];
            else if (a.StartsWith("--shot-dir=", StringComparison.OrdinalIgnoreCase)) ShotDir = a[11..];
            else if (a.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase)) ThemeOverride = a[8..].ToLowerInvariant();
            else if (a.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase))
            {
                var normalized = Services.LanguageCatalog.Normalize(a[7..]);
                LanguageOverride = normalized.Length > 0 ? normalized : a[7..].Trim();
            }
            else if (a.StartsWith("--width=", StringComparison.OrdinalIgnoreCase)
                     && int.TryParse(a[8..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var w))
                WindowWidth = Math.Clamp(w, 320, 3840);
            else if (a.StartsWith("--height=", StringComparison.OrdinalIgnoreCase)
                     && int.TryParse(a[9..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var h))
                WindowHeight = Math.Clamp(h, 320, 2160);
            else if (a.StartsWith("--text-scale=", StringComparison.OrdinalIgnoreCase)
                     && double.TryParse(a[13..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var k))
                TextScale = Math.Clamp(k, 1, 3);
#endif
        }

#if DEBUG
        if (!Portal.AiHost.Core.Shell.ContrastCheckArgs.IsAllowed(args, StateFolder, Environment.GetEnvironmentVariable(Services.SingleInstanceKey.TestRootVariable)))
        {
            WindowsTheme = null;
            ContrastCheck = false;
        }
#endif
    }
}
