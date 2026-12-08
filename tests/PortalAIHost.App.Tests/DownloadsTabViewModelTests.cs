using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class DownloadsTabViewModelTests
{
    private static ModelsViewModel Make(Rig rig) => new(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);

    [Fact]
    public async Task DownloadsTab_ListsActiveQueuedPausedAndFailed_WithSpeedEtaSizeAndActions()
    {
        using var rig = new Rig(FakeScenario.DownloadsQueue);
        using var vm = Make(rig);
        await vm.LoadAsync();

        Assert.True(vm.HasDownloadQueue);
        Assert.True(vm.HasPartialFiles);
        Assert.False(vm.NoDownloadsInTab);
        Assert.True(vm.CanPauseAll);
        Assert.True(vm.CanResumeAll);
        Assert.True(vm.HasDownloadsBadge);
        Assert.Equal("4", vm.DownloadsTabBadgeText);

        var active = vm.DownloadQueue.Single(d => d.Id == "chat-14b");
        Assert.Equal("downloading", active.State);
        Assert.Equal("45%", active.PercentText);
        Assert.True(active.HasSpeed);
        Assert.True(active.HasEta);
        Assert.True(active.CanPause);
        Assert.True(active.CanCancel);
        Assert.False(active.CanMoveUp);
        Assert.True(active.CanMoveDown);

        var queued = vm.DownloadQueue.Single(d => d.Id == "chat-8b");
        Assert.Equal("queued", queued.State);
        Assert.True(queued.CanPause);
        Assert.True(queued.CanMoveUp);
        Assert.False(queued.CanMoveDown);

        var paused = vm.DownloadQueue.Single(d => d.Id == "qwen3-30b");
        Assert.Equal("paused", paused.State);
        Assert.True(paused.CanResume);
        Assert.True(paused.CanCancel);

        var failed = vm.DownloadQueue.Single(d => d.Id == "embed-small");
        Assert.Equal("failed", failed.State);
        Assert.True(failed.HasError);
        Assert.Equal("Connection timed out.", failed.ErrorMessage);
        Assert.True(failed.CanRetry);
        Assert.True(failed.CanCancel);

        // Partial files list includes paused and cancelled items with size
        Assert.Contains(vm.PartialFiles, p => p.Id == "qwen3-30b" && p.PartialSizeText == Fmt.Bytes(6_000_000_000));
        Assert.Contains(vm.PartialFiles, p => p.Id == "vision-7b" && p.PartialSizeText == Fmt.Bytes(1_500_000_000));
    }

    [Fact]
    public async Task QueueReorder_MoveUpAndDown_ChangesActiveAndQueuedOrder()
    {
        using var rig = new Rig(FakeScenario.DownloadsQueue);
        using var vm = Make(rig);
        await vm.LoadAsync();

        var first = vm.DownloadQueue[0];
        var second = vm.DownloadQueue[1];
        Assert.Equal("chat-14b", first.Id);
        Assert.Equal("chat-8b", second.Id);

        await second.MoveUpCommand.ExecuteAsync(null);
        Assert.Equal("chat-8b", vm.DownloadQueue[0].Id);
        Assert.Equal("downloading", vm.DownloadQueue[0].State);
        Assert.Equal("chat-14b", vm.DownloadQueue[1].Id);
        Assert.Equal("queued", vm.DownloadQueue[1].State);

        await vm.DownloadQueue[0].MoveDownCommand.ExecuteAsync(null);
        Assert.Equal("chat-14b", vm.DownloadQueue[0].Id);
        Assert.Equal("chat-8b", vm.DownloadQueue[1].Id);
    }

    [Fact]
    public async Task PauseAllAndResumeAll_TogglesAllActiveQueuedAndPausedFailedDownloads()
    {
        using var rig = new Rig(FakeScenario.DownloadsQueue);
        using var vm = Make(rig);
        await vm.LoadAsync();

        await vm.PauseAllDownloadsCommand.ExecuteAsync(null);
        Assert.False(vm.CanPauseAll);
        Assert.True(vm.CanResumeAll);
        Assert.DoesNotContain(vm.DownloadQueue, d => d.State is "downloading" or "queued");

        await vm.ResumeAllDownloadsCommand.ExecuteAsync(null);
        Assert.True(vm.CanPauseAll);
        Assert.False(vm.CanResumeAll);
        Assert.Contains(vm.DownloadQueue, d => d.State == "downloading");
    }

    [Fact]
    public async Task CancelConfirmation_KeepPreservesPartialFile_DeleteRemovesIt()
    {
        using var rig = new Rig(FakeScenario.DownloadsQueue);
        using var vm = Make(rig);
        await vm.LoadAsync();

        var active = vm.DownloadQueue.Single(d => d.Id == "chat-14b");
        rig.Dialogs.Answer = false; // Keep
        await active.CancelCommand.ExecuteAsync(null);
        Assert.True(rig.Dialogs.DefaultConfirms[^1]);
        Assert.Contains(Fmt.Bytes(4_050_000_000), rig.Dialogs.Bodies[^1]);
        Assert.DoesNotContain(vm.DownloadQueue, d => d.Id == "chat-14b");
        var kept = Assert.Single(vm.PartialFiles, p => p.Id == "chat-14b");
        Assert.Equal(Fmt.Bytes(4_050_000_000), kept.PartialSizeText);

        // Delete partial file via PartialFiles Delete button
        rig.Dialogs.Answer = true; // Delete
        await kept.DeleteCommand.ExecuteAsync(null);
        Assert.DoesNotContain(vm.PartialFiles, p => p.Id == "chat-14b");
    }

    [Fact]
    public async Task ApplyCategoryLink_Downloads_SwitchesToDownloadsTab_OtherCategorySwitchesToBrowse()
    {
        using var rig = new Rig(FakeScenario.DownloadsQueue);
        using var vm = Make(rig);
        await vm.LoadAsync();
        Assert.True(vm.IsBrowseTab);
        Assert.False(vm.IsDownloadsTab);

        vm.ApplyCategoryLink("downloads");
        Assert.False(vm.IsBrowseTab);
        Assert.True(vm.IsDownloadsTab);

        vm.ApplyCategoryLink("chat");
        Assert.True(vm.IsBrowseTab);
        Assert.False(vm.IsDownloadsTab);
        Assert.Equal("chat", vm.CategoryFilter);
    }

    [Fact]
    public async Task ExternalDiscoveredModel_OffersOnlyStopUsing_NeverDeleteModel()
    {
        using var rig = new Rig(FakeScenario.DownloadsQueue);
        using var vm = Make(rig);
        await vm.LoadAsync();

        var ext = vm.Models.Single(m => m.Id == "ext-ollama-llama3");
        Assert.True(ext.ExistingCopy);
        Assert.True(ext.CanStopUsing);
        Assert.False(ext.CanRemove);
        Assert.Equal("Vm_StopUsingVerb", ext.RemoveVerb);
        Assert.Equal("", ext.FreesText);

        var owned = vm.Models.Single(m => m.Id == "chat-3b");
        Assert.False(owned.ExistingCopy);
        Assert.False(owned.CanStopUsing);
        Assert.True(owned.CanRemove);
        Assert.Equal("Vm_RemoveFrees:" + Fmt.Bytes(owned.SizeBytes), owned.FreesText);
        Assert.Contains(owned.FreesText, owned.RemoveBody);
    }
}
