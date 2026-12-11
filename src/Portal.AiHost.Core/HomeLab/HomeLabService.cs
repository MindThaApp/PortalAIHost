using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Portal.AiHost.Core.HomeLab;

/// <summary>The probes the HomeLab tab knows (docs/design/homelab-tab.md section 2).</summary>
public static class HomeLabProbeKinds
{
    public const string Http = "http";
    public const string Tcp = "tcp";
    public const string Ping = "ping";

    public static bool IsKnown(string? kind) => kind is Http or Tcp or Ping;
}

/// <summary>What the last checks found for one service.</summary>
public enum HomeLabState
{
    Unknown,
    Up,
    Slow,
    Down,
    Paused,
}

/// <summary>Thrown when a service or a saved file breaks a HomeLab rule. The message is one plain sentence.</summary>
public sealed class HomeLabException(string message, HomeLabProblem problem = HomeLabProblem.Other) : Exception(message)
{
    /// <summary>Which rule was broken, so a window can say it in the person's own language.</summary>
    public HomeLabProblem Problem { get; } = problem;
}

/// <summary>The rules a service can break.</summary>
public enum HomeLabProblem
{
    Other,
    NoId,
    NoName,
    GroupTooLong,
    BadProbe,
    NoAddress,
    BadPort,
    PortRequired,
    BadHost,
    AnyAddress,
    SecretInAddress,
    SecretField,
    NotHome,
}

/// <summary>
/// One monitored service: a name, a group label and one probe. It holds no secret, ever
/// (see <see cref="HomeLabSecrets"/>). <see cref="Extra"/> keeps fields this version does not know, so a file
/// written by a newer version is not damaged by a save.
/// </summary>
public sealed class HomeLabService
{
    public const int MaxNameLength = 64;
    public const int MaxGroupLength = 32;
    public const int MaxAddressLength = 512;

    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>Label only. Empty means "Other".</summary>
    public string Group { get; set; } = "";

    /// <summary>One of <see cref="HomeLabProbeKinds"/>.</summary>
    public string Probe { get; set; } = HomeLabProbeKinds.Http;

    /// <summary>A URL for http; a host name or address for tcp and ping.</summary>
    public string Address { get; set; } = "";

    /// <summary>Required for tcp; for ping it is the port used when ICMP is blocked.</summary>
    public int? Port { get; set; }

    /// <summary>http only: text the body must contain.</summary>
    public string? ExpectText { get; set; }

    /// <summary>The owner ticked "this is outside my home". Needed for any address that is not private.</summary>
    public bool OutsideHome { get; set; }

    /// <summary>Fields of the stored file this version does not know. Kept and written back unchanged.</summary>
    public JsonObject? Extra { get; set; }

    /// <summary>The host to probe, taken from <see cref="Address"/>.</summary>
    public string Host => HomeLabAddress.HostOf(this) ?? "";

    public HomeLabService Clone() => new()
    {
        Id = Id,
        Name = Name,
        Group = Group,
        Probe = Probe,
        Address = Address,
        Port = Port,
        ExpectText = ExpectText,
        OutsideHome = OutsideHome,
        Extra = Extra?.DeepClone() as JsonObject,
    };

    /// <summary>Throws <see cref="HomeLabException"/> with a plain sentence when the service cannot be saved or probed.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 64)
        {
            throw new HomeLabException("A service needs an id.", HomeLabProblem.NoId);
        }

        if (string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength)
        {
            throw new HomeLabException("Give the service a name of up to 64 characters.", HomeLabProblem.NoName);
        }

        if (Group is { Length: > MaxGroupLength })
        {
            throw new HomeLabException("The group name is too long.", HomeLabProblem.GroupTooLong);
        }

        if (!HomeLabProbeKinds.IsKnown(Probe))
        {
            throw new HomeLabException("Choose http, tcp or ping as the check.", HomeLabProblem.BadProbe);
        }

