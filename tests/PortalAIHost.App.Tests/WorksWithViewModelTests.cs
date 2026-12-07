using System.Text.RegularExpressions;
using System.Xml.Linq;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

internal sealed class ScriptedBackendDialogs : IBackendDialogs
{
    /// <summary>Each shown dialog takes the next step: it fills the draft and says whether the user pressed Add.</summary>
    public Queue<Func<BackendDraft, bool>> Steps { get; } = new();
    public Queue<Func<PeerHostDraft, bool>> PeerSteps { get; } = new();

    public List<string?> ErrorsSeen { get; } = new();
    public int Shown { get; private set; }

    public Task<bool> ShowAddAsync(BackendDraft draft)
    {
        Shown++;
        ErrorsSeen.Add(draft.Error);
        return Task.FromResult(Steps.Count > 0 && Steps.Dequeue()(draft));
    }

    public Task<bool> ShowPairPeerAsync(PeerHostDraft draft)
    {
        Shown++;
        ErrorsSeen.Add(draft.Error);
        return Task.FromResult(PeerSteps.Count > 0 && PeerSteps.Dequeue()(draft));
    }
}

public class WorksWithViewModelTests
{
    private static BackendSummary Ollama(bool key = false) => new()
    {
        Id = "ollama", Name = "Ollama", ProfileId = "ollama", Address = "http://127.0.0.1:11434", Enabled = true, HasKey = key,
        Status = BackendStatuses.Running, Version = "0.5.1",
        Models =
        [
            new BackendModelSummary { Id = "ollama/llama3.2:3b", DisplayId = "llama3.2:3b", RawId = "llama3.2:3b", Features = new ExternalModelFeatures { Tools = FeatureSupport.Yes }, Reported = new ExternalModelFeatures { Tools = FeatureSupport.Yes } },
            new BackendModelSummary { Id = "ollama/gemma", DisplayId = "gemma", RawId = "gemma" },
        ],
    };

