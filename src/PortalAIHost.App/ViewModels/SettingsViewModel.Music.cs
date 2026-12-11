using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>What the Music card says for one capability (music creation or stem separation).</summary>
public enum MusicState
{
    /// <summary>Not available now, or a reason this version does not know: the pill says so, the raw code is in the help text.</summary>
    Unavailable,
    NoModel,
    Ready,
    Downloading,
    Off,
}

/// <summary>
/// Settings > Models and storage > Music. Reads what the host reports for music creation and stem separation
/// (<c>generation.music</c> and <c>generation.stems</c>) and shows each as a word in a status pill. There are no settings
/// and no buttons yet: the worker is a stand-in, and a model download button is added when a model can be fetched.
/// </summary>
public sealed partial class SettingsViewModel
{
    private const int MaxCodeLength = 40;

    [ObservableProperty] private string _musicPill = "";
    [ObservableProperty] private string _musicPillGlyph = "\uE7BA";
    [ObservableProperty] private string _musicPillHelp = "";
    [ObservableProperty] private string _stemsPill = "";
    [ObservableProperty] private string _stemsPillGlyph = "\uE7BA";
    [ObservableProperty] private string _stemsPillHelp = "";
    [ObservableProperty] private string _musicNote = "";
    [ObservableProperty] private bool _hasMusicNote;

    partial void OnMusicNoteChanged(string value) => HasMusicNote = value.Length > 0;

    /// <summary>The state of one capability. The detail words are an open set: anything unknown is <see cref="MusicState.Unavailable"/>.</summary>
    public static MusicState StateOf(MusicCapability? capability)
    {
        if (capability is null) return MusicState.Unavailable;
        if (capability.Available) return MusicState.Ready;
        return (capability.Detail ?? "").Trim().ToLowerInvariant() switch
        {
            GenerationDetailStates.NoModel => MusicState.NoModel,
            "downloading" => MusicState.Downloading,
            "off" or "disabled" => MusicState.Off,
            _ => MusicState.Unavailable,
        };
    }

    /// <summary>Reads the music and stems state for the card (called when the page opens). Only reads.</summary>
    private async Task LoadMusicAsync()
    {
        MusicCapability? music = null, stems = null;
        var reached = false;
        try
        {
            var snapshot = await _shell.Host.GetStatusAsync().ConfigureAwait(false);
            reached = snapshot is { Connected: true, Status: not null };
            music = snapshot.Status?.Generation?.Music;
            stems = snapshot.Status?.Generation?.Stems;
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
        }

        _ui.Post(() => ShowMusic(reached, music, stems));
    }

    private void ShowMusic(bool reached, MusicCapability? music, MusicCapability? stems)
    {
        var musicState = StateOf(music);
        var stemsState = StateOf(stems);
        (MusicPill, MusicPillGlyph, MusicPillHelp) = PillFor(musicState, reached ? music?.Detail : "host_not_running");
        (StemsPill, StemsPillGlyph, StemsPillHelp) = PillFor(stemsState, reached ? stems?.Detail : "host_not_running");
        // One plain sentence, only while no music model is installed (the one state of this version).
        MusicNote = musicState == MusicState.NoModel ? _s.Get("Vm_Music_NoModelNote") : "";
    }

    private (string Pill, string Glyph, string Help) PillFor(MusicState state, string? rawCode)
    {
        switch (state)
        {
            case MusicState.NoModel: { var t = _s.Get("Vm_Music_NoModel"); return (t, "\uE946", t); }
            case MusicState.Ready: { var t = _s.Get("Vm_Music_Ready"); return (t, "\uE73E", t); }
            case MusicState.Downloading: { var t = _s.Get("Vm_Music_Downloading"); return (t, "\uE896", t); }
            case MusicState.Off: { var t = _s.Get("Vm_Music_Off"); return (t, "\uE7E8", t); }
            default:
                // The raw code is for people who report a problem: only in the help text, never as the word on the pill.
                var code = string.IsNullOrWhiteSpace(rawCode) ? "not_reported" : rawCode.Trim();
                if (code.Length > MaxCodeLength) code = code[..MaxCodeLength];
                return (_s.Get("Vm_Music_Unavailable"), "\uE7BA", _s.Format("Vm_Music_Code", code));
        }
    }
    /// <summary>
    /// "Clear music results": asks the host how many result files it holds, says the count and size in one confirmation,
    /// and only then has the host delete them. The host removes only its own music and stem results, never anything else.
    /// </summary>
    [RelayCommand]
    private async Task ClearMusicResultsAsync()
    {
        try
        {
            var held = await _shell.Host.GetMusicResultsAsync().ConfigureAwait(false);
            if (held.Files == 0)
            {
                _ui.Post(() => MusicNote = _s.Get("Vm_MusicClearNone"));
                return;
            }

            var ok = await _dialogs.ConfirmAsync(_s.Get("Vm_MusicClearTitle"),
                _s.Format("Vm_MusicClearBody", held.Files.ToString(System.Globalization.CultureInfo.CurrentCulture), Fmt.Bytes(held.Bytes)),
                _s.Get("Vm_MusicClearButton"), _s.Get("Vm_Cancel")).ConfigureAwait(false);
            if (!ok) return;

            var gone = await _shell.Host.ClearMusicResultsAsync().ConfigureAwait(false);
            _ui.Post(() => MusicNote = _s.Format("Vm_MusicClearDone", gone.Files.ToString(System.Globalization.CultureInfo.CurrentCulture), Fmt.Bytes(gone.Bytes)));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => MusicNote = _s.Get("Vm_NoHostTitle"));
        }
        catch (HostRequestException)
        {
            _ui.Post(() => MusicNote = _s.Get("Vm_MusicClearFailed"));
        }
    }
}
