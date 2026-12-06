using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace PortalAIHost.App.Controls;

/// <summary>A setting with its (i) tip at the end of the row. The setting is the content; the tip texts come from resources.</summary>
[ContentProperty(Name = nameof(Body))]
public sealed partial class TipRow : UserControl
{
    public static readonly DependencyProperty BodyProperty =
        DependencyProperty.Register(nameof(Body), typeof(object), typeof(TipRow), new PropertyMetadata(null, (d, e) => ((TipRow)d).Host.Content = e.NewValue));

    public static readonly DependencyProperty HelpKeyProperty =
        DependencyProperty.Register(nameof(HelpKey), typeof(string), typeof(TipRow), new PropertyMetadata("", (d, e) => ((TipRow)d).Tip.HelpKey = (string)e.NewValue));

    public static readonly DependencyProperty SubjectKeyProperty =
        DependencyProperty.Register(nameof(SubjectKey), typeof(string), typeof(TipRow), new PropertyMetadata("", (d, e) => ((TipRow)d).Tip.SubjectKey = (string)e.NewValue));

    public TipRow() => InitializeComponent();

    /// <summary>The setting this row holds.</summary>
    public object? Body { get => GetValue(BodyProperty); set => SetValue(BodyProperty, value); }

    /// <summary>Resource name of the help text (its .Text).</summary>
    public string HelpKey { get => (string)GetValue(HelpKeyProperty); set => SetValue(HelpKeyProperty, value); }

    /// <summary>Resource name of the setting the tip explains (its .Header, .Content or .Text).</summary>
    public string SubjectKey { get => (string)GetValue(SubjectKeyProperty); set => SetValue(SubjectKeyProperty, value); }
}
