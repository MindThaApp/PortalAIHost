using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class HomeLabViewModelTests
{
    private static HomeLabViewModel Make(Rig rig, int seed = 0) =>
        new(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, newId: () => "id" + seed++);

    private static HomeLabServiceInfo Info(string id, string name, string group = "media", string address = "http://media.example.test:8096") =>
        new() { Id = id, Name = name, Group = group, Probe = "http", Address = address };

    [Fact]
    public async Task An_empty_list_shows_the_empty_state_and_no_summary()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig);
        await vm.LoadAsync();
        Assert.True(vm.ShowEmpty);
        Assert.False(vm.HasServices);
        Assert.Equal("", vm.SummaryLine);
        Assert.Empty(vm.Groups);
    }

    [Fact]
    public async Task Services_are_grouped_and_a_blank_group_becomes_other()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Host.SaveHomeLabAsync([Info("a", "A"), Info("b", "B", "storage"), Info("c", "C"), Info("d", "D", "")]);
        var vm = Make(rig);
        await vm.LoadAsync();
        Assert.False(vm.ShowEmpty);
        Assert.Equal(["media", "storage", "Vm_HomeLabGroupOther"], vm.Groups.Select(g => g.Name).ToArray());
        Assert.Equal(["a", "c"], vm.Groups[0].Cards.Select(c => c.Id).ToArray());
    }

    [Fact]
    public async Task The_summary_counts_the_services_that_answer()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig);
        vm.Show(new HomeLabListing
        {
            Services =
            [
                new() { Service = Info("a", "A"), State = "up" },
                new() { Service = Info("b", "B"), State = "slow" },
                new() { Service = Info("c", "C"), State = "down" },
            ],
        });
        Assert.Equal("Vm_HomeLabSummary:2|3 Vm_HomeLabSummaryDown:1", vm.SummaryLine);
        vm.Show(new HomeLabListing { Services = [new() { Service = Info("a", "A"), State = "unknown" }] });
        Assert.Equal("Vm_HomeLabSummaryChecking", vm.SummaryLine);
        vm.Show(new HomeLabListing { Services = [new() { Service = Info("a", "A"), State = "paused" }] });
        Assert.Equal("Vm_HomeLabSummaryPaused", vm.SummaryLine);
    }

    [Fact]
    public async Task The_group_with_a_down_service_comes_first_and_cards_update_in_place()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig);
        HomeLabListing Listing(string stateB) => new()
        {
            Services = [new() { Service = Info("a", "A", "media"), State = "up" }, new() { Service = Info("b", "B", "storage"), State = stateB }],
        };
        vm.Show(Listing("up"));
        Assert.Equal("media", vm.Groups[0].Name);
        var card = vm.Groups[1].Cards[0];
        vm.Show(Listing("up"));
        Assert.Same(card, vm.Groups[1].Cards[0]);
        vm.Show(Listing("down"));
        Assert.Equal("storage", vm.Groups[0].Name);
        Assert.True(vm.Groups[0].Cards[0].IsDown);
        Assert.Equal("Vm_HomeLabStateDown", vm.Groups[0].Cards[0].StateText);
    }

    [Fact]
    public async Task Adding_a_service_saves_it_and_a_bad_draft_says_why()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig);
        await vm.LoadAsync();
        vm.BeginAdd();
        Assert.False(await vm.SaveDraftAsync());
        Assert.Equal("Vm_HomeLabProblemNoName", vm.DraftError);
        vm.Draft.Name = "Media";
        vm.Draft.Address = "https://www.example.com";
        Assert.False(await vm.SaveDraftAsync());
        Assert.Equal("Vm_HomeLabProblemNotHome", vm.DraftError);
        vm.Draft.OutsideHome = false;
        vm.Draft.Address = "http://media.example.test:8096";
        Assert.True(await vm.SaveDraftAsync());
        Assert.Single(rig.Host.HomeLabServices);
        Assert.Single(vm.Groups);
    }

    [Fact]
    public async Task A_tcp_draft_needs_a_port()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig);
        vm.BeginAdd();
        vm.Draft.Name = "NAS";
        vm.Draft.ProbeIndex = 1;
        vm.Draft.Address = "192.0.2.10";
        Assert.False(await vm.SaveDraftAsync());
        Assert.Equal("Vm_HomeLabProblemBadPort", vm.DraftError);
        vm.Draft.PortText = "445";
        Assert.True(await vm.SaveDraftAsync());
        Assert.Equal(445, rig.Host.HomeLabServices[0].Port);
    }

    [Fact]
    public async Task Deleting_asks_first_and_does_nothing_when_refused()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Host.SaveHomeLabAsync([Info("a", "A")]);
        var vm = Make(rig);
        await vm.LoadAsync();
        rig.Dialogs.Answer = false;
        Assert.False(await vm.RemoveAsync("a"));
        Assert.Equal(1, rig.Dialogs.Asked);
        Assert.Single(rig.Host.HomeLabServices);
        rig.Dialogs.Answer = true;
        Assert.True(await vm.RemoveAsync("a"));
        Assert.Empty(rig.Host.HomeLabServices);
        Assert.True(vm.ShowEmpty);
    }

    [Fact]
    public async Task Moving_a_service_changes_the_saved_order()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Host.SaveHomeLabAsync([Info("a", "A"), Info("b", "B")]);
        var vm = Make(rig);
        await vm.LoadAsync();
        Assert.True(await vm.MoveAsync("a", 1));
        Assert.Equal(["b", "a"], rig.Host.HomeLabServices.Select(s => s.Id).ToArray());
        Assert.False(await vm.MoveAsync("a", 1));
    }

    [Fact]
    public async Task A_refused_save_shows_a_calm_line_in_the_flyout()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig);
        vm.BeginAdd();
        vm.Draft.Name = "Media";
        vm.Draft.Address = "http://media.example.test";
        rig.Host.HomeLabSaveError = "no";
        Assert.False(await vm.SaveDraftAsync());
        Assert.Equal("Vm_HomeLabSaveFailed", vm.DraftError);
    }

    [Fact]
    public async Task A_load_error_from_the_host_is_shown_as_one_calm_line()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = Make(rig);
        vm.Show(new HomeLabListing { LoadError = "x" });
        Assert.Equal("Vm_HomeLabFileRejected", vm.ErrorLine);
        Assert.False(vm.ShowEmpty);
        await Task.CompletedTask;
    }
}
