namespace Portal.AppDirectory;

/// <summary>Detection result for a single Portal suite app.</summary>
public sealed record AppInstallStatus(bool IsInstalled, string? Source = null);

/// <summary>Platform abstraction for non-blocking installed detection and launching apps or Store pages.</summary>
public interface ISuiteAppPlatform
{
    /// <summary>Detects which entries in <paramref name="apps"/> are currently installed for this user.</summary>
    Task<IReadOnlyDictionary<string, AppInstallStatus>> DetectInstalledAsync(IReadOnlyList<PortalAppEntry> apps, CancellationToken ct = default);

    /// <summary>Launches an installed companion app. Returns true if the launch request succeeded.</summary>
    Task<bool> LaunchAppAsync(PortalAppEntry app, CancellationToken ct = default);

    /// <summary>Opens the Microsoft Store product page for <paramref name="app"/>. Returns true if launched.</summary>
    Task<bool> OpenStorePageAsync(PortalAppEntry app, CancellationToken ct = default);
}
