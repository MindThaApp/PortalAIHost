using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.FakeEngine;
using Portal.AiHost.Platform.Windows.Pipes;

namespace Portal.AiHost.Server.Tests;

public sealed class EventsFeedRouteTests : IAsyncLifetime
{
    private const long GiB = 1024L * 1024 * 1024;
    private TestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(new FakeEngineOptions());
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null) await _host.DisposeAsync();
    }

    [Fact]
    public async Task EventsFeed_RequiresAppToken_ReturnsTitlesOnlyOnLoopback()
    {
        // Unauthenticated -> 401
        using var unauth = await _host.Http.GetAsync("/v1/events/feed");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // Seed an event and set interactive GPU pause
        _host.Runtime.BatchScheduler.RecordJobEvent("job-42", "Summarise notes", "done");
        _host.Runtime.BatchScheduler.UpdateInteractiveGpuState(true);

        var token = await _host.GetTokenAsync();
        using var req = _host.Authed(HttpMethod.Get, "/v1/events/feed", token);
        using var resp = await _host.Http.SendAsync(req);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.True(_host.Http.BaseAddress!.IsLoopback);

        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.True(doc.RootElement.GetProperty("paused_for_gpu").GetBoolean());
        var events = doc.RootElement.GetProperty("events");
        Assert.True(events.GetArrayLength() >= 1);

        var found = false;
        foreach (var ev in events.EnumerateArray())
        {
            if (ev.GetProperty("job_id").GetString() == "job-42")
            {
                found = true;
                Assert.Equal("Summarise notes", ev.GetProperty("title").GetString());
                Assert.Equal("done", ev.GetProperty("status").GetString());
                Assert.False(ev.TryGetProperty("prompt", out _));
                Assert.False(ev.TryGetProperty("content", out _));
            }
        }
        Assert.True(found);
    }

    [Fact]
    public async Task EventsFeed_RecordsRealJobLifecycleAndGpuPressureSignal_WithoutPromptContent()
    {
        var tracker = new GpuPressureTracker();
        await using var host = await TestHost.StartAsync(new FakeEngineOptions(), gpuPressure: tracker);
        var token = await host.GetTokenAsync("com.example.notes");

        const string secretPrompt = "SENSITIVE_PROMPT_TEXT_NEVER_EXPOSED";
        using var chatResp = await host.Http.SendAsync(host.Authed(HttpMethod.Post, Routes.ChatCompletions, token, $$"""
            { "model": "qwen3-30b-a3b-q4km", "messages": [{ "role": "user", "content": "{{secretPrompt}}" }] }
            """));
        Assert.Equal(HttpStatusCode.OK, chatResp.StatusCode);

        // Drive GpuPressureTracker to Busy (3 samples) and verify paused_for_gpu updates automatically
        var busy = new GpuPressureReading([new GpuProcessLoad(424242, 90)], new Dictionary<int, long> { [424242] = 2 * GiB }, 6 * GiB, 8 * GiB);
        tracker.Update(busy);
        tracker.Update(busy);
        tracker.Update(busy);

        using var feedResp = await host.Http.SendAsync(host.Authed(HttpMethod.Get, "/v1/events/feed", token));
        Assert.Equal(HttpStatusCode.OK, feedResp.StatusCode);
        var body = await feedResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(secretPrompt, body, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(body);
        Assert.True(doc.RootElement.GetProperty("paused_for_gpu").GetBoolean());
        var statuses = doc.RootElement.GetProperty("events").EnumerateArray()
            .Where(e => e.GetProperty("title").GetString() == "com.example.notes job")
            .Select(e => e.GetProperty("status").GetString())
            .ToList();
        Assert.Contains("running", statuses);
        Assert.Contains("done", statuses);
    }

    [Fact]
    public async Task Status_QueuePausedForGpu_FollowsTheGpuPause()
    {
        var token = await _host.GetTokenAsync();

        async Task<bool> PausedAsync()
        {
            using var resp = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.Status, token));
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("queue").GetProperty("paused_for_gpu").GetBoolean();
        }

        Assert.False(await PausedAsync());
        _host.Runtime.BatchScheduler.UpdateInteractiveGpuState(true);
        Assert.True(await PausedAsync());
        _host.Runtime.BatchScheduler.UpdateInteractiveGpuState(false);
        Assert.False(await PausedAsync());
    }

    [Fact]
    public async Task ControlPipe_GetEventsFeed_ExposesBatchSchedulerFeedAndPausedState()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root);
        harness.Shell.Runtime.BatchScheduler.RecordJobEvent("pipe-job-1", "Summary job", "done");
        harness.Shell.Runtime.BatchScheduler.UpdateInteractiveGpuState(true);

        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);
        var answer = await client.ExchangeAsync(ControlTypes.GetEventsFeed, null);
        var report = answer.Payload!.Value.Deserialize(AiHostJsonContext.Default.EventsFeedReport)!;

        Assert.True(report.PausedForGpu);
        Assert.Contains("Summary job", report.Titles);
    }
}
