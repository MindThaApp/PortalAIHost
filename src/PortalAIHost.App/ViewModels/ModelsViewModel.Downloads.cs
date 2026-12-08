using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One active, queued, paused, or failed download on the Models &gt; Downloads tab.</summary>
public sealed partial class DownloadQueueItemViewModel : ObservableObject
{
    private readonly ModelsViewModel _owner;
    private readonly IStrings _s;

    public DownloadQueueItemViewModel(ModelsViewModel owner, IStrings strings, ModelRowViewModel row)
    {
        _owner = owner;
        _s = strings;
        Id = row.Id;
        Name = row.Name;
        SizeBytes = row.SizeBytes;
        SyncFromRow(row);
    }

    public string Id { get; }
    public string Name { get; }
    public long SizeBytes { get; }

    [ObservableProperty] private string _state = "queued";
    [ObservableProperty] private int? _queuePosition;
    [ObservableProperty] private long _bytesDone;
    [ObservableProperty] private double _percent;
    [ObservableProperty] private string _percentText = "0%";
    [ObservableProperty] private string _sizeText = "";
    [ObservableProperty] private string _speedText = "";
    [ObservableProperty] private string _etaText = "";
    [ObservableProperty] private string _statusLabel = "";
    [ObservableProperty] private string _errorMessage = "";
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private bool _hasSpeed;
    [ObservableProperty] private bool _hasEta;
    [ObservableProperty] private bool _canPause;
    [ObservableProperty] private bool _canResume;
    [ObservableProperty] private bool _canRetry;
    [ObservableProperty] private bool _canCancel;
    [ObservableProperty] private bool _canReorder;
    [ObservableProperty] private bool _canMoveUp;
    [ObservableProperty] private bool _canMoveDown;

    public string AutoPause => _s.Format("Vm_AutoPause", Name);
    public string AutoResume => _s.Format("Vm_AutoResume", Name);
    public string AutoRetry => _s.Format("Vm_AutoRetryDownload", Name);
    public string AutoCancel => _s.Format("Vm_AutoCancel", Name);
    public string AutoMoveUp => _s.Format("Vm_AutoMoveUpDownload", Name);
    public string AutoMoveDown => _s.Format("Vm_AutoMoveDownDownload", Name);

    public void SyncFromRow(ModelRowViewModel row)
    {
        State = row.State;
        QueuePosition = row.QueuePosition;
        BytesDone = row.BytesDone;
        Percent = Math.Clamp(row.Percent, 0, 100);
        PercentText = $"{(int)Math.Round(Percent)}%";
        SizeText = SizeBytes > 0
            ? _s.Format("Vm_DownloadSizePair", Fmt.Bytes(BytesDone), Fmt.Bytes(SizeBytes))
            : Fmt.Bytes(BytesDone);
        SpeedText = row.State == "downloading" && row.SpeedBytesPerSecond is > 0 and var spd ? Fmt.Speed(spd) : "";
        HasSpeed = SpeedText.Length > 0;
        EtaText = row.State == "downloading" && row.EtaSeconds is >= 0 and var eta
            ? FormatEta(_s, eta)
            : "";
        HasEta = EtaText.Length > 0;
        StatusLabel = row.State switch
        {
            "downloading" => _s.Get("Vm_DlStatusDownloading"),
            "verifying" => _s.Get("Vm_DlStatusVerifying"),
            "queued" => _s.Get("Vm_DlStatusQueued"),
            "paused" => _s.Get("Vm_DlStatusPaused"),
            "failed" => _s.Get("Vm_DlStatusFailed"),
            _ => row.State,
        };
        ErrorMessage = row.State == "failed" ? row.DownloadError ?? "" : "";
        HasError = ErrorMessage.Length > 0;
        CanPause = row.State is "downloading" or "queued";
        CanResume = row.State == "paused";
        CanRetry = row.State == "failed";
        CanCancel = row.State is "downloading" or "queued" or "paused" or "failed";
        CanReorder = row.State is "downloading" or "queued";
    }

    internal void UpdateReorderBounds(int index, int activeQueuedCount)
    {
        var reorderable = CanReorder && activeQueuedCount > 1;
        CanMoveUp = reorderable && index > 0;
        CanMoveDown = reorderable && index >= 0 && index < activeQueuedCount - 1;
    }

    private static string FormatEta(IStrings s, double etaSeconds)
    {
        var secs = (int)Math.Ceiling(etaSeconds);
        if (secs < 60) return s.Format("Vm_DlEtaSeconds", Math.Max(1, secs));
        var mins = (int)Math.Ceiling(etaSeconds / 60.0);
        if (mins < 60) return s.Format("Vm_DlEtaMinutes", mins);
        var hrs = mins / 60;
        var remMins = mins % 60;
        return s.Format("Vm_DlEtaHours", hrs, remMins);
    }

