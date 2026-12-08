using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace PortalAIHost.App.Services;

/// <summary>Applies the UI language's layout direction to window content, flyouts, and dialogs.</summary>
public static class UiDirection
{
    private const uint MuiLanguageName = 0x08;

    private static string? _languageOverride;

    /// <summary>Explicit language override active for this process (packaged or unpackaged).</summary>
    public static string? LanguageOverride => _languageOverride;

    /// <summary>Effective BCP-47 language tag used for direction and resource lookup.</summary>
    public static string? ActiveLanguage
    {
        get
        {
            string? primaryOverride = null;
            string? systemLang = null;
            try
            {
                primaryOverride = Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride;
                var languages = Windows.Globalization.ApplicationLanguages.Languages;
                if (languages.Count > 0) systemLang = languages[0];
            }
            catch
            {
                // Unpackaged or early start: fall back to explicit override or thread culture.
            }

            return UiDirectionRule.ResolveLanguage(
                _languageOverride,
                primaryOverride,
                systemLang,
                CultureInfo.CurrentUICulture.Name);
        }
    }

    public static FlowDirection Current =>
        UiDirectionRule.IsRightToLeft(ActiveLanguage) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>
    /// Applies a process-wide UI language override so both packaged and unpackaged runs (including MRT Core
    /// <c>x:Uid</c> lookups and <see cref="Current"/>) honor the chosen locale.
    /// </summary>
    public static void SetLanguageOverride(string? language)
    {
        var normalized = string.IsNullOrWhiteSpace(language) ? null : language.Trim();
        _languageOverride = normalized;

        if (normalized is null) return;

        try
        {
            var culture = CultureInfo.GetCultureInfo(normalized);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
        catch (CultureNotFoundException)
        {
        }

        try
        {
            // Multi-sz buffer: "<tag>\0\0". Ensures Win32 thread UI language matches the override when unpackaged.
            _ = SetThreadPreferredUILanguages(MuiLanguageName, normalized + "\0\0", out _);
        }
        catch
        {
        }
    }

    public static void Apply(FrameworkElement? element)
    {
        if (element is not null) element.FlowDirection = Current;
    }

    public static void Apply(Window window) => Apply(window.Content as FrameworkElement);

    public static void ApplyToFlyout(FlyoutBase? flyout)
    {
        if (flyout is MenuFlyout menu)
        {
            foreach (var item in menu.Items)
            {
                item.FlowDirection = Current;
            }
        }
        else if (flyout is Flyout f && f.Content is FrameworkElement fe)
        {
            fe.FlowDirection = Current;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadPreferredUILanguages(uint dwFlags, string? pwszLanguagesBuffer, out uint pulNumLanguages);
}