    private static async Task<(Rig Rig, ScriptedBackendDialogs Dialogs, WorksWithViewModel Vm)> StartAsync(Action<FakeHostControl>? seed = null)
    {
        var rig = new Rig(FakeScenario.Loaded);
        seed?.Invoke(rig.Host);
        var dialogs = new ScriptedBackendDialogs();
        var vm = new WorksWithViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, dialogs);
        await vm.LoadAsync();
        return (rig, dialogs, vm);
    }

    [Fact]
    public async Task Starts_off_and_empty_with_the_plain_title()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        Assert.False(vm.Enabled);
        Assert.True(vm.IsOff);
        Assert.False(vm.IsLoading);
        Assert.True(vm.ShowEmpty);
        Assert.Empty(vm.Backends);
        Assert.Equal("Vm_WwTitlePlain", vm.TitleText);
        Assert.Equal("Vm_WwProbeIdle", vm.DetectedNote);
    }

    [Fact]
    public async Task Shows_the_placeholder_until_the_first_answer()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new WorksWithViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, new ScriptedBackendDialogs());
        Assert.True(vm.IsLoading);
        Assert.False(vm.IsReady);
        Assert.False(vm.ShowEmpty);
        await vm.LoadAsync();
        Assert.True(vm.IsReady);
    }

    [Fact]
    public async Task Saved_apps_get_a_card_with_words_for_status_models_and_key()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(Ollama(key: true)));
        using var _ = rig;
        var row = Assert.Single(vm.Backends);
        Assert.Equal("Ollama", row.Name);
        Assert.Equal("Vm_WwStatusRunning", row.StatusText);
        Assert.True(row.StatusIsGood);
        Assert.Equal("Vm_WwCountVersion:Vm_WwModelsN:2|0.5.1", row.DetailText);
        Assert.Equal("Vm_WwKeySaved", row.KeyStateText);
        Assert.Equal(2, row.Models.Count);
        Assert.Equal("llama3.2:3b", row.Models[0].RawId);
        Assert.Equal("Vm_WwTitle:Ollama", vm.TitleText);
    }

    [Theory]
    [InlineData(BackendStatuses.NotRunning, "Vm_WwStatusNotRunning", false)]
    [InlineData(BackendStatuses.Disabled, "Vm_WwStatusOff", false)]
    [InlineData(BackendStatuses.NeedsKey, "Vm_WwStatusNeedsKey", true)]
    [InlineData(BackendStatuses.Error, "Vm_WwStatusError", true)]
    public async Task Every_status_has_its_own_words(string status, string words, bool attention)
    {
        var b = Ollama();
        b.Status = status;
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(b));
        using var _ = rig;
        var row = vm.Backends[0];
        Assert.Equal(words, row.StatusText);
        Assert.Equal(attention, row.StatusNeedsAttention);
        Assert.False(row.StatusIsGood);
    }

    [Fact]
    public async Task The_title_names_added_and_found_apps_in_a_list()
    {
        var (rig, _, vm) = await StartAsync(h =>
        {
            h.SeedBackend(Ollama());
            h.ProbeResults.Add(new BackendProbeResult { ProfileId = "lmstudio", Name = "LM Studio", Address = "http://127.0.0.1:1234", Found = true, Status = BackendStatuses.Running });
            h.ProbeResults.Add(new BackendProbeResult { ProfileId = "jan", Name = "Jan", Address = "http://127.0.0.1:1337", Found = true, Status = BackendStatuses.Running });
            h.ProbeResults.Add(new BackendProbeResult { ProfileId = "x", Name = "Not found", Address = "http://127.0.0.1:9", Found = false });
        });
        using var _ = rig;
        await vm.ProbeCommand.ExecuteAsync(null);
        // Ollama, LM Studio and Jan: the first two are joined with the separator, the last with the "and" text.
        Assert.Equal("Vm_WwTitle:Vm_WwAnd:OllamaVm_WwListSeparatorLM Studio|Jan", vm.TitleText);
    }

    [Fact]
    public async Task Probe_lists_only_apps_that_answered_and_changes_nothing()
    {
        var (rig, _, vm) = await StartAsync(h =>
        {
            h.ProbeResults.Add(new BackendProbeResult { ProfileId = "ollama", Name = "Ollama", Address = "http://127.0.0.1:11434", Found = true, Status = BackendStatuses.Running });
            h.ProbeResults.Add(new BackendProbeResult { ProfileId = "jan", Name = "Jan", Address = "http://127.0.0.1:1337", Found = false });
        });
        using var _ = rig;
        await vm.ProbeCommand.ExecuteAsync(null);
        var chip = Assert.Single(vm.Detected);
        Assert.Equal("Ollama", chip.Name);
        Assert.Equal("Vm_WwChipRunning", chip.StatusText);
        Assert.True(chip.CanAdd);
        Assert.Empty(vm.Backends);
        Assert.False(vm.Probing);
        Assert.Equal("Vm_WwTitle:Ollama", vm.TitleText);
    }

    [Fact]
    public async Task Nothing_found_says_what_to_try()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        await vm.ProbeCommand.ExecuteAsync(null);
        Assert.Empty(vm.Detected);
        Assert.Equal("Vm_WwProbeNone", vm.DetectedNote);
        Assert.True(vm.ShowDetectedNote);
    }

    [Fact]
    public async Task Probe_then_Add_saves_the_app_and_turns_its_chip_into_Added()
    {
        var (rig, _, vm) = await StartAsync(h => h.ProbeResults.Add(new BackendProbeResult
        {
            ProfileId = "ollama", Name = "Ollama", Address = "http://127.0.0.1:11434", Found = true, Status = BackendStatuses.Running,
        }));
        using var _ = rig;
        await vm.ProbeCommand.ExecuteAsync(null);
        await vm.AddDetectedCommand.ExecuteAsync("http://127.0.0.1:11434");
        var row = Assert.Single(vm.Backends);
        Assert.Equal("http://127.0.0.1:11434", row.Address);
        Assert.Equal("Vm_WwAdded:Ollama", vm.Message);
        Assert.False(vm.MessageIsError);
        var chip = Assert.Single(vm.Detected);
        Assert.False(chip.CanAdd);
        Assert.Equal("Vm_WwChipAdded", chip.StatusText);
    }

    [Fact]
    public async Task An_app_that_needs_a_key_opens_the_dialog_filled_in()
    {
        var (rig, dialogs, vm) = await StartAsync(h => h.ProbeResults.Add(new BackendProbeResult
        {
            ProfileId = "jan", Name = "Jan", Address = "http://127.0.0.1:1337", Found = true, Status = BackendStatuses.NeedsKey,
        }));
        using var _ = rig;
        BackendDraft? seen = null;
        dialogs.Steps.Enqueue(d =>
        {
            seen = new BackendDraft { ProfileId = d.ProfileId, Name = d.Name, Address = d.Address };
            d.Key = "jan-secret";
            return true;
        });
        await vm.ProbeCommand.ExecuteAsync(null);
        await vm.AddDetectedCommand.ExecuteAsync("http://127.0.0.1:1337");
        Assert.Equal(("jan", "Jan", "http://127.0.0.1:1337"), (seen!.ProfileId, seen.Name, seen.Address));
        Assert.True(Assert.Single(vm.Backends).HasKey);
    }

    [Fact]
    public async Task Chips_are_told_apart_by_address_and_an_unnamed_server_stays_out_of_the_title()
    {
        var (rig, _, vm) = await StartAsync(h =>
        {
            h.ProbeResults.Add(new BackendProbeResult { ProfileId = "openai", Name = "OpenAI-compatible server", Address = "http://127.0.0.1:8080", Found = true, Status = BackendStatuses.Running });
            h.ProbeResults.Add(new BackendProbeResult { ProfileId = "openai", Name = "OpenAI-compatible server", Address = "http://127.0.0.1:5000", Found = true, Status = BackendStatuses.Running });
            h.ProbeResults.Add(new BackendProbeResult { ProfileId = "ollama", Name = "Ollama", Address = "http://127.0.0.1:11434", Found = true, Status = BackendStatuses.Running });
        });
        using var _ = rig;
        await vm.ProbeCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Detected.Count);
        Assert.Equal("Vm_WwTitle:Ollama", vm.TitleText);

        await vm.AddDetectedCommand.ExecuteAsync("http://127.0.0.1:5000");
        var row = Assert.Single(vm.Backends);
        Assert.Equal("http://127.0.0.1:5000", row.Address);
        Assert.False(vm.Detected.Single(c => c.Address == "http://127.0.0.1:5000").CanAdd);
        Assert.True(vm.Detected.Single(c => c.Address == "http://127.0.0.1:8080").CanAdd);
    }

    [Fact]
    public async Task Add_manually_uses_the_dialog_as_the_approval()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        await vm.AddManualCommand.ExecuteAsync(null); // cancelled: the script has no step
        Assert.Equal(1, dialogs.Shown);
        Assert.Empty(vm.Backends);

        dialogs.Steps.Enqueue(d =>
        {
            d.Name = "My server";
            d.Address = "127.0.0.1:8080";
            return true;
        });
        await vm.AddManualCommand.ExecuteAsync(null);
        var row = Assert.Single(vm.Backends);
        Assert.Equal("My server", row.Name);
    }

    [Fact]
    public async Task A_refused_add_shows_the_hosts_own_words_and_the_dialog_opens_again_with_them()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;
        dialogs.Steps.Enqueue(d =>
        {
            d.Address = "192.168.1.5:8080"; // right shape, but not on this PC: the host says no
            return true;
        });
        // Second round: the user gives up.
        await vm.AddManualCommand.ExecuteAsync(null);
        Assert.Equal(2, dialogs.Shown);
        Assert.Null(dialogs.ErrorsSeen[0]);
        Assert.Contains("Only apps on this PC", dialogs.ErrorsSeen[1]);
        Assert.Empty(vm.Backends);
    }

    [Theory]
    [InlineData("127.0.0.1:8080", true)]
    [InlineData("http://127.0.0.1:8080", true)]
    [InlineData("http://127.0.0.1:8080/v1", true)]
    [InlineData("localhost:1234", true)]
    [InlineData("http://[::1]:5000/", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("http://127.0.0.1:99999", false)]
    [InlineData("ftp://127.0.0.1:80", false)]
    [InlineData("not an address", false)]
    [InlineData("", false)]
    public void The_address_shape_is_checked_before_anything_is_sent(string text, bool ok)
    {
        Assert.Equal(ok, BackendDraft.IsAddressShape(text));
        var draft = new BackendDraft { Address = text };
        Assert.Equal(ok, draft.Problem(new KeyStrings()) is null);
    }

    [Fact]
    public async Task The_key_is_not_kept_after_it_is_saved_or_after_an_add()
    {
        var (rig, dialogs, vm) = await StartAsync(h => h.SeedBackend(Ollama()));
        using var _ = rig;
        const string secret = "sk-very-secret-123";
        var row = vm.Backends[0];
        await row.SaveKeyCommand.ExecuteAsync(secret);
        Assert.True(row.HasKey);
        Assert.DoesNotContain(secret, vm.Message);
        Assert.DoesNotContain(StringsInside(row), s => s.Contains(secret, StringComparison.Ordinal));
        Assert.DoesNotContain(StringsInside(vm), s => s.Contains(secret, StringComparison.Ordinal));

        BackendDraft? kept = null;
        dialogs.Steps.Enqueue(d =>
        {
            d.Address = "127.0.0.1:8081";
            d.Key = secret;
            kept = d;
            return true;
        });
        await vm.AddManualCommand.ExecuteAsync(null);
        Assert.Equal("", kept!.Key);
        Assert.DoesNotContain(StringsInside(vm), s => s.Contains(secret, StringComparison.Ordinal));
        Assert.DoesNotContain(secret, new BackendAddCommand { Key = secret }.ToString());
    }

    // Every string a view model holds in a public property, so a retained key would be found.
    private static IEnumerable<string> StringsInside(object model) =>
        model.GetType().GetProperties().Where(p => p.PropertyType == typeof(string) && p.GetIndexParameters().Length == 0).Select(p => (string?)p.GetValue(model) ?? "");

    [Fact]
    public async Task Remove_key_clears_the_saved_key_without_asking()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(Ollama(key: true)));
        using var _ = rig;
        await vm.Backends[0].RemoveKeyCommand.ExecuteAsync(null);
        Assert.False(vm.Backends[0].HasKey);
        Assert.Equal("Vm_WwKeyNone", vm.Backends[0].KeyStateText);
        Assert.Equal(0, rig.Dialogs.Asked);
    }

    [Fact]
    public async Task Remove_asks_first_and_says_nothing_is_deleted_from_the_app()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(Ollama()));
        using var _ = rig;
        rig.Dialogs.Answer = false;
        await vm.Backends[0].RemoveCommand.ExecuteAsync(null);
        Assert.Equal(1, rig.Dialogs.Asked);
        Assert.Single(vm.Backends); // declined: still there

        rig.Dialogs.Answer = true;
        await vm.Backends[0].RemoveCommand.ExecuteAsync(null);
        Assert.Empty(vm.Backends);
        Assert.True(vm.ShowEmpty);
        Assert.Equal("Vm_WwRemoved:Ollama", vm.Message);
        Assert.Equal("Vm_WwRemoveConfirm", rig.Dialogs.ConfirmTexts[^1]);
    }

    [Fact]
    public async Task The_main_switch_goes_to_the_host_and_back()
    {
        var (rig, _, vm) = await StartAsync();
        using var _ = rig;
        vm.Enabled = true;
        Assert.True((await rig.Host.GetBackendsAsync()).Enabled);
        Assert.False(vm.IsOff);
        vm.Enabled = false;
        Assert.False((await rig.Host.GetBackendsAsync()).Enabled);
        await vm.LoadAsync(); // reading back does not send the value again
        Assert.False(vm.Enabled);
    }

    [Fact]
    public async Task A_per_app_switch_turns_one_connection_off_and_shows_Switched_off()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(Ollama()));
        using var _ = rig;
        vm.Backends[0].IsOn = false;
        Assert.False((await rig.Host.GetBackendsAsync()).Backends[0].Enabled);
        Assert.Equal("Vm_WwStatusOff", vm.Backends[0].StatusText);
    }

    [Fact]
    public async Task Test_and_Refresh_ask_the_app_and_say_what_was_found()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(Ollama()));
        using var _ = rig;
        await vm.Backends[0].TestCommand.ExecuteAsync(null);
        Assert.Equal("Vm_WwTestOk:Ollama|Vm_WwModelsN:2", vm.Message);
        Assert.False(vm.MessageIsError);
        await vm.Backends[0].RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Vm_WwRefreshed:Ollama|Vm_WwModelsN:2", vm.Message);
        Assert.False(vm.Backends[0].Busy);
    }

    [Fact]
    public async Task A_failed_test_names_the_status_in_words()
    {
        var b = Ollama();
        b.Status = BackendStatuses.Disabled;
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(b));
        using var _ = rig;
        await vm.Backends[0].TestCommand.ExecuteAsync(null);
        Assert.StartsWith("Vm_WwTestNot:Ollama|", vm.Message);
        Assert.True(vm.MessageIsError);
    }

    [Fact]
    public async Task A_model_flag_round_trips_to_the_host_and_back_to_the_row()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(Ollama()));
        using var _ = rig;
        var gemma = vm.Backends[0].Models[1];
        var vision = gemma.Capabilities.First(c => c.Capability == BackendCapability.Vision);
        Assert.Equal("Vm_WwStateUnknown", vision.StateText);
        Assert.True(vision.CanTick);

        vision.Ticked = true;
        var stored = (await rig.Host.GetBackendsAsync()).Backends[0].Models[1];
        Assert.True(stored.Manual.Vision);
        Assert.Equal(FeatureSupport.Yes, stored.Features.Vision);
        Assert.Equal("Vm_WwStateYesByYou", vision.StateText);
        Assert.Same(gemma, vm.Backends[0].Models[1]); // updated in place: the focus stays

        gemma.ShowToApps = false;
        Assert.True((await rig.Host.GetBackendsAsync()).Backends[0].Models[1].Hidden);
        gemma.ShowToApps = true;
        Assert.False((await rig.Host.GetBackendsAsync()).Backends[0].Models[1].Hidden);
    }

    [Fact]
    public async Task What_the_app_reports_cannot_be_ticked_over()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(Ollama()));
        using var _ = rig;
        var tools = vm.Backends[0].Models[0].Capabilities.First(c => c.Capability == BackendCapability.Tools);
        Assert.Equal("Vm_WwStateYes", tools.StateText);
        Assert.False(tools.CanTick);
    }

    [Fact]
    public async Task A_refused_change_puts_the_real_values_back()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(Ollama()));
        using var _ = rig;
        await rig.Host.RemoveBackendAsync("ollama"); // the app vanishes behind the page
        vm.Backends[0].IsOn = false;
        Assert.True(vm.MessageIsError);
        Assert.Empty(vm.Backends);
    }

    [Fact]
    public async Task No_host_says_so_and_disables_the_page()
    {
        var rig = new Rig(FakeScenario.NoHost);
        using var _ = rig;
        var vm = new WorksWithViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, new ScriptedBackendDialogs());
        await vm.LoadAsync();
        Assert.False(vm.Available);
        Assert.False(vm.IsLoading);
        Assert.True(vm.MessageIsError);
        Assert.False(vm.CanProbe);
    }

    [Fact]
    public async Task The_per_app_grant_goes_to_the_host_and_starts_off()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new AppsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        await vm.LoadAsync();
        var row = vm.Clients[0];
        Assert.False(row.UseExternalModels);
        row.UseExternalModels = true;
        Assert.Equal([(row.AppId, true)], rig.Host.ExternalGrantCalls);
        Assert.True((await rig.Host.ListClientsAsync()).First(c => c.AppId == row.AppId).UseExternalModels);
        row.UseExternalModels = false;
        Assert.Equal((row.AppId, false), rig.Host.ExternalGrantCalls[^1]);
    }

    [Fact]
    public async Task Loading_a_row_with_the_grant_on_does_not_send_it_again()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new AppsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        await vm.LoadAsync();
        await rig.Host.SetUseExternalModelsAsync(vm.Clients[0].AppId, true);
        rig.Host.ExternalGrantCalls.Clear();
        await vm.LoadAsync();
        Assert.True(vm.Clients[0].UseExternalModels);
        Assert.Empty(rig.Host.ExternalGrantCalls);
    }

    [Fact]
    public async Task A_refused_grant_flips_the_switch_back()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new AppsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        await vm.LoadAsync();
        var row = vm.Clients[0];
        await rig.Host.RevokeClientAsync(row.TokenId); // gone behind the page: the host answers not found
        row.UseExternalModels = true;
        Assert.False(row.UseExternalModels);
        Assert.NotEqual("", vm.ErrorLine);
    }

    [Fact]
    public async Task Remote_offline_backend_greys_out_models_with_offline_chip_and_toggles_fallback()
    {
        var (rig, _, vm) = await StartAsync(h => h.SeedBackend(new BackendSummary
        {
            Id = "aimax",
            Name = "AI Max Linux",
            ProfileId = "ollama",
            Address = "http://192.168.1.50:11434",
            Enabled = true,
            IsRemote = true,
            Status = BackendStatuses.NotRunning,
            Models = [new BackendModelSummary { Id = "aimax/llama3", RawId = "llama3", DisplayId = "llama3" }],
        }));

        var row = Assert.Single(vm.Backends);
        Assert.True(row.IsRemote);
        Assert.True(row.IsOffline);
        Assert.Equal(rig.Strings.Get("Vm_WwStatusOffline"), row.StatusText);

        var model = Assert.Single(row.Models);
        Assert.True(model.IsOffline);
        Assert.Equal(0.5, model.ModelOpacity);
        Assert.Equal(rig.Strings.Get("Vm_WwStatusOffline"), model.OfflineChipText);

        Assert.False(vm.FallbackToLocal);
        vm.FallbackToLocal = true;
        await Task.Delay(20);
        Assert.True((await rig.Host.GetBackendsAsync()).FallbackToLocal);
    }

    [Fact]
    public async Task Pairs_peer_host_shows_all_capabilities_and_tests_connection()
    {
        var (rig, dialogs, vm) = await StartAsync();
        using var _ = rig;

        Assert.True(vm.ShowNoPeers);
        Assert.False(vm.HasPeerHosts);

        dialogs.PeerSteps.Enqueue(d => { d.Address = "192.168.1.50"; d.Code = "ABCD12"; d.Name = "Studio PC"; return true; });
        await vm.PairPeerHostCommand.ExecuteAsync(null);

        Assert.False(vm.ShowNoPeers);
        Assert.True(vm.HasPeerHosts);
        var peer = Assert.Single(vm.PeerHosts);
        Assert.Equal("Studio PC", peer.Name);
        Assert.False(peer.IsOffline);
        Assert.Equal(1.0, peer.CardOpacity);
        Assert.Contains("Vm_WwPeerCapChat", peer.CapabilitiesText);
        Assert.Contains("Vm_WwPeerCapImage", peer.CapabilitiesText);
        Assert.Contains("Vm_WwPeerCapVideo", peer.CapabilitiesText);
        Assert.Contains("Vm_WwPeerCapSpeech", peer.CapabilitiesText);

        await vm.TestPeerHostAsync(peer);
        Assert.StartsWith("Vm_WwPeerTestOk:", vm.Message);
    }

    [Fact]
    public async Task Offline_peer_host_shows_offline_chip_greys_card_and_removes_cleanly()
    {
        var (rig, _, vm) = await StartAsync(h =>
        {
            h.PeerHostReachable = false;
            h.SeedPeerHost(new PeerHostSummary
            {
                Id = "studio",
                Name = "Studio PC",
                Address = "192.168.1.60",
                Port = RemoteApi.DefaultPort,
                DeviceId = "dev_studio",
                Enabled = true,
                Paired = true,
                HasToken = true,
                Status = BackendStatuses.NotRunning,
                SupportsChat = true,
                SupportsImage = true,
                SupportsVideo = true,
                SupportsSpeech = true,
                Models = [new BackendModelSummary { Id = "studio/llama3", DisplayId = "llama3", RawId = "llama3" }],
            });
        });
        using var _ = rig;

        var peer = Assert.Single(vm.PeerHosts);
        Assert.True(peer.IsOffline);
        Assert.Equal(0.5, peer.CardOpacity);
        Assert.Equal(rig.Strings.Get("Vm_WwStatusOffline"), peer.StatusText);

        await vm.TestPeerHostAsync(peer);
        Assert.StartsWith("Vm_WwPeerTestNot:", vm.Message);

        peer.IsOn = false;
        await Task.Delay(20);
        Assert.False((await rig.Host.GetPeerHostsAsync()).Peers[0].Enabled);

        rig.Dialogs.Answer = true;
        await vm.RemovePeerHostAsync(peer);
        Assert.Empty(vm.PeerHosts);
        Assert.True(vm.ShowNoPeers);
        Assert.StartsWith("Vm_WwPeerRemoved:", vm.Message);
    }
}

