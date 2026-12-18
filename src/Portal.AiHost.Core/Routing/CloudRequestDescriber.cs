using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Routing;

/// <summary>
/// Builds the <see cref="RouteRequest"/> for a chat request: the prompt size comes from the host's existing estimate
/// (<c>AiHostRuntime.EstimatePromptTokens</c>), and every known provider is a candidate (the planner drops the ones
/// without a key).
/// </summary>
public static class CloudRequestDescriber
{
    /// <summary>Output tokens assumed when the request sets no limit; deliberately on the high side.</summary>
    public const int DefaultCompletionTokens = 1024;

    public static RouteRequest Describe(ChatCompletionRequest body, bool localAvailable, bool localFailed = false)
    {
        var prompt = AiHostRuntime.EstimatePromptTokens(body);
        var completion = body.MaxCompletionTokens ?? body.MaxTokens ?? DefaultCompletionTokens;
        var usage = new CloudUsage(body.Model ?? "", prompt, Math.Max(0, completion), 0, 0, 0);
        return new RouteRequest(localAvailable, localFailed, [.. CloudProviderIds.Known.Select(id => new CloudCandidate(id, usage))]);
    }

    /// <summary>The callback <see cref="PolicyRoutingBackend"/> takes: reads the chat body and describes it.</summary>
    public static Func<InferenceRoute, ApiContext, RouteRequest> Create(Func<bool> localAvailable) =>
        (route, context) => Describe(context.ReadJson(AiHostJsonContext.Default.ChatCompletionRequest), localAvailable());
}
