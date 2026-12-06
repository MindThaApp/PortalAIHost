using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

internal sealed class ScriptedToolDialogs : IToolTokenDialogs
{
    public bool Approve { get; set; } = true;
    public Action<ToolTokenDraft>? Fill { get; set; }
    public int CreateShown { get; private set; }
    public List<(string Name, string Token)> TokenShown { get; } = new();

    public Task<bool> ShowCreateAsync(ToolTokenDraft draft)
    {
        CreateShown++;
        Fill?.Invoke(draft);
        return Task.FromResult(Approve);
    }

    public Task ShowTokenOnceAsync(string name, string token)
    {
        TokenShown.Add((name, token));
        return Task.CompletedTask;
    }
}

public class ToolAccessViewModelTests
{
    private static async Task<(Rig Rig, ScriptedToolDialogs Dialogs, ToolAccessViewModel Vm)> StartAsync(FakeScenario scenario = FakeScenario.Loaded)
    {
        var rig = new Rig(scenario);
        var dialogs = new ScriptedToolDialogs { Fill = d => d.Name = "Build script" };
        var vm = new ToolAccessViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, dialogs, () => new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        await vm.LoadAsync();
        return (rig, dialogs, vm);
    }

    [Fact]
    public async Task Tool_access_starts_off_with_the_empty_list_and_no_create()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        Assert.False(vm.Enabled);
        Assert.True(vm.IsOff);
        Assert.False(vm.CanCreate);
        Assert.False(vm.ShowEmpty); // the off explanation shows instead of the empty state
        Assert.Empty(vm.Tokens);
    }

    [Fact]
    public async Task Turning_it_on_shows_the_empty_state_and_allows_create()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        Assert.True((await rig.Host.GetToolAccessAsync()).Enabled);
        Assert.True(vm.CanCreate);
        Assert.True(vm.ShowEmpty);
    }

    [Fact]
    public async Task Create_does_nothing_while_the_switch_is_off()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.Equal(0, dialogs.CreateShown);
        Assert.Empty(rig.Host.ToolCreateCalls);
    }

    [Fact]
    public async Task The_create_dialog_is_the_approval_and_cancelling_makes_nothing()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        dialogs.Approve = false;
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.Equal(1, dialogs.CreateShown);
        Assert.Empty(rig.Host.ToolCreateCalls);
        Assert.Empty(vm.Tokens);
        Assert.Empty(dialogs.TokenShown);
    }

    [Fact]
    public async Task Create_sends_the_limits_the_user_saw_and_shows_the_token_once()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        dialogs.Fill = d =>
        {
            d.Name = "  Build script ";
            d.Scopes.Add(ToolScopes.Images);
            d.RequestsPerMinute = 60;
            d.MaxConcurrent = 2;
            d.ExpiryDays = 90;
        };
        await vm.CreateCommand.ExecuteAsync(null);

        var sent = Assert.Single(rig.Host.ToolCreateCalls);
        Assert.Equal("Build script", sent.Name);
        Assert.Equal([ToolScopes.Chat, ToolScopes.Images], sent.Scopes);
        Assert.Equal(60, sent.RequestsPerMinute);
        Assert.Equal(2, sent.MaxConcurrent);
        Assert.Equal(90, sent.ExpiresInDays);

        var shown = Assert.Single(dialogs.TokenShown);
        Assert.Equal("Build script", shown.Name);
        Assert.Equal(rig.Host.LastIssuedToolToken, shown.Token);
        Assert.Single(vm.Tokens);
    }

    [Fact]
    public async Task The_token_text_is_never_kept_in_the_view_model()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        await vm.CreateCommand.ExecuteAsync(null);
        var token = rig.Host.LastIssuedToolToken!;
        Assert.StartsWith("pah_", token);

        Assert.DoesNotContain(token, vm.Message, StringComparison.Ordinal);
        foreach (var row in vm.Tokens)
            foreach (var p in row.GetType().GetProperties().Where(p => p.PropertyType == typeof(string)))
                Assert.DoesNotContain(token, (string?)p.GetValue(row) ?? "", StringComparison.Ordinal);
        foreach (var p in vm.GetType().GetProperties().Where(p => p.PropertyType == typeof(string)))
            Assert.DoesNotContain(token, (string?)p.GetValue(vm) ?? "", StringComparison.Ordinal);
        Assert.Single(dialogs.TokenShown); // shown once, and only to the dialog
    }

    [Fact]
    public async Task No_expiry_sends_null_days()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        dialogs.Fill = d => { d.Name = "Editor"; d.NeverExpires = true; };
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.Null(Assert.Single(rig.Host.ToolCreateCalls).ExpiresInDays);
        Assert.Equal("Vm_ToolNeverExpires", vm.Tokens[0].ExpiryText);
    }

    [Fact]
    public async Task An_invalid_draft_is_refused_before_anything_is_sent()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        dialogs.Fill = d => d.Name = "   ";
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.Empty(rig.Host.ToolCreateCalls);
        Assert.True(vm.HasMessage);
        Assert.True(vm.MessageIsError);
        Assert.Equal("Vm_ToolErrName", vm.Message);
    }

    [Theory]
    [InlineData("", 30, 1, 30, false, "Vm_ToolErrName")]
    [InlineData("x", 0, 1, 30, false, "Vm_ToolErrRate:1|600")]
    [InlineData("x", 601, 1, 30, false, "Vm_ToolErrRate:1|600")]
    [InlineData("x", 30, 0, 30, false, "Vm_ToolErrConcurrent:1|8")]
    [InlineData("x", 30, 9, 30, false, "Vm_ToolErrConcurrent:1|8")]
    [InlineData("x", 30, 1, 0, false, "Vm_ToolErrDays:1|365")]
    [InlineData("x", 30, 1, 366, false, "Vm_ToolErrDays:1|365")]
    [InlineData("x", 30, 1, 0, true, null)]
    [InlineData("x", 600, 8, 365, false, null)]
    [InlineData("x", 1, 1, 1, false, null)]
    public void The_draft_checks_the_same_ranges_as_the_host(string name, double rate, double concurrent, double days, bool never, string? expected)
    {
        var draft = new ToolTokenDraft { Name = name, RequestsPerMinute = rate, MaxConcurrent = concurrent, ExpiryDays = days, NeverExpires = never };
        Assert.Equal(expected, draft.Problem(new KeyStrings()));
    }

    [Fact]
    public void The_draft_defaults_match_the_host_defaults()
    {
        var draft = new ToolTokenDraft();
        Assert.Equal([ToolScopes.Chat], draft.Scopes);
        Assert.Equal(30, draft.RequestsPerMinute);
        Assert.Equal(1, draft.MaxConcurrent);
        Assert.Equal(30, draft.ExpiryDays);
        Assert.False(draft.NeverExpires);
    }

    [Fact]
    public void The_draft_needs_at_least_one_scope_and_an_empty_box_is_not_a_number()
    {
        var draft = new ToolTokenDraft { Name = "x" };
        draft.Scopes.Clear();
        Assert.Equal("Vm_ToolErrScopes", draft.Problem(new KeyStrings()));
        draft.Scopes.Add(ToolScopes.Speech);
        draft.RequestsPerMinute = double.NaN;
        Assert.Equal("Vm_ToolErrRate:1|600", draft.Problem(new KeyStrings()));
    }

    [Fact]
    public void The_summary_names_the_scopes_limits_and_expiry()
    {
        var draft = new ToolTokenDraft { Name = "Build script", RequestsPerMinute = 45, MaxConcurrent = 3 };
        draft.Scopes.Add(ToolScopes.Video);
        var text = draft.Summary(new KeyStrings(), new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        Assert.StartsWith("Vm_ToolSummary:Build script|Vm_ToolScope_chatVm_ToolListSeparatorVm_ToolScope_video|45|3|Vm_ToolExpiresOn:", text);
        Assert.Equal("Vm_ToolSummaryIncomplete", new ToolTokenDraft().Summary(new KeyStrings(), DateTimeOffset.Now));
    }

    [Fact]
    public async Task Revoke_asks_first_and_cancelling_changes_nothing()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        await vm.CreateCommand.ExecuteAsync(null);
        var id = vm.Tokens[0].TokenId;
        rig.Dialogs.Answer = false;
        await vm.RevokeCommand.ExecuteAsync(id);
        Assert.Equal(1, rig.Dialogs.Asked);
        Assert.True(vm.Tokens[0].CanRevoke);
        Assert.Equal("Vm_ToolStatusActive", vm.Tokens[0].StatusText);
    }

    [Fact]
    public async Task A_revoked_token_stays_listed_greyed_and_last()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        await vm.CreateCommand.ExecuteAsync(null);
        await vm.CreateCommand.ExecuteAsync(null);
        var first = vm.Tokens[1].TokenId; // the older one is listed second (newest first)
        rig.Dialogs.Answer = true;
        await vm.RevokeCommand.ExecuteAsync(vm.Tokens[0].TokenId);

        Assert.Equal(2, vm.Tokens.Count);
        var revoked = vm.Tokens.Single(t => t.StatusText == "Vm_ToolStatusRevoked");
        Assert.False(revoked.CanRevoke);
        Assert.False(revoked.IsActive);
        Assert.True(revoked.IsInactive);
        Assert.True(revoked.RowOpacity < 1);
        Assert.Same(revoked, vm.Tokens[^1]);
        Assert.Equal(first, vm.Tokens[0].TokenId);
        Assert.Equal(1.0, vm.Tokens[0].RowOpacity);
        Assert.Equal("Vm_ToolRevokeConfirm", rig.Dialogs.ConfirmTexts[^1]);
    }

    [Fact]
    public async Task Turning_the_switch_off_keeps_tokens_listed_as_paused()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        await vm.CreateCommand.ExecuteAsync(null);
        vm.Enabled = false;
        Assert.False(vm.CanCreate);
        Assert.Single(vm.Tokens);
        Assert.Equal("Vm_ToolStatusPaused", vm.Tokens[0].StatusText);
        Assert.False(vm.Tokens[0].IsActive);
        Assert.True(vm.Tokens[0].CanRevoke); // still revocable while paused
    }

    [Fact]
    public async Task Listed_tokens_show_scopes_limits_expiry_and_last_use()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        rig.Host.SeedToolToken(new ToolTokenSummary
        {
            TokenId = "old", Name = "Old tool", Scopes = [ToolScopes.Chat, ToolScopes.Speech], RequestsPerMinute = 10, MaxConcurrent = 2,
            CreatedAt = DateTimeOffset.Now.AddDays(-40), ExpiresAt = DateTimeOffset.Now.AddDays(-10), Expired = true,
            LastUsedAt = DateTimeOffset.Now.AddDays(-12),
        });
        await rig.Host.SetToolAccessAsync(true);
        await vm.LoadAsync();
        var row = Assert.Single(vm.Tokens);
        Assert.Equal("Vm_ToolStatusExpired", row.StatusText);
        Assert.StartsWith("Vm_ToolRowScopes:Vm_ToolScope_chatVm_ToolListSeparatorVm_ToolScope_speech", row.ScopesText);
        Assert.Equal("Vm_ToolRowLimits:10|2", row.LimitsText);
        Assert.StartsWith("Vm_ToolExpiredOn:", row.ExpiryText);
        Assert.StartsWith("Vm_ToolLastUsed:", row.LastUsedText);
        Assert.Equal("Vm_ToolAutoRevoke:Old tool", row.RevokeAutomation);
        Assert.False(row.IsActive);
    }

    [Fact]
    public async Task No_host_says_so_and_blocks_create()
    {
        var (rig, _, vm) = await StartAsync(FakeScenario.NoHost);
        using var _ = rig;
        Assert.False(vm.Available);
        Assert.False(vm.CanCreate);
        Assert.True(vm.HasMessage);
        Assert.Equal("Vm_NoHostTitle", vm.Message);
    }

    [Fact]
    public async Task A_host_refusal_is_shown_and_the_list_is_reloaded()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        await rig.Host.SetToolAccessAsync(false); // the host turned it off behind the window's back
        await vm.CreateCommand.ExecuteAsync(null);
        Assert.Empty(dialogs.TokenShown);
        Assert.True(vm.MessageIsError);
        Assert.False(vm.Enabled); // the reload put the switch back
    }
}

