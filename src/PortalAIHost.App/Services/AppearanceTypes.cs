using System.Text.Json;
using System.Text.Json.Serialization;

namespace PortalAIHost.App.Services;

public enum ThemeChoice { System, Light, Dark }
public enum MaterialChoice { Mica, Acrylic, Solid }
public enum CornerChoice { Rounded, Square, ExtraRound }

/// <summary>
/// Four toolbar/button density presets across the Portal fleet.
/// <see cref="Compact"/> is the default and is measurably tighter than the legacy Standard baseline.
/// </summary>
[JsonConverter(typeof(DensityChoiceJsonConverter))]
public enum DensityChoice
{
    Dense,
    Compact,
    Comfortable,
    Spacious,
}

public enum MotionChoice { FollowWindows, Reduced, Off }

/// <summary>
/// Reads <see cref="DensityChoice"/> tolerantly from JSON so legacy settings saved as "Standard"
/// migrate cleanly to <see cref="DensityChoice.Compact"/> without throwing or resetting other preferences.
/// </summary>
public sealed class DensityChoiceJsonConverter : JsonConverter<DensityChoice>
{
    public override DensityChoice Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString()?.Trim();
            if (string.IsNullOrEmpty(raw)) return DensityChoice.Compact;
            if (raw.Equals("Standard", StringComparison.OrdinalIgnoreCase)) return DensityChoice.Compact;
            if (Enum.TryParse<DensityChoice>(raw, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
                return parsed;
            return DensityChoice.Compact;
        }

        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var num))
        {
            var choice = (DensityChoice)num;
            return Enum.IsDefined(choice) ? choice : DensityChoice.Compact;
        }

        return DensityChoice.Compact;
    }

    public override void Write(Utf8JsonWriter writer, DensityChoice value, JsonSerializerOptions options) =>
        writer.WriteStringValue((Enum.IsDefined(value) ? value : DensityChoice.Compact).ToString());
}

/// <summary>
/// Shared header, toolbar, button, and card sizing tokens for a <see cref="DensityChoice"/>.
/// Strictly monotonic: Dense &lt; Compact &lt; Comfortable &lt; Spacious, with Compact visibly smaller than the legacy baseline.
/// </summary>
public sealed record DensityTokens(
    double HeaderHeight,
    double AppMenuButtonSize,
    double AppMenuIconSize,
    double PaletteButtonHeight,
    double PaletteButtonPaddingX,
    double PaletteButtonRadius,
    double ButtonMinHeight,
    double ButtonPaddingX,
    double ButtonPaddingTop,
    double ButtonPaddingBottom,
    double IconButtonMinWidth,
    double InfoTipButtonSize,
    double ButtonIconSize,
    double ButtonSpacing,
    double ChipPaddingX,
    double ChipPaddingY,
    double CardPadding,
    double RowGap,
    double PagePaddingX,
    double PagePaddingY,
    double ListRowMinHeight,
    double ButtonFontSize);

/// <summary>How the window looks. Defaults follow the shared design tokens; every value can be changed in Settings.</summary>
public sealed record AppearancePrefs
{
    /// <summary>Schema version for <see cref="Density"/>; stamps migrated settings files on save.</summary>
    public const int CurrentDensityVersion = 2;

    public ThemeChoice Theme { get; init; } = ThemeChoice.System;
    public MaterialChoice Material { get; init; } = MaterialChoice.Mica;
    public CornerChoice Corners { get; init; } = CornerChoice.Rounded;
    [JsonConverter(typeof(DensityChoiceJsonConverter))]
    public DensityChoice Density { get; init; } = DensityChoice.Compact;
    public int? DensityVersion { get; init; } = CurrentDensityVersion;

    /// <summary>In-app text size step on top of Windows text scaling: 0 = normal, 1 = larger, 2 = largest.</summary>
    public int TextStep { get; init; }

    public MotionChoice Motion { get; init; } = MotionChoice.FollowWindows;

    public static AppearancePrefs Default { get; } = new();

