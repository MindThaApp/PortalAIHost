using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class ComfyUiStateModelTests
{
    private const string ValidUrl = "http://127.0.0.1:8188";

    [Theory]
    [InlineData("http://127.0.0.1:8188", true)]
    [InlineData("https://comfy.example.local:8443", true)]
    [InlineData("  http://localhost:8188  ", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("127.0.0.1:8188", false)]
    [InlineData("ftp://127.0.0.1:8188", false)]
    [InlineData("not a url", false)]
    public void IsValidHttpUrl_ValidatesSchemeAndHost(string? url, bool expected)
    {
        Assert.Equal(expected, ComfyUiStateModel.IsValidHttpUrl(url));
    }

    [Fact]
    public void HostUnavailable_DisablesAllControlsAndOverridesOtherFlags()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: false,
            enabled: true,
            url: ValidUrl,
            testing: true,
            hasError: true,
            errorMessage: "boom",
            backendStatus: BackendStatuses.Running,
            workflowCount: 2,
            hasImportInput: true);

        Assert.Equal(ComfyUiState.HostUnavailable, status.State);
        Assert.Equal("ComfyUi_State_HostUnavailable", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.None, status.PrimaryAction);
        Assert.False(status.CanToggleEnabled);
        Assert.False(status.CanEditUrl);
        Assert.False(status.CanSave);
        Assert.False(status.CanTestConnection);
        Assert.False(status.CanImportWorkflow);
        Assert.False(status.CanRemoveWorkflow);
        Assert.True(status.ShowWorkflowList);
        Assert.False(status.ShowEmptyWorkflowsHint);
        Assert.False(status.ShowErrorBanner);
    }

    [Fact]
    public void Disabled_AllowsOnlyToggleAndPromptsEnable()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: false,
            url: "",
            testing: false,
            hasError: true,
            errorMessage: "old error",
            backendStatus: BackendStatuses.Running,
            workflowCount: 0,
            hasImportInput: true);

        Assert.Equal(ComfyUiState.Disabled, status.State);
        Assert.Equal("ComfyUi_State_Disabled", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.Enable, status.PrimaryAction);
        Assert.True(status.CanToggleEnabled);
        Assert.False(status.CanEditUrl);
        Assert.False(status.CanSave);
        Assert.False(status.CanTestConnection);
        Assert.False(status.CanImportWorkflow);
        Assert.False(status.CanRemoveWorkflow);
        Assert.False(status.ShowErrorBanner);
    }

    [Fact]
    public void MissingUrl_PromptsEnterUrlAndBlocksSaveAndTest()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: "   ",
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: null,
            workflowCount: 0,
            hasImportInput: true);

        Assert.Equal(ComfyUiState.MissingUrl, status.State);
        Assert.Equal("ComfyUi_State_MissingUrl", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.EnterUrl, status.PrimaryAction);
        Assert.True(status.CanToggleEnabled);
        Assert.True(status.CanEditUrl);
        Assert.False(status.CanSave);
        Assert.False(status.CanTestConnection);
        Assert.False(status.CanImportWorkflow);
        Assert.False(status.CanRemoveWorkflow);
        Assert.True(status.ShowEmptyWorkflowsHint);
    }

    [Fact]
    public void InvalidUrl_PromptsEnterUrlAndBlocksSaveAndTest()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: "ftp://localhost:8188",
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: null,
            workflowCount: 1,
            hasImportInput: true);

        Assert.Equal(ComfyUiState.InvalidUrl, status.State);
        Assert.Equal("ComfyUi_State_InvalidUrl", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.EnterUrl, status.PrimaryAction);
        Assert.True(status.CanToggleEnabled);
        Assert.True(status.CanEditUrl);
        Assert.False(status.CanSave);
        Assert.False(status.CanTestConnection);
        Assert.False(status.CanImportWorkflow);
        Assert.True(status.CanRemoveWorkflow);
        Assert.True(status.ShowWorkflowList);
        Assert.False(status.ShowEmptyWorkflowsHint);
    }

    [Fact]
    public void Testing_DisablesInteractiveControlsWhileInFlight()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: true,
            hasError: true,
            errorMessage: "previous",
            backendStatus: BackendStatuses.Running,
            workflowCount: 1,
            hasImportInput: true);

        Assert.Equal(ComfyUiState.Testing, status.State);
        Assert.Equal("ComfyUi_State_Testing", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.None, status.PrimaryAction);
        Assert.False(status.CanToggleEnabled);
        Assert.False(status.CanEditUrl);
        Assert.False(status.CanSave);
        Assert.False(status.CanTestConnection);
        Assert.False(status.CanImportWorkflow);
        Assert.False(status.CanRemoveWorkflow);
        Assert.False(status.ShowErrorBanner);
    }

    [Fact]
    public void Error_ShowsCustomMessageAndBannerAndAllowsRetry()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: true,
            errorMessage: "  Connection refused  ",
            backendStatus: BackendStatuses.Running,
            workflowCount: 0,
            hasImportInput: false);

        Assert.Equal(ComfyUiState.Error, status.State);
        Assert.Equal("ComfyUi_State_Error", status.StatusKey);
        Assert.Equal("Connection refused", status.DefaultStatusText);
        Assert.Equal(ComfyUiPrimaryAction.TestConnection, status.PrimaryAction);
        Assert.True(status.CanToggleEnabled);
        Assert.True(status.CanEditUrl);
        Assert.True(status.CanSave);
        Assert.True(status.CanTestConnection);
        Assert.False(status.CanImportWorkflow);
        Assert.True(status.ShowErrorBanner);
    }

    [Fact]
    public void Error_UsesFallbackTextWhenMessageBlank()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: true,
            errorMessage: "   ",
            backendStatus: null,
            workflowCount: 0,
            hasImportInput: true);

        Assert.Equal(ComfyUiState.Error, status.State);
        Assert.Equal("The last ComfyUI action failed.", status.DefaultStatusText);
        Assert.True(status.CanImportWorkflow);
    }

    [Theory]
    [InlineData(BackendStatuses.NotRunning)]
    [InlineData(BackendStatuses.Error)]
    public void Offline_PromptsTestConnectionAndHidesErrorBanner(string backendStatus)
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: backendStatus,
            workflowCount: 0,
            hasImportInput: true);

        Assert.Equal(ComfyUiState.Offline, status.State);
        Assert.Equal("ComfyUi_State_Offline", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.TestConnection, status.PrimaryAction);
        Assert.True(status.CanTestConnection);
        Assert.True(status.CanSave);
        Assert.True(status.CanImportWorkflow);
        Assert.False(status.ShowErrorBanner);
    }

    [Fact]
    public void ConnectedNoWorkflows_PromptsImportWorkflow()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: BackendStatuses.Running,
            workflowCount: 0,
            hasImportInput: false);

        Assert.Equal(ComfyUiState.ConnectedNoWorkflows, status.State);
        Assert.Equal("ComfyUi_State_ConnectedNoWorkflows", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.ImportWorkflow, status.PrimaryAction);
        Assert.True(status.CanToggleEnabled);
        Assert.True(status.CanEditUrl);
        Assert.True(status.CanSave);
        Assert.True(status.CanTestConnection);
        Assert.False(status.CanImportWorkflow);
        Assert.False(status.CanRemoveWorkflow);
        Assert.False(status.ShowWorkflowList);
        Assert.True(status.ShowEmptyWorkflowsHint);
        Assert.False(status.ShowErrorBanner);
    }

    [Fact]
    public void Ready_EnablesWorkflowListAndRemovalWithNoPrimaryAction()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: BackendStatuses.Running,
            workflowCount: 3,
            hasImportInput: true);

        Assert.Equal(ComfyUiState.Ready, status.State);
        Assert.Equal("ComfyUi_State_Ready", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.None, status.PrimaryAction);
        Assert.True(status.CanToggleEnabled);
        Assert.True(status.CanEditUrl);
        Assert.True(status.CanSave);
        Assert.True(status.CanTestConnection);
        Assert.True(status.CanImportWorkflow);
        Assert.True(status.CanRemoveWorkflow);
        Assert.True(status.ShowWorkflowList);
        Assert.False(status.ShowEmptyWorkflowsHint);
        Assert.False(status.ShowErrorBanner);
    }

    [Fact]
    public void Idle_PromptsTestConnectionWhenStatusUnknown()
    {
        var status = ComfyUiStateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: null,
            workflowCount: 0,
            hasImportInput: false);

        Assert.Equal(ComfyUiState.Idle, status.State);
        Assert.Equal("ComfyUi_State_Idle", status.StatusKey);
        Assert.Equal(ComfyUiPrimaryAction.TestConnection, status.PrimaryAction);
        Assert.True(status.CanToggleEnabled);
        Assert.True(status.CanEditUrl);
        Assert.True(status.CanSave);
        Assert.True(status.CanTestConnection);
        Assert.False(status.CanImportWorkflow);
        Assert.False(status.CanRemoveWorkflow);
    }

    [Fact]
    public void EveryState_HasUniqueStatusKeyAndDefaultStatusText()
    {
        var allStatuses = new[]
        {
            ComfyUiStateModel.Evaluate(false, true, ValidUrl, false, false, null, null, 0, false),
            ComfyUiStateModel.Evaluate(true, false, ValidUrl, false, false, null, null, 0, false),
            ComfyUiStateModel.Evaluate(true, true, "", false, false, null, null, 0, false),
            ComfyUiStateModel.Evaluate(true, true, "bad", false, false, null, null, 0, false),
            ComfyUiStateModel.Evaluate(true, true, ValidUrl, true, false, null, null, 0, false),
            ComfyUiStateModel.Evaluate(true, true, ValidUrl, false, true, null, null, 0, false),
            ComfyUiStateModel.Evaluate(true, true, ValidUrl, false, false, null, BackendStatuses.NotRunning, 0, false),
            ComfyUiStateModel.Evaluate(true, true, ValidUrl, false, false, null, BackendStatuses.Running, 0, false),
            ComfyUiStateModel.Evaluate(true, true, ValidUrl, false, false, null, BackendStatuses.Running, 1, false),
            ComfyUiStateModel.Evaluate(true, true, ValidUrl, false, false, null, null, 0, false),
        };

        Assert.Equal(Enum.GetValues<ComfyUiState>().Length, allStatuses.Select(s => s.State).Distinct().Count());
        Assert.Equal(allStatuses.Length, allStatuses.Select(s => s.StatusKey).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(allStatuses.Length, allStatuses.Select(s => s.DefaultStatusText).Distinct(StringComparer.Ordinal).Count());
    }
}
