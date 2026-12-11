using System.Net;

namespace Portal.AiHost.Core.Backends.A1111;

/// <summary>
/// Address rules for Automatic1111 / Forge: loopback (127.0.0.1, ::1, localhost) or private LAN addresses only
/// (RFC 1918 IPv4, link-local, RFC 4193 ULA / fe80:: link-local IPv6). Plain http only, never the host's own ports.
/// </summary>
public static class A1111Guard
{
    public const string DefaultUrl = "http://127.0.0.1:7860";

    /// <summary>True for loopback or private LAN addresses; false for public internet addresses.</summary>
    public static bool IsAllowedAddress(IPAddress address) => LoopbackGuard.IsAllowedAddress(address);

    /// <summary>
    /// Parses an Automatic1111 / Forge URL (<c>http://host:port</c>). Accepts loopback or LAN IPs and hostnames
    /// (resolved and checked on connect). Rejects https, public IP literals, paths, query/fragment, and host ports.
    /// </summary>
    public static BackendAddress? Parse(string? text, out string? error)
    {
        error = null;
        var input = (text ?? "").Trim();
        if (input.Length is 0 or > 200 || !BackendText.IsDisplaySafe(input))
        {
            error = "Enter the Automatic1111 / Forge address as http://127.0.0.1:7860 or a LAN address.";
            return null;
        }

        if (!input.Contains("://", StringComparison.Ordinal))
        {
            input = "http://" + input;
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            error = "Enter the Automatic1111 / Forge address as http://127.0.0.1:7860 or a LAN address.";
            return null;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "https addresses are not supported. Use the plain http address on this PC or LAN.";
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
            error = "Enter the address without a path, for example http://127.0.0.1:7860.";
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
            error = "Enter the Automatic1111 / Forge address as http://127.0.0.1:7860 or a LAN address.";
            return null;
        }

        return new BackendAddress(host.ToLowerInvariant(), uri.Port);
    }

    /// <summary>Resolves <paramref name="host"/> and verifies every returned IP is loopback or LAN.</summary>
    public static Task<IPAddress[]> ResolveAllowedAsync(IHostResolver resolver, string host, CancellationToken ct) =>
        LoopbackGuard.ResolveLoopbackAsync(resolver, host, ct);

    /// <summary>HTTP handler that enforces loopback/LAN-only connections with no redirects, proxy, or cookies.</summary>
    public static SocketsHttpHandler CreateHandler(IHostResolver resolver, TimeSpan connectTimeout,
        Action<IPAddress, int>? onConnect = null) =>
        LoopbackGuard.CreateHandler(resolver, connectTimeout, onConnect);
}
