using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace PhotoFilter;

/// <summary>
/// Tells whether a network server name or address is this PC, and which folder one of this PC's shares points to. Network
/// paths to this PC are folders on this PC, so they must be traced back before the folder checks mean anything.
/// </summary>
internal sealed class LocalMachine
{
    private readonly HashSet<string> _names;
    private readonly HashSet<IPAddress> _addresses;
    private readonly Func<string, string?> _shareFolder;

    /// <param name="names">Host names of this PC (short name and full name).</param>
    /// <param name="addresses">Every IP address of this PC.</param>
    /// <param name="shareFolder">The folder a share of this PC points to, or null if unknown.</param>
    public LocalMachine(IEnumerable<string> names, IEnumerable<IPAddress> addresses, Func<string, string?> shareFolder)
    {
        _names = new HashSet<string>(names.Where(n => !string.IsNullOrWhiteSpace(n)), StringComparer.OrdinalIgnoreCase);
        _addresses = [.. addresses.Select(Clean)];
        _shareFolder = shareFolder;
    }

    /// <summary>The real PC: its names, every address of every network adapter, and its shares (if Windows lets this user list them).</summary>
    public static LocalMachine Detect()
    {
        var names = new List<string> { Environment.MachineName };
        var addresses = new List<IPAddress>();
        try
        {
            var props = IPGlobalProperties.GetIPGlobalProperties();
            if (!string.IsNullOrEmpty(props.HostName))
            {
                names.Add(props.HostName);
                if (!string.IsNullOrEmpty(props.DomainName))
                {
                    names.Add(props.HostName + "." + props.DomainName);
                }
            }

            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                addresses.AddRange(nic.GetIPProperties().UnicastAddresses.Select(u => u.Address));
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or InvalidOperationException)
        {
            // fewer names known: the loopback names and addresses below still apply
        }

        return new LocalMachine(names, addresses, ShareFolderFromWindows);
    }

    /// <summary>True for localhost, any loopback address (127.x, ::1), this PC's names and all of this PC's own addresses.</summary>
    public bool IsThisPc(string server)
    {
        var host = server.Trim().Trim('[', ']');
        if (host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.Equals(".", StringComparison.Ordinal))
        {
            return true;
        }

        if (_names.Contains(host))
        {
            return true;
        }

        // the form Windows uses for IPv6 addresses in network paths: fe80--1s4.ipv6-literal.net
        const string literal = ".ipv6-literal.net";
        if (host.EndsWith(literal, StringComparison.OrdinalIgnoreCase))
        {
            host = host[..^literal.Length].Replace('-', ':').Replace('s', '%');
        }

        return IPAddress.TryParse(host, out var address) && (IPAddress.IsLoopback(address) || _addresses.Contains(Clean(address)));
    }

    /// <summary>The folder behind a share of this PC, or null.</summary>
    public string? PathOfShare(string share) => _shareFolder(share);

    private static IPAddress Clean(IPAddress address)
    {
        var copy = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (copy.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && copy.ScopeId != 0)
        {
            copy = new IPAddress(copy.GetAddressBytes());
        }

        return copy;
    }

    private static string? ShareFolderFromWindows(string share)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            if (NetShareGetInfo(null, share, 2, out var buffer) != 0 || buffer == IntPtr.Zero)
            {
                return null; // needs administrator rights for the folder; without them the share is refused
            }

            try
            {
                return Marshal.PtrToStructure<ShareInfo2>(buffer).Path;
            }
            finally
            {
                NetApiBufferFree(buffer);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShareInfo2
    {
        public string NetName;
        public uint Type;
        public string Remark;
        public uint Permissions;
        public uint MaxUses;
        public uint CurrentUses;
        public string Path;
        public string Password;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern uint NetShareGetInfo(string? server, string share, uint level, out IntPtr buffer);

    [DllImport("netapi32.dll")]
    private static extern uint NetApiBufferFree(IntPtr buffer);
}
