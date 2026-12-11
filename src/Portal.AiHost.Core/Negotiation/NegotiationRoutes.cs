using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Negotiation;

/// <summary>
/// The HTTP routes of model negotiation (docs/specs/model-negotiation.md 2.4, api-v1.md "Model negotiation"). Every route
/// needs a valid token; every negotiation and lease is bound to the calling app and device, and another caller's id reads
/// as unknown. Route class <see cref="RouteClass.ModelNegotiation"/>: never for tool tokens; a paired device additionally
/// needs Model control and the capability of the kind it negotiates (checked by the service).
/// </summary>
public static class NegotiationRoutes
{
    public static void Map(ApiPipeline pipeline, ModelNegotiationService service)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(service);
        var json = AiHostJsonContext.Default;

        pipeline.Map("POST", Routes.ModelsNegotiate, async ctx =>
        {
            var body = ctx.ReadJson(json.ModelNegotiateRequest);
            var header = ctx.Request.Headers.TryGetValue(HeaderNames.Priority, out var p) ? p : null;
            var (status, response) = await service.NegotiateAsync(CallerOf(ctx), body, header, ctx.Aborted).ConfigureAwait(false);
            await ctx.WriteJsonAsync(status, response, json.ModelNegotiateResponse).ConfigureAwait(false);
        });

        pipeline.Map("GET", Routes.ModelsNegotiate + "/{id}", async ctx =>
        {
            var (status, response) = await service.GetAsync(CallerOf(ctx), ctx.RouteValues["id"], ctx.Aborted).ConfigureAwait(false);
            await ctx.WriteJsonAsync(status, response, json.ModelNegotiateResponse).ConfigureAwait(false);
        });

        pipeline.Map("DELETE", Routes.ModelsNegotiate + "/{id}", async ctx =>
        {
            var (_, response) = await service.CancelAsync(CallerOf(ctx), ctx.RouteValues["id"], ctx.Aborted).ConfigureAwait(false);
            await ctx.WriteJsonAsync(200, response, json.ModelNegotiateResponse).ConfigureAwait(false);
        });

        pipeline.Map("POST", Routes.ModelsNegotiate + "/{id}/download", async ctx =>
        {
            var body = ctx.ReadJson(json.NegotiationDownloadRequest);
            var (status, response) = await service.ConsentAsync(CallerOf(ctx), ctx.RouteValues["id"], body, ctx.Aborted).ConfigureAwait(false);
            await ctx.WriteJsonAsync(status, response, json.ModelNegotiateResponse).ConfigureAwait(false);
        });

        pipeline.Map("GET", Routes.ModelLeases, ctx =>
            ctx.WriteJsonAsync(200, service.ListLeases(CallerOf(ctx)), json.ModelLeaseList));

        pipeline.Map("POST", Routes.ModelLeases + "/{id}/heartbeat", ctx =>
            ctx.WriteJsonAsync(200, service.Heartbeat(CallerOf(ctx), ctx.RouteValues["id"]), json.ModelLeaseInfo), rawBody: true);

        pipeline.Map("DELETE", Routes.ModelLeases + "/{id}", ctx =>
        {
            service.Release(CallerOf(ctx), ctx.RouteValues["id"]);
            return ctx.WriteEmptyAsync(204);
        });
    }

    /// <summary>The app (and device) behind the token. Tool tokens never reach these routes.</summary>
    private static NegotiationCaller CallerOf(ApiContext ctx)
    {
        var principal = ctx.Principal ?? throw new ApiException(ErrorCodes.AuthRequired, "Authorization: Bearer <token> is required.");
        if (principal.Tool is not null)
        {
            throw new ApiException(ErrorCodes.ToolScopeDenied, "Tool tokens cannot negotiate models.");
        }

        var device = string.Equals(principal.DeviceId, ClientPrincipal.LocalDevice, StringComparison.Ordinal) ? null : principal.DeviceId;
        return new NegotiationCaller(principal.AppId, device);
    }
}
