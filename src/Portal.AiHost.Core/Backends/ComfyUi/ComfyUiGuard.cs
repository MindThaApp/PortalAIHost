using System.Net;
using System.Net.Sockets;

namespace Portal.AiHost.Core.Backends.ComfyUi;

/// <summary>
/// Address rules for ComfyUI: loopback (127.0.0.1, ::1, localhost) or private LAN addresses only
/// (RFC 1918 IPv4, link-local, RFC 4193 ULA / fe80:: link-local IPv6). Plain http only, never the host's own ports.
/// </summary>
public static class ComfyUiGuard
{
    public const string DefaultUrl = "http://127.0.0.1:8188";

    /// <summary>True for loopback or private LAN addresses; false for public internet addresses.</summary>
    public static bool IsAllowedAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.Equals(IPAddress.Loopback) || address.Equals(IPAddress.IPv6Loopback))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10 ||
                (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                (b[0] == 192 && b[1] == 168) ||
                (b[0] == 169 && b[1] == 254);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            // fc00::/7 (ULA) or fe80::/10 (link-local)
            return (b[0] & 0xFE) == 0xFC || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80);
        }

        return false;
    }

    /// <summary>
    /// Parses a ComfyUI URL (<c>http://host:port</c>). Accepts loopback or LAN IPs and hostnames (resolved and checked
    /// on connect). Rejects https, public IP literals, paths, query/fragment, and host ports.
    /// </summary>
    public static BackendAddress? Parse(string? text, out string? error)
    {
        error = null;
        var input = (text ?? "").Trim();
        if (input.Length is 0 or > 200 || !BackendText.IsDisplaySafe(input))
        {
            error = "Enter the ComfyUI address as http://127.0.0.1:8188 or a LAN address.";
            return null;
        }

        if (!input.Contains("://", StringComparison.Ordinal))
        {
            input = "http://" + input;
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            error = "Enter the ComfyUI address as http://127.0.0.1:8188 or a LAN address.";
            return null;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "https addresses are not supported. Use ComfyUI's plain http address on this PC or LAN.";
            return null;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            error = "Only http addresses on this PC or LAN are supported.";
            return null;
        }

        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            error = "The address must not contain a user name, query or fragment.";
            return null;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length > 0)
        {
            error = "Enter the address without a path, for example http://127.0.0.1:8188.";
            return null;
        }

        if (!LoopbackGuard.IsUsablePort(uri.Port))
        {
            error = "That port cannot be used.";
            return null;
        }

        var host = uri.Host.Trim('[', ']');
        if (IPAddress.TryParse(host, out var ip))
        {
            if (!IsAllowedAddress(ip))
            {
                error = "Only loopback (127.0.0.1) or local network (LAN) addresses are allowed.";
                return null;
            }

            host = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();
        }
        else if (host.Length > 63 || !host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.'))
        {
            error = "Enter the ComfyUI address as http://127.0.0.1:8188 or a LAN address.";
            return null;
        }

        return new BackendAddress(host.ToLowerInvariant(), uri.Port);
    }

    /// <summary>Resolves <paramref name="host"/> and verifies every returned IP is loopback or LAN.</summary>
    public static async Task<IPAddress[]> ResolveAllowedAsync(IHostResolver resolver, string host, CancellationToken ct)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await resolver.ResolveAsync(host, ct).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            throw new LoopbackRefusedException("The ComfyUI address could not be resolved.");
        }

        if (addresses.Length == 0 || addresses.Any(a => !IsAllowedAddress(a)))
        {
            throw new LoopbackRefusedException("The ComfyUI address does not point to this PC or LAN.");
        }

        return addresses;
    }

    /// <summary>HTTP handler that enforces loopback/LAN-only connections with no redirects, proxy, or cookies.</summary>
    public static SocketsHttpHandler CreateHandler(IHostResolver resolver, TimeSpan connectTimeout,
        Action<IPAddress, int>? onConnect = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            Proxy = null,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            MaxResponseHeadersLength = 64,
            MaxConnectionsPerServer = 8,
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = connectTimeout,
            ResponseDrainTimeout = TimeSpan.FromMilliseconds(200),
            MaxResponseDrainSize = 64 * 1024,
            ConnectCallback = async (context, ct) =>
            {
                var addresses = await ResolveAllowedAsync(resolver, context.DnsEndPoint.Host, ct).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(connectTimeout);
                Exception? last = null;
                foreach (var address in addresses)
                {
                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        onConnect?.Invoke(address, context.DnsEndPoint.Port);
                        await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), timeout.Token).ConfigureAwait(false);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                    {
                        socket.Dispose();
                        last = ex;
                        if (ct.IsCancellationRequested)
                        {
                            throw;
                        }

                        if (timeout.IsCancellationRequested)
                        {
                            break;
                        }
                    }
                }

                throw new HttpRequestException("ComfyUI is not answering on that address.", last);
            },
        };
    }
}
