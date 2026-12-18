using Portal.AiHost.Contracts.Control;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Explicit state model for the ComfyUI backend settings card.
/// Each state names the real cause, exposes at most one primary action, and determines
/// which controls are enabled or visible in that state.
/// </summary>
public enum ComfyUiState
{
    HostUnavailable,
    Disabled,
    MissingUrl,
    InvalidUrl,
    Testing,
    Error,
    Offline,
    ConnectedNoWorkflows,
    Ready,
    Idle,
}

public enum ComfyUiPrimaryAction
{
    None,
    Enable,
    EnterUrl,
    TestConnection,
    ImportWorkflow,
}

public sealed record ComfyUiStatus(
    ComfyUiState State,
    string StatusKey,
    string DefaultStatusText,
    ComfyUiPrimaryAction PrimaryAction,
    bool CanToggleEnabled,
    bool CanEditUrl,
    bool CanSave,
    bool CanTestConnection,
    bool CanImportWorkflow,
    bool CanRemoveWorkflow,
    bool ShowWorkflowList,
    bool ShowEmptyWorkflowsHint,
    bool ShowErrorBanner);

public static class ComfyUiStateModel
{
    public static bool IsValidHttpUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && !string.IsNullOrWhiteSpace(uri.Host);
    }

    public static ComfyUiStatus Evaluate(
        bool hostConnected,
        bool enabled,
        string? url,
        bool testing,
        bool hasError,
        string? errorMessage,
        string? backendStatus,
        int workflowCount,
        bool hasImportInput)
    {
        var hasWorkflows = workflowCount > 0;

        if (!hostConnected)
        {
            return new ComfyUiStatus(
                ComfyUiState.HostUnavailable,
                "ComfyUi_State_HostUnavailable",
                "The local host is not running.",
                ComfyUiPrimaryAction.None,
                CanToggleEnabled: false,
                CanEditUrl: false,
                CanSave: false,
                CanTestConnection: false,
                CanImportWorkflow: false,
                CanRemoveWorkflow: false,
                ShowWorkflowList: hasWorkflows,
                ShowEmptyWorkflowsHint: false,
                ShowErrorBanner: false);
        }

        if (!enabled)
        {
            return new ComfyUiStatus(
                ComfyUiState.Disabled,
                "ComfyUi_State_Disabled",
                "ComfyUI integration is turned off.",
                ComfyUiPrimaryAction.Enable,
                CanToggleEnabled: true,
                CanEditUrl: false,
                CanSave: false,
                CanTestConnection: false,
                CanImportWorkflow: false,
                CanRemoveWorkflow: false,
                ShowWorkflowList: hasWorkflows,
                ShowEmptyWorkflowsHint: false,
                ShowErrorBanner: false);
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            return new ComfyUiStatus(
                ComfyUiState.MissingUrl,
                "ComfyUi_State_MissingUrl",
                "Enter the ComfyUI server URL to connect.",
                ComfyUiPrimaryAction.EnterUrl,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: false,
                CanTestConnection: false,
                CanImportWorkflow: false,
                CanRemoveWorkflow: hasWorkflows,
                ShowWorkflowList: hasWorkflows,
                ShowEmptyWorkflowsHint: !hasWorkflows,
                ShowErrorBanner: hasError);
        }

        if (!IsValidHttpUrl(url))
        {
            return new ComfyUiStatus(
                ComfyUiState.InvalidUrl,
                "ComfyUi_State_InvalidUrl",
                "Enter a valid http:// or https:// URL for ComfyUI.",
                ComfyUiPrimaryAction.EnterUrl,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: false,
                CanTestConnection: false,
                CanImportWorkflow: false,
                CanRemoveWorkflow: hasWorkflows,
                ShowWorkflowList: hasWorkflows,
                ShowEmptyWorkflowsHint: !hasWorkflows,
                ShowErrorBanner: hasError);
        }

        if (testing)
        {
            return new ComfyUiStatus(
                ComfyUiState.Testing,
                "ComfyUi_State_Testing",
                "Testing connection to ComfyUI...",
                ComfyUiPrimaryAction.None,
                CanToggleEnabled: false,
                CanEditUrl: false,
                CanSave: false,
                CanTestConnection: false,
                CanImportWorkflow: false,
                CanRemoveWorkflow: false,
                ShowWorkflowList: hasWorkflows,
                ShowEmptyWorkflowsHint: !hasWorkflows,
                ShowErrorBanner: false);
        }

        if (hasError)
        {
            var detail = string.IsNullOrWhiteSpace(errorMessage)
                ? "The last ComfyUI action failed."
                : errorMessage.Trim();

            return new ComfyUiStatus(
                ComfyUiState.Error,
                "ComfyUi_State_Error",
                detail,
                ComfyUiPrimaryAction.TestConnection,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: true,
                CanTestConnection: true,
                CanImportWorkflow: hasImportInput,
                CanRemoveWorkflow: hasWorkflows,
                ShowWorkflowList: hasWorkflows,
                ShowEmptyWorkflowsHint: !hasWorkflows,
                ShowErrorBanner: true);
        }

        if (string.Equals(backendStatus, BackendStatuses.NotRunning, StringComparison.Ordinal)
            || string.Equals(backendStatus, BackendStatuses.Error, StringComparison.Ordinal))
        {
            return new ComfyUiStatus(
                ComfyUiState.Offline,
                "ComfyUi_State_Offline",
                "ComfyUI is not reachable at this URL.",
                ComfyUiPrimaryAction.TestConnection,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: true,
                CanTestConnection: true,
                CanImportWorkflow: hasImportInput,
                CanRemoveWorkflow: hasWorkflows,
                ShowWorkflowList: hasWorkflows,
                ShowEmptyWorkflowsHint: !hasWorkflows,
                ShowErrorBanner: false);
        }

        if (string.Equals(backendStatus, BackendStatuses.Running, StringComparison.Ordinal))
        {
            if (!hasWorkflows)
            {
                return new ComfyUiStatus(
                    ComfyUiState.ConnectedNoWorkflows,
                    "ComfyUi_State_ConnectedNoWorkflows",
                    "Connected to ComfyUI. Import a workflow to start generating.",
                    ComfyUiPrimaryAction.ImportWorkflow,
                    CanToggleEnabled: true,
                    CanEditUrl: true,
                    CanSave: true,
                    CanTestConnection: true,
                    CanImportWorkflow: hasImportInput,
                    CanRemoveWorkflow: false,
                    ShowWorkflowList: false,
                    ShowEmptyWorkflowsHint: true,
                    ShowErrorBanner: false);
            }

            return new ComfyUiStatus(
                ComfyUiState.Ready,
                "ComfyUi_State_Ready",
                "Connected to ComfyUI and ready to run workflows.",
                ComfyUiPrimaryAction.None,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: true,
                CanTestConnection: true,
                CanImportWorkflow: hasImportInput,
                CanRemoveWorkflow: true,
                ShowWorkflowList: true,
                ShowEmptyWorkflowsHint: false,
                ShowErrorBanner: false);
        }

        return new ComfyUiStatus(
            ComfyUiState.Idle,
            "ComfyUi_State_Idle",
            "Test the connection to verify ComfyUI is reachable.",
            ComfyUiPrimaryAction.TestConnection,
            CanToggleEnabled: true,
            CanEditUrl: true,
            CanSave: true,
            CanTestConnection: true,
            CanImportWorkflow: hasImportInput,
            CanRemoveWorkflow: hasWorkflows,
            ShowWorkflowList: hasWorkflows,
            ShowEmptyWorkflowsHint: !hasWorkflows,
            ShowErrorBanner: false);
    }
}
