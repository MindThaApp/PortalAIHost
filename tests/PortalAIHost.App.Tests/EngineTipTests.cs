using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class EngineTipTests
{
    private sealed class MemoryTip : IEngineTipState
    {
        public string? DismissedFingerprint { get; private set; }

        public void SaveDismissed(string fingerprint) => DismissedFingerprint = fingerprint;
    }

    private static async Task<(Rig Rig, SettingsViewModel Vm, MemoryTip Tip)> StartAsync(string? suggested, string? dismissed = null)
    {
        var rig = new Rig(FakeScenario.Loaded);
        rig.Host.EngineSuggested = suggested;
        var tip = new MemoryTip();
        if (dismissed is not null) tip.SaveDismissed(dismissed);
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, engineTip: tip);
        await vm.LoadAsync();
        return (rig, vm, tip);
    }

    [Fact]
    public async Task The_tip_shows_for_an_NVIDIA_card_and_stays_away_once_dismissed_for_that_fingerprint()
    {
        var (rig, vm, tip) = await StartAsync("llama-cuda12");
        using var _ = rig;
        Assert.True(vm.ShowNvidiaTip);
        vm.DismissNvidiaTip();
        Assert.False(vm.ShowNvidiaTip);
        Assert.Equal("fp-1", tip.DismissedFingerprint);

        await vm.LoadEnginesAsync();
        Assert.False(vm.ShowNvidiaTip);

        rig.Host.EngineFingerprint = "fp-2"; // a new GPU or driver
        await vm.LoadEnginesAsync();
        Assert.True(vm.ShowNvidiaTip);
    }

    [Fact]
    public async Task No_tip_without_a_suggested_engine()
    {
        var (rig, vm, _) = await StartAsync(null);
        using var _r = rig;
        Assert.False(vm.ShowNvidiaTip);
    }

    [Fact]
    public void The_store_remembers_the_fingerprint_in_its_own_file()
    {
        var folder = Path.Combine(Path.GetTempPath(), "PortalAIHost.tip-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new EngineTipStore(folder);
            Assert.Null(store.DismissedFingerprint);
            store.SaveDismissed("fp-9");
            Assert.Equal("fp-9", new EngineTipStore(folder).DismissedFingerprint);
            Assert.Equal([EngineTipStore.FileName], Directory.GetFiles(folder).Select(Path.GetFileName));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
