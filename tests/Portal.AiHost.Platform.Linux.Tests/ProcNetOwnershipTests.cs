using System.Net;

namespace Portal.AiHost.Platform.Linux.Tests;

/// <summary>Who owns a loopback listener or connection, decided from <c>/proc/net/tcp</c> rows (pure logic, any OS).</summary>
public sealed class ProcNetOwnershipTests
{
    // Port 41880 = 0xA398. Rows: header, then (sl local remote st ... uid timeout inode).
    private static string Row(string local, string remote, string state, int uid, long inode) =>
        $"   0: {local} {remote} {state} 00000000:00000000 00:00000000 00000000  {uid}        0 {inode} 1 0000000000000000 20 4 30 10 -1";

    private const string Header = "  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode";

    private static List<ProcNet.TcpRow> Rows(params string[] rows) => ProcNet.ParseTcp([Header, .. rows]).ToList();

    [Fact]
    public void State_is_parsed()
    {
        var rows = Rows(Row("0100007F:A398", "00000000:0000", "0A", 1000, 1));
        Assert.Equal(ProcNet.ListenState, rows[0].State);
    }

    [Fact]
    public void Our_loopback_listener_is_ours()
    {
        var rows = Rows(Row("0100007F:A398", "00000000:0000", "0A", 1000, 1));
        Assert.Equal(ProcNet.ListenerOwner.Ours, ProcNet.LoopbackListenerOwner(rows, 41880, 1000));
    }

    [Fact]
    public void Another_users_listener_is_refused()
    {
        var rows = Rows(Row("0100007F:A398", "00000000:0000", "0A", 1001, 1));
        Assert.Equal(ProcNet.ListenerOwner.OtherUser, ProcNet.LoopbackListenerOwner(rows, 41880, 1000));
    }

    [Fact]
    public void A_wildcard_listener_of_another_user_counts_even_beside_ours()
    {
        var rows = Rows(
            Row("0100007F:A398", "00000000:0000", "0A", 1000, 1),
            Row("00000000:A398", "00000000:0000", "0A", 1001, 2));
        Assert.Equal(ProcNet.ListenerOwner.OtherUser, ProcNet.LoopbackListenerOwner(rows, 41880, 1000));

        // tcp6 "::" (dual stack) also takes 127.0.0.1 connections.
        var v6 = Rows(Row("00000000000000000000000000000000:A398", "00000000000000000000000000000000:0000", "0A", 1001, 3));
        Assert.Equal(ProcNet.ListenerOwner.OtherUser, ProcNet.LoopbackListenerOwner(v6, 41880, 1000));
    }

    [Fact]
    public void Nothing_listening_or_other_ports_and_states_are_none()
    {
        var rows = Rows(
            Row("0100007F:A399", "00000000:0000", "0A", 1001, 1), // other port
            Row("0100007F:A398", "0100007F:C000", "01", 1001, 2), // established, not a listener
            Row("0200007F:A398", "00000000:0000", "0A", 1001, 3)); // 127.0.0.2 is not reached at 127.0.0.1
        Assert.Equal(ProcNet.ListenerOwner.None, ProcNet.LoopbackListenerOwner(rows, 41880, 1000));
    }

    [Fact]
    public void Server_side_uid_of_an_established_connection()
    {
        var server = new IPEndPoint(IPAddress.Loopback, 41880);
        var client = new IPEndPoint(IPAddress.Loopback, 0xC000);
        var rows = Rows(
            Row("0100007F:A398", "00000000:0000", "0A", 1000, 1),
            Row("0100007F:C000", "0100007F:A398", "01", 1000, 2), // the client's own end
            Row("0100007F:A398", "0100007F:C000", "01", 1001, 3)); // the accepted end, owned by the listener's user
        Assert.Equal(1001, ProcNet.ServerSideUid(rows, server, client));
        Assert.Null(ProcNet.ServerSideUid(rows, server, new IPEndPoint(IPAddress.Loopback, 1)));
    }

    [Fact]
    public void Mapped_ipv4_compares_equal()
    {
        Assert.True(ProcNet.SameEndPoint(new IPEndPoint(IPAddress.Parse("::ffff:127.0.0.1"), 5), new IPEndPoint(IPAddress.Loopback, 5)));
        Assert.False(ProcNet.SameEndPoint(new IPEndPoint(IPAddress.Loopback, 6), new IPEndPoint(IPAddress.Loopback, 5)));
    }
}