public class ToolAccessPipeTests
{
    [Fact]
    public async Task The_pipe_control_uses_the_four_tools_messages()
    {
        var channel = new ScriptedChannel();
        var listing = new ToolTokenListing { Enabled = true };
        channel.Answers[ControlTypes.ToolsGet] = _ => ScriptedChannel.Ok(listing, AiHostJsonContext.Default.ToolTokenListing);
        channel.Answers[ControlTypes.ToolsSetEnabled] = _ => ScriptedChannel.Ok(listing, AiHostJsonContext.Default.ToolTokenListing);
        channel.Answers[ControlTypes.ToolsRevoke] = _ => ScriptedChannel.Ok(listing, AiHostJsonContext.Default.ToolTokenListing);
        channel.Answers[ControlTypes.ToolsCreate] = _ => ScriptedChannel.Ok(
            new ToolTokenCreated { Token = "pah_x", Summary = new ToolTokenSummary { TokenId = "t", Name = "n" } }, AiHostJsonContext.Default.ToolTokenCreated);
        var factory = new ScriptedFactory();
        factory.Next.Enqueue(channel);
        await using var host = new PipeHostControl(factory);

        Assert.True((await host.GetToolAccessAsync()).Enabled);
        await host.SetToolAccessAsync(true);
        var created = await host.CreateToolTokenAsync(new ToolTokenCreate { Name = "n", Scopes = [ToolScopes.Chat] });
        Assert.Equal("pah_x", created.Token);
        Assert.DoesNotContain("pah_x", created.ToString(), StringComparison.Ordinal);
        await host.RevokeToolTokenAsync("t");

        Assert.Equal([ControlTypes.ToolsGet, ControlTypes.ToolsSetEnabled, ControlTypes.ToolsCreate, ControlTypes.ToolsRevoke],
            channel.Sent.Select(s => s.Type).ToArray());
        Assert.True(channel.Sent[1].Payload!.Value.GetProperty("enabled").GetBoolean());
        Assert.Equal("t", channel.Sent[3].Payload!.Value.GetProperty("token_id").GetString());
    }
}
