using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Portal.AiHost.Core.Backends;

/// <summary>Resolves a host name to addresses. Injectable so tests can make a name resolve anywhere.</summary>
public interface IHostResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct);
}

/// <summary>The system resolver. An IP literal is returned as it is, without a lookup.</summary>
public sealed class SystemHostResolver : IHostResolver
{
    public static SystemHostResolver Instance { get; } = new();

    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct) =>
        IPAddress.TryParse(host.Trim('[', ']'), out var ip) ? Task.FromResult(new[] { ip }) : Dns.GetHostAddressesAsync(host, ct);
}

/// <summary>A backend address the user typed, after the shape checks: <c>http://host:port</c>.</summary>
public sealed record BackendAddress(string Host, int Port)
{
    /// <summary>The stored and shown form, for example <c>http://127.0.0.1:11434</c>.</summary>
    public string Origin => "http://" + (Host.Contains(':', StringComparison.Ordinal) ? "[" + Host + "]" : Host) + ":" +
        Port.ToString(CultureInfo.InvariantCulture);

    /// <summary>True when this address targets another machine on the LAN rather than loopback on this PC.</summary>
    public bool IsRemote => !LoopbackGuard.IsLoopbackHost(Host);

    public Uri Resolve(string path) => new(Origin + path, UriKind.Absolute);
}

/// <summary>Refused by the loopback guard. The message is fixed text; it never carries a reply body or a key.</summary>
public sealed class LoopbackRefusedException(string message) : Exception(message);

/// <summary>
/// The address rules for external backends (docs/design/external-backends.md 2.2 and 2.4.9): only 127.0.0.1 and ::1,
/// checked again after name resolution on every connection, plain http only in version 1, never the host's own ports.
/// The HTTP client built here follows no redirects, uses no proxy, sends no cookies and does not decompress.
/// </summary>
public static class LoopbackGuard
{
    /// <summary>The host's own API port range: a backend pointing there would loop back into the host.</summary>
    public const int HostPortFirst = 41890;
    public const int HostPortLast = 41899;

    public static bool IsUsablePort(int port) => port is > 0 and <= 65535 && port is not (>= HostPortFirst and <= HostPortLast);

