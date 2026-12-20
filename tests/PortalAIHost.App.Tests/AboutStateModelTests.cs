using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class AboutStateModelTests
{
    [Fact]
    public void ClipboardBusy_WhenDataFolderExists_ShowsStatusBar_OffersRetryCopy_EnablesDataFolder()
    {
        var s = AboutStateModel.Evaluate(
            dataFolderExists: true,
            isPortableMode: false,
            copyFailed: true);

        Assert.Equal(AboutState.ClipboardBusy, s.State);
        Assert.Equal(AboutPrimaryAction.RetryCopy, s.PrimaryAction);
        Assert.Equal("About_Action_RetryCopy", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.CopyVersionEnabled);
        Assert.True(s.DataFolderEnabled);
        Assert.Empty(s.DataFolderDisabledReasonKey);
        Assert.Empty(s.DefaultDataFolderDisabledReason);
    }

    [Fact]
    public void ClipboardBusy_WhenDataFolderMissing_DisablesDataFolderWithReason()
    {
        var s = AboutStateModel.Evaluate(
            dataFolderExists: false,
            isPortableMode: false,
            copyFailed: true);

        Assert.Equal(AboutState.ClipboardBusy, s.State);
        Assert.Equal(AboutPrimaryAction.RetryCopy, s.PrimaryAction);
        Assert.True(s.ShowStatusBar);
        Assert.False(s.DataFolderEnabled);
        Assert.Equal("About_Disabled_DataFolderMissing", s.DataFolderDisabledReasonKey);
        Assert.NotEmpty(s.DefaultDataFolderDisabledReason);
    }

    [Fact]
    public void DataFolderMissing_ShowsStatusBar_OffersRefresh_DisablesDataFolderWithReason()
    {
        var s = AboutStateModel.Evaluate(
            dataFolderExists: false,
            isPortableMode: false,
            copyFailed: false);

        Assert.Equal(AboutState.DataFolderMissing, s.State);
        Assert.Equal(AboutPrimaryAction.Refresh, s.PrimaryAction);
        Assert.Equal("About_Action_Refresh", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.CopyVersionEnabled);
        Assert.False(s.DataFolderEnabled);
        Assert.Equal("About_Disabled_DataFolderMissing", s.DataFolderDisabledReasonKey);
        Assert.NotEmpty(s.DefaultDataFolderDisabledReason);
    }

    [Fact]
    public void PortableMode_ShowsStatusBar_OffersOpenDataFolder_EnablesControls()
    {
        var s = AboutStateModel.Evaluate(
            dataFolderExists: true,
            isPortableMode: true,
            copyFailed: false);

        Assert.Equal(AboutState.PortableMode, s.State);
        Assert.Equal(AboutPrimaryAction.OpenDataFolder, s.PrimaryAction);
        Assert.Equal("About_Action_OpenDataFolder", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.CopyVersionEnabled);
        Assert.True(s.DataFolderEnabled);
        Assert.Empty(s.DataFolderDisabledReasonKey);
    }

    [Fact]
    public void Ready_HidesStatusBar_EnablesAllControls()
    {
        var s = AboutStateModel.Evaluate(
            dataFolderExists: true,
            isPortableMode: false,
            copyFailed: false);

        Assert.Equal(AboutState.Ready, s.State);
        Assert.Equal(AboutPrimaryAction.None, s.PrimaryAction);
        Assert.Empty(s.PrimaryActionKey);
        Assert.False(s.ShowStatusBar);
        Assert.True(s.CopyVersionEnabled);
        Assert.True(s.DataFolderEnabled);
        Assert.Empty(s.DataFolderDisabledReasonKey);
    }

    [Fact]
    public void EveryState_HasDistinctStatusKeyAndDefaultText()
    {
        var all = new[]
        {
            AboutStateModel.Evaluate(true, false, true),
            AboutStateModel.Evaluate(false, false, false),
            AboutStateModel.Evaluate(true, true, false),
            AboutStateModel.Evaluate(true, false, false),
        };

        Assert.Equal(4, all.Select(x => x.State).Distinct().Count());
        Assert.Equal(4, all.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(4, all.Select(x => x.DefaultStatusText).Distinct().Count());
    }

    [Fact]
    public void ViewModel_StoreBuild_HasNoBuildLine_AndCopyTextIsUnchanged()
    {
        var copied = "";
        var vm = new AboutViewModel(new FakeStrings(), t => copied = t, dataFolderExists: () => true);
        Assert.False(vm.HasBuildLine);
        Assert.Equal("", vm.BuildLine);
        vm.CopyVersionCommand.Execute(null);
        Assert.DoesNotContain("Vm_AboutPersonalBuild", copied);
    }

    [Fact]
    public void ViewModel_PersonalBuild_ShowsCommitAndDate_AndCopiesThem()
    {
        var copied = "";
        var vm = new AboutViewModel(new FakeStrings(), t => copied = t, dataFolderExists: () => true,
            personalCommit: "33453295", personalBuildDate: "2026-12-20");
        Assert.True(vm.HasBuildLine);
        Assert.Equal("Vm_AboutPersonalBuild 33453295 2026-12-20", vm.BuildLine);
        vm.CopyVersionCommand.Execute(null);
        Assert.Contains("33453295", copied);
        Assert.Contains("2026-12-20", copied);
    }

    [Fact]
    public void ViewModel_CopyFailure_ReportsClipboardBusy_AndRetryRecovers()
    {
        var shouldFail = true;
        var copied = "";
        var vm = new AboutViewModel(
            new FakeStrings(),
            text =>
            {
                if (shouldFail) throw new InvalidOperationException("busy");
                copied = text;
            },
            dataFolderExists: () => true,
            isPortableMode: false);

        vm.CopyVersionCommand.Execute(null);

        Assert.Equal(AboutState.ClipboardBusy, vm.AboutStatus.State);
        Assert.True(vm.StatusBarVisible);
        Assert.Equal("", vm.CopyNote);

        shouldFail = false;
        vm.RunPrimaryActionCommand.Execute(null);

        Assert.Equal(AboutState.Ready, vm.AboutStatus.State);
        Assert.False(vm.StatusBarVisible);
        Assert.NotEmpty(copied);
        Assert.NotEmpty(vm.CopyNote);
    }

    [Fact]
    public void ViewModel_DataFolderMissing_RefreshesWhenFolderAppears()
    {
        var exists = false;
        var vm = new AboutViewModel(
            new FakeStrings(),
            _ => { },
            dataFolderExists: () => exists,
            isPortableMode: false);

        Assert.Equal(AboutState.DataFolderMissing, vm.AboutStatus.State);
        Assert.False(vm.DataFolderEnabled);
        Assert.NotEmpty(vm.DataFolderDisabledReason);

        exists = true;
        vm.RunPrimaryActionCommand.Execute(null);

        Assert.Equal(AboutState.Ready, vm.AboutStatus.State);
        Assert.True(vm.DataFolderEnabled);
        Assert.Empty(vm.DataFolderDisabledReason);
    }

    [Fact]
    public void ViewModel_PortableMode_PrimaryActionOpensDataFolder()
    {
        var opened = false;
        var vm = new AboutViewModel(
            new FakeStrings(),
            _ => { },
            dataFolderExists: () => true,
            isPortableMode: true,
            openDataFolder: () => opened = true);

        Assert.Equal(AboutState.PortableMode, vm.AboutStatus.State);
        Assert.True(vm.StatusBarVisible);
        Assert.True(vm.StatusHasPrimaryAction);

        vm.RunPrimaryActionCommand.Execute(null);

        Assert.True(opened);
    }

    private sealed class FakeStrings : IStrings
    {
        public string Get(string key) => key;
        public string Format(string key, params object[] args) => string.Join(" ", new object[] { key }.Concat(args));
    }
}
