using System.Net;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;

namespace Portal.AiHost.Platform.Linux;

/// <summary>
/// Maps a loopback TCP connection to the calling process: the connection's socket inode comes from
/// <c>/proc/net/tcp</c>, the owning process from the <c>/proc/&lt;pid&gt;/fd</c> links. There are no packages on Linux, so a
/// caller is never "verified" or a Portal app; it is identified by its exe path and by whether it runs as the same user.
/// Fails closed: when no owner is found, when the socket's uid in <c>/proc/net/tcp</c> differs from the owning process's
/// uid, or when the process no longer holds the socket after its exe was read (a recycled pid), the request is refused.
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

        var row = FindRow(remote, local);
        if (row is null)
        {
            return null;
        }

        if (FindOwnerPid(row.Inode) is not { } pid)
        {
            return null;
        }

        var (identity, uid) = DescribeWithUid(pid);

        // The socket must belong to the same user as the process we found, and that process must still hold the socket
        // after its exe link was read: otherwise the pid may have ended and been reused by another program in between.
        return uid is { } u && u == row.Uid && ProcessHoldsInode(PidFolder(pid), row.Inode) ? identity : null;
    }

    public CallerIdentity Describe(int processId) => DescribeWithUid(processId).Identity;

    private (CallerIdentity Identity, int? Uid) DescribeWithUid(int processId)
    {
        var dir = PidFolder(processId);
        string? exe = null;
        try
        {
            exe = new FileInfo(Path.Combine(dir, "exe")).LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var uid = ReadUid(Path.Combine(dir, "status"));
        return (new CallerIdentity(processId, null, exe, Verified: false, SameUser: uid is { } u && u == _hostUid && _hostUid >= 0), uid);
    }

    private string PidFolder(int pid) => Path.Combine(_procRoot, pid.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private ProcNet.TcpRow? FindRow(IPEndPoint remote, IPEndPoint local) =>
        // The client's end is the row's local address (that process owns the socket we want).
        ProcNet.ReadTcpRows(_procRoot).FirstOrDefault(row => ProcNet.SameEndPoint(row.Local, remote) && ProcNet.SameEndPoint(row.Remote, local));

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
            if (ProcessHoldsInode(dir, inode))
            {
                return int.Parse(Path.GetFileName(dir), System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    private static bool ProcessHoldsInode(string pidFolder, long inode)
    {
        try
        {
            foreach (var fd in Directory.EnumerateFileSystemEntries(Path.Combine(pidFolder, "fd")))
            {
                if (ProcNet.SocketInode(new FileInfo(fd).LinkTarget) == inode)
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another user's process, or one that just ended.
        }

        return false;
    }

    private static IPAddress Normalize(IPAddress a) => ProcNet.Normalize(a);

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
