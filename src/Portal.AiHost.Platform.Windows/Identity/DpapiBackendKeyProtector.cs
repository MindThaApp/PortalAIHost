using Portal.AiHost.Core.Remote.Client;

namespace Portal.AiHost.Platform.Windows.Identity;

/// <summary>
/// DPAPI (CurrentUser) protection for the API keys of external backends ("Works with"), with its own entropy so these
/// blobs cannot be swapped for the host key or the client-mode secrets.
/// </summary>
public sealed class DpapiBackendKeyProtector : ISecretProtector
{
    private readonly DpapiHostKeyProtector _dpapi = new("PortalAIHost.BackendKey.v1");

    public byte[] Protect(byte[] plaintext) => _dpapi.Protect(plaintext);

    public byte[] Unprotect(byte[] protectedData) => _dpapi.Unprotect(protectedData);
}
