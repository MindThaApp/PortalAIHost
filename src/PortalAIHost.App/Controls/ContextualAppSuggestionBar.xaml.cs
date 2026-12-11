using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Controls;

public sealed partial class ContextualAppSuggestionBar : UserControl
{
    public static readonly DependencyProperty SuggestionsProperty = DependencyProperty.Register(
        nameof(Suggestions),
        typeof(ContextualSuggestionsViewModel),
        typeof(ContextualAppSuggestionBar),
        new PropertyMetadata(null));

    public ContextualAppSuggestionBar()
    {
        InitializeComponent();
    }

    public ContextualSuggestionsViewModel? Suggestions
    {
        get => (ContextualSuggestionsViewModel?)GetValue(SuggestionsProperty);
        set => SetValue(SuggestionsProperty, value);
    }
}
