using System.Globalization;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;

namespace Portal.AiHost.Core.Api;

public sealed class ApiPipelineOptions
{
    public int MaxRequestBytes { get; init; } = ApiLimits.MaxRequestBytes;

    /// <summary>Body limit of POST /v1/chat/completions, which may carry base64 pictures.</summary>
    public int MaxChatRequestBytes { get; init; } = ApiLimits.MaxChatRequestBytes;

    /// <summary>Longest wait_ms accepted on GET /host/auth/requests/{id}.</summary>
    public int MaxAuthWaitMs { get; init; } = 60_000;

    public int EngineRestartRetryAfterMs { get; init; } = 2000;

    /// <summary>When true, loopback requests with null Caller are also refused (fail closed).</summary>
    public bool RequireSameUserOnLoopback { get; init; }
}

/// <summary>
/// Transport-independent request pipeline (architecture section 3, "transport seam"). A transport adapter
/// (Kestrel today, LAN TLS and the relay later) hands in a parsed <see cref="ApiRequest"/> and an
/// <see cref="IResponseSink"/>. The pipeline applies, in order: request id and client request id, the Origin
/// refusal, the body size limit, routing, the JSON content type rule, bearer authentication, the X-Portal-*
/// headers, and then the route handler. Every failure leaves as the api-v1 error envelope from
/// <see cref="ErrorCatalog"/>; after a stream has started it is sent as one in-stream error event.
/// The auth routes (/host/auth/*) are built in; model routes are mapped by the host.
/// </summary>
public sealed class ApiPipeline
{
    private readonly IClientRegistry _registry;
    private readonly ApiPipelineOptions _options;
    private readonly TimeProvider _time;
    private readonly List<Route> _routes = new();
    private readonly ToolRequestLimiter _toolLimiter;
    private Func<ApiContext, Task<bool>>? _interceptor;

    /// <summary>Cancelled when the host quits: cancels long polls, and cancellations then answer host_stopping.</summary>
    public CancellationToken HostStopping { get; set; }

    public ApiPipeline(IClientRegistry registry, ApiPipelineOptions? options = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _options = options ?? new ApiPipelineOptions();
        _time = time ?? TimeProvider.System;
        _toolLimiter = new ToolRequestLimiter(_time);

        Map("POST", Routes.AuthRequests, CreateAccessRequestAsync, requiresAuth: false);
        Map("GET", Routes.AuthRequests + "/{id}", PollAccessRequestAsync, requiresAuth: false);
        Map("DELETE", Routes.AuthToken, RevokeOwnTokenAsync);
        MapDisabled("POST", Routes.AudioTranscriptions);
    }

