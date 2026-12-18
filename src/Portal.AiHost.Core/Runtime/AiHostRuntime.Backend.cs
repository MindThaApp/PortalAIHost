using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Runtime;

public sealed partial class AiHostRuntime
{
    private volatile IInferenceBackend? _backend;
    private int _localInFlight;

    /// <summary>The backend behind the model routes: this machine's engine unless client mode swapped it.</summary>
    public IInferenceBackend Backend
    {
        get
        {
            var inner = _backend ?? _local;
            return _o.CloudRouting is { } routing ? routing.Wrap(inner, () => !_active.IsEmpty) : inner;
        }
    }

    /// <summary>Cloud routing policy, cap and panel state, or null when this host has none.</summary>
    public Portal.AiHost.Core.Routing.CloudRoutingService? CloudRouting => _o.CloudRouting;

    /// <summary>This machine's own engine as a backend, for the laptop-model fallback in client mode.</summary>
    public IInferenceBackend LocalInferenceBackend => _local;

    /// <summary>True while a client-mode backend (not the local engine) answers the model routes.</summary>
    public bool UsesRemoteBackend => _backend is not null;

    /// <summary>Requests the local engine is answering right now (the mode switch waits for them before it unloads).</summary>
    public int LocalInFlightRequests => Volatile.Read(ref _localInFlight);

    /// <summary>Points the model routes at <paramref name="backend"/>; null goes back to the local engine. Bumps the revision apps watch.</summary>
    public void SetBackend(IInferenceBackend? backend)
    {
        _backend = backend;
        BumpRevision();
    }

    /// <summary>Changes <see cref="CapabilitiesRevision"/> so apps re-read the capabilities.</summary>
    public void BumpRevision() => Interlocked.Increment(ref _revision);

    private IInferenceBackend _local => _localBackend ??= new LocalBackend(this);

    private Portal.AiHost.Core.Backends.ExternalBackend? _external;
    private Portal.AiHost.Core.Remote.Peers.PeerHostRouter? _peerRouter;

    /// <summary>"Works with": the saved backends of other local apps, or null when this host has none.</summary>
    public Portal.AiHost.Core.Backends.ExternalBackendHub? ExternalBackends => _o.ExternalBackends;

    /// <summary>Paired Portal AI Host peer backends on the LAN, or null when none are configured.</summary>
    public Portal.AiHost.Core.Remote.Peers.PeerHostHub? PeerHosts => _o.PeerHosts;

    private void InitPeerHosts()
    {
        if (_o.PeerHosts is not { } peers)
        {
            return;
        }

        _peerRouter = new Portal.AiHost.Core.Remote.Peers.PeerHostRouter(peers, _o.Time);
        peers.Changed += (_, _) => BumpRevision();
        Pipeline.SetInterceptor(InterceptForPeerAsync);
    }

    private void MapPeerFallbackRoutes()
    {
        if (_o.PeerHosts is null)
        {
            return;
        }

        static Task DisabledAsync(ApiContext _) =>
            throw new ApiException(Portal.AiHost.Contracts.ErrorCodes.FeatureDisabled, "This endpoint is not available on this host.");

        void EnsureRoute(string method, string template, bool rawBody = false)
        {
            if (!Pipeline.HasRoute(method, template))
            {
                Pipeline.Map(method, template, DisabledAsync, rawBody: rawBody);
            }
        }

        EnsureRoute("GET", Portal.AiHost.Contracts.Routes.Voices);
        EnsureRoute("POST", Portal.AiHost.Contracts.Routes.Voices);
        EnsureRoute("PATCH", Portal.AiHost.Contracts.Routes.VoiceById);
        EnsureRoute("DELETE", Portal.AiHost.Contracts.Routes.VoiceById);
        EnsureRoute("POST", Portal.AiHost.Contracts.Routes.SpeechJobs);
        EnsureRoute("GET", Portal.AiHost.Contracts.Routes.SpeechJobById);
        EnsureRoute("GET", Portal.AiHost.Contracts.Routes.SpeechJobAudio);
        EnsureRoute("DELETE", Portal.AiHost.Contracts.Routes.SpeechJobById);
        EnsureRoute("POST", Portal.AiHost.Contracts.Routes.AudioTranscriptions, rawBody: true);
        foreach (var kind in new[] { Portal.AiHost.Contracts.ModelKinds.Image, Portal.AiHost.Contracts.ModelKinds.Video })
        {
            var root = Portal.AiHost.Contracts.Routes.JobsFor(kind)!;
            EnsureRoute("POST", root);
            EnsureRoute("GET", root);
            EnsureRoute("GET", "/host/" + kind + "/models");
            EnsureRoute("GET", root + "/{id}");
            EnsureRoute("DELETE", root + "/{id}");
            EnsureRoute("GET", root + "/{id}/result");
            EnsureRoute("GET", root + "/{id}/preview");
        }

        EnsureRoute("GET", Portal.AiHost.Contracts.Routes.VideoJobs + "/{id}/last-frame");
    }