        if (string.IsNullOrWhiteSpace(Address) || Address.Length > MaxAddressLength)
        {
            throw new HomeLabException("Type the address of the service.", HomeLabProblem.NoAddress);
        }

        if (Port is { } port && (port < 1 || port > 65535))
        {
            throw new HomeLabException("The port must be between 1 and 65535.", HomeLabProblem.BadPort);
        }

        if (Probe == HomeLabProbeKinds.Tcp && Port is null)
        {
            throw new HomeLabException("A port check needs a port.", HomeLabProblem.PortRequired);
        }

        var host = HomeLabAddress.HostOf(this);
        if (string.IsNullOrEmpty(host))
        {
            throw new HomeLabException(Probe == HomeLabProbeKinds.Http
                ? "Type a web address that starts with http:// or https://."
                : "Type a host name or an address, without any path.", HomeLabProblem.BadHost);
        }

        if (HomeLabAddress.IsAnyAddress(host))
        {
            throw new HomeLabException("That address cannot be checked.", HomeLabProblem.AnyAddress);
        }

        if (HomeLabSecrets.AddressCarriesSecret(Address))
        {
            throw new HomeLabException("The address must not contain a password or token. HomeLab does not store secrets.", HomeLabProblem.SecretInAddress);
        }

        if (HomeLabSecrets.FindSecretName(Extra) is { } bad)
        {
            throw new HomeLabException($"The field \"{bad}\" looks like a secret. HomeLab does not store secrets.", HomeLabProblem.SecretField);
        }

        if (!OutsideHome && !HomeLabAddress.IsHomeAddress(host))
        {
            throw new HomeLabException("That address is not on your home network. Tick \"outside my home\" if you really mean it.", HomeLabProblem.NotHome);
        }
    }
}

/// <summary>Reading an address the way the probes and the safety rules need it. No DNS lookups.</summary>
public static class HomeLabAddress
{
    private static readonly string[] HomeSuffixes = [".local", ".lan", ".home", ".internal", ".home.arpa", ".test", ".localhost", ".example"];

    /// <summary>The host part of the service address, or null when it cannot be read.</summary>
    public static string? HostOf(HomeLabService service)
    {
        var address = service.Address?.Trim() ?? "";
        if (service.Probe == HomeLabProbeKinds.Http)
        {
            return Uri.TryCreate(address, UriKind.Absolute, out var uri)
                   && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host)
                ? uri.Host.Trim('[', ']')
                : null;
        }

        if (address.Length == 0 || address.AsSpan().IndexOfAny("/\\?#@ ") >= 0)
        {
            return null;
        }

        return address.Trim('[', ']');
    }

    /// <summary>The "any address" values are never a service.</summary>
    public static bool IsAnyAddress(string host) =>
        IPAddress.TryParse(host, out var ip) && (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any));

    /// <summary>
    /// True for loopback, private, link-local, shared (100.64/10) and documentation addresses, for names ending in a
    /// home suffix (.local, .lan, .test ...) and for single-label names. Everything else counts as public.
    /// </summary>
    public static bool IsHomeAddress(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            return IsHomeIp(ip);
        }

        var lower = host.TrimEnd('.').ToLowerInvariant();
        if (!lower.Contains('.'))
        {
            return true;
        }

        return HomeSuffixes.Any(s => lower.EndsWith(s, StringComparison.Ordinal));
    }

    private static bool IsHomeIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] == 10
                   || (b[0] == 172 && b[1] is >= 16 and <= 31)
                   || (b[0] == 192 && b[1] == 168)
                   || (b[0] == 169 && b[1] == 254)
                   || (b[0] == 100 && b[1] is >= 64 and <= 127)
                   || (b[0] == 192 && b[1] == 0 && b[2] == 2)
                   || (b[0] == 198 && b[1] == 51 && b[2] == 100)
                   || (b[0] == 203 && b[1] == 0 && b[2] == 113);
        }

        return ip.AddressFamily == AddressFamily.InterNetworkV6
               && (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (b[0] & 0xFE) == 0xFC);
    }
}
