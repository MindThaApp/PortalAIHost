using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.Controls;

/// <summary>
/// The small (i) button of a setting. It opens a tip with the longer help text; closing it puts the focus back on the button.
/// The text and the name come from resources: <see cref="HelpKey"/> names the help text (its Text), <see cref="SubjectKey"/>
/// names the setting the tip is about (its Header, Content or Text), so the button reads "More about {setting}".
/// </summary>
public sealed partial class InfoTip : UserControl
{
    public static readonly DependencyProperty HelpKeyProperty =
        DependencyProperty.Register(nameof(HelpKey), typeof(string), typeof(InfoTip), new PropertyMetadata("", (d, _) => ((InfoTip)d).Refresh()));

    public static readonly DependencyProperty SubjectKeyProperty =
        DependencyProperty.Register(nameof(SubjectKey), typeof(string), typeof(InfoTip), new PropertyMetadata("", (d, _) => ((InfoTip)d).Refresh()));

    public InfoTip()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => Tip.IsOpen = false;
    }

    /// <summary>Resource name of the help text, for example "SettingsMemoryHelp" (its .Text is read).</summary>
    public string HelpKey { get => (string)GetValue(HelpKeyProperty); set => SetValue(HelpKeyProperty, value); }

    /// <summary>Resource name of the setting the tip explains, for example "SettingsMemory" (its .Header is read).</summary>
    public string SubjectKey { get => (string)GetValue(SubjectKeyProperty); set => SetValue(SubjectKeyProperty, value); }

    private void Refresh()
    {
        if (TipButton is null || string.IsNullOrEmpty(HelpKey)) return;
        var loader = new ResourceLoader();
        var help = Read(loader, HelpKey, "Text");
        var subject = string.IsNullOrEmpty(SubjectKey) ? "" : Read(loader, SubjectKey, "Header", "Content", "Text");
        var name = Read(loader, "SettingsInfoTipName", "Text");
        name = name.Length == 0 ? subject : string.Format(name, subject);
        Tip.Title = subject;
        Tip.Subtitle = help;
        AutomationProperties.SetName(TipButton, name);
        AutomationProperties.SetHelpText(TipButton, help);
        ToolTipService.SetToolTip(TipButton, name);
    }

    private static string Read(ResourceLoader loader, string uid, params string[] properties)
    {
        foreach (var property in properties)
        {
            var key = uid + "/" + property;
            if (AppServices.Strings is { } strings)
            {
                var resolved = strings.Get(key);
                if (!string.IsNullOrEmpty(resolved) && !string.Equals(resolved, key, StringComparison.Ordinal))
                {
                    return resolved;
                }
            }
            try
            {
                var text = loader.GetString(key);
                if (!string.IsNullOrEmpty(text)) return text;
            }
            catch (Exception)
            {
                // A missing text leaves the tip empty rather than breaking the page.
            }
        }

        return "";
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        Tip.Target = TipButton;
        Tip.FlowDirection = UiDirection.Current;
        Tip.IsOpen = !Tip.IsOpen;
    }

    private void OnClosed(TeachingTip sender, TeachingTipClosedEventArgs args)
    {
        if (IsLoaded) TipButton.Focus(FocusState.Programmatic);
    }
}
