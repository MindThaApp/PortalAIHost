using System.Globalization;
using System.Net;

namespace Portal.AiHost.Platform.Linux;

/// <summary>Parsing of <c>/proc/net/tcp</c> and <c>/proc/net/tcp6</c> (pure, so it is tested with fixtures).</summary>
public static class ProcNet
{
    public sealed record TcpRow(IPEndPoint Local, IPEndPoint Remote, long Inode, int Uid);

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

            yield return new TcpRow(local, remote, inode, uid);
        }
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
