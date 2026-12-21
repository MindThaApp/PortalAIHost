using System.Text.Json;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.CloudSettings;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>The "Cloud rendering" card: every state of the backend maps to one status line, one primary action and only working controls.</summary>
public class CloudSettingsCardViewModelTests
{
    private const string StoreText = "Cloud rendering is only in the personal build of Portal AI Host. This version keeps every request on this PC.";

    private static CloudSettingsAnswer Answer(CloudBackendFacts f, double job = 2, double day = 10, int idle = 600, string endpoint = "", double month = 10) => new()
    {
        View = CloudBackendStateModel.From(f),
        Enabled = f.Enabled,
        HasKey = f.HasKey,
        EndpointId = f.HasEndpoint && endpoint.Length == 0 ? "ep123" : endpoint,
        MaxJobUsd = job,
        MaxDayUsd = day,
        MonthlyCapUsd = month,
        IdleCancelSeconds = idle,
    };

    private static CloudBackendFacts Facts(bool personal = true, bool enabled = true, bool fake = false, bool key = true, bool endpoint = true,
        double spent = 0, double maxDay = 10, int failures = 0, string? last = null, int unresolved = 0, bool ledger = true, string? problem = null) =>
        new(personal, enabled, fake, key, endpoint, spent, maxDay, failures, last, 0, 0, unresolved, ledger, problem);

    private static CloudSettingsCardModel Card(CloudSettingsAnswer a, CloudCardDraft? draft = null) =>
        CloudSettingsCardModel.From(a, draft ?? CloudCardDraft.Of(a));

    public static TheoryData<CloudBackendState> AllStates() => new()
    {
        CloudBackendState.DisabledInStoreBuild,
        CloudBackendState.Off,
        CloudBackendState.NoKey,
        CloudBackendState.NoEndpoint,
        CloudBackendState.CapReached,
        CloudBackendState.ProviderFailing,
        CloudBackendState.CancelFailed,
        CloudBackendState.LedgerUnavailable,
        CloudBackendState.LedgerNotSaved,
        CloudBackendState.Ready,
    };

    private static CloudSettingsAnswer ForState(CloudBackendState s) => s switch
    {
        CloudBackendState.DisabledInStoreBuild => Answer(Facts(personal: false, enabled: false, key: false, endpoint: false)),
        CloudBackendState.Off => Answer(Facts(enabled: false)),
        CloudBackendState.NoKey => Answer(Facts(key: false)),
        CloudBackendState.NoEndpoint => Answer(Facts(endpoint: false)),
        CloudBackendState.CapReached => Answer(Facts(spent: 10)),
        CloudBackendState.ProviderFailing => Answer(Facts(failures: 3, last: "The provider refused the key.")),
        CloudBackendState.CancelFailed => Answer(Facts(unresolved: 1)),
        CloudBackendState.LedgerUnavailable => Answer(Facts(ledger: false)),
        CloudBackendState.LedgerNotSaved => Answer(Facts() with { LedgerSaveFailed = true }),
        _ => Answer(Facts()),
    };

    [Theory]
    [MemberData(nameof(AllStates))]
    public void Every_state_reaches_its_own_state_and_its_status_line_is_the_models_line(CloudBackendState state)
    {
        var a = ForState(state);
        var c = Card(a);
        Assert.Equal(state, c.State);
        Assert.Equal(a.View.StatusLine, c.StatusLine);
        Assert.False(string.IsNullOrWhiteSpace(c.StatusLine));
    }

    [Fact]
    public void The_ten_states_have_ten_different_status_lines()
    {
        var lines = Enum.GetValues<CloudBackendState>().Select(s => Card(ForState(s)).StatusLine).ToList();
        Assert.Equal(10, lines.Count);
        Assert.Equal(10, lines.Distinct().Count());
    }

