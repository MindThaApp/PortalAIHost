using System.Globalization;
using System.Net;

namespace Portal.AiHost.Platform.Linux;

/// <summary>Parsing of <c>/proc/net/tcp</c> and <c>/proc/net/tcp6</c> (pure, so it is tested with fixtures).</summary>
public static class ProcNet
{
    /// <summary>The <c>st</c> value of a listening socket (TCP_LISTEN).</summary>
    public const int ListenState = 0x0A;

    /// <summary>One socket row. <see cref="Uid"/> is the socket owner's uid; an accepted connection inherits it from its listener.</summary>
    public sealed record TcpRow(IPEndPoint Local, IPEndPoint Remote, long Inode, int Uid, int State = 0);

    /// <summary>Who owns the listener on a loopback port, as far as <c>/proc/net/tcp</c> and <c>tcp6</c> tell.</summary>
    public enum ListenerOwner
    {
        /// <summary>Nothing listens there (the host is not running).</summary>
        None,

        /// <summary>Every socket listening on the port belongs to the given uid.</summary>
        Ours,

        /// <summary>At least one socket that can take a loopback connection on the port belongs to another uid.</summary>
        OtherUser,
    }

    public static IEnumerable<TcpRow> ParseTcp(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var line in lines.Skip(1))
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 10 || !TryEndPoint(f[1], out var local) || !TryEndPoint(f[2], out var remote) ||
                !int.TryParse(f[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out var uid) ||
                !long.TryParse(f[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out var inode))
            {
                continue;
            }

            var state = int.TryParse(f[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var st) ? st : 0;
            yield return new TcpRow(local, remote, inode, uid, state);
        }
    }

    /// <summary>
    /// Decides who owns the listener a client reaches at <c>127.0.0.1:port</c>. Sockets bound to 127.0.0.1, 0.0.0.0 or
    /// <c>::</c> (dual stack) can all take that connection, so a single one owned by another uid makes the answer
    /// <see cref="ListenerOwner.OtherUser"/>. The kernel only lets sockets of the same uid share a port (SO_REUSEPORT).
    /// </summary>
    public static ListenerOwner LoopbackListenerOwner(IEnumerable<TcpRow> rows, int port, int uid)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var any = false;
        foreach (var row in rows)
        {
            if (row.State != ListenState || row.Local.Port != port || !ReachableFromIpv4Loopback(row.Local.Address))
            {
                continue;
            }

            if (row.Uid != uid)
            {
                return ListenerOwner.OtherUser;
            }

            any = true;
        }

        return any ? ListenerOwner.Ours : ListenerOwner.None;
    }

    /// <summary>
    /// The uid owning the server end of an established loopback connection (the row whose local end is
    /// <paramref name="server"/> and remote end is <paramref name="client"/>), or null when there is no such row.
    /// </summary>
    public static int? ServerSideUid(IEnumerable<TcpRow> rows, IPEndPoint server, IPEndPoint client)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(client);
        foreach (var row in rows)
        {
            if (row.State != ListenState && SameEndPoint(row.Local, server) && SameEndPoint(row.Remote, client))
            {
                return row.Uid;
            }
        }

        return null;
    }

    /// <summary>Reads and parses <c>net/tcp</c> and <c>net/tcp6</c> under a proc root; unreadable files give no rows.</summary>
    public static IReadOnlyList<TcpRow> ReadTcpRows(string procRoot = "/proc")
    {
        var rows = new List<TcpRow>();
        foreach (var file in new[] { "tcp", "tcp6" })
        {
            try
            {
                rows.AddRange(ParseTcp(File.ReadAllLines(Path.Combine(procRoot, "net", file))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return rows;
    }

    /// <summary>The real uid of this process from <c>/proc/self/status</c>, or null.</summary>
    public static int? CurrentUid(string procRoot = "/proc") =>
        LinuxCallerIdentityResolver.ReadUid(Path.Combine(procRoot, "self", "status"));

    /// <summary>Same port and address, with IPv4-mapped IPv6 addresses compared as IPv4.</summary>
    public static bool SameEndPoint(IPEndPoint a, IPEndPoint b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Port == b.Port && Normalize(a.Address).Equals(Normalize(b.Address));
    }

    internal static IPAddress Normalize(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;

    private static bool ReachableFromIpv4Loopback(IPAddress address)
    {
        var a = Normalize(address);
        return a.Equals(IPAddress.Loopback) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any);
    }

    /// <summary>"0100007F:A4F2" (IPv4) or a 32-digit IPv6 address, both in the kernel's host-order words.</summary>
    public static bool TryEndPoint(string text, out IPEndPoint endPoint)
    {
        endPoint = null!;
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0 || !int.TryParse(text.AsSpan(colon + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var port))
        {
            return false;
        }

        var hex = text.AsSpan(0, colon);
        if (hex.Length != 8 && hex.Length != 32)
        {
            return false;
        }

        var bytes = new byte[hex.Length / 2];
        for (var word = 0; word < bytes.Length / 4; word++)
        {
            if (!uint.TryParse(hex.Slice(word * 8, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            {
                return false;
            }

            // Each 32-bit word is stored little-endian on little-endian machines (every supported target).
            BitConverter.TryWriteBytes(bytes.AsSpan(word * 4, 4), value);
        }

        endPoint = new IPEndPoint(new IPAddress(bytes), port);
        return true;
    }

    /// <summary>The socket inode in a <c>/proc/&lt;pid&gt;/fd</c> link target such as "socket:[12345]", or null.</summary>
    public static long? SocketInode(string? linkTarget)
    {
        const string prefix = "socket:[";
        if (linkTarget is null || !linkTarget.StartsWith(prefix, StringComparison.Ordinal) || !linkTarget.EndsWith(']'))
        {
            return null;
        }

        return long.TryParse(linkTarget.AsSpan(prefix.Length, linkTarget.Length - prefix.Length - 1), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var inode) ? inode : null;
    }
}
