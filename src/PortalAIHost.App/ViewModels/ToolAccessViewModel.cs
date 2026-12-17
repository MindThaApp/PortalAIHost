using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One tool token in the list. Holds limits and use only, never the token text.</summary>
public sealed record ToolTokenRow(string TokenId, string Name, string StatusText, bool IsActive, bool CanRevoke,
    string ScopesText, string LimitsText, string ExpiryText, string LastUsedText, string RevokeAutomation, double RowOpacity)
{
    /// <summary>True when the status is not "working" (revoked, expired or paused): shown in the quiet colour.</summary>
    public bool IsInactive => !IsActive;
}

/// <summary>The two dialogs of the tool token flow. The Windows implementation lives with the other dialogs.</summary>
public interface IToolTokenDialogs
{
    /// <summary>The create dialog: the user fills the draft and its Create button is the approval. False when cancelled.</summary>
    Task<bool> ShowCreateAsync(ToolTokenDraft draft);

    /// <summary>Shows the new token once, with a Copy button. The caller keeps no copy afterwards.</summary>
    Task ShowTokenOnceAsync(string name, string token);
}

/// <summary>"Tool access": the switch, the token list, creating and revoking tokens.</summary>
public sealed partial class ToolAccessViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly IDialogService _dialogs;
    private readonly IToolTokenDialogs _tokenDialogs;
    private readonly Func<DateTimeOffset> _now;
    private bool _loading;

    public ToolAccessViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings, IDialogService dialogs,
        IToolTokenDialogs tokenDialogs, Func<DateTimeOffset>? now = null)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _dialogs = dialogs;
        _tokenDialogs = tokenDialogs;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    public ObservableCollection<ToolTokenRow> Tokens { get; } = [];

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _available;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasMessage;
    [ObservableProperty] private bool _messageIsError;
    [ObservableProperty] private string _message = "";

    public ToolAccessStateView StateView => ToolAccessStateModel.Evaluate(IsLoading, Available, Enabled, Tokens.Count);

    public ToolAccessPageState PageState => StateView.State;

    public string StateStatusText => Localize(StateView.StatusKey, StateView.DefaultStatusText);

    public bool ShowStateStatusBar => StateView.ShowStatusBar;

    public bool IsStateStatusError => StateView.IsStatusError;

    public bool HasPrimaryAction => StateView.HasPrimaryAction;

    public string PrimaryActionLabel => StateView.PrimaryActionKey is { } key
        ? Localize(key, StateView.DefaultPrimaryActionText ?? "")
        : "";

    public string PrimaryActionTooltip => StateView.PrimaryActionTooltipKey is { } key
        ? Localize(key, StateView.DefaultPrimaryActionTooltip ?? "")
        : "";

    public bool CanToggle => StateView.CanToggle;

    public string ToggleTooltip => Localize(StateView.ToggleTooltipKey, StateView.DefaultToggleTooltip);

    /// <summary>True when the switch is on and the host answers: a token can be made.</summary>
    public bool CanCreate => StateView.CanCreate;

    public string CreateTooltip => Localize(StateView.CreateTooltipKey, StateView.DefaultCreateTooltip);

    /// <summary>True while the host is available and the switch is off (shows why nothing works).</summary>
    public bool IsOff => StateView.ShowOffNote;

    public bool HasTokens => Tokens.Count > 0;

    /// <summary>The empty state: switch on, no tokens yet.</summary>
    public bool ShowEmpty => StateView.ShowEmptyState;

    public bool ShowTokenList => StateView.ShowTokenList;

    partial void OnEnabledChanged(bool value)
    {
        NotifyStateChanged();
        if (_loading) return;
        _ = SetEnabledAsync(value);
    }

    partial void OnAvailableChanged(bool value) => NotifyStateChanged();

    partial void OnIsLoadingChanged(bool value) => NotifyStateChanged();

    [RelayCommand]
    private Task RunPrimaryActionAsync() => StateView.PrimaryAction switch
    {
        ToolAccessPrimaryAction.Retry => LoadAsync(),
        ToolAccessPrimaryAction.Enable => EnableFromPrimaryActionAsync(),
        ToolAccessPrimaryAction.CreateToken => CreateAsync(),
        _ => Task.CompletedTask,
    };

    private Task EnableFromPrimaryActionAsync()
    {
        if (!CanToggle || Enabled) return Task.CompletedTask;
        Enabled = true;
        return Task.CompletedTask;
    }

    /// <summary>Reads the switch and the tokens from the host. Says so when the host is not running.</summary>
    public async Task LoadAsync()
    {
        _ui.Post(() => IsLoading = true);
        try
        {
            Show(await _shell.Host.GetToolAccessAsync().ConfigureAwait(false));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                IsLoading = false;
                Available = false;
                Say(_s.Get("Vm_NoHostTitle"), true);
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                IsLoading = false;
                Say(ex.Message, true);
            });
        }
    }

    private async Task SetEnabledAsync(bool on)
    {
        try
        {
            Show(await _shell.Host.SetToolAccessAsync(on).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
            await LoadAsync().ConfigureAwait(false); // puts the switch back to what the host has
            _ui.Post(() => Say(ex is HostRequestException ? ex.Message : _s.Get("Vm_NoHostTitle"), true));
        }
    }

    /// <summary>
    /// The create flow: the dialog (its Create button is the approval), then the host makes the token, then it is shown
    /// once. The token text lives only in local variables here and is never put in a property or a message.
    /// </summary>
    [RelayCommand]
    private Task CreateAsync() => CreateFromAsync(new ToolTokenDraft());

    /// <summary>
    /// The same create flow with a name and scopes filled in beforehand (the MCP card asks for chat and embeddings). The
    /// dialog still shows them and its Create button is still the approval, so the user can change anything.
    /// </summary>
    public Task CreateForAsync(string name, params string[] scopes)
    {
        var draft = new ToolTokenDraft { Name = name };
        draft.Scopes.Clear();
        foreach (var scope in scopes.Where(Portal.AiHost.Contracts.ToolScopes.IsValid)) draft.Scopes.Add(scope);
        return CreateFromAsync(draft);
    }

    private async Task CreateFromAsync(ToolTokenDraft draft)
    {
        if (!CanCreate) return;
        if (!await _tokenDialogs.ShowCreateAsync(draft).ConfigureAwait(false)) return;
        if (draft.Problem(_s) is { } problem)
        {
            _ui.Post(() => Say(problem, true));
            return;
        }

        ToolTokenCreated created;
        try
        {
            created = await _shell.Host.CreateToolTokenAsync(draft.ToRequest()).ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), true));
            return;
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, true));
            await LoadAsync().ConfigureAwait(false);
            return;
        }

        var name = created.Summary.Name;
        await LoadAsync().ConfigureAwait(false); // the list is up to date behind the dialog
        _ui.Post(() => Say(_s.Format("Vm_ToolCreated", name), false));
        var text = created.Token;
        created.Token = "";
        await _tokenDialogs.ShowTokenOnceAsync(name, text).ConfigureAwait(false);
    }

    /// <summary>Asks first, then revokes. The record stays listed, greyed.</summary>
    [RelayCommand]
    private async Task RevokeAsync(string? tokenId)
    {
        var row = Tokens.FirstOrDefault(t => t.TokenId == tokenId);
        if (row is null || !row.CanRevoke) return;
        var sure = await _dialogs.ConfirmAsync(_s.Format("Vm_ToolRevokeTitle", row.Name), _s.Format("Vm_ToolRevokeBody", row.Name),
            _s.Get("Vm_ToolRevokeConfirm"), _s.Get("Vm_Cancel")).ConfigureAwait(false);
        if (!sure) return;
        try
        {
            Show(await _shell.Host.RevokeToolTokenAsync(row.TokenId).ConfigureAwait(false));
            _ui.Post(() => Say(_s.Format("Vm_ToolRevoked", row.Name), false));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => Say(_s.Get("Vm_NoHostTitle"), true));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => Say(ex.Message, true));
        }
    }

    private void Show(ToolTokenListing listing) => _ui.Post(() =>
    {
        _loading = true;
        IsLoading = false;
        Available = true;
        Enabled = listing.Enabled;
        _loading = false;
        Tokens.Clear();
        foreach (var t in listing.Tokens.OrderBy(t => t.Revoked).ThenByDescending(t => t.CreatedAt)) Tokens.Add(ToRow(t, listing.Enabled));
        OnPropertyChanged(nameof(HasTokens));
        NotifyStateChanged();
    });

    private void NotifyStateChanged()
    {
        OnPropertyChanged(nameof(StateView));
        OnPropertyChanged(nameof(PageState));
        OnPropertyChanged(nameof(StateStatusText));
        OnPropertyChanged(nameof(ShowStateStatusBar));
        OnPropertyChanged(nameof(IsStateStatusError));
        OnPropertyChanged(nameof(HasPrimaryAction));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        OnPropertyChanged(nameof(PrimaryActionTooltip));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(ToggleTooltip));
        OnPropertyChanged(nameof(CanCreate));
        OnPropertyChanged(nameof(CreateTooltip));
        OnPropertyChanged(nameof(IsOff));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowTokenList));
    }

    private string Localize(string key, string fallback)
    {
        var value = _s.Get(key);
        return string.IsNullOrWhiteSpace(value) || string.Equals(value, key, StringComparison.Ordinal)
            ? fallback
            : value;
    }

    private ToolTokenRow ToRow(ToolTokenSummary t, bool accessOn)
    {
        var active = !t.Revoked && !t.Expired;
        var status = t.Revoked ? _s.Get("Vm_ToolStatusRevoked")
            : t.Expired ? _s.Get("Vm_ToolStatusExpired")
            : accessOn ? _s.Get("Vm_ToolStatusActive")
            : _s.Get("Vm_ToolStatusPaused");
        var expiry = t.ExpiresAt is { } e
            ? _s.Format(t.Expired ? "Vm_ToolExpiredOn" : "Vm_ToolExpiresOn", e.LocalDateTime.ToString("d"))
            : _s.Get("Vm_ToolNeverExpires");
        var used = t.LastUsedAt is { } u ? _s.Format("Vm_ToolLastUsed", u.LocalDateTime.ToString("g")) : _s.Get("Vm_ToolNeverUsed");
        return new ToolTokenRow(t.TokenId, t.Name, status, active && accessOn, !t.Revoked,
            _s.Format("Vm_ToolRowScopes", ToolTokenDraft.ScopeWords(t.Scopes, _s)),
            _s.Format("Vm_ToolRowLimits", t.RequestsPerMinute, t.MaxConcurrent),
            expiry, used, _s.Format("Vm_ToolAutoRevoke", t.Name), t.Revoked || t.Expired ? 0.6 : 1.0);
    }

    private void Say(string text, bool error)
    {
        Message = text;
        MessageIsError = error;
        HasMessage = text.Length > 0;
    }
}
