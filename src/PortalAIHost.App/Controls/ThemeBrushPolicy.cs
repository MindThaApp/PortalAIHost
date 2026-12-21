namespace PortalAIHost.App.Controls;

/// <summary>
/// Pure theme-dictionary resolution and binding-map logic for code-built brushes.
/// Shared between the WinUI <see cref="ThemeBrush"/> helper and unit tests.
/// </summary>
internal static class ThemeBrushPolicy
{
    public const string HighContrastThemeKey = "HighContrast";
    public const string DarkThemeKey = "Dark";
    public const string LightThemeKey = "Light";
    public const string DefaultThemeKey = "Default";

    /// <summary>
    /// Picks the theme dictionary name for an element, checking High Contrast first so it overrides
    /// both Light and Dark app themes, then the element's own effective dark/light state.
    /// </summary>
    public static string ResolveThemeKey(bool highContrast, bool isDark) =>
        highContrast
            ? HighContrastThemeKey
            : isDark
                ? DarkThemeKey
                : LightThemeKey;

    /// <summary>
    /// Resolves whether an element is effectively dark: an explicit theme override on the element
    /// wins immediately (even before the element is loaded in the visual tree, and even when Windows
    /// uses the opposite theme); otherwise it falls back to the inherited actual theme.
    /// </summary>
    public static bool ResolveEffectiveIsDark(bool? requestedIsDark, bool actualIsDark) =>
        requestedIsDark ?? actualIsDark;

    /// <summary>
    /// Resolves a resource from a dictionary tree: first checking <paramref name="theme"/> across
    /// the root and merged dictionaries (last-merged wins), then <c>Default</c>, then direct keys.
    /// </summary>
    public static object? ResolveResource<TDict>(
        TDict root,
        string key,
        string theme,
        Func<TDict, string, TDict?> getThemeDictionary,
        Func<TDict, IReadOnlyList<TDict>> getMergedDictionaries,
        Func<TDict, string, object?> tryGetDirect) where TDict : class
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentException.ThrowIfNullOrEmpty(theme);

        var hit = FindInThemeDictionaries(root, key, theme, getThemeDictionary, getMergedDictionaries, tryGetDirect);
        if (hit is not null)
        {
            return hit;
        }

        if (!string.Equals(theme, DefaultThemeKey, StringComparison.Ordinal))
        {
            hit = FindInThemeDictionaries(root, key, DefaultThemeKey, getThemeDictionary, getMergedDictionaries, tryGetDirect);
            if (hit is not null)
            {
                return hit;
            }
        }

        return FindDirect(root, key, getMergedDictionaries, tryGetDirect);
    }

    private static object? FindInThemeDictionaries<TDict>(
        TDict dictionary,
        string key,
        string theme,
        Func<TDict, string, TDict?> getThemeDictionary,
        Func<TDict, IReadOnlyList<TDict>> getMergedDictionaries,
        Func<TDict, string, object?> tryGetDirect) where TDict : class
    {
        var themed = getThemeDictionary(dictionary, theme);
        if (themed is not null)
        {
            var found = tryGetDirect(themed, key);
            if (found is not null)
            {
                return found;
            }
        }

        var merged = getMergedDictionaries(dictionary);
        for (var i = merged.Count - 1; i >= 0; i--)
        {
            var found = FindInThemeDictionaries(merged[i], key, theme, getThemeDictionary, getMergedDictionaries, tryGetDirect);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static object? FindDirect<TDict>(
        TDict dictionary,
        string key,
        Func<TDict, IReadOnlyList<TDict>> getMergedDictionaries,
        Func<TDict, string, object?> tryGetDirect) where TDict : class
    {
        var direct = tryGetDirect(dictionary, key);
        if (direct is not null)
        {
            return direct;
        }

        var merged = getMergedDictionaries(dictionary);
        for (var i = merged.Count - 1; i >= 0; i--)
        {
            var found = FindDirect(merged[i], key, getMergedDictionaries, tryGetDirect);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}

/// <summary>
/// Tracks property-to-brush-key bindings for one element so rebinding replaces the key in place
/// and unbinding stops future theme/accent refreshes from overwriting cleared properties.
/// </summary>
internal sealed class ThemeBrushBindings<TProperty> where TProperty : notnull
{
    private readonly Dictionary<TProperty, string> _keys = new();

    public bool IsHooked { get; set; }

    public int Count => _keys.Count;

    public void Set(TProperty property, string brushKey) => _keys[property] = brushKey;

    public bool Remove(TProperty property) => _keys.Remove(property);

    public IReadOnlyList<KeyValuePair<TProperty, string>> Snapshot()
    {
        if (_keys.Count == 0)
        {
            return [];
        }

        var copy = new KeyValuePair<TProperty, string>[_keys.Count];
        var i = 0;
        foreach (var entry in _keys)
        {
            copy[i++] = entry;
        }

        return copy;
    }
}