    [Theory]
    [InlineData(CloudBackendState.DisabledInStoreBuild, CloudPrimaryAction.None)]
    [InlineData(CloudBackendState.Off, CloudPrimaryAction.TurnOn)]
    [InlineData(CloudBackendState.NoKey, CloudPrimaryAction.EnterKey)]
    [InlineData(CloudBackendState.NoEndpoint, CloudPrimaryAction.EnterEndpoint)]
    [InlineData(CloudBackendState.CapReached, CloudPrimaryAction.RaiseCap)] // the day cap
    [InlineData(CloudBackendState.ProviderFailing, CloudPrimaryAction.TestConnection)]
    [InlineData(CloudBackendState.CancelFailed, CloudPrimaryAction.AcknowledgeCancel)]
    [InlineData(CloudBackendState.LedgerUnavailable, CloudPrimaryAction.RecheckLedger)]
    [InlineData(CloudBackendState.LedgerNotSaved, CloudPrimaryAction.SaveLedgerAgain)]
    [InlineData(CloudBackendState.Ready, CloudPrimaryAction.TestConnection)]
    public void Every_state_has_one_primary_action(CloudBackendState state, CloudPrimaryAction action)
    {
        var c = Card(ForState(state));
        Assert.Equal(action, c.PrimaryAction);
        Assert.Equal(action != CloudPrimaryAction.None, c.ShowPrimary);
        Assert.Equal(action != CloudPrimaryAction.None, c.PrimaryLabel.Length > 0);
    }

    [Theory]
    [InlineData(CloudBackendState.Off, "Cloud rendering is off. Video jobs run only on this PC.")]
    [InlineData(CloudBackendState.NoKey, "No RunPod key is saved. Cloud rendering needs one.")]
    [InlineData(CloudBackendState.NoEndpoint, "No RunPod endpoint id is saved. Cloud rendering needs one.")]
    public void The_status_line_names_the_real_cause(CloudBackendState state, string line) =>
        Assert.Equal(line, Card(ForState(state)).StatusLine);

    [Fact]
    public void The_cap_line_names_the_cap_and_the_spend_and_the_failing_line_names_the_last_problem()
    {
        Assert.Contains("$10.00", Card(ForState(CloudBackendState.CapReached)).StatusLine);
        var failing = Card(ForState(CloudBackendState.ProviderFailing)).StatusLine;
        Assert.Contains("3 jobs", failing);
        Assert.Contains("The provider refused the key", failing);
    }

    [Theory]
    // state, switch, key box, endpoint box, caps, test
    [InlineData(CloudBackendState.Off, true, true, true, true, false)]
    [InlineData(CloudBackendState.NoKey, true, true, true, true, false)]
    [InlineData(CloudBackendState.NoEndpoint, true, true, true, true, false)]
    [InlineData(CloudBackendState.CapReached, true, true, true, true, true)]
    [InlineData(CloudBackendState.ProviderFailing, true, true, true, true, true)]
    [InlineData(CloudBackendState.Ready, true, true, true, true, true)]
    public void Only_the_controls_that_work_now_are_on(CloudBackendState state, bool sw, bool key, bool endpoint, bool caps, bool test)
    {
        var c = Card(ForState(state));
        Assert.Equal(sw, c.SwitchEnabled);
        Assert.Equal(key, c.KeyBoxEnabled);
        Assert.Equal(endpoint, c.EndpointBoxEnabled);
        Assert.Equal(caps, c.CapsEnabled);
        Assert.Equal(test, c.CanTest);
    }

    [Theory]
    [InlineData(CloudBackendState.Off, "Turn cloud rendering on first.")]
    [InlineData(CloudBackendState.NoKey, "Save a key first.")]
    [InlineData(CloudBackendState.NoEndpoint, "Save an endpoint id first.")]
    public void A_test_that_cannot_run_says_why(CloudBackendState state, string reason)
    {
        var c = Card(ForState(state));
        Assert.False(c.CanTest);
        Assert.Equal(reason, c.TestReason);
    }

