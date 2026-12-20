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
    private readonly Func<bool> _dataFolderExists;
    private readonly bool _isPortableMode;
    private readonly Action? _openDataFolder;
    private bool _copyFailed;

    public AboutViewModel(
        IStrings strings,
        Action<string> copyToClipboard,
        Func<bool>? dataFolderExists = null,
        bool isPortableMode = false,
        Action? openDataFolder = null,
        string personalCommit = "",
        string personalBuildDate = "")
    {
        _s = strings;
        _copy = copyToClipboard;
        _dataFolderExists = dataFolderExists ?? (() => true);
        _isPortableMode = isPortableMode;
        _openDataFolder = openDataFolder;
        VersionLine = _s.Format("Vm_AboutVersion", Links.AppVersion);
        // Empty for Store builds: the Store About page stays exactly as it was.
        BuildLine = string.IsNullOrEmpty(personalCommit) ? "" : _s.Format("Vm_AboutPersonalBuild", personalCommit, personalBuildDate);
        LicenceState = _s.Get("Vm_AboutLicenceState");
        LlamaLicence = _s.Get("Vm_LlamaLicence");
        ThirdParty = _s.Get("Vm_ThirdParty");
        RefreshAboutState();
    }

    public string VersionLine { get; }

    /// <summary>"Personal build" with the short commit and build date; empty (and hidden) in Store builds.</summary>
    public string BuildLine { get; }

    public bool HasBuildLine => BuildLine.Length > 0;
    public string LicenceState { get; }
    public string LlamaLicence { get; }
    public string ThirdParty { get; }

    [ObservableProperty] private string _copyNote = "";

    public AboutStatus AboutStatus { get; private set; } = AboutStateModel.Evaluate(true, false, false);

    public bool StatusBarVisible => AboutStatus.ShowStatusBar;

    public string StatusText => ResolveText(AboutStatus.StatusKey, AboutStatus.DefaultStatusText);

    public bool StatusHasPrimaryAction => AboutStatus.PrimaryAction != AboutPrimaryAction.None;

    public string StatusPrimaryActionLabel =>
        ResolveText(AboutStatus.PrimaryActionKey, AboutStatus.DefaultPrimaryActionLabel);

    public bool CopyVersionEnabled => AboutStatus.CopyVersionEnabled;

    public bool DataFolderEnabled => AboutStatus.DataFolderEnabled;

    public string DataFolderDisabledReason =>
        ResolveText(AboutStatus.DataFolderDisabledReasonKey, AboutStatus.DefaultDataFolderDisabledReason);

    private string ResolveText(string key, string fallback)
    {
        if (string.IsNullOrEmpty(key)) return "";
        var value = _s.Get(key);
        return string.IsNullOrEmpty(value) || string.Equals(value, key, StringComparison.Ordinal)
            ? fallback
            : value;
    }

    public void RefreshAboutState()
    {
        AboutStatus = AboutStateModel.Evaluate(
            dataFolderExists: _dataFolderExists(),
            isPortableMode: _isPortableMode,
            copyFailed: _copyFailed);

        OnPropertyChanged(nameof(AboutStatus));
        OnPropertyChanged(nameof(StatusBarVisible));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusHasPrimaryAction));
        OnPropertyChanged(nameof(StatusPrimaryActionLabel));
        OnPropertyChanged(nameof(CopyVersionEnabled));
        OnPropertyChanged(nameof(DataFolderEnabled));
        OnPropertyChanged(nameof(DataFolderDisabledReason));
    }

    /// <summary>Puts the version text on the clipboard so it can be pasted into a message to support.</summary>
    [RelayCommand]
    private void CopyVersion()
    {
        try
        {
            _copy(HasBuildLine
                ? _s.Format("Vm_AboutCopyText", Links.AppVersion) + " (" + BuildLine + ")"
                : _s.Format("Vm_AboutCopyText", Links.AppVersion));
            _copyFailed = false;
            CopyNote = _s.Get("Vm_AboutCopied");
        }
        catch (Exception)
        {
            _copyFailed = true;
            CopyNote = "";
        }

        RefreshAboutState();
    }

    [RelayCommand]
    private void RunPrimaryAction()
    {
        switch (AboutStatus.PrimaryAction)
        {
            case AboutPrimaryAction.RetryCopy:
                CopyVersion();
                break;
            case AboutPrimaryAction.Refresh:
                RefreshAboutState();
                break;
            case AboutPrimaryAction.OpenDataFolder:
                if (_dataFolderExists())
                {
                    _openDataFolder?.Invoke();
                }
                else
                {
                    RefreshAboutState();
                }
                break;
        }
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
