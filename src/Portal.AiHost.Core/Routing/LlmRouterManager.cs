using Portal.AiHost.Core.Backends;

namespace Portal.AiHost.Core.Routing;

public enum RouterManagerState
{
    Disabled,
    NoEndpoint,
    Unreachable,
    SwappingModel,
    NoModelsLoaded,
    MemoryPressure,
    Ready,
}

public sealed record RouterManagerSnapshot(
    RouterManagerState State,
    string StatusText,
    string? PrimaryActionLabel,
    bool CanSendRequests,
    bool CanEditRules,
    string? SendDisabledReason);

public sealed record RouterModelEntry(
    string ModelId,
    string DisplayName,
    int ContextWindowTokens,
    double EstimatedVramGb,
    bool SupportsVision,
    bool SupportsTools,
    bool IsLoaded,
    int Priority = 100);

public sealed record RoutingRule(
    string Id,
    string TaskCategory,
    string PreferredModelId,
    string? SystemPromptPrefix = null,
    double? Temperature = null,
    int? MaxTokens = null,
    bool Enabled = true);

public sealed record RouterRequestContext(
    string TaskCategory,
    int EstimatedPromptTokens,
    bool RequiresVision = false,
    bool RequiresTools = false,
    string? ExplicitModelOverride = null);

public sealed record RouteDecision(
    bool Succeeded,
    string? ModelId,
    string Reason,
    string? InjectedSystemPrefix,
    double? Temperature,
    int? MaxTokens);

public sealed record ModelLease(
    string ModelId,
    double VramGb,
    DateTime LastUsedUtc,
    bool IsActive,
    bool IsPinned);

public sealed record LeasePlan(
    bool Allowed,
    string Reason,
    IReadOnlyList<string> ModelsToUnload);

/// <summary>
/// Pure-core LLM router manager for Portal AI Host (Ledger 293):
/// auto-routing, rules/parameter injection, on-demand model leases with memory headroom,
/// and an explicit Controls-rule state model. Reuses <see cref="MainProbeOutcomeKind"/> from
/// <see cref="LanFailoverCircuitBreaker"/>.
/// </summary>
public static class LlmRouterManager
{
    public static RouterManagerSnapshot EvaluateState(
        bool isEnabled,
        bool hasEndpoint,
        MainProbeOutcomeKind health,
        int loadedModelCount,
        double usedVramGb,
        double budgetVramGb,
        double headroomGb,
        string? lastError = null)
    {
        if (!isEnabled)
        {
            return new RouterManagerSnapshot(
                RouterManagerState.Disabled,
                "Router manager is turned off.",
                "Enable router",
                CanSendRequests: false,
                CanEditRules: true,
                SendDisabledReason: "Enable the router manager to route requests.");
        }

        if (!hasEndpoint)
        {
            return new RouterManagerSnapshot(
                RouterManagerState.NoEndpoint,
                "No router endpoint is configured.",
                "Configure endpoint",
                CanSendRequests: false,
                CanEditRules: true,
                SendDisabledReason: "Add a router endpoint first.");
        }

        if (health is MainProbeOutcomeKind.ConnectionRefused or MainProbeOutcomeKind.ServerError5xx or MainProbeOutcomeKind.Timeout
            || !string.IsNullOrWhiteSpace(lastError))
        {
            return new RouterManagerSnapshot(
                RouterManagerState.Unreachable,
                string.IsNullOrWhiteSpace(lastError)
                    ? "Router endpoint is unreachable."
                    : $"Router endpoint error: {lastError}",
                "Retry connection",
                CanSendRequests: false,
                CanEditRules: true,
                SendDisabledReason: "Router endpoint is not reachable.");
        }

        if (health == MainProbeOutcomeKind.Swapping)
        {
            return new RouterManagerSnapshot(
                RouterManagerState.SwappingModel,
                "Router is swapping models — requests will resume automatically.",
                null,
                CanSendRequests: false,
                CanEditRules: true,
                SendDisabledReason: "Wait for model swap to complete.");
        }

        if (loadedModelCount <= 0)
        {
            return new RouterManagerSnapshot(
                RouterManagerState.NoModelsLoaded,
                "Router is connected, but no models are loaded.",
                "Load a model",
                CanSendRequests: false,
                CanEditRules: true,
                SendDisabledReason: "Load at least one model on the router.");
        }

        var availableHeadroom = budgetVramGb - usedVramGb;
        if (budgetVramGb > 0 && availableHeadroom < headroomGb)
        {
            return new RouterManagerSnapshot(
                RouterManagerState.MemoryPressure,
                $"Memory headroom is low ({usedVramGb:0.0} / {budgetVramGb:0.0} GB used; {headroomGb:0.0} GB reserved).",
                "Unload idle models",
                CanSendRequests: true,
                CanEditRules: true,
                SendDisabledReason: null);
        }

        return new RouterManagerSnapshot(
            RouterManagerState.Ready,
            $"Router ready — {loadedModelCount} model(s) loaded ({usedVramGb:0.0} / {budgetVramGb:0.0} GB).",
            null,
            CanSendRequests: true,
            CanEditRules: true,
            SendDisabledReason: null);
    }

