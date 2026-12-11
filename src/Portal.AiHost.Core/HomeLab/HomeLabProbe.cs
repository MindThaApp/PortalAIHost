using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Portal.AiHost.Core.HomeLab;

/// <summary>What one probe found.</summary>
/// <param name="Success">The service answered the way it should.</param>
/// <param name="RoundTrip">How long the answer took.</param>
/// <param name="Error">One short plain reason when it failed; never a raw exception text.</param>
public readonly record struct HomeLabProbeResult(bool Success, TimeSpan RoundTrip, string? Error = null)
{
    public static HomeLabProbeResult Up(TimeSpan roundTrip) => new(true, roundTrip);

    public static HomeLabProbeResult Down(string reason) => new(false, TimeSpan.Zero, reason);
}

/// <summary>The only thing the host does to a service: one read-only check. Tests use a fake.</summary>
public interface IHomeLabProbe
{
    /// <summary>Checks the service once. Never throws for an unreachable service; cancellation propagates.</summary>
    Task<HomeLabProbeResult> ProbeAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct);
}

/// <summary>Dispatches to the http, tcp or ping probe by <see cref="HomeLabService.Probe"/>.</summary>
public sealed class HomeLabProbes : IHomeLabProbe, IDisposable
{
    private readonly HttpHomeLabProbe _http = new();
    private readonly TcpHomeLabProbe _tcp = new();
    private readonly PingHomeLabProbe _ping;

    public HomeLabProbes() => _ping = new PingHomeLabProbe(_tcp);

    public Task<HomeLabProbeResult> ProbeAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct) =>
        service.Probe switch
        {
            HomeLabProbeKinds.Http => _http.ProbeAsync(service, timeout, ct),
            HomeLabProbeKinds.Tcp => _tcp.ProbeAsync(service, timeout, ct),
            HomeLabProbeKinds.Ping => _ping.ProbeAsync(service, timeout, ct),
            _ => Task.FromResult(HomeLabProbeResult.Down("Unknown check.")),
        };

    public void Dispose() => _http.Dispose();
}

/// <summary>GET the address; up when the status is 200 to 399 and the body holds the expected text, when one is set.</summary>
public sealed class HttpHomeLabProbe : IHomeLabProbe, IDisposable
{
    private const int MaxBodyBytes = 64 * 1024;
    private readonly HttpClient _client;

    public HttpHomeLabProbe(HttpMessageHandler? handler = null)
    {
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("PortalAIHost-HomeLab");
    }

    public async Task<HomeLabProbeResult> ProbeAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var watch = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, service.Address.Trim());
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status is < 200 or > 399)
            {
                return HomeLabProbeResult.Down($"It answered with status {status}.");
            }

            if (!string.IsNullOrEmpty(service.ExpectText))
            {
                var body = await ReadBodyAsync(response, cts.Token).ConfigureAwait(false);
                if (!body.Contains(service.ExpectText, StringComparison.Ordinal))
                {
                    return HomeLabProbeResult.Down("It answered, but not with the expected text.");
                }
            }

            return HomeLabProbeResult.Up(watch.Elapsed);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return HomeLabProbeResult.Down("No answer in time.");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException)
        {
            return HomeLabProbeResult.Down("Cannot reach it. It may be switched off.");
        }
    }

    private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[MaxBodyBytes];
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false);
            if (n == 0)
            {
                break;
            }

            total += n;
        }

        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    public void Dispose() => _client.Dispose();
}

/// <summary>Opens a TCP connection to host and port and closes it at once.</summary>
public sealed class TcpHomeLabProbe : IHomeLabProbe
{
    public Task<HomeLabProbeResult> ProbeAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct) =>
        ConnectAsync(service.Host, service.Port ?? 0, timeout, ct);

    internal static async Task<HomeLabProbeResult> ConnectAsync(string host, int port, TimeSpan timeout, CancellationToken ct)
    {
        if (port is < 1 or > 65535 || string.IsNullOrEmpty(host))
        {
            return HomeLabProbeResult.Down("The address or port is not valid.");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var watch = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            return HomeLabProbeResult.Up(watch.Elapsed);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return HomeLabProbeResult.Down("No answer in time.");
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException)
        {
            return HomeLabProbeResult.Down("Cannot reach it. It may be switched off.");
        }
    }
}

/// <summary>One ICMP echo. When ICMP is blocked or not allowed it falls back to a TCP check on the service port, if it has one.</summary>
public sealed class PingHomeLabProbe(IHomeLabProbe tcp) : IHomeLabProbe
{
    public async Task<HomeLabProbeResult> ProbeAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct)
    {
        var host = service.Host;
        if (string.IsNullOrEmpty(host))
        {
            return HomeLabProbeResult.Down("The address is not valid.");
        }

        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(host, timeout, cancellationToken: ct).ConfigureAwait(false);
            if (reply.Status == IPStatus.Success)
            {
                return HomeLabProbeResult.Up(TimeSpan.FromMilliseconds(reply.RoundtripTime));
            }

            if (reply.Status == IPStatus.TimedOut)
            {
                return await FallbackAsync(service, timeout, ct, "No answer in time.").ConfigureAwait(false);
            }

            return await FallbackAsync(service, timeout, ct, "Cannot reach it. It may be switched off.").ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PingException or InvalidOperationException or SocketException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            return await FallbackAsync(service, timeout, ct, "Cannot reach it. It may be switched off.").ConfigureAwait(false);
        }
    }

    private async Task<HomeLabProbeResult> FallbackAsync(HomeLabService service, TimeSpan timeout, CancellationToken ct, string reason)
    {
        if (service.Port is null)
        {
            return HomeLabProbeResult.Down(reason);
        }

        return await tcp.ProbeAsync(service, timeout, ct).ConfigureAwait(false);
    }
}