    [Theory]
    [InlineData(CloudBackendState.CapReached)]
    [InlineData(CloudBackendState.ProviderFailing)]
    [InlineData(CloudBackendState.Ready)]
    public void A_control_that_works_has_no_reason(CloudBackendState state)
    {
        var c = Card(ForState(state));
        Assert.Null(c.SwitchReason);
        Assert.Null(c.KeyReason);
        Assert.Null(c.EndpointReason);
        Assert.Null(c.CapsReason);
        Assert.Null(c.TestReason);
    }

    [Fact]
    public void In_the_store_build_nothing_is_on_and_every_control_says_why()
    {
        var a = ForState(CloudBackendState.DisabledInStoreBuild);
        // The user could even have typed something: still nothing works.
        var c = Card(a, new CloudCardDraft(true, "abc", "3", "11", "100"));
        Assert.Equal(CloudBackendState.DisabledInStoreBuild, c.State);
        Assert.False(c.ShowPrimary);
        Assert.False(c.SwitchEnabled);
        Assert.False(c.KeyBoxEnabled);
        Assert.False(c.CanSaveKey);
        Assert.False(c.CanClearKey);
        Assert.False(c.EndpointBoxEnabled);
        Assert.False(c.CanSaveEndpoint);
        Assert.False(c.CapsEnabled);
        Assert.False(c.CanSaveCaps);
        Assert.False(c.CanTest);
        Assert.Equal(StoreText, c.StatusLine);
        foreach (var reason in new[] { c.SwitchReason, c.KeyReason, c.SaveKeyReason, c.ClearKeyReason, c.EndpointReason, c.SaveEndpointReason, c.CapsReason, c.SaveCapsReason, c.TestReason })
        {
            Assert.Equal(StoreText, reason);
        }
    }

    [Fact]
    public void The_test_provider_needs_no_key_and_no_endpoint_and_the_boxes_say_so()
    {
        var c = Card(Answer(Facts(fake: true, key: false, endpoint: false)));
        Assert.Equal(CloudBackendState.Ready, c.State);
        Assert.False(c.KeyBoxEnabled);
        Assert.False(c.CanSaveKey);
        Assert.False(c.CanClearKey);
        Assert.Equal("The test provider needs no key.", c.KeyReason);
        Assert.False(c.EndpointBoxEnabled);
        Assert.False(c.CanSaveEndpoint);
        Assert.Equal("The test provider needs no endpoint.", c.EndpointReason);
        Assert.True(c.CanTest);
    }

