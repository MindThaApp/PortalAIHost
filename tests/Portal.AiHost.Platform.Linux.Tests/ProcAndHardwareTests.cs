using System.Net;

namespace Portal.AiHost.Platform.Linux.Tests;

public sealed class ProcAndHardwareTests
{
    private const string Tcp = """
          sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode
           0: 0100007F:A4F2 0100007F:A2B0 01 00000000:00000000 00:00000000 00000000  1000        0 12345 1 0000000000000000 20 4 30 10 -1
           1: 0100007F:A2B0 0100007F:A4F2 01 00000000:00000000 00:00000000 00000000  1001        0 67890 1 0000000000000000 20 4 30 10 -1
        """;

    [LinuxFact]
    public void Tcp_rows_parse_with_addresses_ports_uid_and_inode()
    {
        var rows = ProcNet.ParseTcp(Tcp.Split('\n')).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(new IPEndPoint(IPAddress.Loopback, 0xA4F2), rows[0].Local);
        Assert.Equal(new IPEndPoint(IPAddress.Loopback, 0xA2B0), rows[0].Remote);
        Assert.Equal(12345, rows[0].Inode);
        Assert.Equal(1000, rows[0].Uid);
    }

    [LinuxFact]
    public void Ipv6_loopback_parses()
    {
        Assert.True(ProcNet.TryEndPoint("00000000000000000000000001000000:1F90", out var ep));
        Assert.Equal(new IPEndPoint(IPAddress.IPv6Loopback, 8080), ep);
        Assert.False(ProcNet.TryEndPoint("zz:1", out _));
        Assert.False(ProcNet.TryEndPoint("0100007F", out _));
    }

    [LinuxFact]
    public void Socket_inode_from_link_target()
    {
        Assert.Equal(55, ProcNet.SocketInode("socket:[55]"));
        Assert.Null(ProcNet.SocketInode("pipe:[55]"));
        Assert.Null(ProcNet.SocketInode(null));
        Assert.Null(ProcNet.SocketInode("socket:[x]"));
    }

    [LinuxFact]
    public void Resolver_refuses_a_non_loopback_peer_and_unknown_connection()
    {
        using var s = new Scratch();
        s.Write("self/status", "Uid:\t1000\t1000\t1000\t1000\n");
        s.Write("net/tcp", Tcp);
        var r = new LinuxCallerIdentityResolver(s.Path);
        Assert.Null(r.Resolve(new IPEndPoint(IPAddress.Parse("192.0.2.5"), 5000), new IPEndPoint(IPAddress.Loopback, 41870)));
        Assert.Null(r.Resolve(new IPEndPoint(IPAddress.Loopback, 1), new IPEndPoint(IPAddress.Loopback, 2)));
    }

    [LinuxFact]
    public void Resolver_finds_the_owner_only_when_the_socket_uid_matches_the_process_uid()
    {
        using var s = new Scratch();
        s.Write("self/status", "Uid:\t1000\t1000\t1000\t1000\n");
        s.Write("net/tcp", Tcp);
        s.Write("43/status", "Uid:\t1000\t1000\t1000\t1000\n");
        Directory.CreateDirectory(s.Combine("43", "fd"));
        File.CreateSymbolicLink(s.Combine("43", "fd", "7"), "socket:[12345]");
        File.CreateSymbolicLink(s.Combine("43", "exe"), "/usr/bin/Some-App");
        var r = new LinuxCallerIdentityResolver(s.Path);
        var client = new IPEndPoint(IPAddress.Loopback, 0xA4F2);
        var server = new IPEndPoint(IPAddress.Loopback, 0xA2B0);

        var found = r.Resolve(client, server);
        Assert.NotNull(found);
        Assert.Equal(43, found!.ProcessId);
        Assert.Equal("/usr/bin/Some-App", found.ExePath);
        Assert.True(found.SameUser);

        // The row says uid 1000; a process running as another uid holding that inode is not trusted.
        s.Write("43/status", "Uid:\t1001\t1001\t1001\t1001\n");
        Assert.Null(r.Resolve(client, server));
    }

    [LinuxFact]
    public void Resolver_refuses_when_no_process_holds_the_socket()
    {
        using var s = new Scratch();
        s.Write("self/status", "Uid:\t1000\t1000\t1000\t1000\n");
        s.Write("net/tcp", Tcp);
        s.Write("43/status", "Uid:\t1000\t1000\t1000\t1000\n");
        Directory.CreateDirectory(s.Combine("43", "fd"));
        File.CreateSymbolicLink(s.Combine("43", "fd", "7"), "socket:[99999]");
        var r = new LinuxCallerIdentityResolver(s.Path);
        Assert.Null(r.Resolve(new IPEndPoint(IPAddress.Loopback, 0xA4F2), new IPEndPoint(IPAddress.Loopback, 0xA2B0)));
    }

    [LinuxFact]
    public void Uid_is_read_from_status()
    {
        using var s = new Scratch();
        var p = s.Write("status", "Name:\tx\nUid:\t1001\t1001\t1001\t1001\n");
        Assert.Equal(1001, LinuxCallerIdentityResolver.ReadUid(p));
        Assert.Null(LinuxCallerIdentityResolver.ReadUid(s.Combine("nope")));
    }

