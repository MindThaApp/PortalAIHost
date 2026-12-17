using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class WorksWithStateModelTests
{
    [Fact]
    public void Page_loading_disables_editing_and_probing()
    {
        var s = WorksWithStateModel.EvaluatePage(isLoading: true, available: true, enabled: false, probing: false, backendCount: 0);
        Assert.Equal(WorksWithPageState.Loading, s.State);
        Assert.False(s.IsReady);
        Assert.False(s.CanEditSettings);
        Assert.False(s.CanProbe);
        Assert.False(s.ShowEmpty);
        Assert.Equal(WorksWithPrimaryAction.None, s.PrimaryAction);
    }

    [Fact]
    public void Page_unavailable_disables_editing_and_probing()
    {
        var s = WorksWithStateModel.EvaluatePage(isLoading: false, available: false, enabled: true, probing: false, backendCount: 0);
        Assert.Equal(WorksWithPageState.Unavailable, s.State);
        Assert.True(s.IsReady);
        Assert.False(s.CanEditSettings);
        Assert.False(s.CanProbe);
        Assert.False(s.ShowEmpty);
        Assert.Equal(WorksWithPrimaryAction.None, s.PrimaryAction);
    }

    [Fact]
    public void Page_off_suggests_enabling_and_keeps_probe_available()
    {
        var s = WorksWithStateModel.EvaluatePage(isLoading: false, available: true, enabled: false, probing: false, backendCount: 0);
        Assert.Equal(WorksWithPageState.Off, s.State);
        Assert.True(s.IsReady);
        Assert.True(s.CanEditSettings);
        Assert.True(s.CanProbe);
        Assert.True(s.ShowEmpty);
        Assert.Equal(WorksWithPrimaryAction.Enable, s.PrimaryAction);
    }

    [Fact]
    public void Page_empty_when_enabled_suggests_looking_for_apps()
    {
        var s = WorksWithStateModel.EvaluatePage(isLoading: false, available: true, enabled: true, probing: false, backendCount: 0);
        Assert.Equal(WorksWithPageState.Empty, s.State);
        Assert.True(s.ShowEmpty);
        Assert.True(s.CanProbe);
        Assert.Equal(WorksWithPrimaryAction.LookForApps, s.PrimaryAction);
    }

    [Fact]
    public void Page_ready_with_backends_hides_empty_state()
    {
        var s = WorksWithStateModel.EvaluatePage(isLoading: false, available: true, enabled: true, probing: true, backendCount: 2);
        Assert.Equal(WorksWithPageState.Ready, s.State);
        Assert.False(s.ShowEmpty);
        Assert.False(s.CanProbe);
        Assert.Equal(WorksWithPrimaryAction.None, s.PrimaryAction);
    }

    [Theory]
    [InlineData(BackendStatuses.Running, true, false, false, BackendRowState.Running, "Vm_WwStatusRunning", true, false, false, false, true, "")]
    [InlineData(BackendStatuses.NotRunning, true, false, false, BackendRowState.NotRunning, "Vm_WwStatusNotRunning", false, false, true, false, true, "")]
    [InlineData(BackendStatuses.NeedsKey, true, false, false, BackendRowState.NeedsKey, "Vm_WwStatusNeedsKey", false, true, false, false, true, "")]
    [InlineData(BackendStatuses.Error, true, false, false, BackendRowState.Error, "Vm_WwStatusError", false, true, false, false, true, "")]
    [InlineData("other", true, false, false, BackendRowState.Unknown, "Vm_WwStatusUnknown", false, false, true, false, true, "")]
    [InlineData(BackendStatuses.Disabled, false, false, false, BackendRowState.Disabled, "Vm_WwStatusOff", false, false, true, false, false, "Vm_WwStatusOff")]
    [InlineData(BackendStatuses.NotRunning, true, true, false, BackendRowState.OfflineRemote, "Vm_WwStatusOffline", false, false, true, true, true, "")]
    [InlineData(BackendStatuses.Error, true, true, false, BackendRowState.OfflineRemote, "Vm_WwStatusOffline", false, false, true, true, true, "")]
    [InlineData(BackendStatuses.Running, true, false, true, BackendRowState.Checking, "Vm_WwStatusRunning", true, false, false, false, false, "Vm_WwStatusRunning")]
    public void Row_state_model_covers_every_status(
        string status,
        bool enabled,
        bool isRemote,
        bool busy,
        BackendRowState expectedState,
        string expectedKey,
        bool good,
        bool attention,
        bool quiet,
        bool offline,
        bool canCheck,
        string disabledReasonKey)
    {
        var r = WorksWithStateModel.EvaluateRow(status, enabled, isRemote, busy);
        Assert.Equal(expectedState, r.State);
        Assert.Equal(expectedKey, r.StatusKey);
        Assert.Equal(good, r.StatusIsGood);
        Assert.Equal(attention, r.StatusNeedsAttention);
        Assert.Equal(quiet, r.StatusIsQuiet);
        Assert.Equal(offline, r.IsOffline);
        Assert.Equal(canCheck, r.CanCheck);
        Assert.Equal(disabledReasonKey, r.CheckDisabledReasonKey);
    }

    [Fact]
    public async Task Disabled_backend_row_disables_check_with_reason_tooltip()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.SeedBackend(new BackendSummary
        {
            Id = "ollama",
            Name = "Ollama",
            ProfileId = "ollama",
            Address = "http://127.0.0.1:11434",
            Enabled = false,
            Status = BackendStatuses.Disabled,
        });
        var vm = new WorksWithViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, new ScriptedBackendDialogs());
        await vm.LoadAsync();

        var row = Assert.Single(vm.Backends);
        Assert.Equal(BackendRowState.Disabled, row.RowState.State);
        Assert.False(row.CanCheck);
        Assert.Equal("Vm_WwStatusOff", row.CheckTooltip);
    }

    [Fact]
    public void WorksWithSettings_merges_duplicate_test_and_refresh_buttons()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "PortalAIHost.App", "Pages", "Settings", "WorksWithSettings.xaml"));
        Assert.DoesNotContain("SettingsWwTest", xaml);
        Assert.Contains("SettingsWwRefresh", xaml);
        Assert.Contains("IsEnabled=\"{x:Bind CanCheck, Mode=OneWay}\"", xaml);
        Assert.Contains("ToolTipService.ToolTip=\"{x:Bind CheckTooltip, Mode=OneWay}\"", xaml);
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "PortalAIHost.sln")) && !Directory.Exists(Path.Combine(dir, "src", "PortalAIHost.App")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new DirectoryNotFoundException("Repo root not found.");
    }
}
