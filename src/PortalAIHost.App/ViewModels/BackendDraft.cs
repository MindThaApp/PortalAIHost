using System.Text.RegularExpressions;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// What the user fills in to add an app by hand. The add dialog edits it. The key lives here only while the dialog is
/// open and while the host call runs; the view model clears it afterwards.
/// </summary>
public sealed partial class BackendDraft
{
    public const int MaxNameLength = 60;

    public string ProfileId { get; set; } = "openai";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Key { get; set; } = "";

    /// <summary>The host's own error text from the last attempt, shown in the dialog. Null when there is none.</summary>
    public string? Error { get; set; }

    // host[:port] with an optional http:// in front and an optional "/" or "/v1" behind: the shape the host accepts.
    [GeneratedRegex(@"^(?:http://)?(?<host>[A-Za-z0-9.\-]+|\[[0-9A-Fa-f:]+\]):(?<port>\d{1,5})(?:/(?:v1/?)?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex AddressShape();

    /// <summary>True when the text looks like host:port. Only the shape: the host decides whether the address is allowed.</summary>
    public static bool IsAddressShape(string? text)
    {
        var match = AddressShape().Match((text ?? "").Trim());
        return match.Success && int.TryParse(match.Groups["port"].Value, out var port) && port is > 0 and <= 65535;
    }

    /// <summary>The first thing wrong, in the user's language, or null when the app can be added.</summary>
    public string? Problem(IStrings s)
    {
        if (!IsAddressShape(Address)) return s.Get("Vm_WwErrAddress");
        if (Name.Trim().Length > MaxNameLength) return s.Format("Vm_WwErrName", MaxNameLength);
        return null;
    }

    public BackendAddCommand ToCommand() => new()
    {
        ProfileId = ProfileId,
        Name = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim(),
        Address = WithScheme(Address.Trim()),
        Key = string.IsNullOrEmpty(Key) ? null : Key,
    };

    private static string WithScheme(string address) => address.Contains("://", StringComparison.Ordinal) ? address : "http://" + address;

    /// <summary>Forgets the key (and the last error) once the attempt is over.</summary>
    public void Clear()
    {
        Key = "";
        Error = null;
    }
}

/// <summary>What the user fills in to pair another Portal AI Host on the home network as a peer backend.</summary>
public sealed class PeerHostDraft
{
    public string Link { get; set; } = "";
    public string Address { get; set; } = "";
    public string PortText { get; set; } = Portal.AiHost.Contracts.RemoteApi.DefaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Error { get; set; }

    public string? Problem(IStrings s)
    {
        if (!string.IsNullOrWhiteSpace(Link))
        {
            return Portal.AiHost.Contracts.PairingLink.TryParse(Link.Trim(), out _)
                ? null
                : s.Get("Vm_WwPeerNeedInput");
        }

        if (string.IsNullOrWhiteSpace(Address) || string.IsNullOrWhiteSpace(Code))
        {
            return s.Get("Vm_WwPeerNeedInput");
        }

        if (!int.TryParse(PortText.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535)
        {
            return s.Get("Vm_WwErrAddress");
        }

        if (Name.Trim().Length > BackendDraft.MaxNameLength)
        {
            return s.Format("Vm_WwErrName", BackendDraft.MaxNameLength);
        }

        return null;
    }

    public PeerPairCommand ToCommand()
    {
        int? port = int.TryParse(PortText.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var p)
            ? p
            : null;
        return new PeerPairCommand
        {
            Link = string.IsNullOrWhiteSpace(Link) ? null : Link.Trim(),
            Address = string.IsNullOrWhiteSpace(Address) ? null : Address.Trim(),
            Port = port,
            Code = string.IsNullOrWhiteSpace(Code) ? null : Code.Trim(),
            Name = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim(),
        };
    }

    public void Clear()
    {
        Link = "";
        Code = "";
        Error = null;
    }
}