    [LinuxFact]
    public void Describe_marks_other_users_and_never_verified()
    {
        using var s = new Scratch();
        s.Write("self/status", "Uid:\t1000\t1000\t1000\t1000\n");
        s.Write("42/status", "Uid:\t1001\t1001\t1001\t1001\n");
        s.Write("43/status", "Uid:\t1000\t1000\t1000\t1000\n");
        var r = new LinuxCallerIdentityResolver(s.Path);
        Assert.False(r.Describe(42).SameUser);
        var same = r.Describe(43);
        Assert.True(same.SameUser);
        Assert.False(same.Verified);
        Assert.False(same.PortalApp);
    }

    [LinuxFact]
    public void Meminfo_reports_total_and_available()
    {
        using var s = new Scratch();
        s.Write("meminfo", "MemTotal:       16000000 kB\nMemFree:         1000000 kB\nMemAvailable:    9000000 kB\n");
        Assert.Equal((16000000L * 1024, 9000000L * 1024), LinuxHardwareProbe.ReadMemInfo(s.Path));
        Assert.Equal((0L, 0L), LinuxHardwareProbe.ReadMemInfo(s.Combine("none")));
    }

    [LinuxFact]
    public async Task Gpus_are_read_from_drm_fixture_and_connectors_are_skipped()
    {
        using var s = new Scratch();
        s.Write("sys/class/drm/card0/device/vendor", "0x1002\n");
        s.Write("sys/class/drm/card0/device/device", "0x1586\n");
        s.Write("sys/class/drm/card0/device/mem_info_vram_total", "536870912\n");
        s.Write("sys/class/drm/card0/device/mem_info_vram_used", "1000\n");
        s.Write("sys/class/drm/card0/device/mem_info_gtt_total", "68719476736\n");
        s.Write("sys/class/drm/card0/device/mem_info_gtt_used", "0\n");
        s.Write("sys/class/drm/card0/device/uevent", "PCI_SLOT_NAME=0000:c5:00.0\n");
        s.Write("sys/class/drm/card0-HDMI-A-1/status", "connected\n");
        s.Write("sys/class/drm/card1/device/vendor", "0x10de\n");
        s.Write("sys/class/drm/card1/device/device", "0x2684\n");
        s.Write("sys/class/drm/card1/device/mem_info_vram_total", "25769803776\n");
        s.Write("sys/class/drm/card1/device/mem_info_vram_vendor", "samsung\n");
        s.Write("proc/meminfo", "MemTotal: 131072 kB\nMemAvailable: 65536 kB\n");
        var probe = new LinuxHardwareProbe(["/"], s.Combine("proc"), s.Combine("sys"), _ => null);
        var hw = await probe.ProbeAsync(CancellationToken.None);
        Assert.Equal("linux", hw.Os);
        Assert.Equal(2, hw.Gpus.Count);
        var apu = hw.Gpus[0];
        Assert.Equal("amd", apu.Vendor);
        Assert.True(apu.IsUnifiedMemory);
        Assert.Equal(68719476736, apu.SharedMemoryBytes);
        Assert.Equal("pci:0000:c5:00.0", apu.LuidOrId);
        var dgpu = hw.Gpus[1];
        Assert.Equal("nvidia", dgpu.Vendor);
        Assert.False(dgpu.IsUnifiedMemory);
        Assert.Equal(25769803776, dgpu.VramBytes);
        Assert.Equal(16, hw.Fingerprint.Length);
        Assert.Equal(131072L * 1024, probe.GetMemory().TotalRamBytes);
    }

    [LinuxFact]
    public void Unified_override_marks_every_gpu()
    {
        using var s = new Scratch();
        s.Write("sys/class/drm/card0/device/vendor", "0x1002\n");
        s.Write("sys/class/drm/card0/device/mem_info_vram_vendor", "samsung\n");
        s.Write("sys/class/drm/card0/device/mem_info_vram_total", "1\n");
        Assert.False(LinuxHardwareProbe.ReadGpus(s.Combine("sys"), forceUnified: false)[0].IsIntegrated);
        Assert.True(LinuxHardwareProbe.ReadGpus(s.Combine("sys"), forceUnified: true)[0].IsIntegrated);
    }

    [LinuxFact]
    public void Battery_needs_discharging_and_no_mains()
    {
        using var s = new Scratch();
        s.Write("class/power_supply/BAT0/type", "Battery\n");
        s.Write("class/power_supply/BAT0/status", "Discharging\n");
        s.Write("class/power_supply/AC/type", "Mains\n");
        s.Write("class/power_supply/AC/online", "0\n");
        Assert.True(LinuxHardwareProbe.ReadBattery(s.Path));
        s.Write("class/power_supply/AC/online", "1\n");
        Assert.False(LinuxHardwareProbe.ReadBattery(s.Path));
        Assert.False(LinuxHardwareProbe.ReadBattery(s.Combine("none")));
    }

    [LinuxFact]
    public void Usage_probe_reads_statm_and_stat_with_odd_names()
    {
        using var s = new Scratch();
        s.Write("77/statm", "5000 250 10 1 0 100 0\n");
        s.Write("77/stat", "77 (llama (x) server) S 1 77 77 0 -1 4194560 100 0 0 0 300 200 0 0 20 0 4 0 100 1000 250 18446744073709551615\n");
        var u = new LinuxProcessUsageProbe(s.Path, 4096, 100).Read(77);
        Assert.NotNull(u);
        Assert.Equal(250L * 4096, u!.Value.RamBytes);
        Assert.Equal(TimeSpan.FromSeconds(5), u.Value.CpuTime);
        Assert.Null(new LinuxProcessUsageProbe(s.Path).Read(78));
    }
}
