using System.Net;
using Portal.AiHost.Contracts;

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

    internal const int MaxDownloadRedirects = 3;

    /// <summary>
    /// Downloads result bytes from <paramref name="url"/> without following redirects automatically.
    /// Each redirect hop is checked with <see cref="ParseDownload"/> and <paramref name="isAllowedHost"/> before the next request is sent.
    /// </summary>
    internal static async Task<byte[]> DownloadBytesAsync(
        HttpClient http,
        string? url,
        int maxBytes,
        CancellationToken ct,
        Func<string, bool>? isAllowedHost = null,
        Func<string, bool>? isAllowedContentType = null)
    {
        var currentUri = ValidateDownloadUri(url, isAllowedHost);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(10));

        for (var redirects = 0; ; redirects++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, currentUri);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);

            if (resp.RequestMessage?.RequestUri is { } actualUri &&
                actualUri != currentUri &&
                (ParseDownload(actualUri.AbsoluteUri, out _) is null || (isAllowedHost is not null && !isAllowedHost(actualUri.IdnHost))))
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result host is not allowed.");
            }

            if (IsRedirectStatus(resp.StatusCode))
            {
                if (redirects >= MaxDownloadRedirects)
                {
                    throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result redirected too many times.");
                }

                currentUri = ResolveRedirectTarget(currentUri, resp, isAllowedHost);
                continue;
            }

            if (!resp.IsSuccessStatusCode)
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed,
                    $"The result could not be downloaded (HTTP {(int)resp.StatusCode}).");
            }

            if (isAllowedContentType is not null &&
                resp.Content.Headers.ContentType?.MediaType is { Length: > 0 } mediaType &&
                !isAllowedContentType(mediaType))
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result is not a video file.");
            }

            if (resp.Content.Headers.ContentLength is > 0 && resp.Content.Headers.ContentLength > maxBytes)
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result is too large.");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + read > maxBytes)
                {
                    throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result is too large.");
                }

                ms.Write(buffer, 0, read);
            }

            return ms.ToArray();
        }
    }

    private static Uri ValidateDownloadUri(string? url, Func<string, bool>? isAllowedHost)
    {
        var uri = ParseDownload(url, out var error)
            ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed, error ?? "The result address is not valid.");
        if (isAllowedHost is not null && !isAllowedHost(uri.IdnHost))
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result host is not allowed.");
        }

        return uri;
    }

    private static Uri ResolveRedirectTarget(Uri currentUri, HttpResponseMessage resp, Func<string, bool>? isAllowedHost)
    {
        var location = resp.Headers.Location
            ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed,
                $"The result could not be downloaded (HTTP {(int)resp.StatusCode}).");

        if (location.IsAbsoluteUri)
        {
            return ValidateDownloadUri(location.AbsoluteUri, isAllowedHost);
        }

        if (!Uri.TryCreate(currentUri, location, out var resolved))
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The result address is not valid.");
        }

        return ValidateDownloadUri(resolved.AbsoluteUri, isAllowedHost);
    }

    private static bool IsRedirectStatus(HttpStatusCode statusCode) => statusCode is
        HttpStatusCode.MovedPermanently or
        HttpStatusCode.Found or
        HttpStatusCode.SeeOther or
        HttpStatusCode.TemporaryRedirect or
        HttpStatusCode.PermanentRedirect;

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
