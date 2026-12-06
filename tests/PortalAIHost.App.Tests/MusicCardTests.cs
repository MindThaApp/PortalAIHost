using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>The Music card on Models and storage: one word per state from what the host reports, no settings, no buttons.</summary>
public class MusicCardTests
{
    private static async Task<(Rig Rig, SettingsViewModel Vm)> StartAsync(Action<FakeHostControl>? arrange = null, FakeScenario scenario = FakeScenario.Loaded)
    {
        var rig = new Rig(scenario);
        arrange?.Invoke(rig.Host);
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();
        return (rig, vm);
    }

    private static MusicCapability Cap(bool available, string detail) => new() { Available = available, Detail = detail };

    [Fact]
    public async Task The_one_state_today_is_no_model_installed_with_the_plain_sentence()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        Assert.Equal("Vm_Music_NoModel", vm.MusicPill);
        Assert.Equal("Vm_Music_NoModel", vm.StemsPill);
        Assert.Equal("Vm_Music_NoModelNote", vm.MusicNote);
        Assert.True(vm.HasMusicNote);
    }

    [Fact]
    public async Task A_ready_capability_says_ready_and_the_sentence_goes()
    {
        var (rig, vm) = await StartAsync(h => { h.Music = Cap(true, "ready"); h.Stems = Cap(true, "busy"); });
        using var _ = rig;
        Assert.Equal("Vm_Music_Ready", vm.MusicPill);
        Assert.Equal("Vm_Music_Ready", vm.StemsPill); // busy with a model installed still counts as ready
        Assert.Equal("", vm.MusicNote);
        Assert.False(vm.HasMusicNote);
    }

    [Fact]
    public async Task Downloading_and_turned_off_have_their_own_words()
    {
        var (rig, vm) = await StartAsync(h => { h.Music = Cap(false, "downloading"); h.Stems = Cap(false, "off"); });
        using var _ = rig;
        Assert.Equal("Vm_Music_Downloading", vm.MusicPill);
        Assert.Equal("Vm_Music_Off", vm.StemsPill);
        Assert.False(vm.HasMusicNote);
    }

    [Theory]
    [InlineData("no_engine")]
    [InlineData("worker_error")]
    [InlineData("needs_download")]
    [InlineData("something_new")]
    public async Task An_unknown_reason_is_not_available_and_the_raw_code_stays_in_the_help_text(string detail)
    {
        var (rig, vm) = await StartAsync(h => h.Music = Cap(false, detail));
        using var _ = rig;
        Assert.Equal("Vm_Music_Unavailable", vm.MusicPill);
        Assert.Equal("Vm_Music_Code:" + detail, vm.MusicPillHelp);
        Assert.DoesNotContain(detail, vm.MusicPill);
        Assert.Equal("", vm.MusicNote);
    }

    [Fact]
    public async Task An_older_host_that_reports_nothing_reads_as_not_available()
    {
        var (rig, vm) = await StartAsync(h => { h.Music = null; h.Stems = null; });
        using var _ = rig;
        Assert.Equal("Vm_Music_Unavailable", vm.MusicPill);
        Assert.Equal("Vm_Music_Code:not_reported", vm.MusicPillHelp);
    }

    [Fact]
    public void The_state_is_chosen_the_same_way_whatever_the_case_of_the_word()
    {
        Assert.Equal(MusicState.NoModel, SettingsViewModel.StateOf(Cap(false, " No_Model ")));
        Assert.Equal(MusicState.Ready, SettingsViewModel.StateOf(Cap(true, "anything")));
        Assert.Equal(MusicState.Unavailable, SettingsViewModel.StateOf(null));
    }

    [Fact]
    public async Task The_card_reads_only_and_adds_no_setting()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        Assert.Empty(rig.Host.SavedSettings);
        Assert.DoesNotContain(vm.InspectRestore(SettingsSections.Models), i => i.LabelUid.Contains("Music", StringComparison.Ordinal) || i.Property.Contains("Music", StringComparison.Ordinal));
    }
}
