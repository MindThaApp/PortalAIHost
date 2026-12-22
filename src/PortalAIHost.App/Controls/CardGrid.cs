using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace PortalAIHost.App.Controls;

/// <summary>
/// Lays cards out in columns that reflow with the width: as many columns as fit (at most <see cref="MaxColumns"/>), each
/// at least <see cref="MinColumnWidth"/> wide, and one column when the window is narrow. A row is as tall as its tallest
/// card, so large text never clips. Start and end follow the flow direction, so it mirrors in right-to-left languages.
/// </summary>
public sealed class CardGrid : Panel
{
    public double MinColumnWidth { get; set; } = 340;

    public int MaxColumns { get; set; } = 2;

    /// <summary>A dependency property so XAML can bind it (a binding to a plain CLR property throws when the page loads).</summary>
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(CardGrid), new PropertyMetadata(12d, OnSpacingChanged));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private static void OnSpacingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((Panel)d).InvalidateMeasure();

    private int Columns(double width)
    {
        if (double.IsInfinity(width)) return 1;
        var fit = (int)Math.Floor((width + Spacing) / (MinColumnWidth + Spacing));
        return Math.Clamp(fit, 1, Math.Max(1, MaxColumns));
    }

    protected override Size MeasureOverride(Size available)
    {
        var columns = Columns(available.Width);
        var cell = double.IsInfinity(available.Width) ? double.PositiveInfinity : (available.Width - Spacing * (columns - 1)) / columns;
        foreach (var child in Children) child.Measure(new Size(cell, double.PositiveInfinity)); // collapsed ones too: one shown later must not stay 0x0
        var visible = Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        double height = 0;
        for (var row = 0; row * columns < visible.Count; row++)
        {
            double rowHeight = 0;
            for (var col = 0; col < columns && row * columns + col < visible.Count; col++)
            {
                var child = visible[row * columns + col];
                child.Measure(new Size(cell, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }

            height += rowHeight + (row > 0 ? Spacing : 0);
        }

        return new Size(double.IsInfinity(available.Width) ? 0 : available.Width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var columns = Columns(final.Width);
        var cell = (final.Width - Spacing * (columns - 1)) / columns;
        var visible = Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        double y = 0;
        for (var row = 0; row * columns < visible.Count; row++)
        {
            double rowHeight = 0;
            for (var col = 0; col < columns && row * columns + col < visible.Count; col++)
                rowHeight = Math.Max(rowHeight, visible[row * columns + col].DesiredSize.Height);
            for (var col = 0; col < columns && row * columns + col < visible.Count; col++)
                visible[row * columns + col].Arrange(new Rect(col * (cell + Spacing), y, cell, rowHeight));
            y += rowHeight + Spacing;
        }

        return final;
    }
}

/// <summary>Chips side by side, wrapping onto the next line when the width runs out.</summary>
public sealed class ChipWrap : Panel
{
    /// <summary>A dependency property so XAML can bind it (a binding to a plain CLR property throws when the page loads).</summary>
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(ChipWrap), new PropertyMetadata(8d, OnSpacingChanged));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private static void OnSpacingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((Panel)d).InvalidateMeasure();

    protected override Size MeasureOverride(Size available)
    {
        double x = 0, y = 0, rowHeight = 0, widest = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(available.Width, double.PositiveInfinity)); // collapsed ones too: one shown later must not stay 0x0
            if (child.Visibility != Visibility.Visible) continue;
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > available.Width)
            {
                x = 0;
                y += rowHeight + Spacing;
                rowHeight = 0;
            }

            x += size.Width + Spacing;
            rowHeight = Math.Max(rowHeight, size.Height);
            widest = Math.Max(widest, x - Spacing);
        }

        return new Size(double.IsInfinity(available.Width) ? widest : Math.Min(available.Width, widest), y + rowHeight);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0, y = 0, rowHeight = 0;
        foreach (var child in Children)
        {
            if (child.Visibility != Visibility.Visible) continue;
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > final.Width)
            {
                x = 0;
                y += rowHeight + Spacing;
                rowHeight = 0;
            }

            child.Arrange(new Rect(x, y, size.Width, size.Height));
            x += size.Width + Spacing;
            rowHeight = Math.Max(rowHeight, size.Height);
        }

        return final;
    }
}
