using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace PortalAIHost.App.Controls;

/// <summary>
/// A settings row of two children: the text block first, the control second. They sit side by side while the
/// text keeps a readable width, and the control drops under the text when the window is narrow or the text is large.
/// Start and end follow the flow direction, so the row mirrors in right-to-left languages.
/// </summary>
public sealed class SettingRow : Panel
{
    /// <summary>The smallest width the text may be squeezed to before the control moves below it.</summary>
    public double TextMinWidth { get; set; } = 200;

    /// <summary>Space between the text and the control.</summary>
    public double Spacing { get; set; } = 16;

    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count == 0) return new Size(0, 0);
        var text = Children[0];
        if (Children.Count == 1)
        {
            text.Measure(available);
            return text.DesiredSize;
        }

        var control = Children[1];
        control.Measure(new Size(double.PositiveInfinity, available.Height));
        var side = FitsBeside(available.Width, control, out var controlWidth);
        if (side)
        {
            control.Measure(new Size(controlWidth, available.Height));
            var gap = controlWidth > 0 ? Spacing : 0;
            text.Measure(new Size(double.IsInfinity(available.Width) ? available.Width : Math.Max(0, available.Width - controlWidth - gap), available.Height));
            var width = text.DesiredSize.Width + gap + controlWidth;
            return new Size(double.IsInfinity(available.Width) ? width : Math.Min(available.Width, width), Math.Max(text.DesiredSize.Height, control.DesiredSize.Height));
        }

        text.Measure(available);
        control.Measure(new Size(available.Width, double.PositiveInfinity));
        return new Size(available.Width, text.DesiredSize.Height + Spacing + control.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Children.Count == 0) return final;
        var text = Children[0];
        if (Children.Count == 1)
        {
            text.Arrange(new Rect(0, 0, final.Width, final.Height));
            return final;
        }

        var control = Children[1];
        if (FitsBeside(final.Width, control, out var controlWidth))
        {
            var gap = controlWidth > 0 ? Spacing : 0;
            var textWidth = Math.Max(0, final.Width - controlWidth - gap);
            text.Arrange(new Rect(0, 0, textWidth, final.Height));
            var y = Math.Max(0, (final.Height - control.DesiredSize.Height) / 2);
            control.Arrange(new Rect(final.Width - controlWidth, y, controlWidth, Math.Min(final.Height, control.DesiredSize.Height)));
        }
        else
        {
            var textHeight = text.DesiredSize.Height;
            text.Arrange(new Rect(0, 0, final.Width, textHeight));
            var top = textHeight + Spacing;
            control.Arrange(new Rect(0, top, Math.Min(final.Width, control.DesiredSize.Width), Math.Max(0, final.Height - top)));
        }

        return final;
    }

    private bool FitsBeside(double available, UIElement control, out double controlWidth)
    {
        controlWidth = control.Visibility == Visibility.Collapsed ? 0 : control.DesiredSize.Width;
        if (controlWidth == 0 || double.IsInfinity(available)) return true;
        return available - controlWidth - Spacing >= TextMinWidth;
    }
}