public class WorksWithResourceTests
{
    private static readonly string AppDir = FindAppDir();

    private static string FindAppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PortalAIHost.App");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("App folder not found above the test output.");
    }

    [Fact]
    public void Every_text_key_the_page_code_asks_for_exists_in_English()
    {
        var keys = XDocument.Load(Path.Combine(AppDir, "Strings", "en-US", "Resources.resw")).Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet();
        var wanted = new HashSet<string>();
        foreach (var file in new[] { "ViewModels/WorksWithViewModel.cs", "ViewModels/WorksWithRows.cs", "ViewModels/BackendDraft.cs", "Services/WinUiDialogService.WorksWith.cs" })
            foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(AppDir, file)), "\"(Vm_Ww[A-Za-z0-9]+)\"")) wanted.Add(m.Groups[1].Value);
        // The capability words are built from the capability name.
        foreach (var c in Enum.GetNames<BackendCapability>()) wanted.Add("Vm_WwCap" + c);
        wanted.Add("Vm_AutoExternalModels");
        wanted.Remove("Vm_WwCap");
        var missing = wanted.Where(k => !keys.Contains(k)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void The_page_never_carries_a_colour_a_brand_or_a_logo()
    {
        var xaml = File.ReadAllText(Path.Combine(AppDir, "Pages", "Settings", "WorksWithSettings.xaml"));
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{6,8}\b", xaml);
        Assert.DoesNotContain("<Image", xaml);
        Assert.DoesNotContain("ImageIcon", xaml);
        Assert.DoesNotMatch("<SolidColorBrush|Foreground=\"(Red|Green|Blue|Black|White)", xaml);
    }
}
