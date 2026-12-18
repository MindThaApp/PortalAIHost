using System.Net;
using System.Text;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Backends.Media;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class MediaBackendRegistryTests
{
    public static TheoryData<MediaBackendKind> AllBackends =>
    [
        MediaBackendKind.ComfyUi,
        MediaBackendKind.SpeechServer,
        MediaBackendKind.LmStudioOrLlamaServer,
    ];

    public static TheoryData<MediaBackendKind, MediaBackendState> AllBackendStates
    {
        get
        {
            var data = new TheoryData<MediaBackendKind, MediaBackendState>();
            foreach (MediaBackendKind kind in Enum.GetValues<MediaBackendKind>())
            {
                foreach (MediaBackendState state in Enum.GetValues<MediaBackendState>())
                {
                    data.Add(kind, state);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(AllBackends))]
    public void StateModel_EveryStateHasDistinctStatusLine_AndExplicitAction(MediaBackendKind kind)
    {
        var details = new MediaBackendProbeDetails(
            EndpointUrl: "http://192.168.4.10:8188",
            CauseDetail: "Connection refused.",
            DetectedVersion: "0.2.0",
            RequiredMinimumVersion: "1.0.0",
            ActiveJobs: 1,
            QueuedJobs: 2,
            HttpStatusCode: 401);

        var statusLines = new HashSet<string>(StringComparer.Ordinal);
        var actionIds = new HashSet<MediaBackendActionId>();

        foreach (var state in Enum.GetValues<MediaBackendState>())
        {
            var snapshot = MediaBackendStateModel.BuildSnapshot(kind, state, details);

            Assert.Equal(kind, snapshot.Kind);
            Assert.Equal(state, snapshot.State);
            Assert.False(string.IsNullOrWhiteSpace(snapshot.StatusLine));
            Assert.True(statusLines.Add(snapshot.StatusLine), $"Duplicate status line for {kind}/{state}: {snapshot.StatusLine}");

            Assert.NotNull(snapshot.PrimaryAction);
            Assert.True(snapshot.PrimaryAction.Enabled);
            Assert.False(string.IsNullOrWhiteSpace(snapshot.PrimaryAction.Label));
            Assert.False(string.IsNullOrWhiteSpace(snapshot.PrimaryAction.Tooltip));
            Assert.True(actionIds.Add(snapshot.PrimaryAction.Id), $"Duplicate primary action for {kind}/{state}");
        }

        Assert.Equal(7, statusLines.Count);
        Assert.Equal(7, actionIds.Count);
    }

    [Theory]
    [MemberData(nameof(AllBackendStates))]
    public void StateModel_ControlsHaveExplicitEnablementAndDisabledReasonTooltips(
        MediaBackendKind kind,
        MediaBackendState state)
    {
        var snapshot = MediaBackendStateModel.BuildSnapshot(
            kind,
            state,
            new MediaBackendProbeDetails(
                EndpointUrl: "http://192.168.4.10:8188",
                DetectedVersion: "0.9.0",
                RequiredMinimumVersion: "1.0.0"));

        Assert.Equal(4, snapshot.Controls.Count);

        foreach (var control in snapshot.Controls)
        {
            Assert.False(string.IsNullOrWhiteSpace(control.ControlId));
            Assert.False(string.IsNullOrWhiteSpace(control.Label));

            if (control.Enabled)
            {
                Assert.Null(control.DisabledReasonTooltip);
            }
            else
            {
                Assert.False(
                    string.IsNullOrWhiteSpace(control.DisabledReasonTooltip),
                    $"Disabled control '{control.ControlId}' in {kind}/{state} must provide a disabled-reason tooltip.");
            }
        }

        var runControl = snapshot.GetControl(MediaBackendStateModel.ControlRunJob);
        Assert.Equal(state == MediaBackendState.Ready, runControl.Enabled);
        Assert.Equal(state != MediaBackendState.Unconfigured, runControl.Visible);

        var testControl = snapshot.GetControl(MediaBackendStateModel.ControlTestConnection);
        Assert.Equal(state is not (MediaBackendState.Unconfigured or MediaBackendState.Checking), testControl.Enabled);

        var editEndpoint = snapshot.GetControl(MediaBackendStateModel.ControlEditEndpoint);
        Assert.Equal(state != MediaBackendState.Checking, editEndpoint.Enabled);

        var editCreds = snapshot.GetControl(MediaBackendStateModel.ControlEditCredentials);
        Assert.Equal(state is not (MediaBackendState.Unconfigured or MediaBackendState.Checking), editCreds.Enabled);
    }

    [Theory]
    [MemberData(nameof(AllBackends))]
    public async Task CheckHealthAsync_Unconfigured_WhenNotRegistered(MediaBackendKind kind)
    {
        using var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });

        var snapshot = await registry.CheckHealthAsync(kind, TestContext.Current.CancellationToken);

        Assert.Equal(MediaBackendState.Unconfigured, snapshot.State);
        Assert.Equal(MediaBackendActionId.Configure, snapshot.PrimaryAction.Id);
        Assert.False(snapshot.GetControl(MediaBackendStateModel.ControlRunJob).Enabled);
    }

    [Theory]
    [MemberData(nameof(AllBackends))]
    public async Task CheckHealthAsync_TransitionsThroughChecking_ToReady(MediaBackendKind kind)
    {
        var observedStates = new List<MediaBackendState>();
        using var handler = new StubHttpHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return kind switch
            {
                MediaBackendKind.ComfyUi when path == "/system_stats" =>
                    JsonResponse(HttpStatusCode.OK, """{"system":{"comfyui_version":"0.3.10"}}"""),
                MediaBackendKind.ComfyUi when path == "/queue" =>
                    JsonResponse(HttpStatusCode.OK, """{"queue_running":[],"queue_pending":[]}"""),
                MediaBackendKind.SpeechServer =>
                    JsonResponse(HttpStatusCode.OK, """{"status":"ok","version":"1.2.0","active_jobs":0,"queued_jobs":0}"""),
                MediaBackendKind.LmStudioOrLlamaServer =>
                    JsonResponse(HttpStatusCode.OK, """{"data":[],"version":"0.3.5","slots_processing":0}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        });

        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });
        registry.Register(new MediaBackendRegistration(
            kind,
            DefaultLanEndpoint(kind),
            MinimumVersion: new Version(0, 3, 0)));

        registry.StateChanged += (_, s) =>
        {
            if (s.Kind == kind)
            {
                observedStates.Add(s.State);
            }
        };

        var snapshot = await registry.CheckHealthAsync(kind, TestContext.Current.CancellationToken);

        Assert.Equal(MediaBackendState.Ready, snapshot.State);
        Assert.Equal(MediaBackendActionId.OpenWorkspace, snapshot.PrimaryAction.Id);
        Assert.True(snapshot.GetControl(MediaBackendStateModel.ControlRunJob).Enabled);
        Assert.Equal([MediaBackendState.Checking, MediaBackendState.Ready], observedStates);
    }

    [Theory]
    [MemberData(nameof(AllBackends))]
    public async Task CheckHealthAsync_Offline_WhenConnectionFails(MediaBackendKind kind)
    {
        using var handler = new StubHttpHandler(_ => throw new HttpRequestException("Connection refused"));
        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });
        registry.Register(new MediaBackendRegistration(kind, DefaultLanEndpoint(kind)));

        var snapshot = await registry.CheckHealthAsync(kind, TestContext.Current.CancellationToken);

        Assert.Equal(MediaBackendState.Offline, snapshot.State);
        Assert.Equal(MediaBackendActionId.RetryCheck, snapshot.PrimaryAction.Id);
        Assert.False(snapshot.GetControl(MediaBackendStateModel.ControlRunJob).Enabled);
        Assert.True(snapshot.GetControl(MediaBackendStateModel.ControlTestConnection).Enabled);
    }

    [Theory]
    [MemberData(nameof(AllBackends))]
    public async Task CheckHealthAsync_AuthFailed_WhenHttp401_AndSendsBearerHeader(MediaBackendKind kind)
    {
        string? seenAuth = null;
        using var handler = new StubHttpHandler(req =>
        {
            seenAuth = req.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        });

        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });
        registry.Register(new MediaBackendRegistration(kind, DefaultLanEndpoint(kind), ApiKey: "test-secret-token"));

        var snapshot = await registry.CheckHealthAsync(kind, TestContext.Current.CancellationToken);

        Assert.Equal("Bearer test-secret-token", seenAuth);
        Assert.Equal(MediaBackendState.AuthFailed, snapshot.State);
        Assert.Equal(MediaBackendActionId.UpdateCredentials, snapshot.PrimaryAction.Id);
        Assert.Contains("401", snapshot.StatusLine, StringComparison.Ordinal);
        Assert.False(snapshot.GetControl(MediaBackendStateModel.ControlRunJob).Enabled);
        Assert.True(snapshot.GetControl(MediaBackendStateModel.ControlEditCredentials).Enabled);
    }

    [Theory]
    [MemberData(nameof(AllBackends))]
    public async Task CheckHealthAsync_VersionMismatch_WhenBelowMinimum(MediaBackendKind kind)
    {
        using var handler = new StubHttpHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return kind switch
            {
                MediaBackendKind.ComfyUi when path == "/system_stats" =>
                    JsonResponse(HttpStatusCode.OK, """{"system":{"comfyui_version":"0.1.0"}}"""),
                MediaBackendKind.SpeechServer =>
                    JsonResponse(HttpStatusCode.OK, """{"status":"ok","version":"0.5.0"}"""),
                MediaBackendKind.LmStudioOrLlamaServer =>
                    JsonResponse(HttpStatusCode.OK, """{"version":"0.2.0"}"""),
                _ => JsonResponse(HttpStatusCode.OK, "{}"),
            };
        });

        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });
        registry.Register(new MediaBackendRegistration(
            kind,
            DefaultLanEndpoint(kind),
            MinimumVersion: new Version(2, 0, 0)));

        var snapshot = await registry.CheckHealthAsync(kind, TestContext.Current.CancellationToken);

        Assert.Equal(MediaBackendState.VersionMismatch, snapshot.State);
        Assert.Equal(MediaBackendActionId.UpdateBackend, snapshot.PrimaryAction.Id);
        Assert.Equal("2.0.0", snapshot.RequiredMinimumVersion);
        Assert.False(snapshot.GetControl(MediaBackendStateModel.ControlRunJob).Enabled);
    }

    [Theory]
    [MemberData(nameof(AllBackends))]
    public async Task CheckHealthAsync_Busy_WhenServerReportsActiveWork(MediaBackendKind kind)
    {
        using var handler = new StubHttpHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return kind switch
            {
                MediaBackendKind.ComfyUi when path == "/system_stats" =>
                    JsonResponse(HttpStatusCode.OK, """{"system":{"comfyui_version":"0.3.10"}}"""),
                MediaBackendKind.ComfyUi when path == "/queue" =>
                    JsonResponse(HttpStatusCode.OK, """{"queue_running":[["job-1"]],"queue_pending":[["job-2"]]}"""),
                MediaBackendKind.SpeechServer =>
                    JsonResponse(HttpStatusCode.OK, """{"status":"busy","version":"1.2.0","active_jobs":1,"queued_jobs":1}"""),
                MediaBackendKind.LmStudioOrLlamaServer =>
                    JsonResponse(HttpStatusCode.OK, """{"version":"1.0.0","slots_processing":2}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        });

        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });
        registry.Register(new MediaBackendRegistration(kind, DefaultLanEndpoint(kind)));

        var snapshot = await registry.CheckHealthAsync(kind, TestContext.Current.CancellationToken);

        Assert.Equal(MediaBackendState.Busy, snapshot.State);
        Assert.Equal(MediaBackendActionId.RefreshQueue, snapshot.PrimaryAction.Id);
        Assert.True(snapshot.ActiveJobs > 0);
        Assert.False(snapshot.GetControl(MediaBackendStateModel.ControlRunJob).Enabled);
        Assert.True(snapshot.GetControl(MediaBackendStateModel.ControlTestConnection).Enabled);
    }

    [Fact]
    public void Register_RejectsPublicInternetAndHttpsAddresses()
    {
        using var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });

        Assert.Throws<ArgumentException>(() =>
            registry.Register(new MediaBackendRegistration(MediaBackendKind.ComfyUi, "http://8.8.8.8:8188")));
        Assert.Throws<ArgumentException>(() =>
            registry.Register(new MediaBackendRegistration(MediaBackendKind.SpeechServer, "https://192.168.4.10:8000")));
        Assert.Throws<ArgumentException>(() =>
            registry.Register(new MediaBackendRegistration(MediaBackendKind.LmStudioOrLlamaServer, "http://127.0.0.1:41890")));
    }

    [Fact]
    public void ToHomeLabService_ProducesValidHomeLabDescriptor_AndUnregisterResetsState()
    {
        using var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });

        registry.Register(new MediaBackendRegistration(
            MediaBackendKind.LmStudioOrLlamaServer,
            "http://192.168.4.10:1240",
            ProfileId: BuiltInProfiles.LlamaCpp.Id));

        var service = registry.ToHomeLabService(MediaBackendKind.LmStudioOrLlamaServer);
        Assert.NotNull(service);
        service.Validate();
        Assert.Equal("http://192.168.4.10:1240/v1/models", service.Address);

        var reset = registry.Unregister(MediaBackendKind.LmStudioOrLlamaServer);
        Assert.Equal(MediaBackendState.Unconfigured, reset.State);
        Assert.Null(registry.ToHomeLabService(MediaBackendKind.LmStudioOrLlamaServer));
    }

    [Fact]
    public async Task CheckAllAsync_ReturnsAllThreeBackendsInOrder()
    {
        using var handler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, """{"version":"1.0.0"}"""));
        using var registry = new MediaBackendRegistry(options: new MediaBackendRegistryOptions { HttpHandler = handler });

        var all = await registry.CheckAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, all.Count);
        Assert.Equal(MediaBackendKind.ComfyUi, all[0].Kind);
        Assert.Equal(MediaBackendKind.SpeechServer, all[1].Kind);
        Assert.Equal(MediaBackendKind.LmStudioOrLlamaServer, all[2].Kind);
    }

    private static string DefaultLanEndpoint(MediaBackendKind kind) => kind switch
    {
        MediaBackendKind.ComfyUi => "http://192.168.4.10:8188",
        MediaBackendKind.SpeechServer => "http://192.168.4.10:8000",
        MediaBackendKind.LmStudioOrLlamaServer => "http://192.168.4.10:1240",
        _ => "http://127.0.0.1:8080",
    };

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
