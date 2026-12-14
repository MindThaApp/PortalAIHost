using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One highlight card on the What's new page.</summary>
public sealed record WhatsNewCard(string Title, string Body, string ShowMeText, string Page, string ShowMeName)
{
    /// <summary>Thank-you and fix cards have no page to show.</summary>
    public bool HasLink => Page.Length > 0;
}

/// <summary>About page: version, licence state in words, licences, and where to send feedback.</summary>
public sealed partial class AboutViewModel : ObservableObject
{
    private readonly IStrings _s;
    private readonly Action<string> _copy;

    public AboutViewModel(IStrings strings, Action<string> copyToClipboard)
    {
        _s = strings;
        _copy = copyToClipboard;
        VersionLine = _s.Format("Vm_AboutVersion", Links.AppVersion);
        LicenceState = _s.Get("Vm_AboutLicenceState");
        LlamaLicence = _s.Get("Vm_LlamaLicence");
        ThirdParty = _s.Get("Vm_ThirdParty");
    }

    public string VersionLine { get; }
    public string LicenceState { get; }
    public string LlamaLicence { get; }
    public string ThirdParty { get; }

    [ObservableProperty] private string _copyNote = "";

    /// <summary>Puts the version text on the clipboard so it can be pasted into a message to support.</summary>
    [RelayCommand]
    private void CopyVersion()
    {
        _copy(_s.Format("Vm_AboutCopyText", Links.AppVersion));
        CopyNote = _s.Get("Vm_AboutCopied");
    }
}

/// <summary>What's new for this release: a few highlight cards, each with a link to its page.</summary>
public sealed class WhatsNewViewModel
{
    public WhatsNewViewModel(IStrings s, bool? includeMcp = null)
    {
        Heading = s.Format("Vm_WhatsNewHeading", Links.WhatsNewVersion);
        var cards = new List<WhatsNewCard>
        {
            Card(s, "Vm_Wn1", ""),
            Card(s, "Vm_Wn27", "models"),
            Card(s, "Vm_Wn28", "settings/speed"),
            Card(s, "Vm_Wn29", "suiteapps"),
            Card(s, "Vm_Wn30", "settings"),
            Card(s, "Vm_Wn31", "homelab"),
            Card(s, "Vm_Wn24", "settings/works-with"),
            Card(s, "Vm_Wn25", "settings/works-with"),
        };
        // The MCP server is part of the personal build only; the Store build never mentions it.
        if (includeMcp ?? !BuildFlavour.IsStoreBuild) cards.Add(Card(s, "Vm_Wn26", "settings/tools/mcp"));
        Cards = cards;
    }

    private static WhatsNewCard Card(IStrings s, string key, string page) =>
        new(s.Get(key + "Title"), s.Get(key + "Body"), s.Get("Vm_WnShowMe"), page, s.Format("Vm_WnShowMeName", s.Get(key + "Title")));

    public string Heading { get; }
    public IReadOnlyList<WhatsNewCard> Cards { get; }
}
