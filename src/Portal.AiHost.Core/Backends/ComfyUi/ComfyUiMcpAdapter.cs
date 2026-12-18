using System.Text.Json;
using System.Text.Json.Serialization;

namespace Portal.AiHost.Core.Backends.ComfyUi;

/// <summary>Schema definition for a standalone ComfyUI MCP tool exposed to Host chat tool-calling.</summary>
public sealed record ComfyUiMcpToolSchema(
    string Name,
    string Description,
    IReadOnlyList<string> RequiredParameters);

/// <summary>Workflow metadata returned by <c>list_workflows</c>.</summary>
public sealed record ComfyUiMcpWorkflowInfo(string WorkflowId, string DisplayName, string Category);

/// <summary>Job status returned by <c>run_workflow</c> and <c>job_status</c>.</summary>
public sealed record ComfyUiMcpJobStatus(
    string JobId,
    string State,
    double Progress,
    IReadOnlyList<string> OutputPaths,
    string? Error = null);

/// <summary>Result of dispatching a Host chat tool call to the standalone ComfyUI MCP server.</summary>
public sealed record ComfyUiMcpToolResult(bool Ok, string PayloadJson, string? Error = null);

/// <summary>Client boundary to the standalone external ComfyUI MCP server process.</summary>
public interface IComfyUiMcpClient
{
    Task<IReadOnlyList<ComfyUiMcpWorkflowInfo>> ListWorkflowsAsync(CancellationToken ct);
    Task<ComfyUiMcpJobStatus> RunWorkflowAsync(string workflowId, IReadOnlyDictionary<string, string> inputs, CancellationToken ct);
    Task<ComfyUiMcpJobStatus> GetJobStatusAsync(string jobId, CancellationToken ct);
    Task<bool> CancelJobAsync(string jobId, CancellationToken ct);
}

/// <summary>Result of cancelling a ComfyUI workflow job via MCP.</summary>
public sealed record ComfyUiMcpCancelResult(string JobId, bool Cancelled);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(List<ComfyUiMcpWorkflowInfo>))]
[JsonSerializable(typeof(ComfyUiMcpJobStatus))]
[JsonSerializable(typeof(ComfyUiMcpCancelResult))]
internal sealed partial class ComfyUiMcpJsonContext : JsonSerializerContext;

/// <summary>
/// Host chat tool-calling adapter for the standalone ComfyUI MCP server.
/// Exposes <c>list_workflows</c>, <c>run_workflow</c>, <c>job_status</c>, and <c>cancel</c>.
/// </summary>
public sealed class ComfyUiMcpChatAdapter
{
    public const string ToolListWorkflows = "list_workflows";
    public const string ToolRunWorkflow = "run_workflow";
    public const string ToolJobStatus = "job_status";
    public const string ToolCancel = "cancel";

    public static IReadOnlyList<ComfyUiMcpToolSchema> ToolSchemas { get; } =
    [
        new(ToolListWorkflows, "List available ComfyUI workflows on the configured media server.", []),
        new(ToolRunWorkflow, "Queue a ComfyUI workflow by ID with optional key/value inputs.", ["workflow_id"]),
        new(ToolJobStatus, "Check progress and output paths for a ComfyUI workflow job.", ["job_id"]),
        new(ToolCancel, "Cancel a queued or running ComfyUI workflow job.", ["job_id"]),
    ];

    private readonly IComfyUiMcpClient _client;

    public ComfyUiMcpChatAdapter(IComfyUiMcpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    public async Task<ComfyUiMcpToolResult> DispatchToolCallAsync(
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);

        switch (toolName)
        {
            case ToolListWorkflows:
            {
                var list = await _client.ListWorkflowsAsync(ct).ConfigureAwait(false);
                var payload = JsonSerializer.Serialize(
                    list as List<ComfyUiMcpWorkflowInfo> ?? [.. list],
                    ComfyUiMcpJsonContext.Default.ListComfyUiMcpWorkflowInfo);
                return new ComfyUiMcpToolResult(true, payload);
            }

            case ToolRunWorkflow:
            {
                if (!TryGetNonEmptyString(arguments, "workflow_id", out var workflowId))
                {
                    return new ComfyUiMcpToolResult(false, "{}", "Missing required parameter: workflow_id.");
                }

                var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
                if (arguments.ValueKind == JsonValueKind.Object
                    && arguments.TryGetProperty("inputs", out var inputsEl)
                    && inputsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in inputsEl.EnumerateObject())
                    {
                        inputs[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                            ? prop.Value.GetString() ?? string.Empty
                            : prop.Value.GetRawText();
                    }
                }

                var status = await _client.RunWorkflowAsync(workflowId, inputs, ct).ConfigureAwait(false);
                return new ComfyUiMcpToolResult(true, JsonSerializer.Serialize(status, ComfyUiMcpJsonContext.Default.ComfyUiMcpJobStatus));
            }

            case ToolJobStatus:
            {
                if (!TryGetNonEmptyString(arguments, "job_id", out var jobId))
                {
                    return new ComfyUiMcpToolResult(false, "{}", "Missing required parameter: job_id.");
                }

                var status = await _client.GetJobStatusAsync(jobId, ct).ConfigureAwait(false);
                return new ComfyUiMcpToolResult(true, JsonSerializer.Serialize(status, ComfyUiMcpJsonContext.Default.ComfyUiMcpJobStatus));
            }

            case ToolCancel:
            {
                if (!TryGetNonEmptyString(arguments, "job_id", out var jobId))
                {
                    return new ComfyUiMcpToolResult(false, "{}", "Missing required parameter: job_id.");
                }

                var cancelled = await _client.CancelJobAsync(jobId, ct).ConfigureAwait(false);
                var cancelPayload = JsonSerializer.Serialize(
                    new ComfyUiMcpCancelResult(jobId, cancelled),
                    ComfyUiMcpJsonContext.Default.ComfyUiMcpCancelResult);
                return new ComfyUiMcpToolResult(true, cancelPayload);
            }

            default:
                return new ComfyUiMcpToolResult(false, "{}", $"Unknown ComfyUI MCP tool: {toolName}.");
        }
    }