    [Fact]
    public void The_key_box_shows_key_saved_and_never_the_key()
    {
        var withKey = Card(Answer(Facts()));
        Assert.Equal("Key saved", withKey.KeyStatusText);

        var without = Card(Answer(Facts(key: false)));
        Assert.Equal("No key saved", without.KeyStatusText);

        // The answer has no field that could carry the key, so even its JSON has nothing to show.
        var json = JsonSerializer.Serialize(Answer(Facts()), CloudSettingsJsonContext.Default.CloudSettingsAnswer);
        Assert.Contains("\"hasKey\":true", json);
        Assert.DoesNotContain("keyProtected", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_key_needs_text_and_clear_key_needs_a_saved_key()
    {
        var noKey = Answer(Facts(key: false));
        var empty = CloudSettingsCardModel.From(noKey, new CloudCardDraft(false, "ep123", "2", "10", "600"));
        Assert.False(empty.CanSaveKey);
        Assert.Equal("Type the key first.", empty.SaveKeyReason);
        Assert.False(empty.CanClearKey);
        Assert.Equal("No key is saved.", empty.ClearKeyReason);

        var typed = CloudSettingsCardModel.From(noKey, new CloudCardDraft(true, "ep123", "2", "10", "600"));
        Assert.True(typed.CanSaveKey);
        Assert.Null(typed.SaveKeyReason);

        var saved = Card(Answer(Facts()));
        Assert.True(saved.CanClearKey);
        Assert.Null(saved.ClearKeyReason);
    }

    [Fact]
    public void Save_endpoint_needs_a_valid_changed_id()
    {
        var a = Answer(Facts());
        Assert.Equal("Nothing has changed.", CloudSettingsCardModel.From(a, CloudCardDraft.Of(a)).SaveEndpointReason);
        Assert.Equal("Use letters, digits, dashes and underscores only.",
            CloudSettingsCardModel.From(a, CloudCardDraft.Of(a) with { Endpoint = "a b/c" }).SaveEndpointReason);
        var changed = CloudSettingsCardModel.From(a, CloudCardDraft.Of(a) with { Endpoint = " ep456 " });
        Assert.True(changed.CanSaveEndpoint);
        Assert.Null(changed.SaveEndpointReason);
    }

    [Fact]
    public void Save_caps_needs_valid_changed_amounts()
    {
        var a = Answer(Facts());
        var same = CloudCardDraft.Of(a);
        Assert.Equal("Nothing has changed.", CloudSettingsCardModel.From(a, same).SaveCapsReason);
        Assert.Equal("2", same.MaxJob);
        Assert.Equal("10", same.MaxDay);
        Assert.Equal("600", same.Idle);

        foreach (var bad in new[] { same with { MaxJob = "0" }, same with { MaxDay = "-1" }, same with { MaxJob = "abc" }, same with { Idle = "10" }, same with { Idle = "5000" }, same with { MaxJob = "2000" } })
        {
            var c = CloudSettingsCardModel.From(a, bad);
            Assert.False(c.CanSaveCaps);
            Assert.Equal(CloudCardTexts.English.BadAmount, c.SaveCapsReason);
        }

        Assert.True(CloudSettingsCardModel.From(a, same with { MaxDay = "25" }).CanSaveCaps);
        Assert.True(CloudSettingsCardModel.From(a, same with { MaxDay = "2,5" }).CanSaveCaps);
        Assert.True(CloudSettingsCardModel.From(a, same with { Idle = "300" }).CanSaveCaps);
    }

    [Fact]
    public void The_card_shows_the_saved_values()
    {
        var c = Card(Answer(Facts(), job: 1.5, day: 20, idle: 120, endpoint: "abc-1"));
        Assert.Equal("abc-1", c.EndpointId);
        Assert.Equal("1.5", c.MaxJobText);
        Assert.Equal("20", c.MaxDayText);
        Assert.Equal("120", c.IdleText);
        Assert.True(c.SwitchOn);
    }

    [Fact]
    public void Without_an_answer_from_the_host_nothing_is_on_and_the_one_reason_is_shown()
    {
        var c = CloudSettingsCardModel.NoAnswer("Portal AI Host is not running");
        Assert.Null(c.State);
        Assert.Equal("Portal AI Host is not running", c.StatusLine);
        Assert.False(c.ShowPrimary);
        Assert.False(c.SwitchEnabled);
        Assert.False(c.KeyBoxEnabled);
        Assert.False(c.CanSaveKey);
        Assert.False(c.CanClearKey);
        Assert.False(c.EndpointBoxEnabled);
        Assert.False(c.CanSaveEndpoint);
        Assert.False(c.CapsEnabled);
        Assert.False(c.CanSaveCaps);
        Assert.False(c.CanTest);
        Assert.All(new[] { c.SwitchReason, c.KeyReason, c.SaveKeyReason, c.ClearKeyReason, c.EndpointReason, c.SaveEndpointReason, c.CapsReason, c.SaveCapsReason, c.TestReason },
            r => Assert.Equal("Portal AI Host is not running", r));
    }

    [Theory]
    [MemberData(nameof(AllStates))]
    public void The_answer_survives_the_trip_through_the_control_pipe(CloudBackendState state)
    {
        var a = ForState(state);
        var json = JsonSerializer.Serialize(a, CloudSettingsJsonContext.Default.CloudSettingsAnswer);
        var back = JsonSerializer.Deserialize(json, CloudSettingsJsonContext.Default.CloudSettingsAnswer)!;
        Assert.Equal(a.View, back.View);
        Assert.Equal(a.HasKey, back.HasKey);
        Assert.Equal(a.MaxDayUsd, back.MaxDayUsd);
    }

    // ---- the view model over the scripted host: the card is re-read after every action

    private static async Task<(Rig Rig, CloudRenderCardViewModel Vm)> LoadedAsync(Action<FakeHostControl>? script = null)
    {
        var rig = new Rig(FakeScenario.Loaded);
        script?.Invoke(rig.Host);
        var vm = new CloudRenderCardViewModel(rig.Shell, rig.Ui, rig.Strings);
        await vm.LoadAsync();
        return (rig, vm);
    }

    [Fact]
    public async Task The_off_state_turns_on_with_the_primary_button_and_the_next_state_asks_for_the_key()
    {
        var (rig, vm) = await LoadedAsync();
        using var _ = rig;
        Assert.Equal(CloudBackendState.Off, vm.Card.State);
        Assert.False(vm.CanTest);

        await vm.RunPrimaryCommand.ExecuteAsync(null);

        Assert.True(vm.SwitchOn);
        Assert.Equal(CloudBackendState.NoKey, vm.Card.State);
        Assert.Equal(CloudPrimaryAction.EnterKey, vm.Card.PrimaryAction);
    }

    [Fact]
    public async Task The_set_up_walks_from_key_to_endpoint_to_ready_and_the_test_reports_the_answer()
    {
        var (rig, vm) = await LoadedAsync(h => h.CloudUsesFake = false);
        using var _ = rig;
        await vm.RunPrimaryCommand.ExecuteAsync(null);

        var focus = new List<CloudCardFocus>();
        vm.FocusRequested += focus.Add;
        await vm.RunPrimaryCommand.ExecuteAsync(null);
        Assert.Equal(new[] { CloudCardFocus.Key }, focus);

        await vm.SaveKeyCommand.ExecuteAsync("secret-key");
        Assert.Equal(CloudBackendState.NoEndpoint, vm.Card.State);
        Assert.Equal("Vm_CloudKeySaved", vm.Card.KeyStatusText);
        Assert.True(vm.CanClearKey);

        await vm.RunPrimaryCommand.ExecuteAsync(null);
        Assert.Equal(new[] { CloudCardFocus.Key, CloudCardFocus.Endpoint }, focus);

        vm.EndpointText = "abc123";
        Assert.True(vm.CanSaveEndpoint);
        await vm.SaveEndpointCommand.ExecuteAsync(null);
        Assert.Equal(CloudBackendState.Ready, vm.Card.State);
        Assert.False(vm.CanSaveEndpoint);

        await vm.RunPrimaryCommand.ExecuteAsync(null);
        Assert.True(vm.HasMessage);
        Assert.False(vm.MessageIsError);

        rig.Host.CloudTestReachable = false;
        await vm.TestCommand.ExecuteAsync(null);
        Assert.True(vm.MessageIsError);
    }

    [Fact]
    public async Task Clearing_the_key_goes_back_to_asking_for_one()
    {
        var (rig, vm) = await LoadedAsync();
        using var _ = rig;
        await vm.RunPrimaryCommand.ExecuteAsync(null);
        await vm.SaveKeyCommand.ExecuteAsync("secret-key");
        await vm.ClearKeyCommand.ExecuteAsync(null);
        Assert.Equal(CloudBackendState.NoKey, vm.Card.State);
        Assert.Equal("Vm_CloudNoKey", vm.Card.KeyStatusText);
        Assert.False(vm.CanClearKey);
    }

    [Fact]
    public async Task The_cap_state_focuses_the_day_cap_and_raising_it_returns_to_ready()
    {
        var (rig, vm) = await LoadedAsync(h => { h.CloudUsesFake = true; h.CloudSpentTodayUsd = 10; });
        using var _ = rig;
        Assert.Equal(CloudBackendState.CapReached, vm.Card.State);

        var focus = new List<CloudCardFocus>();
        vm.FocusRequested += focus.Add;
        await vm.RunPrimaryCommand.ExecuteAsync(null);
        Assert.Equal(new[] { CloudCardFocus.MaxDay }, focus);

        vm.MaxDayText = "20";
        Assert.True(vm.CanSaveCaps);
        await vm.SaveCapsCommand.ExecuteAsync(null);
        Assert.Equal(CloudBackendState.Ready, vm.Card.State);
        Assert.Equal("20", vm.MaxDayText);
    }

    [Fact]
    public async Task The_failing_provider_state_offers_the_test()
    {
        var (rig, vm) = await LoadedAsync(h => { h.CloudUsesFake = true; h.CloudRecentFailures = 3; h.CloudLastFailure = "Bad gateway."; });
        using var _ = rig;
        Assert.Equal(CloudBackendState.ProviderFailing, vm.Card.State);
        Assert.Equal(CloudPrimaryAction.TestConnection, vm.Card.PrimaryAction);
        Assert.True(vm.CanRunPrimary);
        await vm.RunPrimaryCommand.ExecuteAsync(null);
        Assert.True(vm.HasMessage);
    }

    [Fact]
    public async Task In_the_store_build_the_view_model_offers_nothing_and_the_tooltips_are_the_reason()
    {
        var (rig, vm) = await LoadedAsync(h => h.CloudPersonalBuild = false);
        using var _ = rig;
        Assert.Equal(CloudBackendState.DisabledInStoreBuild, vm.Card.State);
        Assert.False(vm.SwitchEnabled);
        Assert.False(vm.KeyBoxEnabled);
        Assert.False(vm.CanSaveKey);
        Assert.False(vm.CanClearKey);
        Assert.False(vm.EndpointBoxEnabled);
        Assert.False(vm.CanSaveEndpoint);
        Assert.False(vm.CapsEnabled);
        Assert.False(vm.CanSaveCaps);
        Assert.False(vm.CanTest);
        Assert.False(vm.ShowPrimary);
        Assert.False(vm.CanRunPrimary);
        Assert.Equal(StoreText, vm.SwitchTip);
        Assert.Equal(StoreText, vm.SaveKeyTip);
        Assert.Equal(StoreText, vm.TestTip);

        // A save is not even sent: the box is off, so the state stays as the host reported it.
        await vm.SaveKeyCommand.ExecuteAsync("secret-key");
        Assert.Equal(CloudBackendState.DisabledInStoreBuild, vm.Card.State);
    }

    [Fact]
    public async Task Without_the_host_the_card_has_one_reason_and_nothing_works()
    {
        var rig = new Rig(FakeScenario.NoHost);
        using var _ = rig;
        var vm = new CloudRenderCardViewModel(rig.Shell, rig.Ui, rig.Strings);
        await vm.LoadAsync();
        Assert.Null(vm.Card.State);
        Assert.Equal("Vm_NoHostTitle", vm.Card.StatusLine);
        Assert.False(vm.SwitchEnabled);
        Assert.False(vm.CanTest);
        Assert.False(vm.CanSaveKey);
        Assert.False(vm.ShowPrimary);
        Assert.Equal("Vm_NoHostTitle", vm.SwitchTip);
    }

    [Fact]
    public async Task A_typed_value_changes_the_buttons_at_once_and_the_key_box_text_never_reaches_the_model()
    {
        var (rig, vm) = await LoadedAsync();
        using var _ = rig;
        await vm.RunPrimaryCommand.ExecuteAsync(null);
        Assert.False(vm.CanSaveKey);
        vm.KeyHasText = true;
        Assert.True(vm.CanSaveKey);
        vm.KeyHasText = false;
        Assert.False(vm.CanSaveKey);
    }

    [Theory]
    [InlineData("locked", CloudPrimaryAction.RecheckLedger, "close any program")]
    [InlineData("newer version", CloudPrimaryAction.RecheckLedger, "Update the Host")]
    [InlineData("damaged", CloudPrimaryAction.RecheckLedger, "provider's dashboard")]
    public void An_unusable_spend_record_names_its_real_cause_and_offers_the_action_that_can_fix_it(string problem, CloudPrimaryAction action, string words)
    {
        var c = Card(Answer(Facts(ledger: false, problem: problem)));
        Assert.Equal(action, c.PrimaryAction);
        Assert.Contains(words, c.StatusLine);
    }

    [Fact]
    public void The_shared_monthly_cap_box_works_when_the_ledger_is_usable_and_saves_only_a_changed_value()
    {
        var a = Answer(Facts());
        var c = Card(a);
        Assert.True(c.MaxMonthEnabled);
        Assert.Equal("10", c.MaxMonthText);
        Assert.False(c.CanSaveCaps);
        var changed = CloudSettingsCardModel.From(a, CloudCardDraft.Of(a) with { MaxMonth = "25" });
        Assert.True(changed.CanSaveCaps);
        var absurd = CloudSettingsCardModel.From(a, CloudCardDraft.Of(a) with { MaxMonth = "0" });
        Assert.False(absurd.CanSaveCaps);
    }

    [Fact]
    public void While_the_spend_record_is_unreadable_the_monthly_cap_box_is_off_with_the_one_line_and_cannot_be_saved()
    {
        var a = Answer(Facts(ledger: false, problem: "damaged"));
        var c = Card(a);
        Assert.False(c.MaxMonthEnabled);
        var changed = CloudSettingsCardModel.From(a, CloudCardDraft.Of(a) with { MaxMonth = "25" });
        Assert.False(changed.CanSaveCaps);
        Assert.Equal(a.View.StatusLine, changed.SaveCapsReason);
        // The other caps are not held back by the month value when it did not change.
        var other = CloudSettingsCardModel.From(a, CloudCardDraft.Of(a) with { MaxDay = "20" });
        Assert.True(other.CanSaveCaps);
    }

    [Fact]
    public void A_cap_shown_rounded_is_not_an_edit_of_the_shared_cap()
    {
        Assert.False(CloudSettingsCardModel.SameMoney(7.5, 7.52));
        Assert.False(CloudSettingsCardModel.SameMoney(7.5, 7.51)); // one cent is an edit
        var a = Answer(Facts(ledger: false, problem: "damaged"), month: 7.505);
        var other = CloudSettingsCardModel.From(a, CloudCardDraft.Of(a) with { MaxDay = "20" });
        Assert.True(other.CanSaveCaps); // the other caps are not held back by a rounded month value
    }

    [Fact]
    public async Task The_harness_flag_shows_the_not_saved_state_and_save_again_clears_it()
    {
        var (rig, vm) = await LoadedAsync(h => h.CloudLedgerSaveFailed = true);
        using var _ = rig;
        Assert.Equal(CloudBackendState.LedgerNotSaved, vm.Card.State);
        Assert.Equal(CloudPrimaryAction.SaveLedgerAgain, vm.Card.PrimaryAction);
        Assert.True(vm.ShowPrimary);
        await vm.RunPrimaryCommand.ExecuteAsync(null);
        Assert.NotEqual(CloudBackendState.LedgerNotSaved, vm.Card.State);
    }

    [Theory]
    [InlineData(7.505)]
    [InlineData(7.515)]
    [InlineData(10)]
    [InlineData(0.01)]
    public void A_typed_cap_is_compared_with_the_value_the_box_shows(double stored)
    {
        var shown = double.Parse(CloudCardDraft.Money(stored), System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(CloudSettingsCardModel.SameMoney(shown, stored)); // typing back what is shown is not an edit
        Assert.False(CloudSettingsCardModel.SameMoney(shown + 0.01, stored)); // one cent either way is an edit
        Assert.False(CloudSettingsCardModel.SameMoney(shown - 0.01 > 0 ? shown - 0.01 : shown + 0.02, stored));
    }
}
