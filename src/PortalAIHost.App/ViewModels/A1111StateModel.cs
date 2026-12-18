using Portal.AiHost.Contracts.Control;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Explicit state model for the Automatic1111 / Forge backend settings card.
/// Each state names the real cause, exposes at most one primary action, and determines
/// which controls are enabled or visible in that state.
/// </summary>
public enum A1111State
{
    HostUnavailable,
    Disabled,
    MissingUrl,
    InvalidUrl,
    Testing,
    Error,
    Offline,
    ConnectedNoModels,
    Ready,
    Idle,
}

public enum A1111PrimaryAction
{
    None,
    Enable,
    EnterUrl,
    TestConnection,
}

public sealed record A1111Status(
    A1111State State,
    string StatusKey,
    string DefaultStatusText,
    A1111PrimaryAction PrimaryAction,
    bool CanToggleEnabled,
    bool CanEditUrl,
    bool CanSave,
    bool CanTestConnection,
    bool ShowModelList,
    bool ShowEmptyModelsHint,
    bool ShowErrorBanner);

public static class A1111StateModel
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

    public static A1111Status Evaluate(
        bool hostConnected,
        bool enabled,
        string? url,
        bool testing,
        bool hasError,
        string? errorMessage,
        string? backendStatus,
        int modelCount)
    {
        var hasModels = modelCount > 0;

        if (!hostConnected)
        {
            return new A1111Status(
                A1111State.HostUnavailable,
                "A1111_State_HostUnavailable",
                "The local host is not running.",
                A1111PrimaryAction.None,
                CanToggleEnabled: false,
                CanEditUrl: false,
                CanSave: false,
                CanTestConnection: false,
                ShowModelList: hasModels,
                ShowEmptyModelsHint: false,
                ShowErrorBanner: false);
        }

        if (!enabled)
        {
            return new A1111Status(
                A1111State.Disabled,
                "A1111_State_Disabled",
                "Automatic1111 / Forge integration is turned off.",
                A1111PrimaryAction.Enable,
                CanToggleEnabled: true,
                CanEditUrl: false,
                CanSave: false,
                CanTestConnection: false,
                ShowModelList: hasModels,
                ShowEmptyModelsHint: false,
                ShowErrorBanner: false);
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            return new A1111Status(
                A1111State.MissingUrl,
                "A1111_State_MissingUrl",
                "Enter the Automatic1111 / Forge server URL to connect.",
                A1111PrimaryAction.EnterUrl,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: false,
                CanTestConnection: false,
                ShowModelList: hasModels,
                ShowEmptyModelsHint: !hasModels,
                ShowErrorBanner: hasError);
        }

        if (!IsValidHttpUrl(url))
        {
            return new A1111Status(
                A1111State.InvalidUrl,
                "A1111_State_InvalidUrl",
                "Enter a valid http:// or https:// URL for Automatic1111 / Forge.",
                A1111PrimaryAction.EnterUrl,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: false,
                CanTestConnection: false,
                ShowModelList: hasModels,
                ShowEmptyModelsHint: !hasModels,
                ShowErrorBanner: hasError);
        }

        if (testing)
        {
            return new A1111Status(
                A1111State.Testing,
                "A1111_State_Testing",
                "Testing connection to Automatic1111 / Forge...",
                A1111PrimaryAction.None,
                CanToggleEnabled: false,
                CanEditUrl: false,
                CanSave: false,
                CanTestConnection: false,
                ShowModelList: hasModels,
                ShowEmptyModelsHint: !hasModels,
                ShowErrorBanner: false);
        }

        if (hasError)
        {
            var detail = string.IsNullOrWhiteSpace(errorMessage)
                ? "The last Automatic1111 / Forge action failed."
                : errorMessage.Trim();

            return new A1111Status(
                A1111State.Error,
                "A1111_State_Error",
                detail,
                A1111PrimaryAction.TestConnection,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: true,
                CanTestConnection: true,
                ShowModelList: hasModels,
                ShowEmptyModelsHint: !hasModels,
                ShowErrorBanner: true);
        }

        if (string.Equals(backendStatus, BackendStatuses.NotRunning, StringComparison.Ordinal)
            || string.Equals(backendStatus, BackendStatuses.Error, StringComparison.Ordinal))
        {
            return new A1111Status(
                A1111State.Offline,
                "A1111_State_Offline",
                "Automatic1111 / Forge is not reachable at this URL.",
                A1111PrimaryAction.TestConnection,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: true,
                CanTestConnection: true,
                ShowModelList: hasModels,
                ShowEmptyModelsHint: !hasModels,
                ShowErrorBanner: false);
        }

        if (string.Equals(backendStatus, BackendStatuses.Running, StringComparison.Ordinal))
        {
            if (!hasModels)
            {
                return new A1111Status(
                    A1111State.ConnectedNoModels,
                    "A1111_State_ConnectedNoModels",
                    "Connected to Automatic1111 / Forge, but no checkpoint models were found.",
                    A1111PrimaryAction.TestConnection,
                    CanToggleEnabled: true,
                    CanEditUrl: true,
                    CanSave: true,
                    CanTestConnection: true,
                    ShowModelList: false,
                    ShowEmptyModelsHint: true,
                    ShowErrorBanner: false);
            }

            return new A1111Status(
                A1111State.Ready,
                "A1111_State_Ready",
                "Connected to Automatic1111 / Forge and ready to generate.",
                A1111PrimaryAction.None,
                CanToggleEnabled: true,
                CanEditUrl: true,
                CanSave: true,
                CanTestConnection: true,
                ShowModelList: true,
                ShowEmptyModelsHint: false,
                ShowErrorBanner: false);
        }

        return new A1111Status(
            A1111State.Idle,
            "A1111_State_Idle",
            "Test the connection to verify Automatic1111 / Forge is reachable.",
            A1111PrimaryAction.TestConnection,
            CanToggleEnabled: true,
            CanEditUrl: true,
            CanSave: true,
            CanTestConnection: true,
            ShowModelList: hasModels,
            ShowEmptyModelsHint: !hasModels,
            ShowErrorBanner: false);
    }
}
