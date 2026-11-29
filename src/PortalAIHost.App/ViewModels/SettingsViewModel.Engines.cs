using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Settings > Engine downloads. The host owns the list and the downloads (temp name, check, then a new folder); this
/// card shows each engine's state and starts one download at a time.
/// </summary>
public sealed partial class SettingsViewModel
{
    private bool _enginesSubscribed;

    public ObservableCollection<EngineRowViewModel> Engines { get; } = new();

    [ObservableProperty] private bool _hasEngines;

    private readonly IEngineTipState? _engineTip;
    private string? _tipFingerprint;

    /// <summary>True while the "NVIDIA card found: get the faster engine" bar shows (once per hardware fingerprint).</summary>
    [ObservableProperty] private bool _showNvidiaTip;

    /// <summary>Called when the person closes the bar: it stays away until the hardware changes.</summary>
    public void DismissNvidiaTip()
    {
        if (_tipFingerprint is { } f) _engineTip?.SaveDismissed(f);
        ShowNvidiaTip = false;
    }

    private void InitEngines()
    {
        if (_enginesSubscribed) return;
        _shell.Host.EngineDownload += OnEngineDownload;
        _enginesSubscribed = true;
    }

    private void DisposeEngines()
    {
        if (_enginesSubscribed) _shell.Host.EngineDownload -= OnEngineDownload;
        _enginesSubscribed = false;
    }

    /// <summary>Reads the engine list for the card (called when the page opens).</summary>
    public async Task LoadEnginesAsync()
    {
        try
        {
            var list = await _shell.Host.ListEnginesAsync().ConfigureAwait(false);
            _ui.Post(() =>
            {
                Engines.Clear();
                foreach (var e in list.Engines) Engines.Add(new EngineRowViewModel(e, _s));
                HasEngines = Engines.Count > 0;
                _tipFingerprint = list.Fingerprint;
                ShowNvidiaTip = list is { NvidiaFound: true, SuggestedEngine: not null, Fingerprint: { } fp } && _engineTip?.DismissedFingerprint != fp;
            });
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
            _ui.Post(() => { Engines.Clear(); HasEngines = false; ShowNvidiaTip = false; });
        }
    }

    [RelayCommand]
    private async Task DownloadEngineAsync(EngineRowViewModel? row)
    {
        if (row is null || !row.CanDownload) return;
        _ui.Post(() => row.Apply(EngineFlavourStates.Downloading, "checking", 0, 0));
        try
        {
            await _shell.Host.DownloadEngineAsync(row.Id).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
            _ui.Post(() => row.Apply(EngineFlavourStates.Failed, null, 0, 0));
        }
    }

    private void OnEngineDownload(EngineDownloadEvent e) => _ui.Post(() =>
    {
        var row = Engines.FirstOrDefault(r => r.Id == e.Id);
        row?.Apply(e.State, e.Step, e.BytesDone, e.BytesTotal);
    });
}
