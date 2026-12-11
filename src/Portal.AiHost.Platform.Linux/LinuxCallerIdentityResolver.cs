using System.Net;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;

namespace Portal.AiHost.Platform.Linux;

/// <summary>
/// Maps a loopback TCP connection to the calling process: the connection's socket inode comes from
/// <c>/proc/net/tcp</c>, the owning process from the <c>/proc/&lt;pid&gt;/fd</c> links. There are no packages on Linux, so a
/// caller is never "verified" or a Portal app; it is identified by its exe path and by whether it runs as the same user.
/// Fails closed: when no owner is found the request is refused.
/// </summary>
public sealed class LinuxCallerIdentityResolver : ICallerIdentityResolver
{
    private readonly string _procRoot;
    private readonly int _hostUid;

    public LinuxCallerIdentityResolver(string procRoot = "/proc")
    {
        _procRoot = procRoot;
        _hostUid = ReadUid(Path.Combine(procRoot, "self", "status")) ?? -1;
    }

    public CallerIdentity? Resolve(IPEndPoint remote, IPEndPoint local)
    {
        ArgumentNullException.ThrowIfNull(remote);
        ArgumentNullException.ThrowIfNull(local);
        if (!IPAddress.IsLoopback(Normalize(remote.Address)) || !IPAddress.IsLoopback(Normalize(local.Address)))
        {
            return null;
        }

        var inode = FindInode(remote, local);
        if (inode is null)
        {
            return null;
        }

        var pid = FindOwnerPid(inode.Value);
        return pid is { } p ? Describe(p) : null;
    }

    public CallerIdentity Describe(int processId)
    {
        var dir = Path.Combine(_procRoot, processId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string? exe = null;
        try
        {
            exe = new FileInfo(Path.Combine(dir, "exe")).LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var uid = ReadUid(Path.Combine(dir, "status"));
        return new CallerIdentity(processId, null, exe, Verified: false, SameUser: uid is { } u && u == _hostUid && _hostUid >= 0);
    }

    private long? FindInode(IPEndPoint remote, IPEndPoint local)
    {
        foreach (var file in new[] { "tcp", "tcp6" })
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(Path.Combine(_procRoot, "net", file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            // The client's end is the row's local address (that process owns the socket we want).
            foreach (var row in ProcNet.ParseTcp(lines))
            {
                if (SameEndPoint(row.Local, remote) && SameEndPoint(row.Remote, local))
                {
                    return row.Inode;
                }
            }
        }

        return null;
    }

    private int? FindOwnerPid(long inode)
    {
        IEnumerable<string> pids;
        try
        {
            pids = Directory.EnumerateDirectories(_procRoot).Where(d => int.TryParse(Path.GetFileName(d), out _)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        foreach (var dir in pids)
        {
            try
            {
                foreach (var fd in Directory.EnumerateFileSystemEntries(Path.Combine(dir, "fd")))
                {
                    if (ProcNet.SocketInode(new FileInfo(fd).LinkTarget) == inode)
                    {
                        return int.Parse(Path.GetFileName(dir), System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another user's process, or one that just ended.
            }
        }

        return null;
    }

    private static bool SameEndPoint(IPEndPoint a, IPEndPoint b) =>
        a.Port == b.Port && Normalize(a.Address).Equals(Normalize(b.Address));

    private static IPAddress Normalize(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;

    /// <summary>The real uid from a <c>status</c> file ("Uid:\treal\teffective\t...").</summary>
    internal static int? ReadUid(string statusPath)
    {
        try
        {
            foreach (var line in File.ReadLines(statusPath))
            {
                if (line.StartsWith("Uid:", StringComparison.Ordinal))
                {
                    var f = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    return f.Length > 1 && int.TryParse(f[1], out var uid) ? uid : null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }
}
