using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Picks the line a person sees for a failed action. A host answer already carries a message written for people; any
/// other exception (a file, a process, Explorer) has operating-system text that must not reach the screen, so it is
/// logged and replaced by a localized line.
/// </summary>
public static class FriendlyError
{
    /// <summary>Where unexpected exceptions go. The app points this at its log; tests can watch it.</summary>
    public static Action<Exception> Log { get; set; } = static _ => { };

    /// <summary>The host's own message for a host answer; otherwise the logged exception becomes <paramref name="fallback"/>.</summary>
    public static string For(Exception ex, string fallback)
    {
        if (ex is HostRequestException host)
        {
            return host.Message;
        }

        Log(ex);
        return fallback;
    }
}
