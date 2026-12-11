using System.Net;
using System.Net.Sockets;
using Portal.AiHost.Core.HomeLab;

namespace Portal.AiHost.Core.Tests.HomeLab;

public sealed class HomeLabProbeTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpMethod> Methods { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Methods.Add(request.Method);
            return Task.FromResult(answer(request));
        }
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage();
        }
    }

    private static HomeLabService Web(string? expect = null) =>
        new() { Id = "w", Name = "Web", Probe = HomeLabProbeKinds.Http, Address = "http://media.example.test/status", ExpectText = expect };

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    [Theory]
    [InlineData(200, true)]
    [InlineData(302, true)]
    [InlineData(399, true)]
    [InlineData(404, false)]
    [InlineData(500, false)]
    public async Task Http_is_up_for_status_200_to_399(int status, bool up)
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage((HttpStatusCode)status));
        using var probe = new HttpHomeLabProbe(handler);
        var r = await probe.ProbeAsync(Web(), Wait, CancellationToken.None);
        Assert.Equal(up, r.Success);
        Assert.Equal([HttpMethod.Get], handler.Methods);
    }

    [Fact]
    public async Task Http_checks_the_expected_text()
    {
        using var probe = new HttpHomeLabProbe(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("all systems ok") }));
        Assert.True((await probe.ProbeAsync(Web("systems ok"), Wait, CancellationToken.None)).Success);
        Assert.False((await probe.ProbeAsync(Web("maintenance"), Wait, CancellationToken.None)).Success);
    }

    [Fact]
    public async Task Http_failure_to_connect_is_down_with_a_calm_reason()
    {
        using var probe = new HttpHomeLabProbe(new FakeHandler(_ => throw new HttpRequestException("secret internals")));
        var r = await probe.ProbeAsync(Web(), Wait, CancellationToken.None);
        Assert.False(r.Success);
        Assert.DoesNotContain("internals", r.Error);
    }

    [Fact]
    public async Task Http_times_out()
    {
        using var probe = new HttpHomeLabProbe(new HangingHandler());
        var r = await probe.ProbeAsync(Web(), TimeSpan.FromMilliseconds(50), CancellationToken.None);
        Assert.False(r.Success);
    }

    [Fact]
    public async Task Cancelling_stops_the_probe_with_an_exception()
    {
        using var probe = new HttpHomeLabProbe(new HangingHandler());
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probe.ProbeAsync(Web(), TimeSpan.FromSeconds(30), cts.Token));
    }

    [Fact]
    public async Task Tcp_is_up_for_a_listening_loopback_port_and_down_for_a_closed_one()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port;
        try
        {
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var open = new HomeLabService { Id = "t", Name = "T", Probe = HomeLabProbeKinds.Tcp, Address = "127.0.0.1", Port = port };
            var up = await new TcpHomeLabProbe().ProbeAsync(open, Wait, CancellationToken.None);
            Assert.True(up.Success);
        }
        finally
        {
            listener.Stop();
        }

        var closed = new HomeLabService { Id = "t", Name = "T", Probe = HomeLabProbeKinds.Tcp, Address = "127.0.0.1", Port = port };
        Assert.False((await new TcpHomeLabProbe().ProbeAsync(closed, Wait, CancellationToken.None)).Success);
    }

    [Fact]
    public async Task The_dispatcher_answers_down_for_an_unknown_kind()
    {
        using var probes = new HomeLabProbes();
        var bad = new HomeLabService { Id = "x", Name = "X", Probe = "nope", Address = "x" };
        Assert.False((await probes.ProbeAsync(bad, Wait, CancellationToken.None)).Success);
    }

    private sealed class RecordingTcp : IHomeLabProbe
    {
        public int Calls { get; private set; }

        public Task<HomeLabProbeResult> ProbeAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(HomeLabProbeResult.Up(TimeSpan.FromMilliseconds(3)));
        }
    }

    [Fact]
    public async Task Ping_with_an_unusable_address_is_down_without_trying_tcp()
    {
        var tcp = new RecordingTcp();
        var ping = new PingHomeLabProbe(tcp);
        var s = new HomeLabService { Id = "p", Name = "P", Probe = HomeLabProbeKinds.Ping, Address = "" };
        var r = await ping.ProbeAsync(s, Wait, CancellationToken.None);
        Assert.False(r.Success);
        Assert.Equal(0, tcp.Calls);
    }
}