    [RelayCommand] private Task PauseAsync() => _owner.PauseByIdAsync(Id);
    [RelayCommand] private Task ResumeAsync() => _owner.ResumeByIdAsync(Id);
    [RelayCommand] private Task RetryAsync() => _owner.ResumeByIdAsync(Id);
    [RelayCommand] private Task CancelAsync() => _owner.CancelDownloadByIdAsync(Id, Name, BytesDone);
    [RelayCommand] private Task MoveUpAsync() => _owner.MoveDownloadUpAsync(this);
    [RelayCommand] private Task MoveDownAsync() => _owner.MoveDownloadDownAsync(this);
}

/// <summary>One paused or cancelled partial download file on disk with its size and a Delete action.</summary>
public sealed partial class PartialFileItemViewModel : ObservableObject
{
    private readonly ModelsViewModel _owner;
    private readonly IStrings _s;

    public PartialFileItemViewModel(ModelsViewModel owner, IStrings strings, ModelRowViewModel row)
    {
        _owner = owner;
        _s = strings;
        Id = row.Id;
        Name = row.Name;
        SizeBytes = row.SizeBytes;
        SyncFromRow(row);
    }

    public string Id { get; }
    public string Name { get; }
    public long SizeBytes { get; }

    [ObservableProperty] private long _bytesDone;
    [ObservableProperty] private string _partialSizeText = "";
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private string _stateLabel = "";

    public string AutoResume => _s.Format("Vm_AutoResume", Name);
    public string AutoDelete => _s.Format("Vm_AutoDeletePartial", Name);

    public void SyncFromRow(ModelRowViewModel row)
    {
        BytesDone = row.BytesDone;
        PartialSizeText = Fmt.Bytes(BytesDone);
        StateLabel = row.State == "cancelled" ? _s.Get("Vm_DlStatusCancelled") : _s.Get("Vm_DlStatusPaused");
        DetailText = SizeBytes > 0
            ? _s.Format("Vm_PartialFileDetail", PartialSizeText, Fmt.Bytes(SizeBytes), StateLabel)
            : _s.Format("Vm_PartialFileDetailNoTotal", PartialSizeText, StateLabel);
    }

    [RelayCommand] private Task ResumeAsync() => _owner.ResumeByIdAsync(Id);
    [RelayCommand] private Task DeleteAsync() => _owner.DeletePartialAsync(this);
}

public sealed partial class ModelsViewModel
{
    /// <summary>Active, queued, paused, and failed downloads displayed on the Downloads tab.</summary>
    public ObservableCollection<DownloadQueueItemViewModel> DownloadQueue { get; } = new();

