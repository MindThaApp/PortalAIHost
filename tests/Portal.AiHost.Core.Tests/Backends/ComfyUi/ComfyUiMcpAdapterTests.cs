using System.Text.Json;
using Portal.AiHost.Core.Backends.ComfyUi;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends.ComfyUi;

public sealed class ComfyUiMcpAdapterTests
{
    private sealed class FakeComfyUiMcpClient : IComfyUiMcpClient
    {
        public string? LastRunWorkflowId { get; private set; }
        public IReadOnlyDictionary<string, string>? LastInputs { get; private set; }
        public string? LastStatusJobId { get; private set; }
        public string? LastCancelledJobId { get; private set; }

        public Task<IReadOnlyList<ComfyUiMcpWorkflowInfo>> ListWorkflowsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ComfyUiMcpWorkflowInfo>>(
                [new("wan22-draft", "Wan 2.2 5B Draft", "video"), new("lipsync-musetalk", "MuseTalk Lip-Sync", "lipsync")]);

        public Task<ComfyUiMcpJobStatus> RunWorkflowAsync(string workflowId, IReadOnlyDictionary<string, string> inputs, CancellationToken ct)
        {
            LastRunWorkflowId = workflowId;
            LastInputs = inputs;
            return Task.FromResult(new ComfyUiMcpJobStatus("job-42", "queued", 0.0, []));
        }

        public Task<ComfyUiMcpJobStatus> GetJobStatusAsync(string jobId, CancellationToken ct)
        {
            LastStatusJobId = jobId;
            return Task.FromResult(new ComfyUiMcpJobStatus(jobId, "running", 0.65, []));
        }

        public Task<bool> CancelJobAsync(string jobId, CancellationToken ct)
        {
            LastCancelledJobId = jobId;
            return Task.FromResult(true);
        }
    }

    [Fact]
    public void ToolSchemas_ExposesAllFourExpectedTools()
    {
        var names = ComfyUiMcpChatAdapter.ToolSchemas.Select(s => s.Name).ToArray();
        Assert.Equal(["list_workflows", "run_workflow", "job_status", "cancel"], names);
    }

    [Fact]
    public async Task DispatchToolCallAsync_HandlesAllFourToolsAndValidationErrors()
    {
        var client = new FakeComfyUiMcpClient();
        var adapter = new ComfyUiMcpChatAdapter(client);
        var ct = TestContext.Current.CancellationToken;

        var listRes = await adapter.DispatchToolCallAsync("list_workflows", JsonDocument.Parse("{}").RootElement, ct);
        Assert.True(listRes.Ok);
        Assert.Contains("wan22-draft", listRes.PayloadJson);

        var runRes = await adapter.DispatchToolCallAsync(
            "run_workflow",
            JsonDocument.Parse("""{"workflow_id":"wan22-draft","inputs":{"prompt":"ocean sunset"}}""").RootElement,
            ct);
        Assert.True(runRes.Ok);
        Assert.Equal("wan22-draft", client.LastRunWorkflowId);
        Assert.Equal("ocean sunset", client.LastInputs?["prompt"]);

        var statusRes = await adapter.DispatchToolCallAsync(
            "job_status",
            JsonDocument.Parse("""{"job_id":"job-42"}""").RootElement,
            ct);
        Assert.True(statusRes.Ok);
        Assert.Equal("job-42", client.LastStatusJobId);
        Assert.Contains("0.65", statusRes.PayloadJson);

        var cancelRes = await adapter.DispatchToolCallAsync(
            "cancel",
            JsonDocument.Parse("""{"job_id":"job-42"}""").RootElement,
            ct);
        Assert.True(cancelRes.Ok);
        Assert.Equal("job-42", client.LastCancelledJobId);

        var badParam = await adapter.DispatchToolCallAsync("run_workflow", JsonDocument.Parse("{}").RootElement, ct);
        Assert.False(badParam.Ok);
        Assert.Contains("workflow_id", badParam.Error);

        var unknown = await adapter.DispatchToolCallAsync("delete_everything", JsonDocument.Parse("{}").RootElement, ct);
        Assert.False(unknown.Ok);
        Assert.Contains("Unknown", unknown.Error);
    }

    [Fact]
    public void StateModel_CoversEveryStateWithUniqueStatusLinesAndTooltips()
    {
        var cases = new (ComfyUiMcpState Expected, ComfyUiMcpSnapshot Snapshot)[]
        {
            (ComfyUiMcpState.Disabled, new(false, false, false, false, 0)),
            (ComfyUiMcpState.ServerOffline, new(true, false, false, false, 0)),
            (ComfyUiMcpState.ComfyUiUnreachable, new(true, true, false, false, 0)),
            (ComfyUiMcpState.GuestReadOnly, new(true, true, true, true, 0)),
            (ComfyUiMcpState.Busy, new(true, true, true, false, 2)),
            (ComfyUiMcpState.Ready, new(true, true, true, false, 0)),
        };

        var lines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (expected, snapshot) in cases)
        {
            var view = ComfyUiMcpStateModel.Evaluate(snapshot);
            Assert.Equal(expected, view.State);
            Assert.False(string.IsNullOrWhiteSpace(view.StatusLine));
            Assert.True(lines.Add(view.StatusLine), $"Duplicate status line: {view.StatusLine}");
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionLabel));
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionTooltip));

            if (!view.CanRunWorkflow)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.RunDisabledReason));
            }

            if (!view.CanCancelJob)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.CancelDisabledReason));
            }
        }
    }
}
