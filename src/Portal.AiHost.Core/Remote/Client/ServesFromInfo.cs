using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Remote.Client;

/// <summary>
/// Where chats are served from right now, as <c>/host/status</c> and <c>/host/capabilities</c> report it. Holds only
/// the three public fields: never an address, a device id or a token.
/// </summary>
public sealed record ServesFromInfo(string Value, string? Route = null, string? PairedPcName = null)
{
    /// <summary>This PC's own model answers (server mode, or the laptop-model fallback).</summary>
    public static ServesFromInfo ThisPc { get; } = new(ServesFromValues.ThisPc);

    /// <summary>The mode or link state cannot be told yet.</summary>
    public static ServesFromInfo Unknown { get; } = new(ServesFromValues.Unknown);

    /// <summary>
    /// The paired PC's route in client mode. A connected link names its route; a link that is down still means the
    /// paired PC is the one asked, but the route is omitted. A link that has not reported yet is <c>unknown</c>.
    /// </summary>
    public static ServesFromInfo FromLink(RemoteHostLink? link)
    {
        if (link is null)
        {
            return Unknown;
        }

        var status = link.Status;
        var name = string.IsNullOrWhiteSpace(link.Remote?.PcName) ? null : link.Remote!.PcName;
        return status.State switch
        {
            RemoteLinkState.Connected => new ServesFromInfo(ServesFromValues.PairedPc,
                status.Route == RemoteRoutes.Relay ? RemoteRoutes.Relay : RemoteRoutes.Lan, name),
            RemoteLinkState.Unreachable or RemoteLinkState.Revoked or RemoteLinkState.FingerprintChanged =>
                new ServesFromInfo(ServesFromValues.PairedPc, null, name),
            _ => Unknown,
        };
    }
}
