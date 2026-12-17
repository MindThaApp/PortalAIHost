using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class A1111StateModelTests
{
    private const string ValidUrl = "http://127.0.0.1:7860";

    [Fact]
    public void HostUnavailable_DisablesAllControls_AndHasNoPrimaryAction()
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: false,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: true,
            errorMessage: "boom",
            backendStatus: BackendStatuses.Running,
            modelCount: 2);

        Assert.Equal(A1111State.HostUnavailable, s.State);
        Assert.Equal("A1111_State_HostUnavailable", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.None, s.PrimaryAction);
        Assert.False(s.CanToggleEnabled);
        Assert.False(s.CanEditUrl);
        Assert.False(s.CanSave);
        Assert.False(s.CanTestConnection);
        Assert.True(s.ShowModelList);
        Assert.False(s.ShowEmptyModelsHint);
        Assert.False(s.ShowErrorBanner);
    }

    [Fact]
    public void Disabled_AllowsOnlyToggleEnabled_AndRecommendsEnable()
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: false,
            url: "",
            testing: false,
            hasError: true,
            errorMessage: "ignored",
            backendStatus: BackendStatuses.Error,
            modelCount: 0);

        Assert.Equal(A1111State.Disabled, s.State);
        Assert.Equal("A1111_State_Disabled", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.Enable, s.PrimaryAction);
        Assert.True(s.CanToggleEnabled);
        Assert.False(s.CanEditUrl);
        Assert.False(s.CanSave);
        Assert.False(s.CanTestConnection);
        Assert.False(s.ShowModelList);
        Assert.False(s.ShowEmptyModelsHint);
        Assert.False(s.ShowErrorBanner);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void MissingUrl_BlocksSaveAndTest_AndRecommendsEnterUrl(string? url)
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: url,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: null,
            modelCount: 0);

        Assert.Equal(A1111State.MissingUrl, s.State);
        Assert.Equal("A1111_State_MissingUrl", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.EnterUrl, s.PrimaryAction);
        Assert.True(s.CanToggleEnabled);
        Assert.True(s.CanEditUrl);
        Assert.False(s.CanSave);
        Assert.False(s.CanTestConnection);
        Assert.False(s.ShowModelList);
        Assert.True(s.ShowEmptyModelsHint);
        Assert.False(s.ShowErrorBanner);
    }

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("ftp://127.0.0.1:7860")]
    [InlineData("file:///C:/models")]
    [InlineData("http://")]
    public void InvalidUrl_BlocksSaveAndTest_AndRecommendsEnterUrl(string url)
    {
        Assert.False(A1111StateModel.IsValidHttpUrl(url));

        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: url,
            testing: false,
            hasError: true,
            errorMessage: "Invalid URL",
            backendStatus: null,
            modelCount: 1);

        Assert.Equal(A1111State.InvalidUrl, s.State);
        Assert.Equal("A1111_State_InvalidUrl", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.EnterUrl, s.PrimaryAction);
        Assert.True(s.CanToggleEnabled);
        Assert.True(s.CanEditUrl);
        Assert.False(s.CanSave);
        Assert.False(s.CanTestConnection);
        Assert.True(s.ShowModelList);
        Assert.False(s.ShowEmptyModelsHint);
        Assert.True(s.ShowErrorBanner);
    }

    [Theory]
    [InlineData("http://127.0.0.1:7860")]
    [InlineData("https://a1111.local:7860")]
    [InlineData("  http://localhost:7860/  ")]
    public void IsValidHttpUrl_AcceptsHttpAndHttpsUrls(string url)
    {
        Assert.True(A1111StateModel.IsValidHttpUrl(url));
    }

    [Fact]
    public void Testing_DisablesMutatingControls_AndHidesErrorBanner()
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: true,
            hasError: true,
            errorMessage: "stale error",
            backendStatus: BackendStatuses.NotRunning,
            modelCount: 0);

        Assert.Equal(A1111State.Testing, s.State);
        Assert.Equal("A1111_State_Testing", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.None, s.PrimaryAction);
        Assert.False(s.CanToggleEnabled);
        Assert.False(s.CanEditUrl);
        Assert.False(s.CanSave);
        Assert.False(s.CanTestConnection);
        Assert.False(s.ShowModelList);
        Assert.True(s.ShowEmptyModelsHint);
        Assert.False(s.ShowErrorBanner);
    }

    [Fact]
    public void Error_UsesTrimmedErrorMessage_AndRecommendsTestConnection()
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: true,
            errorMessage: "  HTTP 502 Bad Gateway  ",
            backendStatus: BackendStatuses.Running,
            modelCount: 1);

        Assert.Equal(A1111State.Error, s.State);
        Assert.Equal("A1111_State_Error", s.StatusKey);
        Assert.Equal("HTTP 502 Bad Gateway", s.DefaultStatusText);
        Assert.Equal(A1111PrimaryAction.TestConnection, s.PrimaryAction);
        Assert.True(s.CanToggleEnabled);
        Assert.True(s.CanEditUrl);
        Assert.True(s.CanSave);
        Assert.True(s.CanTestConnection);
        Assert.True(s.ShowModelList);
        Assert.False(s.ShowEmptyModelsHint);
        Assert.True(s.ShowErrorBanner);
    }

    [Fact]
    public void Error_WithBlankMessage_FallsBackToDefaultMessage()
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: true,
            errorMessage: "   ",
            backendStatus: null,
            modelCount: 0);

        Assert.Equal(A1111State.Error, s.State);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultStatusText));
        Assert.True(s.ShowErrorBanner);
    }

    [Theory]
    [InlineData(BackendStatuses.NotRunning)]
    [InlineData(BackendStatuses.Error)]
    public void Offline_AllowsEditingAndRetesting_AndRecommendsTestConnection(string backendStatus)
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: backendStatus,
            modelCount: 0);

        Assert.Equal(A1111State.Offline, s.State);
        Assert.Equal("A1111_State_Offline", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.TestConnection, s.PrimaryAction);
        Assert.True(s.CanToggleEnabled);
        Assert.True(s.CanEditUrl);
        Assert.True(s.CanSave);
        Assert.True(s.CanTestConnection);
        Assert.False(s.ShowModelList);
        Assert.True(s.ShowEmptyModelsHint);
        Assert.False(s.ShowErrorBanner);
    }

    [Fact]
    public void ConnectedNoModels_ShowsEmptyHint_AndRecommendsTestConnection()
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: BackendStatuses.Running,
            modelCount: 0);

        Assert.Equal(A1111State.ConnectedNoModels, s.State);
        Assert.Equal("A1111_State_ConnectedNoModels", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.TestConnection, s.PrimaryAction);
        Assert.True(s.CanToggleEnabled);
        Assert.True(s.CanEditUrl);
        Assert.True(s.CanSave);
        Assert.True(s.CanTestConnection);
        Assert.False(s.ShowModelList);
        Assert.True(s.ShowEmptyModelsHint);
        Assert.False(s.ShowErrorBanner);
    }

    [Fact]
    public void Ready_ShowsModelList_AndHasNoPrimaryAction()
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: BackendStatuses.Running,
            modelCount: 3);

        Assert.Equal(A1111State.Ready, s.State);
        Assert.Equal("A1111_State_Ready", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.None, s.PrimaryAction);
        Assert.True(s.CanToggleEnabled);
        Assert.True(s.CanEditUrl);
        Assert.True(s.CanSave);
        Assert.True(s.CanTestConnection);
        Assert.True(s.ShowModelList);
        Assert.False(s.ShowEmptyModelsHint);
        Assert.False(s.ShowErrorBanner);
    }

    [Fact]
    public void Idle_WhenEnabledWithValidUrlAndUnknownStatus_RecommendsTestConnection()
    {
        var s = A1111StateModel.Evaluate(
            hostConnected: true,
            enabled: true,
            url: ValidUrl,
            testing: false,
            hasError: false,
            errorMessage: null,
            backendStatus: null,
            modelCount: 0);

        Assert.Equal(A1111State.Idle, s.State);
        Assert.Equal("A1111_State_Idle", s.StatusKey);
        Assert.Equal(A1111PrimaryAction.TestConnection, s.PrimaryAction);
        Assert.True(s.CanToggleEnabled);
        Assert.True(s.CanEditUrl);
        Assert.True(s.CanSave);
        Assert.True(s.CanTestConnection);
        Assert.False(s.ShowModelList);
        Assert.True(s.ShowEmptyModelsHint);
        Assert.False(s.ShowErrorBanner);
    }

    [Fact]
    public void AllStates_HaveDistinctStatusKeysAndNonEmptyStatusText()
    {
        var statuses = new[]
        {
            A1111StateModel.Evaluate(false, true, ValidUrl, false, false, null, null, 0),
            A1111StateModel.Evaluate(true, false, ValidUrl, false, false, null, null, 0),
            A1111StateModel.Evaluate(true, true, "", false, false, null, null, 0),
            A1111StateModel.Evaluate(true, true, "bad", false, false, null, null, 0),
            A1111StateModel.Evaluate(true, true, ValidUrl, true, false, null, null, 0),
            A1111StateModel.Evaluate(true, true, ValidUrl, false, true, "Connection refused", null, 0),
            A1111StateModel.Evaluate(true, true, ValidUrl, false, false, null, BackendStatuses.NotRunning, 0),
            A1111StateModel.Evaluate(true, true, ValidUrl, false, false, null, BackendStatuses.Running, 0),
            A1111StateModel.Evaluate(true, true, ValidUrl, false, false, null, BackendStatuses.Running, 2),
            A1111StateModel.Evaluate(true, true, ValidUrl, false, false, null, null, 0),
        };

        var allEnumValues = Enum.GetValues<A1111State>();
        Assert.Equal(allEnumValues.Length, statuses.Select(x => x.State).Distinct().Count());
        Assert.Equal(allEnumValues.Length, statuses.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(allEnumValues.Length, statuses.Select(x => x.DefaultStatusText).Distinct().Count());
        Assert.All(statuses, x => Assert.False(string.IsNullOrWhiteSpace(x.DefaultStatusText)));
    }
}