    /// <summary>
    /// Normalizes enum values, preserves valid choices, and stamps <see cref="DensityVersion"/>
    /// after migrating legacy saved files.
    /// </summary>
    public AppearancePrefs Normalized() => this with
    {
        Theme = Enum.IsDefined(Theme) ? Theme : ThemeChoice.System,
        Material = Enum.IsDefined(Material) ? Material : MaterialChoice.Mica,
        Corners = Enum.IsDefined(Corners) ? Corners : CornerChoice.Rounded,
        Density = Enum.IsDefined(Density) ? Density : DensityChoice.Compact,
        DensityVersion = CurrentDensityVersion,
        TextStep = Math.Clamp(TextStep, 0, 2),
        Motion = Enum.IsDefined(Motion) ? Motion : MotionChoice.FollowWindows,
    };
}

/// <summary>Pure rules that turn the choices into numbers, so they can be tested without a window.</summary>
public static class AppearanceMath
{
    private static readonly DensityTokens DenseTokens = new(
        HeaderHeight: 32,
        AppMenuButtonSize: 26,
        AppMenuIconSize: 18,
        PaletteButtonHeight: 24,
        PaletteButtonPaddingX: 8,
        PaletteButtonRadius: 12,
        ButtonMinHeight: 24,
        ButtonPaddingX: 6,
        ButtonPaddingTop: 1,
        ButtonPaddingBottom: 1,
        IconButtonMinWidth: 26,
        InfoTipButtonSize: 22,
        ButtonIconSize: 13,
        ButtonSpacing: 4,
        ChipPaddingX: 8,
        ChipPaddingY: 2,
        CardPadding: 10,
        RowGap: 6,
        PagePaddingX: 20,
        PagePaddingY: 16,
        ListRowMinHeight: 28,
        ButtonFontSize: 12);

    private static readonly DensityTokens CompactTokens = new(
        HeaderHeight: 36,
        AppMenuButtonSize: 28,
        AppMenuIconSize: 20,
        PaletteButtonHeight: 26,
        PaletteButtonPaddingX: 9,
        PaletteButtonRadius: 13,
        ButtonMinHeight: 26,
        ButtonPaddingX: 8,
        ButtonPaddingTop: 2,
        ButtonPaddingBottom: 3,
        IconButtonMinWidth: 28,
        InfoTipButtonSize: 24,
        ButtonIconSize: 14,
        ButtonSpacing: 5,
        ChipPaddingX: 10,
        ChipPaddingY: 3,
        CardPadding: 12,
        RowGap: 8,
        PagePaddingX: 24,
        PagePaddingY: 18,
        ListRowMinHeight: 32,
        ButtonFontSize: 13);

    private static readonly DensityTokens ComfortableTokens = new(
        HeaderHeight: 40,
        AppMenuButtonSize: 32,
        AppMenuIconSize: 24,
        PaletteButtonHeight: 28,
        PaletteButtonPaddingX: 10,
        PaletteButtonRadius: 14,
        ButtonMinHeight: 32,
        ButtonPaddingX: 11,
        ButtonPaddingTop: 5,
        ButtonPaddingBottom: 6,
        IconButtonMinWidth: 34,
        InfoTipButtonSize: 28,
        ButtonIconSize: 16,
        ButtonSpacing: 8,
        ChipPaddingX: 12,
        ChipPaddingY: 4,
        CardPadding: 16,
        RowGap: 10,
        PagePaddingX: 32,
        PagePaddingY: 24,
        ListRowMinHeight: 36,
        ButtonFontSize: 14);

    private static readonly DensityTokens SpaciousTokens = new(
        HeaderHeight: 44,
        AppMenuButtonSize: 36,
        AppMenuIconSize: 26,
        PaletteButtonHeight: 32,
        PaletteButtonPaddingX: 12,
        PaletteButtonRadius: 16,
        ButtonMinHeight: 38,
        ButtonPaddingX: 14,
        ButtonPaddingTop: 8,
        ButtonPaddingBottom: 8,
        IconButtonMinWidth: 40,
        InfoTipButtonSize: 34,
        ButtonIconSize: 18,
        ButtonSpacing: 10,
        ChipPaddingX: 14,
        ChipPaddingY: 6,
        CardPadding: 24,
        RowGap: 14,
        PagePaddingX: 40,
        PagePaddingY: 30,
        ListRowMinHeight: 42,
        ButtonFontSize: 14);

