using System.Net;
using System.Text.Json;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

public sealed class EventsFeedRouteTests : IAsyncLifetime
{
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
}
