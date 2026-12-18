using System.Net;

namespace Portal.AiHost.Core.Backends.SwarmUi;

/// <summary>Address rules for SwarmUI: the same loopback or LAN rules as every other backend (see <see cref="LoopbackGuard"/>).</summary>
public static class SwarmUiGuard
{
    public const string DefaultUrl = "http://127.0.0.1:7801";

    public static BackendAddress? Parse(string? text, out string? error)
    {
        var address = LoopbackGuard.Parse(text, out error);
        if (address is null)
        {
            error = "Enter the SwarmUI address as http://127.0.0.1:7801 or a LAN address.";
        }

        return address;
    }

    public static SocketsHttpHandler CreateHandler(IHostResolver resolver, TimeSpan connectTimeout, Action<IPAddress, int>? onConnect = null) =>
        LoopbackGuard.CreateHandler(resolver, connectTimeout, onConnect);
}
