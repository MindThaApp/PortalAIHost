using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class HomeEventsFeedTests
{
    [Fact]
    public async Task HomeViewModel_PullsRecentJobsAndPausedForGpuThroughIHostControl()
    {
        using var rig = new Rig(default);
        rig.Host.EventsFeed = new EventsFeedSnapshot(true, ["Summarise notes"]);

        // Uses the exact 3-arg production constructor (same as HomePage.xaml.cs)
        using var vm = new HomeViewModel(rig.Shell, rig.Ui, rig.Strings);
        await vm.RefreshEventsFeedAsync();

        Assert.True(vm.PausedForGpu);
        Assert.True(vm.HasRecentJobs);
        Assert.False(vm.NoRecentJobs);
        Assert.Contains("Summarise notes", vm.RecentJobs);

        // Updating IHostControl feed and refreshing updates the VM
        rig.Host.EventsFeed = new EventsFeedSnapshot(false, ["Summarise notes", "Transcribe audio"]);
        await vm.RefreshEventsFeedAsync();

        Assert.False(vm.PausedForGpu);
        Assert.Equal(2, vm.RecentJobs.Count);
        Assert.Contains("Transcribe audio", vm.RecentJobs);
    }
}
