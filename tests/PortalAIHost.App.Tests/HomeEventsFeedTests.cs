using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class HomeEventsFeedTests
{
    [Fact]
    public void HomeViewModel_PullsRecentJobsAndPausedForGpuFromEventsFeedSource()
    {
        using var rig = new Rig(default);
        bool paused = true;
        var titles = new List<string> { "Summarise notes" };

        using var vm = new HomeViewModel(rig.Shell, rig.Ui, rig.Strings, () => (paused, titles));

        Assert.True(vm.PausedForGpu);
        Assert.True(vm.HasRecentJobs);
        Assert.False(vm.NoRecentJobs);
        Assert.Contains("Summarise notes", vm.RecentJobs);

        // Updating feed source and refreshing reflects new state
        paused = false;
        titles.Add("Transcribe audio");
        vm.RefreshEventsFeed();

        Assert.False(vm.PausedForGpu);
        Assert.Equal(2, vm.RecentJobs.Count);
        Assert.Contains("Transcribe audio", vm.RecentJobs);
    }
}
