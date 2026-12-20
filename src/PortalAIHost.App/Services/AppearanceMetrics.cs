using System.ComponentModel;
using Microsoft.UI.Xaml;

namespace PortalAIHost.App.Services;

/// <summary>
/// Live card, header, toolbar, and button sizing metrics bound by XAML styles and views,
/// so switching density in Settings or via a toolbar context menu updates the entire window at once.
/// </summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed class AppearanceMetrics : INotifyPropertyChanged
{
    public static AppearanceMetrics Instance { get; private set; } = new();

    public AppearanceMetrics()
    {
        Instance = this;
        ApplyValues(AppearancePrefs.Default);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CornerRadius CardRadius { get; private set; } = new(8);
    public CornerRadius ControlRadius { get; private set; } = new(4);
    public Thickness CardPadding { get; private set; } = new(12);
    public double HeaderHeight { get; private set; } = 36;
    public double AppMenuButtonSize { get; private set; } = 28;
    public double AppMenuIconSize { get; private set; } = 20;
    public double PaletteButtonHeight { get; private set; } = 26;
    public Thickness PaletteButtonPadding { get; private set; } = new(9, 0, 9, 0);
    public CornerRadius PaletteButtonRadius { get; private set; } = new(13);
    public double ButtonMinHeight { get; private set; } = 26;
    public Thickness ButtonPadding { get; private set; } = new(8, 2, 8, 3);
    public double IconButtonMinWidth { get; private set; } = 28;
    public double InfoTipButtonSize { get; private set; } = 24;
    public double ButtonIconSize { get; private set; } = 14;
    public double ButtonSpacing { get; private set; } = 5;
    public Thickness ChipPadding { get; private set; } = new(10, 3, 10, 3);
    public Thickness PagePadding { get; private set; } = new(24, 18, 24, 18);
    public double RowGap { get; private set; } = 8;
    public double ListRowMinHeight { get; private set; } = 32;
    public double ButtonFontSize { get; private set; } = 13;
    public Thickness CardMargin { get; private set; } = new(0, 0, 0, 8);

    public void Set(AppearancePrefs p)
    {
        ApplyValues(p);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private void ApplyValues(AppearancePrefs p)
    {
        var t = AppearanceMath.Tokens(p.Density);
        CardRadius = new CornerRadius(AppearanceMath.CardRadius(p.Corners));
        ControlRadius = new CornerRadius(AppearanceMath.ControlRadius(p.Corners));
        CardPadding = new Thickness(t.CardPadding);
        HeaderHeight = t.HeaderHeight;
        AppMenuButtonSize = t.AppMenuButtonSize;
        AppMenuIconSize = t.AppMenuIconSize;
        PaletteButtonHeight = t.PaletteButtonHeight;
        PaletteButtonPadding = new Thickness(t.PaletteButtonPaddingX, 0, t.PaletteButtonPaddingX, 0);
        PaletteButtonRadius = new CornerRadius(t.PaletteButtonRadius);
        ButtonMinHeight = t.ButtonMinHeight;
        ButtonPadding = new Thickness(t.ButtonPaddingX, t.ButtonPaddingTop, t.ButtonPaddingX, t.ButtonPaddingBottom);
        IconButtonMinWidth = t.IconButtonMinWidth;
        InfoTipButtonSize = t.InfoTipButtonSize;
        ButtonIconSize = t.ButtonIconSize;
        ButtonSpacing = t.ButtonSpacing;
        ChipPadding = new Thickness(t.ChipPaddingX, t.ChipPaddingY, t.ChipPaddingX, t.ChipPaddingY);
        PagePadding = new Thickness(t.PagePaddingX, t.PagePaddingY, t.PagePaddingX, t.PagePaddingY);
        RowGap = t.RowGap;
        ListRowMinHeight = t.ListRowMinHeight;
        ButtonFontSize = AppearanceMath.ButtonFontSize(p.Density, p.TextStep);
        CardMargin = new Thickness(0, 0, 0, RowGap);
    }
}