    public static DensityTokens Tokens(DensityChoice d) => d switch
    {
        DensityChoice.Dense => DenseTokens,
        DensityChoice.Comfortable => ComfortableTokens,
        DensityChoice.Spacious => SpaciousTokens,
        _ => CompactTokens,
    };

    public static double CardRadius(CornerChoice c) => c switch { CornerChoice.Square => 0, CornerChoice.ExtraRound => 16, _ => 8 };

    public static double ControlRadius(CornerChoice c) => c switch { CornerChoice.Square => 0, CornerChoice.ExtraRound => 8, _ => 4 };

    public static double CardPadding(DensityChoice d) => Tokens(d).CardPadding;

    public static double RowGap(DensityChoice d) => Tokens(d).RowGap;

    /// <summary>Body text size for a step (the Windows default is 14).</summary>
    public static double BodyFontSize(int step) => 14 * (1 + 0.12 * Math.Clamp(step, 0, 2));

    /// <summary>Button text size combining density preset and user text scaling (respects the 12 px floor).</summary>
    public static double ButtonFontSize(DensityChoice d, int textStep) =>
        Math.Max(12, Math.Round(Tokens(d).ButtonFontSize * (BodyFontSize(textStep) / 14.0), 1));

    /// <summary>True when slides and fades should be skipped: the user asked for it, or Windows has animations off.</summary>
    public static bool ReducedMotion(MotionChoice choice, bool windowsAnimationsOn) =>
        choice != MotionChoice.FollowWindows || !windowsAnimationsOn;

    /// <summary>
    /// Resolves the effective backdrop material kind for a window.
    /// Windows High Contrast always forces a plain <see cref="MaterialChoice.Solid"/> surface.
    /// </summary>
    public static MaterialChoice EffectiveMaterial(MaterialChoice material, bool highContrast) =>
        highContrast || material == MaterialChoice.Solid
            ? MaterialChoice.Solid
            : material == MaterialChoice.Acrylic
                ? MaterialChoice.Acrylic
                : MaterialChoice.Mica;

    /// <summary>
    /// Returns true only when the active backdrop kind differs from the desired effective material,
    /// so colour or theme notifications keep the existing backdrop intact.
    /// </summary>
    public static bool NeedsBackdropSwap(MaterialChoice currentKind, MaterialChoice desiredMaterial, bool highContrast) =>
        currentKind != EffectiveMaterial(desiredMaterial, highContrast);
}

/// <summary>
/// Live UI density preference shared between the header/toolbar context menus, App menu, and Settings &gt; Appearance.
/// </summary>
public static class DensityPreference
{
    public static DensityChoice Current { get; private set; } = DensityChoice.Compact;

    public static DensityTokens Tokens => AppearanceMath.Tokens(Current);

    public static event EventHandler? Changed;

    /// <summary>Raised when a toolbar/header context menu or App menu submenu requests a density change.</summary>
    public static event EventHandler<DensityChoice>? ChangeRequested;

    public static void Set(DensityChoice density)
    {
        var normalized = Enum.IsDefined(density) ? density : DensityChoice.Compact;
        if (normalized == Current) return;
        Current = normalized;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Requests a density change from a toolbar/header menu; falls back to <see cref="Set"/> when no host listens.</summary>
    public static void RequestChange(DensityChoice density)
    {
        var normalized = Enum.IsDefined(density) ? density : DensityChoice.Compact;
        if (ChangeRequested is { } handlers)
        {
            handlers.Invoke(null, normalized);
        }
        else
        {
            Set(normalized);
        }
    }
}

/// <summary>Applies appearance choices to the live window. Implemented by the window; tests use a recorder.</summary>
public interface IAppearanceApplier
{
    void Apply(AppearancePrefs prefs);
}