    private async Task<bool> InterceptForPeerAsync(ApiContext ctx)
    {
        if (_peerRouter is null || UsesRemoteBackend || ctx.Principal is { IsRemote: true })
        {
            return false;
        }

        var path = ctx.Request.Path;
        if (!Portal.AiHost.Core.Remote.Peers.PeerHostRouter.IsPeerForwardable(ctx.Request.Method, path))
        {
            return false;
        }

        var model = PeekModel(ctx.Request.Body.Span);
        if (path is Portal.AiHost.Contracts.Routes.ChatCompletions or Portal.AiHost.Contracts.Routes.Embeddings &&
            !ctx.Request.Headers.ContainsKey(Portal.AiHost.Contracts.HeaderNames.PeerHost) &&
            model is not null &&
            _o.ExternalBackends?.Owns(model) == true)
        {
            return false;
        }

        return await _peerRouter.TryHandleAsync(ctx, model).ConfigureAwait(false);
    }

    private void InitExternalBackends()
    {
        if (_o.ExternalBackends is not { } hub)
        {
            return;
        }

        _external = new Portal.AiHost.Core.Backends.ExternalBackend(hub, new Portal.AiHost.Core.Backends.ExternalBackendOptions
        {
            Scheduler = _o.Scheduler,
            IsAllowed = ExternalAllowed,
            IsContextAllowed = ctx => ExternalAllowed(ctx.Principal, ctx.Request.Caller?.Remote),
            Activity = Activity,
            MaxOutputTokens = _o.MaxOutputTokens,
            MaxBatchInputs = _o.MaxBatchInputs,
            ProgressInterval = _o.ProgressInterval,
        });
        hub.Changed += (_, _) => BumpRevision();
    }

    /// <summary>
    /// The per-app grant for external models: an approved app on this PC that the user allowed, while the main switch
    /// is on and this host serves its own models (not client mode). Tool tokens and paired devices never qualify by default.
    /// </summary>
    internal bool ExternalAllowed(ClientPrincipal? principal) => ExternalAllowed(principal, remote: null);

    /// <summary>
    /// Evaluates external-model access for both local apps and paired devices. A paired device authenticated by P-256
    /// signature in <c>LanServer</c> qualifies ONLY when its explicit per-device <see cref="RemoteDevice.UseExternalModels"/>
    /// grant is on (off by default, read from <c>DeviceStore</c>, never from request headers).
    /// </summary>
    internal bool ExternalAllowed(ClientPrincipal? principal, RemoteDevice? remote)
    {
        if (principal is { Tool: not null } || UsesRemoteBackend || _o.ExternalBackends is not { Enabled: true })
        {
            return false;
        }

        // Paired device authenticated by P-256 signature in LanServer (Caller.Remote comes from DeviceStore, never headers).
        if (remote is not null)
        {
            return remote.UseExternalModels;
        }

        if (principal is null || principal.IsRemote)
        {
            return false;
        }

        return _o.AppControls?.Get(principal.AppId).UseExternalModels == true;
    }

    /// <summary>
    /// Chat and embeddings: a request whose model is <c>&lt;saved backend&gt;/&lt;id&gt;</c> goes to that backend, every
    /// other request is served exactly as before (the host's own model, or the paired PC in client mode). When a remote
    /// LAN backend is offline, falls back to the local engine only if the user enabled "Fall back to this PC"; otherwise
    /// fails fast.
    /// </summary>
    private async Task RouteModelAsync(InferenceRoute route, ApiContext ctx)
    {
        if (_external is not null && !UsesRemoteBackend && PeekModel(ctx.Request.Body.Span) is { } model &&
            _o.ExternalBackends!.Owns(model) && !_active.Values.Any(m => m.ModelId == model))
        {
            try
            {
                await _external.HandleAsync(route, ctx).ConfigureAwait(false);
                return;
            }
            catch (ApiException ex) when (
                ex.Code == Portal.AiHost.Contracts.ErrorCodes.BackendUnavailable &&
                !ctx.ResponseStarted &&
                _o.ExternalBackends.FallbackToLocal &&
                _o.ExternalBackends.IsRemoteModel(model))
            {
                // User opted into "Fall back to this PC": run on the local engine instead of failing.
            }
        }

        await Backend.HandleAsync(route, ctx).ConfigureAwait(false);
    }

