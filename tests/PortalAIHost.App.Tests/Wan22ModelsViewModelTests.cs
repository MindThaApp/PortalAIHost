using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class Wan22ModelsViewModelTests
{
    private static CatalogueModelSummary WanSummary(string id = "wan2.2-a14b-q4", double? minVramGb = 12, double? recVramGb = 24, long sizeBytes = 21_808_960_630) => new()
    {
        Id = id,
        DisplayName = "Wan 2.2 A14B Text/Picture-to-Video (Q4)",
        Kind = "video",
        Category = "video",
        SizeBytes = sizeBytes,
        Quality = 76,
        FitsThisPc = true,
        MinVramGb = minVramGb,
        RecommendedVramGb = recVramGb,
    };

    [Fact]
    public void TwelveGbOrHigherShowsVramRequirementAndHighVramHint()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);

        var heavy = new ModelRowViewModel(vm, rig.Strings, WanSummary(minVramGb: 12, recVramGb: 24), existingCopy: false, freeDiskBytes: 100L << 30);
        Assert.True(heavy.HasVram);
        Assert.Contains("Vm_VramBoth:12|24", heavy.VramText, StringComparison.Ordinal);
        Assert.True(heavy.NeedsHighVram);
        Assert.Equal("Vm_VramNeeds12Plus", heavy.VramHintText);

        var light = new ModelRowViewModel(vm, rig.Strings, WanSummary(id: "wan2.2-ti2v-5b-q4", minVramGb: 6, recVramGb: 8), existingCopy: false, freeDiskBytes: 100L << 30);
        Assert.True(light.HasVram);
        Assert.False(light.NeedsHighVram);
        Assert.Equal("", light.VramHintText);
    }

    [Fact]
    public async Task LowFreeDiskSpaceGatesDownloadAndBlocksStartAsync()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        using var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);

        var model = WanSummary(sizeBytes: 20L << 30); // needs ~22.4 GiB with headroom
        var blocked = new ModelRowViewModel(vm, rig.Strings, model, existingCopy: false, freeDiskBytes: 10L << 30);
        Assert.True(blocked.NotEnoughDiskSpace);
        Assert.False(blocked.CanDownload);
        Assert.StartsWith("Vm_NotEnoughDiskSpace:", blocked.DiskSpaceHint, StringComparison.Ordinal);

        await vm.StartAsync(blocked);
        Assert.Equal(blocked.DiskSpaceHint, vm.ErrorLine);

        var fits = new ModelRowViewModel(vm, rig.Strings, model, existingCopy: false, freeDiskBytes: 40L << 30);
        Assert.False(fits.NotEnoughDiskSpace);
        Assert.True(fits.CanDownload);
        Assert.Equal("", fits.DiskSpaceHint);
    }
}
