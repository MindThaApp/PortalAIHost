using System.Net;

namespace Portal.AiHost.Core.Cloud;

/// <summary>
/// The address check for cloud calls. It is separate from ComfyUiGuard and LoopbackGuard, which stay strict for local
/// endpoints: a cloud call is https only, and the API call may only reach the one host the provider is configured for.
/// </summary>
public static class CloudGuard
{
    /// <summary>The provider's API address: https, exactly <paramref name="allowedHost"/>, no user info, no odd port.</summary>
    public static Uri? ParseApi(string? address, string allowedHost, out string? error)
    {
        error = null;
        if (!TryParse(address, out var uri, out error))
        {
            return null;
        }

        if (!string.Equals(uri!.IdnHost, allowedHost, StringComparison.OrdinalIgnoreCase))
        {
            error = "That is not the provider's address.";
            return null;
        }

        return uri;
    }

    /// <summary>
    /// A result address the provider hands back: https, a public host name or address. Loopback, private and link-local
    /// addresses (and plain names such as <c>localhost</c>) are refused, so a hostile reply cannot aim the Host at the LAN.
    /// </summary>
    public static Uri? ParseDownload(string? address, out string? error)
    {
        if (!TryParse(address, out var uri, out error))
        {
            return null;
        }

        var host = uri!.IdnHost;
        if (IPAddress.TryParse(host, out var ip))
        {
            if (IsPrivate(ip))
            {
                error = "The result address is not a public address.";
                return null;
            }
        }
        else if (!host.Contains('.') || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
                 host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase) ||
                 host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            error = "The result address is not a public address.";
            return null;
        }

        return uri;
    }

    private static bool TryParse(string? address, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;
        if (string.IsNullOrWhiteSpace(address) || address.Length > 2048 ||
            !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var parsed))
        {
            error = "The address is not valid.";
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttps)
        {
            error = "Cloud addresses must use https.";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo) || (!parsed.IsDefaultPort))
        {
            error = "The address must not carry a user name or a port.";
            return false;
        }

        uri = parsed;
        return true;
    }

    private static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.IsIPv6LinkLocal ||
            ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal)
        {
            return true;
        }

        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 0 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) ||
               (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and <= 127);
    }
}
