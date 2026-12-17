namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Tools settings page so every state has an honest status and valid controls.</summary>
public enum ToolAccessPageState
{
    Loading,
    HostUnavailable,
    Disabled,
    Empty,
    Ready,
}

/// <summary>Single primary action offered for the current Tools settings page state.</summary>
public enum ToolAccessPrimaryAction
{
    None,
    Retry,
    Enable,
    CreateToken,
}

public sealed record ToolAccessStateView(
    ToolAccessPageState State,
    string StatusKey,
    string DefaultStatusText,
    ToolAccessPrimaryAction PrimaryAction,
    string? PrimaryActionKey,
    string? DefaultPrimaryActionText,
    string? PrimaryActionTooltipKey,
    string? DefaultPrimaryActionTooltip,
    bool ShowStatusBar,
    bool IsStatusError,
    bool CanToggle,
    string ToggleTooltipKey,
    string DefaultToggleTooltip,
    bool CanCreate,
    string CreateTooltipKey,
    string DefaultCreateTooltip,
    bool ShowOffNote,
    bool ShowEmptyState,
    bool ShowTokenList)
{
    public bool HasPrimaryAction => PrimaryAction != ToolAccessPrimaryAction.None;
}

public static class ToolAccessStateModel
{
    public static ToolAccessStateView Evaluate(
        bool isLoading,
        bool available,
        bool enabled,
        int tokenCount)
    {
        var safeTokens = Math.Max(0, tokenCount);

        if (isLoading)
        {
            return new ToolAccessStateView(
                ToolAccessPageState.Loading,
                "ToolsState_Loading",
                "Checking tool access with the host...",
                ToolAccessPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                PrimaryActionTooltipKey: null,
                DefaultPrimaryActionTooltip: null,
                ShowStatusBar: true,
                IsStatusError: false,
                CanToggle: false,
                ToggleTooltipKey: "ToolsState_ToggleLoadingTip",
                DefaultToggleTooltip: "Checking tool access with the host.",
                CanCreate: false,
                CreateTooltipKey: "ToolsState_CreateLoadingTip",
                DefaultCreateTooltip: "Checking tool access with the host.",
                ShowOffNote: false,
                ShowEmptyState: false,
                ShowTokenList: safeTokens > 0);
        }

        if (!available)
        {
            return new ToolAccessStateView(
                ToolAccessPageState.HostUnavailable,
                "ToolsState_HostUnavailable",
                "AI Host is not running. Start the host to manage tool access and tokens.",
                ToolAccessPrimaryAction.Retry,
                PrimaryActionKey: "ToolsState_Retry",
                DefaultPrimaryActionText: "Try again",
                PrimaryActionTooltipKey: "ToolsState_RetryTip",
                DefaultPrimaryActionTooltip: "Check again whether AI Host is running.",
                ShowStatusBar: true,
                IsStatusError: true,
                CanToggle: false,
                ToggleTooltipKey: "ToolsState_ToggleNoHostTip",
                DefaultToggleTooltip: "Start AI Host before changing tool access.",
                CanCreate: false,
                CreateTooltipKey: "ToolsState_CreateNoHostTip",
                DefaultCreateTooltip: "Start AI Host before creating a token.",
                ShowOffNote: false,
                ShowEmptyState: false,
                ShowTokenList: false);
        }

        if (!enabled)
        {
            return new ToolAccessStateView(
                ToolAccessPageState.Disabled,
                "ToolsState_Disabled",
                "Tool access is off. Turn it on to let local tools and MCP clients connect.",
                ToolAccessPrimaryAction.Enable,
                PrimaryActionKey: "ToolsState_Enable",
                DefaultPrimaryActionText: "Turn on",
                PrimaryActionTooltipKey: "ToolsState_EnableTip",
                DefaultPrimaryActionTooltip: "Turn on tool access so local tools can use tokens.",
                ShowStatusBar: true,
                IsStatusError: false,
                CanToggle: true,
                ToggleTooltipKey: "ToolsState_ToggleReadyTip",
                DefaultToggleTooltip: "Turn tool access on or off for local tools and MCP clients.",
                CanCreate: false,
                CreateTooltipKey: "ToolsState_CreateDisabledTip",
                DefaultCreateTooltip: "Turn on tool access before creating a token.",
                ShowOffNote: true,
                ShowEmptyState: false,
                ShowTokenList: safeTokens > 0);
        }

        if (safeTokens == 0)
        {
            return new ToolAccessStateView(
                ToolAccessPageState.Empty,
                "ToolsState_Empty",
                "Tool access is on, but no tokens exist yet. Create a token to connect a tool.",
                ToolAccessPrimaryAction.CreateToken,
                PrimaryActionKey: "ToolsState_CreateToken",
                DefaultPrimaryActionText: "Create token",
                PrimaryActionTooltipKey: "ToolsState_CreateReadyTip",
                DefaultPrimaryActionTooltip: "Create a new access token for a local tool or MCP client.",
                ShowStatusBar: false,
                IsStatusError: false,
                CanToggle: true,
                ToggleTooltipKey: "ToolsState_ToggleReadyTip",
                DefaultToggleTooltip: "Turn tool access on or off for local tools and MCP clients.",
                CanCreate: true,
                CreateTooltipKey: "ToolsState_CreateReadyTip",
                DefaultCreateTooltip: "Create a new access token for a local tool or MCP client.",
                ShowOffNote: false,
                ShowEmptyState: true,
                ShowTokenList: false);
        }

        return new ToolAccessStateView(
            ToolAccessPageState.Ready,
            "ToolsState_Ready",
            "Tool access is on and ready for connected tools.",
            ToolAccessPrimaryAction.None,
            PrimaryActionKey: null,
            DefaultPrimaryActionText: null,
            PrimaryActionTooltipKey: null,
            DefaultPrimaryActionTooltip: null,
            ShowStatusBar: false,
            IsStatusError: false,
            CanToggle: true,
            ToggleTooltipKey: "ToolsState_ToggleReadyTip",
            DefaultToggleTooltip: "Turn tool access on or off for local tools and MCP clients.",
            CanCreate: true,
            CreateTooltipKey: "ToolsState_CreateReadyTip",
            DefaultCreateTooltip: "Create a new access token for a local tool or MCP client.",
            ShowOffNote: false,
            ShowEmptyState: false,
            ShowTokenList: true);
    }
}
