using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Runtime;

public sealed partial class AiHostRuntime
{
    private volatile IInferenceBackend? _backend;
    private int _localInFlight;

    /// <summary>The backend behind the model routes: this machine's engine unless client mode swapped it.</summary>
    public IInferenceBackend Backend => _backend ?? _local;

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

    /// <summary>"Works with": the saved backends of other local apps, or null when this host has none.</summary>
    public Portal.AiHost.Core.Backends.ExternalBackendHub? ExternalBackends => _o.ExternalBackends;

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
            Activity = Activity,
            MaxOutputTokens = _o.MaxOutputTokens,
            MaxBatchInputs = _o.MaxBatchInputs,
            ProgressInterval = _o.ProgressInterval,
        });
        hub.Changed += (_, _) => BumpRevision();
    }

    /// <summary>
    /// The per-app grant for external models: an approved app on this PC that the user allowed, while the main switch
    /// is on and this host serves its own models (not client mode). Tool tokens and paired devices never qualify.
    /// </summary>
    internal bool ExternalAllowed(ClientPrincipal? principal) =>
        principal is { Tool: null, IsRemote: false } && !UsesRemoteBackend && _o.ExternalBackends is { Enabled: true } &&
        _o.AppControls?.Get(principal.AppId).UseExternalModels == true;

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
        if (_o.ExternalBackends is { } hub && ExternalAllowed(ctx.Principal))
        {
            await hub.EnsureFreshAsync(ctx.Aborted).ConfigureAwait(false);
            var external = hub.ListForApps();
            if (external.Count > 0)
            {
                caps.Chat.ExternalModels = [.. external];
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
