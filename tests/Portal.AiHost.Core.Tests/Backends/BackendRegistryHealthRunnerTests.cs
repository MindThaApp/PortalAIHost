using System.Net;
using System.Text;
using Portal.AiHost.Core.Backends.Media;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class BackendRegistryHealthRunnerTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task PollOnceAsync_AllBackendsHealthy_ReportsAllReady()
    {
        using var handler = new StubHttpHandler((req, _) =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (path.Contains("system_stats"))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"system":{"comfyui_version":"0.3.10"}}"""));
            }

            if (path.Contains("queue"))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"queue_running":[],"queue_pending":[]}"""));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"data":[{"id":"model-1"}]}"""));
        });

        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });
        registry.Register(new MediaBackendRegistration(MediaBackendKind.ComfyUi, "http://127.0.0.1:8188"));
        registry.Register(new MediaBackendRegistration(MediaBackendKind.SpeechServer, "http://127.0.0.1:8000"));
        registry.Register(new MediaBackendRegistration(MediaBackendKind.LmStudioOrLlamaServer, "http://127.0.0.1:1234"));

        using var runner = new BackendRegistryHealthRunner(registry);
        var summary = await runner.PollOnceAsync(TestContext.Current.CancellationToken);

        Assert.True(summary.AllReady);
        Assert.False(summary.HasOffline);
        Assert.False(summary.HasAuthFailure);
        Assert.False(summary.TimedOut);
        Assert.Same(summary, runner.LastSummary);
    }

    [Fact]
    public async Task PollOnceAsync_AuthFailureAndOffline_SetsExactFlags()
    {
        using var handler = new StubHttpHandler((req, _) =>
        {
            var port = req.RequestUri?.Port ?? 0;
            if (port == 8188)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }

            if (port == 8000)
            {
                throw new HttpRequestException("Connection refused");
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"data":[]}"""));
        });

        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });
        registry.Register(new MediaBackendRegistration(MediaBackendKind.ComfyUi, "http://127.0.0.1:8188"));
        registry.Register(new MediaBackendRegistration(MediaBackendKind.SpeechServer, "http://127.0.0.1:8000"));
        registry.Register(new MediaBackendRegistration(MediaBackendKind.LmStudioOrLlamaServer, "http://127.0.0.1:1234"));

        using var runner = new BackendRegistryHealthRunner(registry);
        var summary = await runner.PollOnceAsync(TestContext.Current.CancellationToken);

        Assert.False(summary.AllReady);
        Assert.True(summary.HasAuthFailure);
        Assert.True(summary.HasOffline);
        Assert.Equal(MediaBackendState.AuthFailed, registry.GetSnapshot(MediaBackendKind.ComfyUi).State);
        Assert.Equal(MediaBackendState.Offline, registry.GetSnapshot(MediaBackendKind.SpeechServer).State);
        Assert.Equal(MediaBackendState.Ready, registry.GetSnapshot(MediaBackendKind.LmStudioOrLlamaServer).State);
    }

    [Fact]
    public async Task PollOnceAsync_DegradedBusyBackend_SetsHasDegraded()
    {
        using var handler = new StubHttpHandler((req, _) =>
        {
            var path = req.RequestUri?.AbsolutePath ?? "";
            if (path.Contains("system_stats"))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"system":{"comfyui_version":"0.3.10"}}"""));
            }

            if (path.Contains("queue"))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"queue_running":[["job1"]],"queue_pending":[]}"""));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"data":[]}"""));
        });

        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });
        registry.Register(new MediaBackendRegistration(MediaBackendKind.ComfyUi, "http://127.0.0.1:8188"));

        using var runner = new BackendRegistryHealthRunner(registry);
        var summary = await runner.PollOnceAsync(TestContext.Current.CancellationToken);

        Assert.False(summary.AllReady);
        Assert.True(summary.HasDegraded);
        Assert.Equal(MediaBackendState.Busy, registry.GetSnapshot(MediaBackendKind.ComfyUi).State);
    }

    [Fact]
    public async Task PollOnceAsync_SlowEndpointExceedingTimeout_HandlesTimeoutCleanly()
    {
        using var handler = new StubHttpHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions
        {
            HttpHandler = handler,
            ProbeTimeout = TimeSpan.FromMilliseconds(50),
        });
        registry.Register(new MediaBackendRegistration(MediaBackendKind.SpeechServer, "http://127.0.0.1:8000"));

        using var runner = new BackendRegistryHealthRunner(registry, cycleTimeout: TimeSpan.FromSeconds(2));
        var summary = await runner.PollOnceAsync(TestContext.Current.CancellationToken);

        Assert.False(summary.AllReady);
        Assert.True(summary.HasOffline);
        Assert.Equal(MediaBackendState.Offline, registry.GetSnapshot(MediaBackendKind.SpeechServer).State);
    }
}