    /// <summary>The top-level "model" string of a JSON body, or null (the normal path then reports any error).</summary>
    internal static string? PeekModel(ReadOnlySpan<byte> body)
    {
        try
        {
            var reader = new System.Text.Json.Utf8JsonReader(body, new System.Text.Json.JsonReaderOptions { MaxDepth = 64 });
            if (!reader.Read() || reader.TokenType != System.Text.Json.JsonTokenType.StartObject)
            {
                return null;
            }

            while (reader.Read())
            {
                if (reader.TokenType == System.Text.Json.JsonTokenType.EndObject)
                {
                    return null;
                }

                if (reader.TokenType != System.Text.Json.JsonTokenType.PropertyName)
                {
                    return null;
                }

                var isModel = reader.ValueTextEquals("model"u8);
                if (!reader.Read())
                {
                    return null;
                }

                if (isModel)
                {
                    return reader.TokenType == System.Text.Json.JsonTokenType.String ? reader.GetString() : null;
                }

                reader.Skip();
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }

        return null;
    }

    /// <summary>GET /host/capabilities on this machine: the host's own model, plus the external models this app may use.</summary>
    private async Task CapabilitiesEndpointAsync(ApiContext ctx)
    {
        var caps = BuildCapabilities(ctx.Request.Caller?.Remote?.Id);
        if (_o.ExternalBackends is { } hub && ExternalAllowed(ctx.Principal, ctx.Request.Caller?.Remote))
        {
            await hub.EnsureFreshAsync(ctx.Aborted).ConfigureAwait(false);
            var external = hub.ListForApps();
            if (external.Count > 0)
            {
                caps.Chat.ExternalModels = [.. external];
            }
        }

        if (_o.PeerHosts is { } peers && ctx.Principal is not { IsRemote: true } && !UsesRemoteBackend)
        {
            var peerModels = peers.ListForApps();
            if (peerModels.Count > 0)
            {
                caps.Chat.ExternalModels = caps.Chat.ExternalModels is { Count: > 0 } existing
                    ? [.. existing, .. peerModels]
                    : [.. peerModels];
            }

            if (peers.ActiveCapabilities() is { } peerCaps)
            {
                if (peerCaps.Generation is { } pg && (caps.Generation is null || (!caps.Generation.Image && !caps.Generation.Video)))
                {
                    caps.Generation = pg;
                    if (pg.Image && !caps.Endpoints.Contains(Portal.AiHost.Contracts.EndpointNames.ImageJobs))
                    {
                        caps.Endpoints.Add(Portal.AiHost.Contracts.EndpointNames.ImageJobs);
                    }

                    if (pg.Video && !caps.Endpoints.Contains(Portal.AiHost.Contracts.EndpointNames.VideoJobs))
                    {
                        caps.Endpoints.Add(Portal.AiHost.Contracts.EndpointNames.VideoJobs);
                    }
                }

                if (peerCaps.Voice is { Speech: true } pv && (caps.Voice is null || !caps.Voice.Speech))
                {
                    caps.Voice = pv;
                    if (!caps.Endpoints.Contains(Portal.AiHost.Contracts.EndpointNames.Voices))
                    {
                        caps.Endpoints.Add(Portal.AiHost.Contracts.EndpointNames.Voices);
                    }

                    if (!caps.Endpoints.Contains(Portal.AiHost.Contracts.EndpointNames.Speech))
                    {
                        caps.Endpoints.Add(Portal.AiHost.Contracts.EndpointNames.Speech);
                    }
                }
            }
        }

        await ctx.WriteJsonAsync(200, caps, Portal.AiHost.Contracts.AiHostJsonContext.Default.HostCapabilities).ConfigureAwait(false);
    }

    private IInferenceBackend? _localBackend;

    private sealed class LocalBackend(AiHostRuntime runtime) : IInferenceBackend
    {
        public async Task HandleAsync(InferenceRoute route, ApiContext context)
        {
            Interlocked.Increment(ref runtime._localInFlight);
            try
            {
                await (route switch
                {
                    InferenceRoute.Capabilities => runtime.CapabilitiesEndpointAsync(context),
                    InferenceRoute.Models => runtime.ListModelsAsync(context),
                    InferenceRoute.Performance => runtime.PerformanceEndpointAsync(context),
                    InferenceRoute.Health => runtime.HealthEndpointAsync(context),
                    InferenceRoute.EaseOffSet => runtime.EaseOffSetAsync(context),
                    InferenceRoute.EaseOffClear => runtime.EaseOffClearAsync(context),
                    InferenceRoute.Warmup => runtime.WarmupAsync(context),
                    InferenceRoute.Tokenize => runtime.TokenizeAsync(context),
                    InferenceRoute.ChatCompletions => runtime.ChatAsync(context),
                    InferenceRoute.Embeddings => runtime.EmbeddingsAsync(context),
                    InferenceRoute.Rerank => runtime.RerankAsync(context),
                    _ => throw new ArgumentOutOfRangeException(nameof(route)),
                }).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref runtime._localInFlight);
            }
        }
    }
}
