using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace PortalAIHost.App.Controls;

/// <summary>
/// Theme-aware brushes for controls built in code. A brush fetched straight from
/// <see cref="Application.Current"/> resources resolves once against the Windows theme and
/// goes stale on theme, accent, or high-contrast switches. These helpers resolve against the
/// element's own theme and re-apply on load, theme change, and system colour changes.
/// </summary>
internal static class ThemeBrush
{
    private static readonly ConditionalWeakTable<FrameworkElement, ElementState> States = new();
    private static readonly AccessibilitySettings Access = new();
    private static readonly object ListenersLock = new();
    private static readonly List<WeakReference<FrameworkElement>> ColorListeners = new();
    private static readonly UISettings? Ui = InitUiSettings();

    private static UISettings? InitUiSettings()
    {
        try
        {
            var ui = new UISettings();
            ui.ColorValuesChanged += OnColorValuesChanged;
            return ui;
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sets <paramref name="property"/> to the named brush now, and re-applies it on
    /// <see cref="FrameworkElement.Loaded"/>, <see cref="FrameworkElement.ActualThemeChanged"/>,
    /// and system colour/high-contrast changes. Rebinding the same property replaces its key in place.
    /// </summary>
    public static T Bind<T>(T element, DependencyProperty property, string brushKey) where T : FrameworkElement
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentException.ThrowIfNullOrEmpty(brushKey);

        var state = States.GetOrCreateValue(element);
        if (!state.Bindings.IsHooked)
        {
            state.Bindings.IsHooked = true;
            state.Dispatcher = element.DispatcherQueue;
            element.Loaded += OnElementLoaded;
            element.ActualThemeChanged += OnActualThemeChanged;
            if (Ui is not null)
            {
                lock (ListenersLock)
                {
                    ColorListeners.Add(new WeakReference<FrameworkElement>(element));
                }
            }
        }

        state.Bindings.Set(property, brushKey);
        if (Resolve(element, brushKey) is { } brush)
        {
            element.SetValue(property, brush);
        }

        return element;
    }

    /// <summary>
    /// Removes a binding so future theme or system colour refreshes do not overwrite a cleared property.
    /// </summary>
    public static void Unbind(FrameworkElement element, DependencyProperty property)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(property);

        if (States.TryGetValue(element, out var state))
        {
            state.Bindings.Remove(property);
        }
    }

    /// <summary>Resolves the named brush for the element's current theme and High Contrast state.</summary>
    public static Brush? Resolve(FrameworkElement element, string brushKey)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentException.ThrowIfNullOrEmpty(brushKey);

        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return null;
        }

        var isDark = ThemeBrushPolicy.ResolveEffectiveIsDark(
            element.RequestedTheme switch
            {
                ElementTheme.Dark => true,
                ElementTheme.Light => false,
                _ => null,
            },
            element.ActualTheme == ElementTheme.Dark);
        var theme = ThemeBrushPolicy.ResolveThemeKey(IsHighContrast(), isDark);

        return ThemeBrushPolicy.ResolveResource(
            resources,
            brushKey,
            theme,
            static (dict, t) => dict.ThemeDictionaries.TryGetValue(t, out var found) ? found as ResourceDictionary : null,
            static dict => dict.MergedDictionaries as IReadOnlyList<ResourceDictionary> ?? [.. dict.MergedDictionaries],
            static (dict, k) => dict.TryGetValue(k, out var value) ? value : null) as Brush;
    }

    private static bool IsHighContrast()
    {
        try
        {
            return Access.HighContrast;
        }
        catch (COMException)
        {
            return false;
        }
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            ApplyAll(element);
        }
    }

    private static void OnActualThemeChanged(FrameworkElement sender, object args) => ApplyAll(sender);

    private static void ApplyAll(FrameworkElement element)
    {
        if (!States.TryGetValue(element, out var state) || state.Bindings.Count == 0)
        {
            return;
        }

        foreach (var entry in state.Bindings.Snapshot())
        {
            if (Resolve(element, entry.Value) is { } brush)
            {
                element.SetValue(entry.Key, brush);
            }
        }
    }

    private static void OnColorValuesChanged(UISettings sender, object args)
    {
        List<FrameworkElement> targets;
        lock (ListenersLock)
        {
            targets = new List<FrameworkElement>(ColorListeners.Count);
            for (var i = ColorListeners.Count - 1; i >= 0; i--)
            {
                if (ColorListeners[i].TryGetTarget(out var target))
                {
                    targets.Add(target);
                }
                else
                {
                    ColorListeners.RemoveAt(i);
                }
            }
        }

        foreach (var target in targets)
        {
            if (!States.TryGetValue(target, out var state) || state.Bindings.Count == 0)
            {
                continue;
            }

            state.Dispatcher?.TryEnqueue(() => ApplyAll(target));
        }
    }

    private sealed class ElementState
    {
        public ThemeBrushBindings<DependencyProperty> Bindings { get; } = new();
        public DispatcherQueue? Dispatcher { get; set; }
    }
}