    public static RouteDecision SelectRoute(
        RouterRequestContext request,
        IReadOnlyList<RouterModelEntry> models,
        IReadOnlyList<RoutingRule> rules)
    {
        if (models.Count == 0)
        {
            return new RouteDecision(false, null, "No models available.", null, null, null);
        }

        var matchingRule = rules.FirstOrDefault(r =>
            r.Enabled && string.Equals(r.TaskCategory, request.TaskCategory, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(request.ExplicitModelOverride))
        {
            var explicitModel = models.FirstOrDefault(m =>
                string.Equals(m.ModelId, request.ExplicitModelOverride, StringComparison.OrdinalIgnoreCase));
            if (explicitModel is not null)
            {
                return new RouteDecision(
                    true,
                    explicitModel.ModelId,
                    $"Explicit model override ({explicitModel.ModelId}).",
                    matchingRule?.SystemPromptPrefix,
                    matchingRule?.Temperature,
                    matchingRule?.MaxTokens);
            }
        }

        bool Fits(RouterModelEntry m) =>
            m.ContextWindowTokens >= request.EstimatedPromptTokens
            && (!request.RequiresVision || m.SupportsVision)
            && (!request.RequiresTools || m.SupportsTools);

        if (matchingRule is not null)
        {
            var preferred = models.FirstOrDefault(m =>
                string.Equals(m.ModelId, matchingRule.PreferredModelId, StringComparison.OrdinalIgnoreCase) && Fits(m));
            if (preferred is not null)
            {
                return new RouteDecision(
                    true,
                    preferred.ModelId,
                    $"Matched rule '{matchingRule.Id}' for {request.TaskCategory}.",
                    matchingRule.SystemPromptPrefix,
                    matchingRule.Temperature,
                    matchingRule.MaxTokens);
            }
        }

        var fallback = models
            .Where(Fits)
            .OrderByDescending(m => m.IsLoaded)
            .ThenBy(m => m.Priority)
            .FirstOrDefault();

        if (fallback is null)
        {
            return new RouteDecision(false, null, "No model satisfies context window or capability requirements.", null, null, null);
        }

        return new RouteDecision(
            true,
            fallback.ModelId,
            $"Auto-selected {fallback.ModelId} by capability and priority.",
            matchingRule?.SystemPromptPrefix,
            matchingRule?.Temperature,
            matchingRule?.MaxTokens);
    }

    /// <summary>Plans an on-demand model lease while preserving <paramref name="headroomGb"/> of free memory.</summary>
    public static LeasePlan PlanLease(
        string targetModelId,
        double targetVramGb,
        IReadOnlyList<ModelLease> currentLeases,
        double totalBudgetGb,
        double headroomGb)
    {
        if (currentLeases.Any(l => string.Equals(l.ModelId, targetModelId, StringComparison.OrdinalIgnoreCase)))
        {
            return new LeasePlan(true, "Model is already loaded.", []);
        }

        var maxAllowedUsed = Math.Max(0, totalBudgetGb - Math.Max(0, headroomGb));
        var currentUsed = currentLeases.Sum(l => Math.Max(0, l.VramGb));
        if (currentUsed + targetVramGb <= maxAllowedUsed)
        {
            return new LeasePlan(true, "Fits within memory headroom.", []);
        }

        var toUnload = new List<string>();
        var evictable = currentLeases
            .Where(l => !l.IsActive && !l.IsPinned)
            .OrderBy(l => l.LastUsedUtc)
            .ToList();

        foreach (var candidate in evictable)
        {
            toUnload.Add(candidate.ModelId);
            currentUsed -= Math.Max(0, candidate.VramGb);
            if (currentUsed + targetVramGb <= maxAllowedUsed)
            {
                return new LeasePlan(true, $"Unloading {toUnload.Count} idle model(s) to preserve headroom.", toUnload);
            }
        }

        return new LeasePlan(false, "Insufficient memory headroom even after unloading all idle models.", []);
    }
}
