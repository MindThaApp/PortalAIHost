using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Server;

namespace PortalAIHost.LinuxService;

/// <summary>
/// The model store as device Model control sees it. Read-only: it lists complete models and resolves one to an active
/// model. Nothing here writes, moves or deletes a model file.
/// </summary>
internal sealed class LinuxModelHost(LinuxHost host) : IModelControlHost
{
    public async Task<IReadOnlyList<InstalledModel>> ListInstalledAsync(CancellationToken ct)
    {
        var all = await host.Store.ListAsync(ct).ConfigureAwait(false);
        return [.. all.Where(m => m.IsComplete && m.UnsupportedReason is null && m.Kind is ModelKinds.Chat or ModelKinds.Embedding)
            .Select(m => new InstalledModel(m.Id, m.DisplayName, m.Kind, m.TotalBytes, FitsThisPc: true))];
    }

    public async Task<ActiveModel?> ResolveAsync(string modelId, CancellationToken ct) =>
        await host.Store.GetAsync(modelId, ct).ConfigureAwait(false) is { IsComplete: true } stored ? host.ToActive(stored) : null;

    public Task ChangedAsync() => Task.CompletedTask;
}
