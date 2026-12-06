using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Controls;

/// <summary>A card of the Settings home: opens its topic, shows a live sentence, and can hold one quick control.</summary>
public sealed partial class SettingsStatusCard : UserControl
{
    public static readonly DependencyProperty CardProperty =
        DependencyProperty.Register(nameof(Card), typeof(SettingsCardViewModel), typeof(SettingsStatusCard), new PropertyMetadata(null, (d, _) => ((SettingsStatusCard)d).Bindings?.Update()));

    public static readonly DependencyProperty QuickProperty =
        DependencyProperty.Register(nameof(Quick), typeof(object), typeof(SettingsStatusCard), new PropertyMetadata(null, (d, _) => ((SettingsStatusCard)d).Bindings?.Update()));

    public SettingsStatusCard() => InitializeComponent();

    /// <summary>What the card shows; set once.</summary>
    public SettingsCardViewModel Card
    {
        get => (SettingsCardViewModel)GetValue(CardProperty);
        set => SetValue(CardProperty, value);
    }

    /// <summary>The quick control under the sentence (a switch or a choice), or null.</summary>
    public object? Quick
    {
        get => GetValue(QuickProperty);
        set => SetValue(QuickProperty, value);
    }

    /// <summary>Raised with the topic page when the card is clicked or Enter is pressed on it.</summary>
    public event Action<string>? OpenRequested;

    /// <summary>Puts the keyboard focus on the card's button (when coming back from its topic).</summary>
    public bool FocusCard() => OpenButton.Focus(FocusState.Programmatic);

    private void OnOpen(object sender, RoutedEventArgs e) => OpenRequested?.Invoke(Card.Page);
}
