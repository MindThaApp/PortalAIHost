using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Auth;

/// <summary>Tool tokens (docs/design/tool-tokens.md): registry rules and pipeline limits.</summary>
public sealed class ToolTokenTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ManualTimeProvider _time = new();
    private readonly CancellationToken _ct = CancellationToken.None;
    private readonly List<ClientRegistry> _registries = new();

    public void Dispose()
    {
        _registries.ForEach(r => r.Dispose());
        _dir.Dispose();
    }

    private ClientRegistry NewRegistry()
    {
        var r = new ClientRegistry(new ClientRegistryOptions { DataDirectory = _dir.Path }, new FakeKeyProtector(), _time);
        _registries.Add(r);
        return r;
    }

    private static ToolTokenCreate Spec(int rpm = 30, int concurrent = 1, int? days = 30, params string[] scopes) => new()
    {
        Name = "My script",
        Scopes = scopes.Length == 0 ? [ToolScopes.Chat] : scopes.ToList(),
        RequestsPerMinute = rpm,
        MaxConcurrent = concurrent,
        ExpiresInDays = days,
    };

    private async Task<(ClientRegistry Registry, ToolTokenCreated Created)> EnabledWithTokenAsync(ToolTokenCreate? spec = null)
    {
        var registry = NewRegistry();
        await registry.SetToolAccessAsync(true, _ct);
        return (registry, await registry.CreateToolTokenAsync(spec ?? Spec(), _ct));
    }

    // ---- registry ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Tool_access_is_off_by_default_and_no_token_can_be_made()
    {
        var registry = NewRegistry();
        Assert.False(registry.ToolAccessEnabled);
        Assert.False(registry.ListToolTokens().Enabled);
        var ex = await Assert.ThrowsAsync<ApiException>(() => registry.CreateToolTokenAsync(Spec(), _ct));
        Assert.Equal(ErrorCodes.FeatureDisabled, ex.Code);
        Assert.Empty(registry.ListToolTokens().Tokens);
    }

    [Fact]
    public async Task A_created_token_carries_the_approved_limits_and_a_tool_app_id()
    {
        var (registry, created) = await EnabledWithTokenAsync(Spec(rpm: 12, concurrent: 2, days: 7, ToolScopes.Chat, ToolScopes.Embeddings));
        Assert.True(TokenFormat.IsWellFormed(created.Token));

        var validation = await registry.ValidateAsync("Bearer " + created.Token, _ct);
        Assert.True(validation.IsValid);
        var principal = validation.Principal!;
        Assert.Equal("tool:" + created.Summary.TokenId, principal.AppId);
        Assert.Equal(ClientPrincipal.LocalDevice, principal.DeviceId);
        Assert.NotNull(principal.Tool);
        Assert.Equal(12, principal.Tool!.RequestsPerMinute);
        Assert.Equal(2, principal.Tool.MaxConcurrent);
        Assert.Equal(new[] { ToolScopes.Chat, ToolScopes.Embeddings }, principal.Tool.Scopes);
        Assert.Equal(_time.GetUtcNow().AddDays(7), principal.Tool.ExpiresAt);

        // Tool tokens are not apps: the Apps list and app revocation do not see them.
        Assert.Empty(await registry.ListAsync(_ct));
    }

    [Fact]
    public async Task Tokens_and_the_switch_survive_a_restart_and_the_token_text_is_never_stored()
    {
        var (_, created) = await EnabledWithTokenAsync();
        var file = await File.ReadAllTextAsync(Path.Combine(_dir.Path, ClientRegistry.FileName));
        Assert.DoesNotContain(created.Token, file, StringComparison.Ordinal);
        Assert.DoesNotContain(created.Token[ApiInfo.TokenPrefix.Length..], file, StringComparison.Ordinal);

        var restarted = NewRegistry();
        Assert.True(restarted.ToolAccessEnabled);
        Assert.Single(restarted.ListToolTokens().Tokens);
        var validation = await restarted.ValidateAsync(created.Token, _ct);
        Assert.True(validation.IsValid);
        Assert.Equal(30, validation.Principal!.Tool!.RequestsPerMinute);
    }

    [Fact]
    public async Task A_revoked_token_is_refused_at_once_and_stays_listed()
    {
        var (registry, created) = await EnabledWithTokenAsync();
        Assert.True((await registry.ValidateAsync(created.Token, _ct)).IsValid);

        await registry.RevokeToolTokenAsync(created.Summary.TokenId, _ct);

        Assert.Equal(ErrorCodes.TokenRevoked, (await registry.ValidateAsync(created.Token, _ct)).ErrorCode);
        Assert.True(registry.ListToolTokens().Tokens.Single().Revoked);
        Assert.Equal(ErrorCodes.TokenRevoked, (await NewRegistry().ValidateAsync(created.Token, _ct)).ErrorCode);
    }

    [Fact]
    public async Task Switching_tool_access_off_refuses_tokens_but_keeps_them()
    {
        var (registry, created) = await EnabledWithTokenAsync();
        await registry.SetToolAccessAsync(false, _ct);
        Assert.Equal(ErrorCodes.ToolAccessOff, (await registry.ValidateAsync(created.Token, _ct)).ErrorCode);

        await registry.SetToolAccessAsync(true, _ct);
        Assert.True((await registry.ValidateAsync(created.Token, _ct)).IsValid);
    }

    [Fact]
    public async Task An_expired_token_is_refused_and_a_never_expiring_one_is_not()
    {
        var (registry, created) = await EnabledWithTokenAsync(Spec(days: 1));
        var forever = await registry.CreateToolTokenAsync(Spec(days: null), _ct);
        Assert.Null(forever.Summary.ExpiresAt);

        _time.Advance(TimeSpan.FromDays(1));

        Assert.Equal(ErrorCodes.TokenExpired, (await registry.ValidateAsync(created.Token, _ct)).ErrorCode);
        Assert.True(registry.ListToolTokens().Tokens.Single(t => t.TokenId == created.Summary.TokenId).Expired);
        Assert.True((await registry.ValidateAsync(forever.Token, _ct)).IsValid);
    }

    [Theory]
    [InlineData("", 30, 1, 30, "chat", "name")]
    [InlineData("Tool", 0, 1, 30, "chat", "requests_per_minute")]
    [InlineData("Tool", 601, 1, 30, "chat", "requests_per_minute")]
    [InlineData("Tool", 30, 0, 30, "chat", "max_concurrent")]
    [InlineData("Tool", 30, 9, 30, "chat", "max_concurrent")]
    [InlineData("Tool", 30, 1, 0, "chat", "expires_in_days")]
    [InlineData("Tool", 30, 1, 366, "chat", "expires_in_days")]
    [InlineData("Tool", 30, 1, 30, "faces", "scopes")]
    [InlineData("Tool", 30, 1, 30, "", "scopes")]
    [InlineData("Bad‮name", 30, 1, 30, "chat", "name")]
    public async Task Out_of_range_limits_are_refused(string name, int rpm, int concurrent, int days, string scope, string param)
    {
        var registry = NewRegistry();
        await registry.SetToolAccessAsync(true, _ct);
        var spec = new ToolTokenCreate
        {
            Name = name, RequestsPerMinute = rpm, MaxConcurrent = concurrent, ExpiresInDays = days,
            Scopes = scope.Length == 0 ? [] : [scope],
        };
        var ex = await Assert.ThrowsAsync<ApiException>(() => registry.CreateToolTokenAsync(spec, _ct));
        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
        Assert.Equal(param, ex.Param);
        Assert.Empty(registry.ListToolTokens().Tokens);
    }

    [Fact]
    public async Task At_most_sixteen_tokens_are_active_at_once()
    {
        var (registry, first) = await EnabledWithTokenAsync();
        for (var i = 1; i < ToolTokenLimits.MaxActiveTokens; i++)
        {
            await registry.CreateToolTokenAsync(Spec(), _ct);
        }

        var ex = await Assert.ThrowsAsync<ApiException>(() => registry.CreateToolTokenAsync(Spec(), _ct));
        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);

        await registry.RevokeToolTokenAsync(first.Summary.TokenId, _ct);
        await registry.CreateToolTokenAsync(Spec(), _ct);
    }

    [Fact]
    public async Task Tool_tokens_cannot_be_rotated_or_revoked_through_the_app_routes()
    {
        var (registry, created) = await EnabledWithTokenAsync();
        var rotate = await Assert.ThrowsAsync<ApiException>(() => registry.RotateAsync(created.Token, _ct));
        Assert.Equal(ErrorCodes.InvalidRequest, rotate.Code);
        var revoke = await Assert.ThrowsAsync<ApiException>(() => registry.RevokeAsync(created.Summary.TokenId, _ct));
        Assert.Equal(ErrorCodes.NotFound, revoke.Code);
        Assert.True((await registry.ValidateAsync(created.Token, _ct)).IsValid);
    }

    [Fact]
    public void The_created_answer_never_prints_the_token()
    {
        var created = new ToolTokenCreated { Token = "pah_secret", Summary = new ToolTokenSummary { TokenId = "tk_1" } };
        Assert.DoesNotContain("pah_secret", created.ToString(), StringComparison.Ordinal);
    }

    // ---- pipeline ---------------------------------------------------------------------------------------------------

    private sealed class Gate
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static ApiPipeline Pipeline(ClientRegistry registry, ManualTimeProvider time, Gate? gate = null)
    {
        var pipeline = new ApiPipeline(registry, new ApiPipelineOptions(), time);
        pipeline.Map("POST", Routes.ChatCompletions, async ctx =>
        {
            if (gate is not null)
            {
                gate.Entered.TrySetResult();
                await gate.Release.Task;
            }

            await ctx.WriteJsonAsync(200, "ok", AiHostJsonContext.Default.String);
        });
        pipeline.Map("POST", Routes.Embeddings, ctx => ctx.WriteJsonAsync(200, "ok", AiHostJsonContext.Default.String));
        pipeline.Map("GET", Routes.Status, ctx => ctx.WriteJsonAsync(200, "ok", AiHostJsonContext.Default.String));
        pipeline.Map("POST", Routes.EaseOff, ctx => ctx.WriteJsonAsync(200, "ok", AiHostJsonContext.Default.String));
        pipeline.Map("POST", Routes.FacesAnalyse, ctx => ctx.WriteJsonAsync(200, "ok", AiHostJsonContext.Default.String));
        pipeline.Map("POST", Routes.FacesEmbed, ctx => ctx.WriteJsonAsync(200, "ok", AiHostJsonContext.Default.String));
        pipeline.Map("POST", Routes.VisionCaption, ctx => ctx.WriteJsonAsync(200, "ok", AiHostJsonContext.Default.String));
        pipeline.Map("POST", Routes.VisionOcr, ctx => ctx.WriteJsonAsync(200, "ok", AiHostJsonContext.Default.String));
        return pipeline;
    }

    private static ApiRequest Req(string method, string path, string token) => new()
    {
        Method = method,
        Path = path,
        Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = "Bearer " + token,
            ["Content-Type"] = "application/json",
        },
        Body = method == "POST" ? Encoding.UTF8.GetBytes("{}") : ReadOnlyMemory<byte>.Empty,
        Caller = Callers.Packaged(),
    };

    private static async Task<RecordingSink> SendAsync(ApiPipeline pipeline, ApiRequest request)
    {
        var sink = new RecordingSink();
        await pipeline.HandleAsync(request, sink);
        return sink;
    }

    private static string Code(RecordingSink sink) =>
        JsonDocument.Parse(sink.BodyText).RootElement.GetProperty("error").GetProperty("code").GetString()!;

    private static string Reason(RecordingSink sink) =>
        JsonDocument.Parse(sink.BodyText).RootElement.GetProperty("error").GetProperty("details").GetProperty("reason").GetString()!;

    [Fact]
    public async Task Routes_outside_the_granted_scopes_are_refused()
    {
        var (registry, created) = await EnabledWithTokenAsync();
        var pipeline = Pipeline(registry, _time);

        Assert.Equal(200, (await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token))).Status);
        Assert.Equal(200, (await SendAsync(pipeline, Req("GET", Routes.Status, created.Token))).Status);
        foreach (var (method, path) in new[]
                 {
                     ("POST", Routes.Embeddings), ("POST", Routes.EaseOff), ("POST", Routes.FacesAnalyse), ("POST", Routes.FacesEmbed),
                     ("POST", Routes.VisionCaption), ("POST", Routes.VisionOcr),
                     ("DELETE", Routes.AuthToken),
                 })
        {
            var sink = await SendAsync(pipeline, Req(method, path, created.Token));
            Assert.Equal(403, sink.Status);
            Assert.Equal(ErrorCodes.ToolScopeDenied, Code(sink));
        }

        // DELETE /host/auth/token did not revoke the tool token.
        Assert.True((await registry.ValidateAsync(created.Token, _ct)).IsValid);
    }

    [Fact]
    public async Task Requests_per_minute_are_limited_with_a_retry_time()
    {
        var (registry, created) = await EnabledWithTokenAsync(Spec(rpm: 2));
        var pipeline = Pipeline(registry, _time);

        Assert.Equal(200, (await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token))).Status);
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(200, (await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token))).Status);

        var refused = await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token));
        Assert.Equal(429, refused.Status);
        Assert.Equal(ErrorCodes.ToolLimitReached, Code(refused));
        Assert.Equal("per_minute", Reason(refused));
        Assert.Equal("50", refused.Headers[HeaderNames.RetryAfter]);

        _time.Advance(TimeSpan.FromSeconds(50));
        Assert.Equal(200, (await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token))).Status);
    }

    [Fact]
    public async Task Concurrent_requests_are_limited_and_the_slot_frees_when_a_request_ends()
    {
        var (registry, created) = await EnabledWithTokenAsync(Spec(rpm: 100, concurrent: 1));
        var gate = new Gate();
        var pipeline = Pipeline(registry, _time, gate);

        var first = SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token));
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var second = await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token));
        Assert.Equal(429, second.Status);
        Assert.Equal("concurrent", Reason(second));

        gate.Release.SetResult();
        Assert.Equal(200, (await first).Status);
        Assert.Equal(200, (await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token))).Status);
    }

    [Fact]
    public async Task Revoked_expired_and_switched_off_tokens_get_their_own_codes()
    {
        var (registry, created) = await EnabledWithTokenAsync(Spec(rpm: 100, days: 1));
        var other = await registry.CreateToolTokenAsync(Spec(rpm: 100), _ct);
        var pipeline = Pipeline(registry, _time);

        await registry.RevokeToolTokenAsync(other.Summary.TokenId, _ct);
        var revoked = await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, other.Token));
        Assert.Equal((401, ErrorCodes.TokenRevoked), (revoked.Status!.Value, Code(revoked)));

        await registry.SetToolAccessAsync(false, _ct);
        var off = await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token));
        Assert.Equal((403, ErrorCodes.ToolAccessOff), (off.Status!.Value, Code(off)));

        await registry.SetToolAccessAsync(true, _ct);
        _time.Advance(TimeSpan.FromDays(2));
        var expired = await SendAsync(pipeline, Req("POST", Routes.ChatCompletions, created.Token));
        Assert.Equal((401, ErrorCodes.TokenExpired), (expired.Status!.Value, Code(expired)));
    }

    [Fact]
    public void Scope_map_is_default_deny()
    {
        var all = new ToolGrant("t", ToolScopes.All, 10, 1, null);
        Assert.True(ToolRouteScopes.Allows(all, "POST", Routes.ImageJobs));
        Assert.True(ToolRouteScopes.Allows(all, "GET", Routes.VideoJobs + "/job_1/result"));
        Assert.True(ToolRouteScopes.Allows(all, "POST", Routes.SpeechJobs));
        Assert.False(ToolRouteScopes.Allows(all, "POST", Routes.VisionEmbed));
        Assert.False(ToolRouteScopes.Allows(all, "POST", Routes.DeviceModelLoad));
        Assert.False(ToolRouteScopes.Allows(all, "GET", Routes.DeviceModels));
        Assert.False(ToolRouteScopes.Allows(all, "DELETE", Routes.EaseOff));
        Assert.False(ToolRouteScopes.Allows(all, "POST", Routes.AuthRequests));
        Assert.False(ToolRouteScopes.Allows(all, "POST", "/host/something-new"));
    }
}
