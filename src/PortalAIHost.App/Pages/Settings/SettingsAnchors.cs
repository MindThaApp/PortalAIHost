using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.Pages.Settings;

/// <summary>
/// Brings one setting of a topic page into view: opens any Fine-tune expander on the way, scrolls to it, puts the focus on
/// the control and lights its card for a moment. A setting's anchor is the name of its element, written
/// <c>Anchor_&lt;anchor&gt;</c> in the page's XAML (a test checks every indexed anchor is there).
/// </summary>
internal static class SettingsAnchors
{
    private static readonly UISettings Ui = new();

    /// <summary>The app's Motion choice read live, together with the Windows animation setting.</summary>
    public static bool ReducedMotion =>
        AppearanceMath.ReducedMotion(AppServices.Shell.State.Appearance.Motion, Ui.AnimationsEnabled);

    /// <summary>Finds the element for the anchor, or null when this page has none of that name.</summary>
    public static FrameworkElement? Find(FrameworkElement topic, string? anchor) =>
        string.IsNullOrEmpty(anchor) ? null : topic.FindName("Anchor_" + anchor) as FrameworkElement;

    /// <summary>Opens the part of the page the anchor names. Unknown anchors are ignored.</summary>
    public static void Show(FrameworkElement topic, string? anchor)
    {
        var target = Find(topic, anchor);
        if (target is null) return;
        // Fine-tune (and any other expander around the setting) opens first; the controls inside need one layout pass.
        for (DependencyObject? p = target; p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is Expander { IsExpanded: false } ex) ex.IsExpanded = true;
        topic.UpdateLayout();
        topic.DispatcherQueue.TryEnqueue(() =>
        {
            var reduced = ReducedMotion;
            target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = !reduced, VerticalAlignmentRatio = 0.25 });
            (FirstFocusable(target) ?? FirstFocusable(CardOf(target)))?.Focus(FocusState.Programmatic);
            Highlight(CardOf(target) ?? target, reduced);
        });
    }

    // The card around a setting: the card border, or the Fine-tune expander when the setting sits inside one.
    private static FrameworkElement? CardOf(FrameworkElement element)
    {
        var card = Application.Current.Resources.TryGetValue("SettingsCard", out var style) ? style as Style : null;
        for (DependencyObject? p = VisualTreeHelper.GetParent(element); p is not null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is Border b && card is not null && ReferenceEquals(b.Style, card)) return b;
            if (p is Expander ex) return ex;
        }

        return element is Border own && card is not null && ReferenceEquals(own.Style, card) ? own : null;
    }

    /// <summary>The element itself when it takes focus, else the first control inside it that does (never the (i) button).</summary>
    private static Control? FirstFocusable(DependencyObject? root)
    {
        if (root is null) return null;
        if (root is Control c && Takes(c)) return c;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FirstFocusable(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }

        return null;
    }

    private static bool Takes(Control c) =>
        c.IsTabStop && c.IsEnabled && c.Visibility == Visibility.Visible && c is not Controls.InfoTip && !IsTipButton(c);

    private static bool IsTipButton(Control c) =>
        c is Button b && Application.Current.Resources.TryGetValue("InfoTipButtonStyle", out var style) && ReferenceEquals(b.Style, style);

    /// <summary>
    /// A 2 px border in the accent colour (the system highlight colour in high contrast). With motion it fades out over
    /// 1.2 s on the shared curve; with reduced motion it stays still for 2 s and then goes.
    /// </summary>
    public static void Highlight(FrameworkElement card, bool reduced)
    {
        var accessibility = new AccessibilitySettings();
        var colour = accessibility.HighContrast ? Ui.UIElementColor(UIElementType.Highlight) : Ui.GetColorValue(UIColorType.Accent);
        var brush = new SolidColorBrush(colour);
        Set(card, brush, new Thickness(2));

        void Clear() => Set(card, null, null);

        if (reduced)
        {
            var timer = card.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => Clear();
            timer.Start();
            return;
        }

        var fade = new ColorAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteColorKeyFrame { KeyTime = TimeSpan.Zero, Value = colour });
        fade.KeyFrames.Add(new SplineColorKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(1200),
            Value = Windows.UI.Color.FromArgb(0, colour.R, colour.G, colour.B),
            KeySpline = new KeySpline
            {
                ControlPoint1 = new Windows.Foundation.Point(Motion.CurveX1, Motion.CurveY1),
                ControlPoint2 = new Windows.Foundation.Point(Motion.CurveX2, Motion.CurveY2),
            },
        });
        Storyboard.SetTarget(fade, brush);
        Storyboard.SetTargetProperty(fade, "Color");
        var board = new Storyboard();
        board.Children.Add(fade);
        board.Completed += (_, _) => Clear();
        board.Begin();
    }

    // Sets or (with null) clears the local border so the card goes back to its style.
    private static void Set(FrameworkElement card, Brush? brush, Thickness? thickness)
    {
        switch (card)
        {
            case Border b when brush is null:
                b.ClearValue(Border.BorderBrushProperty);
                b.ClearValue(Border.BorderThicknessProperty);
                b.ClearValue(Border.PaddingProperty);
                break;
            case Border b:
                // One pixel more border takes one pixel from the padding, so the content does not move.
                var pad = b.Padding;
                b.BorderBrush = brush;
                b.BorderThickness = thickness!.Value;
                b.Padding = new Thickness(Math.Max(0, pad.Left - 1), Math.Max(0, pad.Top - 1), Math.Max(0, pad.Right - 1), Math.Max(0, pad.Bottom - 1));
                break;
            case Control c when brush is null:
                c.ClearValue(Control.BorderBrushProperty);
                c.ClearValue(Control.BorderThicknessProperty);
                break;
            case Control c:
                c.BorderBrush = brush;
                c.BorderThickness = thickness!.Value;
                break;
        }
    }
}
