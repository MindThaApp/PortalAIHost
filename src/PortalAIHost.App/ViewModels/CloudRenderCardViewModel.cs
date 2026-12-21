using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.CloudSettings;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>Where the card moves the keyboard focus when its primary button asks the user to type something.</summary>
public enum CloudCardFocus
{
    Key,
    Endpoint,
    MaxDay,
    MaxMonth,
}

/// <summary>
/// Settings ViewModel for the "Cloud rendering" card. It asks the host for the answer (state, saved values, whether a key
/// exists), keeps what the user typed, and hands both to <see cref="CloudSettingsCardModel"/>. The saved key is never read back:
/// the box is write-only and the card says "Key saved" instead.
/// </summary>
public sealed partial class CloudRenderCardViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private CloudSettingsAnswer? _answer;
    private bool _loading;

    public CloudRenderCardViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _card = CloudSettingsCardModel.NoAnswer(strings.Get("Vm_CloudLoading"), Texts());
    }

    /// <summary>Raised when the primary button wants the user to type into a box.</summary>
    public event Action<CloudCardFocus>? FocusRequested;

    [ObservableProperty] private CloudSettingsCardModel _card;
    [ObservableProperty] private bool _switchOn;
    [ObservableProperty] private string _endpointText = "";
    [ObservableProperty] private string _maxJobText = "";
    [ObservableProperty] private string _maxDayText = "";
    [ObservableProperty] private string _maxMonthText = "";
    [ObservableProperty] private string _idleText = "";
    [ObservableProperty] private bool _keyHasText;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _messageIsError;

    public bool HasMessage => Message.Length > 0;
    public bool NotBusy => !Busy;

    // What each control may do right now: the model's answer, and nothing while a request is on its way.
    public bool SwitchEnabled => Card.SwitchEnabled && !Busy;
    public bool KeyBoxEnabled => Card.KeyBoxEnabled && !Busy;
    public bool CanSaveKey => Card.CanSaveKey && !Busy;
    public bool CanClearKey => Card.CanClearKey && !Busy;
    public bool EndpointBoxEnabled => Card.EndpointBoxEnabled && !Busy;
    public bool CanSaveEndpoint => Card.CanSaveEndpoint && !Busy;
    public bool CapsEnabled => Card.CapsEnabled && !Busy;
    public bool MaxMonthEnabled => Card.MaxMonthEnabled && !Busy;
    public bool CanSaveCaps => Card.CanSaveCaps && !Busy;
    public bool CanTest => Card.CanTest && !Busy;
    public bool CanRunPrimary => Card.ShowPrimary && !Busy;
    public bool ShowPrimary => Card.ShowPrimary;

    // Tooltips: the reason when a control is off, else a short help line. Never a line of text under a button.
    public string SwitchTip => Card.SwitchReason ?? _s.Get("Vm_CloudTipSwitch");
    public string KeyTip => Card.KeyReason ?? _s.Get("Vm_CloudTipKey");
    public string SaveKeyTip => Card.SaveKeyReason ?? _s.Get("Vm_CloudTipSaveKey");
    public string ClearKeyTip => Card.ClearKeyReason ?? _s.Get("Vm_CloudTipClearKey");
    public string EndpointTip => Card.EndpointReason ?? _s.Get("Vm_CloudTipEndpoint");
    public string SaveEndpointTip => Card.SaveEndpointReason ?? _s.Get("Vm_CloudTipSaveEndpoint");
    public string CapsTip => Card.CapsReason ?? _s.Get("Vm_CloudTipCaps");
    public string MaxMonthTip => Card.MaxMonthEnabled ? _s.Get("Vm_CloudTipMaxMonth") : (Card.CapsReason ?? Card.StatusLine);
    public string SaveCapsTip => Card.SaveCapsReason ?? _s.Get("Vm_CloudTipSaveCaps");
    public string TestTip => Card.TestReason ?? _s.Get("Vm_CloudTipTest");
    public string PrimaryTip => _s.Get("Vm_CloudTipPrimary");

    /// <summary>The primary button's label in the window's language (the model's own label for an action without a string).</summary>
    public string PrimaryLabel => Card.PrimaryAction switch
    {
        CloudPrimaryAction.TurnOn => _s.Get("Vm_CloudPrimaryTurnOn"),
        CloudPrimaryAction.EnterKey => _s.Get("Vm_CloudPrimaryEnterKey"),
        CloudPrimaryAction.EnterEndpoint => _s.Get("Vm_CloudPrimaryEnterEndpoint"),
        CloudPrimaryAction.RaiseCap => _s.Get("Vm_CloudPrimaryRaiseCap"),
        CloudPrimaryAction.TestConnection => _s.Get("Vm_CloudPrimaryTest"),
        CloudPrimaryAction.AcknowledgeCancel => _s.Get("Vm_CloudPrimaryAck"),
        CloudPrimaryAction.RecheckLedger => _s.Get("Vm_CloudPrimaryRecheck"),
        CloudPrimaryAction.SaveLedgerAgain => _s.Get("Vm_CloudPrimarySaveAgain"),
        _ => Card.PrimaryLabel,
    };

    public string PrimaryGlyph => Card.PrimaryAction switch
    {
        CloudPrimaryAction.TurnOn => "",
        CloudPrimaryAction.EnterKey => "",
        CloudPrimaryAction.EnterEndpoint => "",
        CloudPrimaryAction.RaiseCap => "",
        _ => "",
    };

    private CloudCardTexts Texts() => new(
        _s.Get("Vm_CloudKeySaved"), _s.Get("Vm_CloudNoKey"), _s.Get("Vm_CloudTypeKey"), _s.Get("Vm_CloudNoKeyToClear"),
        _s.Get("Vm_CloudNothingToSave"), _s.Get("Vm_CloudBadEndpoint"), _s.Get("Vm_CloudBadAmount"));

    private CloudCardDraft Draft() => new(KeyHasText, EndpointText, MaxJobText, MaxDayText, IdleText, MaxMonthText);

    partial void OnCardChanged(CloudSettingsCardModel value) => RaiseFlags();
    partial void OnBusyChanged(bool value) => RaiseFlags();
    partial void OnMessageChanged(string value) => OnPropertyChanged(nameof(HasMessage));
    partial void OnKeyHasTextChanged(bool value) => Refresh();
    partial void OnEndpointTextChanged(string value) => Refresh();
    partial void OnMaxJobTextChanged(string value) => Refresh();
    partial void OnMaxDayTextChanged(string value) => Refresh();
    partial void OnMaxMonthTextChanged(string value) => Refresh();
    partial void OnIdleTextChanged(string value) => Refresh();

    partial void OnSwitchOnChanged(bool value)
    {
        if (_loading || _answer is null || value == _answer.Enabled) return;
        _ = SaveAsync(new CloudSettingsSaveCommand { Enabled = value });
    }

    private void RaiseFlags()
    {
        foreach (var name in new[]
        {
            nameof(NotBusy), nameof(SwitchEnabled), nameof(KeyBoxEnabled), nameof(CanSaveKey), nameof(CanClearKey), nameof(EndpointBoxEnabled),
            nameof(CanSaveEndpoint), nameof(CapsEnabled), nameof(MaxMonthEnabled), nameof(CanSaveCaps), nameof(CanTest), nameof(CanRunPrimary), nameof(ShowPrimary),
            nameof(SwitchTip), nameof(KeyTip), nameof(SaveKeyTip), nameof(ClearKeyTip), nameof(EndpointTip), nameof(SaveEndpointTip),
            nameof(CapsTip), nameof(MaxMonthTip), nameof(SaveCapsTip), nameof(TestTip), nameof(PrimaryLabel), nameof(PrimaryGlyph),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Works the card out again after a typed change (the saved answer stays the same).</summary>
    private void Refresh()
    {
        if (_loading || _answer is null) return;
        Card = CloudSettingsCardModel.From(_answer, Draft(), Texts());
    }

    public async Task LoadAsync()
    {
        try
        {
            Apply(await _shell.Host.GetCloudSettingsAsync().ConfigureAwait(false), true, true);
        }
        catch (HostUnavailableException)
        {
            ShowNoAnswer(_s.Get("Vm_NoHostTitle"));
        }
        catch (HostRequestException ex)
        {
            ShowNoAnswer(ex.Message);
        }
    }

    [RelayCommand]
    public async Task SaveEndpointAsync()
    {
        if (!CardAllows(Card.CanSaveEndpoint)) return;
        await SaveAsync(new CloudSettingsSaveCommand { EndpointId = EndpointText.Trim() }).ConfigureAwait(false);
    }

    [RelayCommand]
    public async Task SaveCapsAsync()
    {
        if (!CardAllows(Card.CanSaveCaps)) return;
        if (!CloudSettingsCardModel.TryAmount(MaxJobText, 1000, out var job) || !CloudSettingsCardModel.TryAmount(MaxDayText, 10000, out var day)
            || !CloudSettingsCardModel.TryIdle(IdleText, out var idle) || !CloudSettingsCardModel.TryAmount(MaxMonthText, 1_000_000, out var month))
        {
            return;
        }

        // The shared monthly cap goes along only when it changed: saving the other caps never depends on the spend record.
        double? monthToSave = _answer is { } a && CloudSettingsCardModel.SameMoney(month, a.MonthlyCapUsd) ? null : month;
        await SaveAsync(new CloudSettingsSaveCommand { MaxJobUsd = job, MaxDayUsd = day, IdleCancelSeconds = idle, MonthlyCapUsd = monthToSave }).ConfigureAwait(false);
    }

    /// <summary>The key goes from the box to the host in one step. This class keeps no copy of it.</summary>
    [RelayCommand]
    public async Task SaveKeyAsync(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || !CardAllows(Card.KeyBoxEnabled)) return;
        await RunAsync(() => _shell.Host.SaveCloudKeyAsync(key), reset: Reset.None).ConfigureAwait(false);
    }

    [RelayCommand]
    public async Task ClearKeyAsync()
    {
        if (!CardAllows(Card.CanClearKey)) return;
        await RunAsync(() => _shell.Host.ClearCloudKeyAsync(), reset: Reset.None).ConfigureAwait(false);
    }

    [RelayCommand]
    public async Task TestAsync()
    {
        if (!CardAllows(Card.CanTest)) return;
        await RunAsync(() => _shell.Host.TestCloudAsync(), reset: Reset.None).ConfigureAwait(false);
    }

    /// <summary>Does what the state model says fixes the current state.</summary>
    [RelayCommand]
    public async Task RunPrimaryAsync()
    {
        switch (Card.PrimaryAction)
        {
            case CloudPrimaryAction.TurnOn when Card.SwitchEnabled:
                await SaveAsync(new CloudSettingsSaveCommand { Enabled = true }).ConfigureAwait(false);
                break;
            case CloudPrimaryAction.EnterKey:
                FocusRequested?.Invoke(CloudCardFocus.Key);
                break;
            case CloudPrimaryAction.EnterEndpoint:
                FocusRequested?.Invoke(CloudCardFocus.Endpoint);
                break;
            case CloudPrimaryAction.RaiseCap:
                FocusRequested?.Invoke(CloudCardFocus.MaxDay);
                break;
            case CloudPrimaryAction.RaiseMonthlyCap:
                FocusRequested?.Invoke(CloudCardFocus.MaxMonth);
                break;
            case CloudPrimaryAction.TestConnection:
                await TestAsync().ConfigureAwait(false);
                break;
            case CloudPrimaryAction.RecheckLedger:
                await SaveAsync(new CloudSettingsSaveCommand { RecheckLedger = true }).ConfigureAwait(false);
                break;
            case CloudPrimaryAction.SaveLedgerAgain:
                await SaveAsync(new CloudSettingsSaveCommand { RetryLedgerSave = true }).ConfigureAwait(false);
                break;
            case CloudPrimaryAction.AcknowledgeCancel:
                if (_answer?.UnresolvedCancelIds is not { Count: > 0 } shown)
                {
                    await LoadAsync().ConfigureAwait(false); // a stale card: show the current list instead of confirming nothing
                    break;
                }

                await SaveAsync(new CloudSettingsSaveCommand { AcknowledgeCancelIds = shown.ToList() }).ConfigureAwait(false);
                break;
        }
    }

    private bool CardAllows(bool allowed) => allowed && !Busy;

    private Task SaveAsync(CloudSettingsSaveCommand command) =>
        RunAsync(() => _shell.Host.SaveCloudSettingsAsync(command), command.EndpointId is not null ? Reset.Endpoint : command.MaxJobUsd is not null ? Reset.Caps : Reset.None);

    private enum Reset
    {
        None,
        Endpoint,
        Caps,
    }

    private async Task RunAsync(Func<Task<CloudSettingsAnswer>> call, Reset reset)
    {
        _ui.Post(() =>
        {
            Busy = true;
            Message = "";
        });
        try
        {
            var answer = await call().ConfigureAwait(false);
            Apply(answer, reset == Reset.Endpoint, reset == Reset.Caps);
            if (answer.Message is { Length: > 0 } text)
            {
                _ui.Post(() =>
                {
                    MessageIsError = answer.TestOk != true;
                    Message = text;
                });
            }
        }
        catch (HostRequestException ex)
        {
            Fail(ex.Message);
        }
        catch (HostUnavailableException)
        {
            Fail(_s.Get("Vm_NoHostTitle"));
        }
        finally
        {
            _ui.Post(() => Busy = false);
        }
    }

    // A failed change puts the card back to what the host last said, so the switch never shows a value that was not saved.
    private void Fail(string text) => _ui.Post(() =>
    {
        MessageIsError = true;
        Message = text;
        if (_answer is not null)
        {
            _loading = true;
            try
            {
                SwitchOn = _answer.Enabled;
            }
            finally
            {
                _loading = false;
            }

            Refresh();
        }
    });

    private void Apply(CloudSettingsAnswer answer, bool resetEndpointDraft, bool resetCapsDraft)
    {
        _ui.Post(() =>
        {
            _loading = true;
            try
            {
                var first = _answer is null;
                _answer = answer;
                SwitchOn = answer.Enabled;
                if (first || resetEndpointDraft) EndpointText = answer.EndpointId;
                if (first || resetCapsDraft)
                {
                    MaxJobText = CloudCardDraft.Money(answer.MaxJobUsd);
                    MaxDayText = CloudCardDraft.Money(answer.MaxDayUsd);
                    MaxMonthText = CloudCardDraft.Money(answer.MonthlyCapUsd);
                    IdleText = answer.IdleCancelSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                Card = CloudSettingsCardModel.From(answer, Draft(), Texts());
            }
            finally
            {
                _loading = false;
            }
        });
    }

    private void ShowNoAnswer(string line) => _ui.Post(() =>
    {
        _answer = null;
        Card = CloudSettingsCardModel.NoAnswer(line, Texts());
    });
}