    /// <summary>Paused and cancelled partial files on disk with their size and Delete action.</summary>
    public ObservableCollection<PartialFileItemViewModel> PartialFiles { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDownloadsTab))]
    private bool _isBrowseTab = true;

    public bool IsDownloadsTab => !IsBrowseTab;

    [ObservableProperty] private bool _hasDownloadQueue;
    [ObservableProperty] private bool _hasPartialFiles;
    [ObservableProperty] private bool _noDownloadsInTab = true;
    [ObservableProperty] private bool _canPauseAll;
    [ObservableProperty] private bool _canResumeAll;
    [ObservableProperty] private string _downloadsSummaryLine = "";
    [ObservableProperty] private string _downloadsTabBadgeText = "";
    [ObservableProperty] private bool _hasDownloadsBadge;

    public string DownloadsTabLabel => _s.Get("ModelsDownloadsTabLabel");

    [RelayCommand]
    private void SelectBrowseTab() => IsBrowseTab = true;

    [RelayCommand]
    private void SelectDownloadsTab() => IsBrowseTab = false;

    [RelayCommand]
    private async Task PauseAllDownloadsAsync()
    {
        await Run(() => _shell.Host.PauseAllDownloadsAsync()).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ResumeAllDownloadsAsync()
    {
        await Run(() => _shell.Host.ResumeAllDownloadsAsync()).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    internal async Task PauseByIdAsync(string id)
    {
        await Run(() => _shell.Host.PauseDownloadAsync(id)).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    internal async Task ResumeByIdAsync(string id)
    {
        await Run(() => _shell.Host.ResumeDownloadAsync(id)).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    internal async Task CancelDownloadByIdAsync(string id, string name, long bytesDone)
    {
        var sizeText = Fmt.Bytes(bytesDone);
        var delete = await _dialogs.ConfirmAsync(
            _s.Get("Vm_CancelDlTitle"),
            _s.Format("Vm_CancelDlDeleteBody", sizeText),
            _s.Get("Vm_CancelDlDeleteVerb"),
            _s.Get("Vm_CancelDlKeepVerb"),
            defaultConfirm: true);

        await Run(() => _shell.Host.CancelDownloadAsync(id, delete)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            var row = Models.FirstOrDefault(m => m.Id == id && !m.InOldFolder);
            if (row is not null)
            {
                if (delete || bytesDone <= 0)
                {
                    row.State = "none";
                    row.BytesDone = 0;
                    row.Percent = 0;
                    row.ProgressText = "";
                }
                else
                {
                    row.State = "cancelled";
                    row.ProgressText = "";
                }

                row.Refresh();
            }

            RefreshDownloadsTab();
        });
    }

    internal async Task DeletePartialAsync(PartialFileItemViewModel item)
    {
        var delete = await _dialogs.ConfirmAsync(
            _s.Get("Vm_DeletePartialTitle"),
            _s.Format("Vm_CancelDlDeleteBody", Fmt.Bytes(item.BytesDone)),
            _s.Get("Vm_CancelDlDeleteVerb"),
            _s.Get("Vm_CancelDlKeepVerb"),
            defaultConfirm: true);
        if (!delete) return;

        await Run(() => _shell.Host.CancelDownloadAsync(item.Id, deletePartial: true)).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    public Task MoveDownloadUpAsync(DownloadQueueItemViewModel item)
    {
        var idx = DownloadQueue.IndexOf(item);
        return idx > 0 ? ReorderDownloadAsync(item, idx - 1) : Task.CompletedTask;
    }

    public Task MoveDownloadDownAsync(DownloadQueueItemViewModel item)
    {
        var idx = DownloadQueue.IndexOf(item);
        var activeQueued = DownloadQueue.Count(x => x.CanReorder);
        return idx >= 0 && idx + 1 < activeQueued ? ReorderDownloadAsync(item, idx + 1) : Task.CompletedTask;
    }

    public async Task ReorderDownloadAsync(DownloadQueueItemViewModel item, int targetIndex)
    {
        var activeQueued = DownloadQueue.Count(x => x.CanReorder);
        if (activeQueued <= 1) return;
        targetIndex = Math.Clamp(targetIndex, 0, activeQueued - 1);

        var oldIndex = DownloadQueue.IndexOf(item);
        if (oldIndex >= 0 && oldIndex != targetIndex)
        {
            DownloadQueue.Move(oldIndex, targetIndex);
            UpdateQueueReorderBounds();
        }

        await Run(() => _shell.Host.ReorderDownloadAsync(item.Id, targetIndex)).ConfigureAwait(false);
        await LoadAsync().ConfigureAwait(false);
    }

    internal void RefreshDownloadsTab()
    {
        var queueRows = Models
            .Where(m => !m.InOldFolder && !m.Installed && m.State is "downloading" or "verifying" or "queued" or "paused" or "failed")
            .OrderBy(m => m.State is "downloading" or "verifying" ? 0 : m.State == "queued" ? 1 : m.State == "paused" ? 2 : 3)
            .ThenBy(m => m.QueuePosition ?? int.MaxValue)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var desiredQueue = new List<DownloadQueueItemViewModel>(queueRows.Count);
        foreach (var r in queueRows)
        {
            var existing = DownloadQueue.FirstOrDefault(x => x.Id == r.Id);
            if (existing is null)
            {
                existing = new DownloadQueueItemViewModel(this, _s, r);
            }
            else
            {
                existing.SyncFromRow(r);
            }

            desiredQueue.Add(existing);
        }

        SyncList(DownloadQueue, desiredQueue);
        UpdateQueueReorderBounds();

        var partialRows = Models
            .Where(m => !m.InOldFolder && !m.Installed && m.State is "paused" or "cancelled")
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var desiredPartials = new List<PartialFileItemViewModel>(partialRows.Count);
        foreach (var r in partialRows)
        {
            var existing = PartialFiles.FirstOrDefault(x => x.Id == r.Id);
            if (existing is null)
            {
                existing = new PartialFileItemViewModel(this, _s, r);
            }
            else
            {
                existing.SyncFromRow(r);
            }

            desiredPartials.Add(existing);
        }

        SyncList(PartialFiles, desiredPartials);

        HasDownloadQueue = DownloadQueue.Count > 0;
        HasPartialFiles = PartialFiles.Count > 0;
        NoDownloadsInTab = !HasDownloadQueue && !HasPartialFiles;

        var activeCount = DownloadQueue.Count(x => x.State is "downloading" or "verifying" or "queued");
        var pausedCount = DownloadQueue.Count(x => x.State == "paused");
        var failedCount = DownloadQueue.Count(x => x.State == "failed");
        CanPauseAll = activeCount > 0;
        CanResumeAll = pausedCount > 0 || failedCount > 0;

        DownloadsSummaryLine = NoDownloadsInTab
            ? _s.Get("Vm_DownloadsEmpty")
            : _s.Format("Vm_DownloadsSummary", activeCount, pausedCount, failedCount);

        var badgeCount = activeCount + pausedCount + failedCount;
        HasDownloadsBadge = badgeCount > 0;
        DownloadsTabBadgeText = badgeCount > 0 ? badgeCount.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    }

    private void UpdateQueueReorderBounds()
    {
        var activeQueuedCount = DownloadQueue.Count(x => x.CanReorder);
        for (var i = 0; i < DownloadQueue.Count; i++)
        {
            DownloadQueue[i].UpdateReorderBounds(i, activeQueuedCount);
        }
    }
}