    /// <summary>
    /// Adds a route. A template segment "{name}" matches one segment of [A-Za-z0-9_-], at most 64 characters.
    /// Routes need a valid token unless <paramref name="requiresAuth"/> is false.
    /// </summary>
    public void Map(string method, string template, ApiHandler handler, bool requiresAuth = true, bool rawBody = false)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _routes.RemoveAll(r => r.Method == method && r.Template == template);
        _routes.Add(new Route(method, template, template.Split('/'), handler, requiresAuth, Disabled: false, RawBody: rawBody));
    }

    /// <summary>True when a non-disabled route is registered for <paramref name="method"/> and <paramref name="template"/>.</summary>
    public bool HasRoute(string method, string template) =>
        _routes.Any(r => !r.Disabled && r.Method == method && r.Template == template);

    /// <summary>Every route mapped now (method and template), switched-off ones included. For the route table tests.</summary>
    public IReadOnlyList<(string Method, string Template)> RouteTemplates => [.. _routes.Select(r => (r.Method, r.Template))];

    /// <summary>Installs an optional pre-handler interceptor invoked after auth for matched routes.</summary>
    public void SetInterceptor(Func<ApiContext, Task<bool>> interceptor) => _interceptor = interceptor;

    /// <summary>A route that exists in the API but is switched off here (404 feature_disabled).</summary>
    public void MapDisabled(string method, string template)
    {
        _routes.RemoveAll(r => r.Method == method && r.Template == template);
        _routes.Add(new Route(method, template, template.Split('/'), static _ => Task.CompletedTask,
            RequiresAuth: false, Disabled: true, RawBody: false));
    }

    /// <summary>Maps the authenticated, titles-only read-only host events feed at <c>GET /v1/events/feed</c>.</summary>
    public void MapEventsFeed(Services.UnattendedBatchScheduler scheduler)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        Map("GET", "/v1/events/feed", async ctx =>
        {
            var items = scheduler.GetReadOnlyFeed(50);
            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteBoolean("paused_for_gpu", scheduler.IsPausedForInteractiveGpu);
                writer.WritePropertyName("events");
                writer.WriteStartArray();
                foreach (var e in items)
                {
                    writer.WriteStartObject();
                    writer.WriteString("job_id", e.JobId);
                    writer.WriteString("title", e.Title);
                    writer.WriteString("status", e.Status);
                    writer.WriteString("timestamp", e.Timestamp);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            await ctx.WriteBytesAsync(200, "application/json; charset=utf-8", ms.ToArray()).ConfigureAwait(false);
        }, requiresAuth: true);
    }

    public async Task HandleAsync(ApiRequest request, IResponseSink sink)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        var tracking = new TrackingSink(sink);
        var context = new ApiContext(request, tracking, TokenFormat.NewId("req_", 12), _time);
        context.ResponseHeaders[HeaderNames.RequestId] = context.RequestId;

        try
        {
            await RunAsync(context, request).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (sink.ClientAborted.IsCancellationRequested)
        {
            // The client went away: nothing to write.
        }
        catch (Exception ex)
        {
            await WriteErrorAsync(context, tracking, ToApiException(ex)).ConfigureAwait(false);
        }
    }

    private async Task RunAsync(ApiContext context, ApiRequest request)
    {
        // Echo a valid client request id; refuse a malformed one.
        if (request.Headers.TryGetValue(HeaderNames.ClientRequestId, out var clientId))
        {
            if (!RequestValidator.IsValidClientRequestId(clientId))
            {
                throw new ApiException(ErrorCodes.InvalidRequest,
                    "X-Portal-Client-Request-Id must be 1-64 characters of [A-Za-z0-9._-].",
                    HeaderNames.ClientRequestId);
            }

            context.ResponseHeaders[HeaderNames.ClientRequestId] = clientId;
        }

        // Browsers always send Origin on cross-site requests; no legitimate client does.
        if (request.Headers.ContainsKey("Origin"))
        {
            throw new ApiException(ErrorCodes.ForbiddenOrigin, "Browser requests are not accepted.");
        }

        // Loopback callers must run as the same Windows user on every route (including /host/ping and authenticated
        // routes). Remote paired devices carry Caller.Remote and authenticate with P-256 device signatures instead.
        if (request.Caller is { Remote: null, SameUser: false }
            || (_options.RequireSameUserOnLoopback && request.Caller is null))
        {
            throw new ApiException(ErrorCodes.AccessDenied,
                "The calling process could not be identified as running for the current Windows user.");
        }

        var bodyLimit = ApiLimits.BodyLimitFor(request.Method, request.Path, _options.MaxRequestBytes, _options.MaxChatRequestBytes);
        if (request.Body.Length > bodyLimit)
        {
            throw new ApiException(ErrorCodes.RequestTooLarge,
                $"The request body is larger than {bodyLimit} bytes.");
        }

        var (route, values) = Match(request.Method, request.Path);
        if (route is null)
        {
            throw new ApiException(ErrorCodes.NotFound, "Unknown route.");
        }

        if (route.Disabled)
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "This endpoint is not available on this host.");
        }

        context.RouteValues = values;

        if (request.Method is "POST" or "PUT" or "PATCH" && !route.RawBody)
        {
            request.Headers.TryGetValue("Content-Type", out var contentType);
            if (!RequestValidator.IsJsonContentType(contentType))
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "Content-Type must be application/json.",
                    "Content-Type");
            }
        }

        if (route.RequiresAuth)
        {
            context.Principal = await AuthenticateAsync(request, context.Aborted).ConfigureAwait(false);
        }

        // Tool tokens: only the scopes the user granted, within the token's rate and concurrency limits.
        IDisposable? toolLease = null;
        if (context.Principal?.Tool is { } grant)
        {
            if (!ToolRouteScopes.Allows(grant, request.Method, request.Path))
            {
                throw new ApiException(ErrorCodes.ToolScopeDenied, "This tool token does not allow this endpoint.");
            }

            toolLease = _toolLimiter.Enter(context.Principal.TokenId, grant);
        }

        try
        {
            context.Options = RequestValidator.ParseOptions(request.Headers, _time.GetUtcNow());
            if (_interceptor is not null && await _interceptor(context).ConfigureAwait(false))
            {
                if (!context.ResponseStarted)
                {
                    throw new InvalidOperationException("The handler wrote no response.");
                }

                return;
            }

            await route.Handler(context).ConfigureAwait(false);

            if (!context.ResponseStarted)
            {
                throw new InvalidOperationException("The handler wrote no response.");
            }
        }
        finally
        {
            toolLease?.Dispose();
        }
    }

    private async Task<ClientPrincipal> AuthenticateAsync(ApiRequest request, CancellationToken ct)
    {
        if (!request.Headers.TryGetValue(HeaderNames.Authorization, out var auth) ||
            !auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            auth.Length <= "Bearer ".Length)
        {
            throw new ApiException(ErrorCodes.AuthRequired, "Authorization: Bearer <token> is required.");
        }

        var result = await _registry.ValidateAsync(auth, ct).ConfigureAwait(false);
        if (result.Principal is null)
        {
            throw result.ErrorCode switch
            {
                ErrorCodes.TokenRevoked => new ApiException(ErrorCodes.TokenRevoked,
                    "Access to Portal AI Host was removed for this app."),
                ErrorCodes.TokenExpired => new ApiException(ErrorCodes.TokenExpired,
                    "This tool token has expired. Create a new one in Portal AI Host."),
                ErrorCodes.ToolAccessOff => new ApiException(ErrorCodes.ToolAccessOff,
                    "Tool access is switched off in Portal AI Host."),
                _ => new ApiException(ErrorCodes.TokenInvalid, "The token is not known to this host."),
            };
        }

        // A token belongs to one device: a LAN device cannot use a token issued on this PC or to another device,
        // and a loopback caller cannot use a token issued to a device.
        var deviceId = DeviceIdOf(request);
        if (result.Principal.DeviceId != deviceId)
        {
            throw new ApiException(ErrorCodes.TokenInvalid, "The token is not known to this host.");
        }

        return request.Caller?.Remote is null
            ? result.Principal
            : result.Principal with { Transport = Transport.Lan };
    }

    /// <summary>"local" for a request from this PC, else the id of the paired device that signed it.</summary>
    private static string DeviceIdOf(ApiRequest request) => request.Caller?.Remote?.Id ?? ClientPrincipal.LocalDevice;

    private (Route? Route, IReadOnlyDictionary<string, string> Values) Match(string method, string path)
    {
        var segments = path.Split('/');
        foreach (var route in _routes)
        {
            if (!string.Equals(route.Method, method, StringComparison.Ordinal) ||
                route.Segments.Length != segments.Length)
            {
                continue;
            }

            Dictionary<string, string>? values = null;
            var ok = true;
            for (var i = 0; i < segments.Length && ok; i++)
            {
                var t = route.Segments[i];
                if (t.Length > 2 && t[0] == '{' && t[^1] == '}')
                {
                    ok = RequestValidator.IsRouteValue(segments[i]);
                    if (ok)
                    {
                        (values ??= new(StringComparer.Ordinal))[t[1..^1]] = segments[i];
                    }
                }
                else
                {
                    ok = string.Equals(t, segments[i], StringComparison.Ordinal);
                }
            }

            if (ok)
            {
                return (route, values ?? new Dictionary<string, string>(StringComparer.Ordinal));
            }
        }

        return (null, new Dictionary<string, string>());
    }

    // ---- built-in auth routes --------------------------------------------------------------------

    private async Task CreateAccessRequestAsync(ApiContext context)
    {
        var caller = RequireCaller(context);
        var body = context.ReadJson(AiHostJsonContext.Default.AuthRequestCreate);
        var info = await _registry.CreateRequestAsync(body, caller, DeviceIdOf(context.Request), context.Aborted)
            .ConfigureAwait(false);
        await context.WriteJsonAsync(202, new AuthRequestCreated
        {
            RequestId = info.RequestId,
            Status = AuthStatuses.Pending,
            ExpiresAt = info.ExpiresAt,
            PollWaitMs = ApiLimits.AuthWaitMsDefault,
        }, AiHostJsonContext.Default.AuthRequestCreated).ConfigureAwait(false);
    }

    private async Task PollAccessRequestAsync(ApiContext context)
    {
        var caller = RequireCaller(context);
        var id = context.RouteValues["id"];
        var waitMs = 0;
        if (context.Request.Query.TryGetValue("wait_ms", out var waitText) &&
            (!int.TryParse(waitText, NumberStyles.None, CultureInfo.InvariantCulture, out waitMs) ||
             waitMs > _options.MaxAuthWaitMs))
        {
            throw new ApiException(ErrorCodes.InvalidRequest,
                $"wait_ms must be a whole number from 0 to {_options.MaxAuthWaitMs}.", "wait_ms");
        }

        // Only the process that made the request (same package, or same exe) may collect its token.
        if (_registry is ICallerBoundRequests bound && !bound.IsSameCaller(id, caller))
        {
            throw new ApiException(ErrorCodes.NotFound, "Unknown or expired access request.");
        }

        using var poll = CancellationTokenSource.CreateLinkedTokenSource(context.Aborted, HostStopping);
        var result = await _registry.WaitForRequestAsync(id, TimeSpan.FromMilliseconds(waitMs), poll.Token)
            .ConfigureAwait(false) ?? throw new ApiException(ErrorCodes.NotFound, "Unknown or expired access request.");

        await context.WriteJsonAsync(200, new AuthRequestStatus
        {
            Status = result.Status,
            Token = result.Token,
            TokenId = result.TokenId,
            AppId = result.AppId,
        }, AiHostJsonContext.Default.AuthRequestStatus).ConfigureAwait(false);
    }

    private async Task RevokeOwnTokenAsync(ApiContext context)
    {
        if (context.Principal!.Tool is not null)
        {
            // There is no HTTP route that mints or revokes tool tokens: the user does both in the host.
            throw new ApiException(ErrorCodes.ToolScopeDenied, "Tool tokens are revoked by the user in Portal AI Host.");
        }

        await _registry.RevokeAsync(context.Principal!.TokenId, context.Aborted).ConfigureAwait(false);
        await context.WriteEmptyAsync(204).ConfigureAwait(false);
    }

    /// <summary>Fail closed: without a resolved, same-user caller there is no access request.</summary>
    private static CallerIdentity RequireCaller(ApiContext context)
    {
        var caller = context.Request.Caller;
        if (caller is null || !caller.SameUser)
        {
            throw new ApiException(ErrorCodes.AccessDenied,
                "The calling process could not be identified as running for the current Windows user.");
        }

        return caller;
    }

    // ---- errors ------------------------------------------------------------------------------------

    private ApiException ToApiException(Exception ex) => ex switch
    {
        ApiException api => api,
        OperationCanceledException when HostStopping.IsCancellationRequested =>
            new ApiException(ErrorCodes.HostStopping, "Portal AI Host is quitting."),
        EngineCrashedException => new ApiException(ErrorCodes.EngineRestarting,
            "The engine stopped and is restarting. Try again shortly.",
            retryAfterMs: _options.EngineRestartRetryAfterMs),
        EngineException engine when ErrorCatalog.TryGet(engine.ErrorCode, out _) =>
            new ApiException(engine.ErrorCode, PublicMessage(engine.ErrorCode)),
        EngineException => new ApiException(ErrorCodes.EngineError, PublicMessage(ErrorCodes.EngineError)),

        // Never echo exception text: it could carry request content or paths.
        _ => new ApiException(ErrorCodes.InternalError, PublicMessage(ErrorCodes.InternalError)),
    };

    private static string PublicMessage(string code) => code switch
    {
        ErrorCodes.EngineError => "The engine failed to answer.",
        ErrorCodes.InternalError => "Unexpected host error.",
        ErrorCodes.InsufficientMemory => "The model cannot load in the memory available now.",
        ErrorCodes.NoModel => "No model of the needed kind is installed.",
        ErrorCodes.ModelLoading => "The model is loading. Try again shortly.",
        ErrorCodes.ContextLengthExceeded => "The input is longer than the model's context.",
        ErrorCodes.DeadlineExceeded => "The request deadline passed.",
        _ => "The request failed.",
    };

    private static async Task WriteErrorAsync(ApiContext context, TrackingSink sink, ApiException error)
    {
        var envelope = ErrorCatalog.Create(error.Code, error.Message, error.Param, error.RetryAfterMs, error.Details);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, AiHostJsonContext.Default.ApiError);
        var ct = sink.ClientAborted;
        try
        {
            if (sink.Started)
            {
                if (sink.Streaming && !sink.Completed)
                {
                    // In-stream error: one data event, then close without [DONE].
                    await sink.WriteSseDataAsync(bytes, ct).ConfigureAwait(false);
                }

                await sink.CompleteAsync(ct).ConfigureAwait(false);
                return;
            }

            var headers = new Dictionary<string, string>(context.ResponseHeaders, StringComparer.OrdinalIgnoreCase);
            if (error.RetryAfterMs is { } ms && ErrorCatalog.Get(error.Code).Retryable)
            {
                headers[HeaderNames.RetryAfter] =
                    ((ms + 999) / 1000).ToString(CultureInfo.InvariantCulture);
            }

            await sink.StartAsync(ErrorCatalog.Get(error.Code).HttpStatus, "application/json; charset=utf-8",
                headers, ct).ConfigureAwait(false);
            await sink.WriteAsync(bytes, ct).ConfigureAwait(false);
            await sink.CompleteAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private sealed record Route(
        string Method, string Template, string[] Segments, ApiHandler Handler, bool RequiresAuth, bool Disabled, bool RawBody);
}
