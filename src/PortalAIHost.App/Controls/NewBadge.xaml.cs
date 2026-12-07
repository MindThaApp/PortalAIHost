using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.Controls;

/// <summary>
/// A small "New" tag for a feature that arrived in the release named by <see cref="Since"/>. It is hidden for any other
/// release (and when Since is empty), so it needs no clean-up in the next version.
/// </summary>
public sealed partial class NewBadge : UserControl
{
    public static readonly DependencyProperty SinceProperty =
        DependencyProperty.Register(nameof(Since), typeof(string), typeof(NewBadge), new PropertyMetadata(null, (d, _) => ((NewBadge)d).Refresh()));

    public NewBadge()
    {
        InitializeComponent();
        Refresh();
    }

    /// <summary>The release the feature arrived in, for example "1.0.11".</summary>
    public string? Since { get => (string?)GetValue(SinceProperty); set => SetValue(SinceProperty, value); }

    private void Refresh() => Visibility = NewBadgeRule.IsNew(Since) ? Visibility.Visible : Visibility.Collapsed;
}
