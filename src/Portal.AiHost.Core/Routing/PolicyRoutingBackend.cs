using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Routing;

/// <summary>
/// Wraps the existing router (the <c>FallbackRouter</c> or the plain local engine) as the "local" side and adds the
/// routing policy in front of it. The router itself is not changed. A cloud call runs only when
/// <see cref="CloudRoutePlanner"/> allows it; its estimated cost is recorded after it finishes. When nothing may run
/// the request ends with <see cref="BlockedCode"/> and the planner's status line, so the app can show the real cause.
/// </summary>
public sealed class PolicyRoutingBackend(
    IInferenceBackend local,
    IInferenceBackend cloud,
    CloudRoutePlanner planner,
    CloudSpendStore store,
    Func<InferenceRoute, ApiContext, RouteRequest> describe) : IInferenceBackend
{
    public const string BlockedCode = ErrorCodes.CloudRoutingBlocked;

    /// <summary>The latest decision, for the status screen.</summary>
    public RouteDecision? Last { get; private set; }

    public async Task HandleAsync(InferenceRoute route, ApiContext context)
    {
        // Only chat can leave the PC; capabilities, health, embeddings and the rest always answer locally.
        if (route != InferenceRoute.ChatCompletions)
        {
            await local.HandleAsync(route, context).ConfigureAwait(false);
            return;
        }

        var decision = planner.Decide(describe(route, context));
        Last = decision;
        switch (decision.Target)
        {
            case RouteTarget.Local:
                await local.HandleAsync(route, context).ConfigureAwait(false);
                return;
            case RouteTarget.Cloud:
                await cloud.HandleAsync(route, context).ConfigureAwait(false);
                // Only a call that finished without throwing is counted.
                store.Record(decision.ProviderId!, decision.Estimate ?? 0m);
                return;
            default:
                throw new ApiException(BlockedCode, decision.StatusLine,
                    decision.Reason == RouteReason.CloudBlockedLedgerUnreadable ? CloudLedgerText.ErrorParam : null);
        }
    }
}
