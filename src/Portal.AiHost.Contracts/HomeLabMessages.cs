namespace Portal.AiHost.Contracts.Control;

/// <summary>
/// One service of the HomeLab tab as it is stored and edited (docs/design/homelab-tab.md). Holds no secret: names,
/// addresses and probe settings only. Not part of the public HTTP API; only the host window uses it.
/// </summary>
public sealed class HomeLabServiceInfo
{
    /// <summary>Stable id, made by the window when a service is added.</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>Label only (media, books, storage, network ...). Empty means "Other".</summary>
    public string Group { get; set; } = "";

    /// <summary>"http", "tcp" or "ping".</summary>
    public string Probe { get; set; } = "http";

    /// <summary>A URL for http; a host name or address for tcp and ping.</summary>
    public string Address { get; set; } = "";

    /// <summary>The port for tcp (required), and the tcp fallback port for ping (optional).</summary>
    public int? Port { get; set; }

    /// <summary>http only: text the body must contain.</summary>
    public string? ExpectText { get; set; }

    /// <summary>True when the address is outside the home network on purpose. Needed for any public address.</summary>
    public bool OutsideHome { get; set; }
}

/// <summary>A service plus what the last checks found.</summary>
public sealed class HomeLabServiceStatusInfo
{
    public HomeLabServiceInfo Service { get; set; } = new();

    /// <summary>"unknown", "up", "slow", "down" or "paused".</summary>
    public string State { get; set; } = "unknown";

    public DateTimeOffset? LastCheck { get; set; }

    public DateTimeOffset? LastUp { get; set; }

    public int? RoundTripMs { get; set; }

    /// <summary>Plain short reason of the last failure, or null.</summary>
    public string? LastError { get; set; }
}

/// <summary>Answer of homelab.get, homelab.save and homelab.probe_now.</summary>
public sealed class HomeLabListing
{
    public List<HomeLabServiceStatusInfo> Services { get; set; } = [];

    /// <summary>Set when the saved list could not be read (for example it held a secret-looking field).</summary>
    public string? LoadError { get; set; }
}

/// <summary>Payload of homelab.save: the whole list.</summary>
public sealed class HomeLabSaveCommand
{
    public List<HomeLabServiceInfo> Services { get; set; } = [];
}
