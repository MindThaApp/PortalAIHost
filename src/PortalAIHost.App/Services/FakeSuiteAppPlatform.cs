using Portal.AppDirectory;

namespace PortalAIHost.App.Services;

/// <summary>Fake/test implementation of <see cref="ISuiteAppPlatform"/> with deterministic installed state and recorded actions.</summary>
public sealed class FakeSuiteAppPlatform : ISuiteAppPlatform
{
    private readonly HashSet<string> _installedIds;

    public FakeSuiteAppPlatform(params string[] installedIds)
    {
        _installedIds = new HashSet<string>(installedIds, StringComparer.OrdinalIgnoreCase);
    }

    public List<string> LaunchedAppIds { get; } = [];

    public List<string> OpenedStoreIds { get; } = [];

    public bool LaunchShouldSucceed { get; set; } = true;

    public bool StoreShouldSucceed { get; set; } = true;

    public Task<IReadOnlyDictionary<string, AppInstallStatus>> DetectInstalledAsync(IReadOnlyList<PortalAppEntry> apps, CancellationToken ct = default)
    {
        var result = new Dictionary<string, AppInstallStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            var installed = _installedIds.Contains(app.Id);
            result[app.Id] = new AppInstallStatus(installed, installed ? "fake" : null);
        }

        return Task.FromResult<IReadOnlyDictionary<string, AppInstallStatus>>(result);
    }

    public Task<bool> LaunchAppAsync(PortalAppEntry app, CancellationToken ct = default)
    {
        LaunchedAppIds.Add(app.Id);
        return Task.FromResult(LaunchShouldSucceed);
    }

    public Task<bool> OpenStorePageAsync(PortalAppEntry app, CancellationToken ct = default)
    {
        OpenedStoreIds.Add(app.StoreProductId);
        return Task.FromResult(StoreShouldSucceed);
    }
}
