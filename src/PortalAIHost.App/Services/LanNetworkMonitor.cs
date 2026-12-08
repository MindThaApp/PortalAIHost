using Portal.AiHost.Contracts.Control;
#if WINDOWS10_0_17763_0_OR_GREATER
using Windows.Networking.Connectivity;
#endif

namespace PortalAIHost.App.Services;

/// <summary>
/// Watches Windows network status changes so LAN sharing warnings and health checks
/// re-evaluate immediately when the user switches Wi-Fi/Ethernet between Public and Private. Read-only.
/// </summary>
public sealed class LanNetworkMonitor : IDisposable
{
    public const string EthernetSettingsUri = "ms-settings:network-ethernet";
    public const string WifiSettingsUri = "ms-settings:network-wifi";

#if WINDOWS10_0_17763_0_OR_GREATER
    private bool _subscribed;
#endif

    public event Action? NetworkChanged;

    /// <summary>Launches safe system settings URIs (ms-settings:network-ethernet / network-wifi).</summary>
    public static Func<Uri, Task<bool>> DefaultUriLauncher { get; set; } = static async uri =>
    {
#if WINDOWS10_0_17763_0_OR_GREATER
        return await Windows.System.Launcher.LaunchUriAsync(uri);
#else
        await Task.CompletedTask;
        return false;
#endif
    };

    public LanNetworkMonitor(bool subscribe = true)
    {
#if WINDOWS10_0_17763_0_OR_GREATER
        if (subscribe)
        {
            try
            {
                NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
                _subscribed = true;
            }
            catch
            {
                // Non-packaged / headless test hosts may not expose WinRT NetworkInformation events.
            }
        }
#else
        _ = subscribe;
#endif
    }

    public void RaiseNetworkChanged() => NetworkChanged?.Invoke();

    public static string SettingsUriFor(string? adapterKind) =>
        string.Equals(adapterKind, NetworkAdapterKinds.Wifi, StringComparison.OrdinalIgnoreCase)
            ? WifiSettingsUri
            : EthernetSettingsUri;

    public static string InferActiveAdapterKind()
    {
#if WINDOWS10_0_17763_0_OR_GREATER
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile()
                ?? NetworkInformation.GetConnectionProfiles().FirstOrDefault(p => p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None);
            var iana = profile?.NetworkAdapter?.IanaInterfaceType;
            return iana switch
            {
                71 => NetworkAdapterKinds.Wifi,
                6 => NetworkAdapterKinds.Ethernet,
                _ => NetworkAdapterKinds.Unknown,
            };
        }
        catch
        {
            return NetworkAdapterKinds.Unknown;
        }
#else
        return NetworkAdapterKinds.Unknown;
#endif
    }

#if WINDOWS10_0_17763_0_OR_GREATER
    private void OnNetworkStatusChanged(object sender) => NetworkChanged?.Invoke();
#endif

    public void Dispose()
    {
#if WINDOWS10_0_17763_0_OR_GREATER
        if (_subscribed)
        {
            _subscribed = false;
            try
            {
                NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;
            }
            catch
            {
            }
        }
#endif
    }
}