    /// <summary>True only for 127.0.0.1 and ::1 (an IPv4-mapped 127.0.0.1 counts as 127.0.0.1).</summary>
    public static bool IsLoopbackAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.Equals(IPAddress.Loopback) || address.Equals(IPAddress.IPv6Loopback);
    }

    /// <summary>True for the well-known cloud instance-metadata endpoints: 169.254.169.254, 169.254.170.2 and fd00:ec2::254. These stay blocked even though the rest of link-local is allowed.</summary>
    public static bool IsCloudMetadataAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.Equals(MetadataV4A) || address.Equals(MetadataV4B) || address.Equals(MetadataV6);
    }

    private static readonly IPAddress MetadataV4A = IPAddress.Parse("169.254.169.254");
    private static readonly IPAddress MetadataV4B = IPAddress.Parse("169.254.170.2");
    private static readonly IPAddress MetadataV6 = IPAddress.Parse("fd00:ec2::254");

    /// <summary>True for RFC1918 private IPv4, IPv4/IPv6 link-local, and IPv6 unique-local (fc00::/7) LAN addresses.</summary>
    public static bool IsPrivateLanAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IsCloudMetadataAddress(address)) return false;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> b = stackalloc byte[4];
            if (!address.TryWriteBytes(b, out _)) return false;
            return b[0] == 10 ||
                (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                (b[0] == 192 && b[1] == 168) ||
                (b[0] == 169 && b[1] == 254);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal) return true;
            Span<byte> b = stackalloc byte[16];
            if (!address.TryWriteBytes(b, out _)) return false;
            return (b[0] & 0xFE) == 0xFC;
        }

        return false;
    }

    /// <summary>True for loopback (127.0.0.1, ::1) or private LAN addresses (RFC1918, link-local, ULA). Never public internet.</summary>
    public static bool IsAllowedAddress(IPAddress address) => IsLoopbackAddress(address) || IsPrivateLanAddress(address);

    /// <summary>True when <paramref name="host"/> is a loopback literal or <c>localhost</c>.</summary>
    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var trimmed = host.Trim().Trim('[', ']');
        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(trimmed, out var ip) && IsLoopbackAddress(ip);
    }

    /// <summary>
    /// Checks the shape of a typed address. Accepts <c>http://host:port</c>, optionally ending in <c>/</c> or <c>/v1</c>.
    /// The host may be a name (it is resolved and checked when used) or 127.0.0.1 / ::1. Returns null and a reason
    /// otherwise.
    /// </summary>
    public static BackendAddress? Parse(string? text, out string? error)
    {
        error = null;
        var input = (text ?? "").Trim();
        if (input.Length is 0 or > 200 || !BackendText.IsDisplaySafe(input))
        {
            error = "Enter the address as http://127.0.0.1:<port>.";
            return null;
        }

        if (!input.Contains("://", StringComparison.Ordinal))
        {
            input = "http://" + input;
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            error = "Enter the address as http://127.0.0.1:<port>.";
            return null;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "https addresses are not supported yet. Use the app's plain http address on this PC.";
            return null;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            error = "Only http addresses on this PC are supported.";
            return null;
        }

        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            error = "The address must not contain a user name, query or fragment.";
            return null;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length > 0 && !string.Equals(path, "/v1", StringComparison.OrdinalIgnoreCase))
        {
            error = "Enter the address without a path, for example http://127.0.0.1:1234.";
            return null;
        }

        if (!IsUsablePort(uri.Port))
        {
            error = "That port cannot be used.";
            return null;
        }

        var host = uri.Host.Trim('[', ']');
        if (IPAddress.TryParse(host, out var ip))
        {
            if (!IsAllowedAddress(ip))
            {
                error = "Only addresses on this PC or your local network can be added.";
                return null;
            }

            host = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();
        }
        else if (host.Length > 63 || !host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.'))
        {
            error = "Enter the address as http://127.0.0.1:<port>.";
            return null;
        }

        return new BackendAddress(host.ToLowerInvariant(), uri.Port);
    }

    /// <summary>Resolves <paramref name="host"/> and returns its addresses only when every one is loopback; throws otherwise.</summary>
    public static async Task<IPAddress[]> ResolveLoopbackAsync(IHostResolver resolver, string host, CancellationToken ct)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await resolver.ResolveAsync(host, ct).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            throw new LoopbackRefusedException("The address could not be resolved.");
        }

        if (addresses.Length == 0 || addresses.Any(a => !IsAllowedAddress(a)))
        {
            throw new LoopbackRefusedException("The address does not point to this PC or your local network.");
        }

        return addresses;
    }

    /// <summary>
    /// The HTTP handler for backend calls. Each connection resolves the host itself, refuses it unless every address is
    /// loopback, and connects to that checked address with <paramref name="connectTimeout"/>.
    /// </summary>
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
                var addresses = await ResolveLoopbackAsync(resolver, context.DnsEndPoint.Host, ct).ConfigureAwait(false);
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

                throw new HttpRequestException("Nothing answers on that address.", last);
            },
        };
    }
}

/// <summary>Text from a backend reply is untrusted: shown and logged only after this cleaning.</summary>
public static class BackendText
{
    /// <summary>True when the text has no control, format, separator, private-use or unassigned characters.</summary>
    public static bool IsDisplaySafe(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (!IsSafe(rune))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Replaces unsafe characters with U+FFFD, trims, and cuts to <paramref name="maxLength"/> (with an ellipsis).</summary>
    public static string Clean(string? text, int maxLength)
    {
        var sb = new StringBuilder();
        foreach (var rune in (text ?? "").EnumerateRunes())
        {
            sb.Append(IsSafe(rune) ? rune.ToString() : "�");
            if (sb.Length > maxLength + 8)
            {
                break;
            }
        }

        var clean = sb.ToString().Trim();
        if (clean.Length <= maxLength)
        {
            return clean;
        }

        var cut = clean[..Math.Max(0, maxLength - 1)];
        if (cut.Length > 0 && char.IsHighSurrogate(cut[^1]))
        {
            cut = cut[..^1];
        }

        return cut.TrimEnd() + "…";
    }

    private static bool IsSafe(Rune rune) => Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control
        or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned);
}
