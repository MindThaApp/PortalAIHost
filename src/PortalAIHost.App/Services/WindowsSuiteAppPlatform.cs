using System.Diagnostics;
using System.Runtime.InteropServices;
using Portal.AppDirectory;
using Windows.Management.Deployment;

namespace PortalAIHost.App.Services;

/// <summary>
/// Windows implementation of <see cref="ISuiteAppPlatform"/>: detects installed Store/MSIX packages via
/// <see cref="PackageManager.FindPackagesForUser(string)"/> and app execution aliases off the UI thread, and
/// launches installed apps via AppListEntry, protocol URI, or execution alias.
/// </summary>
public sealed class WindowsSuiteAppPlatform : ISuiteAppPlatform
{
    public Task<IReadOnlyDictionary<string, AppInstallStatus>> DetectInstalledAsync(IReadOnlyList<PortalAppEntry> apps, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(apps);
        return Task.Run<IReadOnlyDictionary<string, AppInstallStatus>>(() =>
        {
            var installedFamilies = FindInstalledPackageFamilies(ct);
            var map = new Dictionary<string, AppInstallStatus>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in apps)
            {
                ct.ThrowIfCancellationRequested();
                if (!string.IsNullOrWhiteSpace(app.PackageFamilyName)
                    && installedFamilies.Contains(app.PackageFamilyName))
                {
                    map[app.Id] = new AppInstallStatus(true, "package");
                }
                else if (AppExecutionAliasProbe.IsAliasPresent(app.AppAlias))
                {
                    map[app.Id] = new AppInstallStatus(true, "alias");
                }
                else
                {
                    map[app.Id] = new AppInstallStatus(false);
                }
            }

            return map;
        }, ct);
    }

    public async Task<bool> LaunchAppAsync(PortalAppEntry app, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        // 1. Prefer launching the installed MSIX package's AppListEntry (works even for apps without a protocol).
        if (!string.IsNullOrWhiteSpace(app.PackageFamilyName))
        {
            try
            {
                var pm = new PackageManager();
                foreach (var pkg in pm.FindPackagesForUser(string.Empty, app.PackageFamilyName))
                {
                    var entries = await pkg.GetAppListEntriesAsync();
                    if (entries.Count > 0 && await entries[0].LaunchAsync())
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
            {
            }
        }

        // 2. Fall back to safe custom protocol URI.
        if (AppDirectoryStoreUri.IsSafeAppProtocol(app.ProtocolUri)
            && Uri.TryCreate(app.ProtocolUri!.Trim(), UriKind.Absolute, out var protocol))
        {
            try
            {
                if (await Windows.System.Launcher.LaunchUriAsync(protocol))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or UriFormatException)
            {
            }
        }

        // 3. Fall back to app execution alias if present in %LOCALAPPDATA%\Microsoft\WindowsApps.
        var aliasPath = AppExecutionAliasProbe.ResolveWindowsAppsPath(app.AppAlias);
        if (aliasPath is not null && File.Exists(aliasPath))
        {
            try
            {
                Process.Start(new ProcessStartInfo(aliasPath) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
            }
        }

        return false;
    }

    public async Task<bool> OpenStorePageAsync(PortalAppEntry app, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!AppDirectoryStoreUri.TryFormat(app.StoreProductId, out var uri) || uri is null)
        {
            return false;
        }

        try
        {
            return await Windows.System.Launcher.LaunchUriAsync(uri);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UriFormatException)
        {
            return false;
        }
    }

    private static HashSet<string> FindInstalledPackageFamilies(CancellationToken ct)
    {
        var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var pm = new PackageManager();
            foreach (var pkg in pm.FindPackagesForUser(string.Empty))
            {
                ct.ThrowIfCancellationRequested();
                var family = pkg.Id?.FamilyName;
                if (!string.IsNullOrWhiteSpace(family))
                {
                    families.Add(family);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
        }

        return families;
    }
}
