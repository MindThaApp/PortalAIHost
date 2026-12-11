using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Remote;

namespace Portal.AiHost.Platform.Windows.Security;

/// <summary>Snapshot of the serving network adapter's profile, kind, and read-only Windows Firewall posture.</summary>
public sealed record WindowsLanPosture(string Profile, string AdapterKind, string FirewallStatus);

/// <summary>
/// Read-only probe of the serving LAN adapter profile (<c>INetworkListManager</c>) and Windows Firewall inbound
/// status for the Private profile (via read-only registry inspection). Never modifies network profiles or firewall rules.
/// </summary>
public static unsafe partial class WindowsLanNetworkProbe
{
    private const int RpcEChangedMode = unchecked((int)0x80010106);
    private const uint ClsCtxAll = 23;
    private const int NlmEnumNetworkConnected = 1;

    private static readonly Guid ClsidNetworkListManager = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");
    private static readonly Guid IidNetworkListManager = new("DCB00000-570F-4A9B-8D69-199FDBA5723B");

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* rclsid, nint pUnkOuter, uint dwClsContext, Guid* riid, nint* ppv);

    public static WindowsLanPosture Inspect(int port, string? serviceExePath = null)
    {
        var (profile, adapterKind) = ReadActiveLanProfile();
        var firewall = ReadPrivateFirewallStatus(port, serviceExePath ?? Environment.ProcessPath);
        return new WindowsLanPosture(profile, adapterKind, firewall);
    }

    internal static (string Profile, string AdapterKind) ReadActiveLanProfile()
    {
        var adapters = GetPrivateLanAdapters();
        var fallbackKind = adapters.FirstOrDefault()?.Kind ?? NetworkAdapterKinds.Unknown;

        nint manager = 0;
        var hrInit = CoInitializeEx(0, 0 /* COINIT_MULTITHREADED */);
        var uninit = hrInit is 0 or 1;
        if (hrInit < 0 && hrInit != RpcEChangedMode)
        {
            return (NetworkProfileNames.Unknown, fallbackKind);
        }

        try
        {
            var clsid = ClsidNetworkListManager;
            var iid = IidNetworkListManager;
            if (CoCreateInstance(&clsid, 0, ClsCtxAll, &iid, &manager) < 0 || manager == 0)
            {
                return (NetworkProfileNames.Unknown, fallbackKind);
            }

            // Prefer matching the serving private LAN adapter via INetworkListManager::GetNetworkConnections (slot 9).
            if (TryReadByAdapterConnection(manager, adapters, out var matchedProfile, out var matchedKind))
            {
                return (matchedProfile, matchedKind);
            }

            // Fallback: connected networks via INetworkListManager::GetNetworks (slot 7).
            var getNetworks = (delegate* unmanaged<nint, int, nint*, int>)Vtbl(manager)[7];
            nint enumNet = 0;
            if (getNetworks(manager, NlmEnumNetworkConnected, &enumNet) >= 0 && enumNet != 0)
            {
                try
                {
                    var next = (delegate* unmanaged<nint, uint, nint*, uint*, int>)Vtbl(enumNet)[8];
                    var best = NetworkProfileNames.Unknown;
                    while (true)
                    {
                        nint network = 0;
                        uint fetched = 0;
                        var hr = next(enumNet, 1, &network, &fetched);
                        if (hr != 0 || fetched == 0 || network == 0)
                        {
                            break;
                        }

                        try
                        {
                            var cat = ReadCategory(network);
                            if (cat == NetworkProfileNames.Public)
                            {
                                return (NetworkProfileNames.Public, fallbackKind);
                            }

                            if (best == NetworkProfileNames.Unknown && cat != NetworkProfileNames.Unknown)
                            {
                                best = cat;
                            }
                        }
                        finally
                        {
                            Release(network);
                        }
                    }

                    return (best, fallbackKind);
                }
                finally
                {
                    Release(enumNet);
                }
            }
        }
        catch
        {
            // Ignore COM probe errors and fall back to unknown.
        }
        finally
        {
            if (manager != 0)
            {
                Release(manager);
            }

            if (uninit)
            {
                CoUninitialize();
            }
        }

        return (NetworkProfileNames.Unknown, fallbackKind);
    }

    private static bool TryReadByAdapterConnection(
        nint manager,
        IReadOnlyList<LanAdapterInfo> adapters,
        out string profile,
        out string kind)
    {
        profile = NetworkProfileNames.Unknown;
        kind = NetworkAdapterKinds.Unknown;

        var getConnections = (delegate* unmanaged<nint, nint*, int>)Vtbl(manager)[9];
        nint enumConn = 0;
        if (getConnections(manager, &enumConn) < 0 || enumConn == 0)
        {
            return false;
        }

        try
        {
            var next = (delegate* unmanaged<nint, uint, nint*, uint*, int>)Vtbl(enumConn)[8];
            var adapterLookup = adapters.ToDictionary(a => a.AdapterGuid, a => a);

            string? bestProfile = null;
            string? bestKind = null;
            var bestHasGateway = false;

            while (true)
            {
                nint conn = 0;
                uint fetched = 0;
                if (next(enumConn, 1, &conn, &fetched) != 0 || fetched == 0 || conn == 0)
                {
                    break;
                }

                try
                {
                    // INetworkConnection::GetAdapterId (slot 12), GetNetwork (slot 7).
                    Guid adapterGuid;
                    var getAdapterId = (delegate* unmanaged<nint, Guid*, int>)Vtbl(conn)[12];
                    if (getAdapterId(conn, &adapterGuid) < 0)
                    {
                        continue;
                    }

                    if (!adapterLookup.TryGetValue(adapterGuid, out var info))
                    {
                        continue;
                    }

                    nint network = 0;
                    var getNetwork = (delegate* unmanaged<nint, nint*, int>)Vtbl(conn)[7];
                    if (getNetwork(conn, &network) < 0 || network == 0)
                    {
                        continue;
                    }

                    try
                    {
                        var cat = ReadCategory(network);
                        if (cat == NetworkProfileNames.Unknown)
                        {
                            continue;
                        }

                        if (bestProfile is null || (!bestHasGateway && info.HasGateway)
                            || (bestHasGateway == info.HasGateway && cat == NetworkProfileNames.Public))
                        {
                            bestProfile = cat;
                            bestKind = info.Kind;
                            bestHasGateway = info.HasGateway;
                        }
                    }
                    finally
                    {
                        Release(network);
                    }
                }
                finally
                {
                    Release(conn);
                }
            }

            if (bestProfile is not null)
            {
                profile = bestProfile;
                kind = bestKind ?? NetworkAdapterKinds.Unknown;
                return true;
            }
        }
        finally
        {
            Release(enumConn);
        }

        return false;
    }

    private static string ReadCategory(nint network)
    {
        int category = 0;
        var getCategory = (delegate* unmanaged<nint, int*, int>)Vtbl(network)[18];
        if (getCategory(network, &category) < 0)
        {
            return NetworkProfileNames.Unknown;
        }

        return category switch
        {
            0 => NetworkProfileNames.Public,
            1 => NetworkProfileNames.Private,
            2 => NetworkProfileNames.Domain,
            _ => NetworkProfileNames.Unknown,
        };
    }

    private static nint* Vtbl(nint obj) => *(nint**)obj;

    private static void Release(nint obj)
    {
        if (obj != 0)
        {
            ((delegate* unmanaged<nint, uint>)Vtbl(obj)[2])(obj);
        }
    }

    private sealed record LanAdapterInfo(Guid AdapterGuid, string Kind, bool HasGateway);

    private static List<LanAdapterInfo> GetPrivateLanAdapters()
    {
        var list = new List<LanAdapterInfo>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                if (!Guid.TryParse(nic.Id, out var guid))
                {
                    continue;
                }

                var props = nic.GetIPProperties();
                var hasPrivate = props.UnicastAddresses.Any(u =>
                    u.Address.AddressFamily == AddressFamily.InterNetwork && RemoteNetwork.IsPrivateAddress(u.Address));
                if (!hasPrivate)
                {
                    continue;
                }

                var hasGateway = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                var kind = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                    ? NetworkAdapterKinds.Wifi
                    : NetworkAdapterKinds.Ethernet;
                list.Add(new LanAdapterInfo(guid, kind, hasGateway));
            }
        }
        catch (NetworkInformationException)
        {
        }

        return list;
    }

    internal static string ReadPrivateFirewallStatus(int port, string? serviceExePath)
    {
        try
        {
            using var policy = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy", writable: false);
            if (policy is null)
            {
                return FirewallRuleStatuses.Unknown;
            }

            var privateFirewallEnabled = true;
            var privateBlockInboundDefault = true;
            using (var std = policy.OpenSubKey("StandardProfile", writable: false))
            {
                if (std is not null)
                {
                    if (std.GetValue("EnableFirewall") is int enabled)
                    {
                        privateFirewallEnabled = enabled != 0;
                    }

                    if (std.GetValue("DefaultInboundAction") is int action)
                    {
                        privateBlockInboundDefault = action != 0;
                    }
                }
            }

            var rawRules = new List<string>();
            foreach (var subName in new[]
            {
                "FirewallRules",
                @"RestrictedServices\Configurable\System",
                @"RestrictedServices\AppIso\FirewallRules",
            })
            {
                using var rulesKey = policy.OpenSubKey(subName, writable: false);
                if (rulesKey is null)
                {
                    continue;
                }

                foreach (var valName in rulesKey.GetValueNames())
                {
                    if (rulesKey.GetValue(valName) is string s && !string.IsNullOrWhiteSpace(s))
                    {
                        rawRules.Add(s);
                    }
                }
            }

            return EvaluatePrivateFirewallRules(rawRules, privateFirewallEnabled, privateBlockInboundDefault, port, serviceExePath);
        }
        catch
        {
            return FirewallRuleStatuses.Unknown;
        }
    }

    /// <summary>Evaluates Windows Firewall rule strings read-only for inbound TCP on the Private profile.</summary>
    internal static string EvaluatePrivateFirewallRules(
        IEnumerable<string> rawRules,
        bool privateFirewallEnabled,
        bool privateBlockInboundDefault,
        int port,
        string? serviceExePath)
    {
        if (!privateFirewallEnabled)
        {
            return FirewallRuleStatuses.Allowed;
        }

        var exeName = string.IsNullOrWhiteSpace(serviceExePath)
            ? "PortalAIHost.Service.exe"
            : Path.GetFileName(serviceExePath);

        var hasAllow = false;
        foreach (var raw in rawRules)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string? action = null;
            string? active = null;
            string? dir = null;
            string? protocol = null;
            string? app = null;
            var profiles = new List<string>();
            var lports = new List<string>();

            foreach (var part in raw.Split('|'))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                var key = part[..eq];
                var val = part[(eq + 1)..];
                if (key.Equals("Action", StringComparison.OrdinalIgnoreCase)) action = val;
                else if (key.Equals("Active", StringComparison.OrdinalIgnoreCase)) active = val;
                else if (key.Equals("Dir", StringComparison.OrdinalIgnoreCase)) dir = val;
                else if (key.Equals("Protocol", StringComparison.OrdinalIgnoreCase)) protocol = val;
                else if (key.Equals("App", StringComparison.OrdinalIgnoreCase)) app = val;
                else if (key.Equals("Profile", StringComparison.OrdinalIgnoreCase)) profiles.Add(val);
                else if (key.Equals("LPort", StringComparison.OrdinalIgnoreCase)) lports.Add(val);
            }

            if (active is not null && !active.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(dir, "In", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(protocol) && !protocol.Equals("6", StringComparison.OrdinalIgnoreCase)
                && !protocol.Equals("TCP", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (profiles.Count > 0 && !profiles.Any(p =>
                p.Contains("Private", StringComparison.OrdinalIgnoreCase)
                || p.Contains("Any", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var appMatches = !string.IsNullOrWhiteSpace(app) && (
                (!string.IsNullOrWhiteSpace(serviceExePath) && string.Equals(app, serviceExePath, StringComparison.OrdinalIgnoreCase))
                || string.Equals(Path.GetFileName(app), exeName, StringComparison.OrdinalIgnoreCase));
            var portMatches = lports.Count == 0
                ? appMatches
                : lports.Any(spec => PortMatches(spec, port));

            if (!portMatches)
            {
                continue;
            }

            // If an app is specified, it must match our host executable unless the rule has no App filter (port-wide rule).
            if (!string.IsNullOrWhiteSpace(app) && !appMatches)
            {
                continue;
            }

            if (string.Equals(action, "Block", StringComparison.OrdinalIgnoreCase))
            {
                return FirewallRuleStatuses.Blocked;
            }

            if (string.Equals(action, "Allow", StringComparison.OrdinalIgnoreCase))
            {
                hasAllow = true;
            }
        }

        if (hasAllow)
        {
            return FirewallRuleStatuses.Allowed;
        }

        return privateBlockInboundDefault ? FirewallRuleStatuses.Blocked : FirewallRuleStatuses.Allowed;
    }

    private static bool PortMatches(string spec, int port)
    {
        if (string.Equals(spec, "*", StringComparison.Ordinal) || string.Equals(spec, "Any", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var token in spec.Split(','))
        {
            var t = token.Trim();
            var dash = t.IndexOf('-');
            if (dash > 0)
            {
                if (int.TryParse(t[..dash], NumberStyles.Integer, CultureInfo.InvariantCulture, out var min)
                    && int.TryParse(t[(dash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var max)
                    && port >= min && port <= max)
                {
                    return true;
                }
            }
            else if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var single) && single == port)
            {
                return true;
            }
        }

        return false;
    }
}