    private static bool TryGetNonEmptyString(JsonElement obj, string name, out string value)
    {
        value = string.Empty;
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var s = prop.GetString()?.Trim();
        if (string.IsNullOrEmpty(s))
        {
            return false;
        }

        value = s;
        return true;
    }
}

public enum ComfyUiMcpState
{
    Disabled,
    ServerOffline,
    ComfyUiUnreachable,
    GuestReadOnly,
    Busy,
    Ready,
}

public sealed record ComfyUiMcpSnapshot(
    bool IsEnabled,
    bool McpServerReachable,
    bool ComfyUiReachable,
    bool IsGuestReadOnly,
    int ActiveWorkflowCount);

public sealed record ComfyUiMcpViewState(
    ComfyUiMcpState State,
    string StatusLine,
    string PrimaryActionId,
    string PrimaryActionLabel,
    string PrimaryActionTooltip,
    bool CanListWorkflows,
    bool CanRunWorkflow,
    bool CanCancelJob,
    string? RunDisabledReason,
    string? CancelDisabledReason);

/// <summary>Explicit, unit-tested state model for the standalone ComfyUI MCP integration.</summary>
public static class ComfyUiMcpStateModel
{
    public static ComfyUiMcpViewState Evaluate(ComfyUiMcpSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);

        if (!s.IsEnabled)
        {
            const string reason = "Enable the ComfyUI MCP integration in Settings first.";
            return new ComfyUiMcpViewState(
                ComfyUiMcpState.Disabled,
                "ComfyUI MCP tool server is turned off.",
                "enable-mcp",
                "Enable MCP",
                "Turn on the standalone ComfyUI MCP tool server.",
                CanListWorkflows: false,
                CanRunWorkflow: false,
                CanCancelJob: false,
                RunDisabledReason: reason,
                CancelDisabledReason: reason);
        }

        if (!s.McpServerReachable)
        {
            const string reason = "The standalone ComfyUI MCP server is offline.";
            return new ComfyUiMcpViewState(
                ComfyUiMcpState.ServerOffline,
                "Standalone ComfyUI MCP server is not responding.",
                "reconnect-mcp",
                "Reconnect",
                "Retry connecting to the standalone ComfyUI MCP server.",
                CanListWorkflows: false,
                CanRunWorkflow: false,
                CanCancelJob: false,
                RunDisabledReason: reason,
                CancelDisabledReason: reason);
        }

        if (!s.ComfyUiReachable)
        {
            const string reason = "ComfyUI backend is unreachable from the MCP server.";
            return new ComfyUiMcpViewState(
                ComfyUiMcpState.ComfyUiUnreachable,
                "ComfyUI backend is offline; workflows cannot run.",
                "check-comfyui",
                "Check ComfyUI",
                "Verify the configured ComfyUI endpoint is running.",
                CanListWorkflows: true,
                CanRunWorkflow: false,
                CanCancelJob: false,
                RunDisabledReason: reason,
                CancelDisabledReason: reason);
        }

        if (s.IsGuestReadOnly)
        {
            const string reason = "Guest read-only mode cannot run or cancel ComfyUI workflows.";
            return new ComfyUiMcpViewState(
                ComfyUiMcpState.GuestReadOnly,
                "Connected in read-only guest mode; workflow listing only.",
                "list-workflows",
                "List workflows",
                "Browse available ComfyUI workflows in read-only mode.",
                CanListWorkflows: true,
                CanRunWorkflow: false,
                CanCancelJob: false,
                RunDisabledReason: reason,
                CancelDisabledReason: reason);
        }

        if (s.ActiveWorkflowCount > 0)
        {
            return new ComfyUiMcpViewState(
                ComfyUiMcpState.Busy,
                $"Running {s.ActiveWorkflowCount} ComfyUI workflow job(s) via MCP.",
                "view-status",
                "View status",
                "Inspect live progress for running ComfyUI workflow jobs.",
                CanListWorkflows: true,
                CanRunWorkflow: true,
                CanCancelJob: true,
                RunDisabledReason: null,
                CancelDisabledReason: null);
        }

        return new ComfyUiMcpViewState(
            ComfyUiMcpState.Ready,
            "ComfyUI MCP server is connected and ready for workflow calls.",
            "run-workflow",
            "Run workflow",
            "Queue a ComfyUI workflow through the MCP tool server.",
            CanListWorkflows: true,
            CanRunWorkflow: true,
            CanCancelJob: false,
            RunDisabledReason: null,
            CancelDisabledReason: "No active ComfyUI workflow jobs to cancel.");
    }
}
