namespace PortalAIHost.App.Services;

/// <summary>
/// The Settings topic pages and the links that open them: <c>settings/speed</c>, <c>settings/speed/easeoff</c>.
/// Older section names (such as <c>performance</c>) keep working as aliases.
/// </summary>
public static class SettingsSections
{
    public const string Ai = "ai";
    public const string Speed = "speed";
    public const string Models = "models";
    public const string Devices = "devices";
    public const string Look = "look";
    public const string Privacy = "privacy";
    public const string Tools = "tools";
    public const string WorksWith = "works-with";

    /// <summary>Every topic page, in the order the Settings home lists them.</summary>
    public static readonly string[] Pages = [Ai, Speed, Models, WorksWith, Devices, Look, Privacy, Tools];

    private static readonly Dictionary<string, (string Page, string? Anchor)> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["performance"] = (Speed, "performance"),
        ["hardware"] = (Speed, "hardware"),
        ["engines"] = (Speed, "engines"),
        ["media"] = (Models, "media"),
        ["folder"] = (Models, "folder"),
        ["general"] = (Ai, null),
        ["notifications"] = (Ai, "notifications"),
        ["remote"] = (Devices, null),
        ["appearance"] = (Look, null),
        ["crash"] = (Privacy, null),
        ["feedback"] = (Privacy, "feedback"),
        ["backends"] = (WorksWith, null),
    };

    /// <summary>
    /// Reads "speed", "speed/easeoff" or an old alias. Returns the page (null for the Settings home or an unknown name)
    /// and the anchor inside it (null when none was given).
    /// </summary>
    public static (string? Page, string? Anchor) Parse(string? section)
    {
        if (string.IsNullOrWhiteSpace(section)) return (null, null);
        var text = section.Trim().ToLowerInvariant();
        var slash = text.IndexOf('/');
        var head = slash < 0 ? text : text[..slash];
        var tail = slash < 0 || slash == text.Length - 1 ? null : text[(slash + 1)..];
        if (Array.IndexOf(Pages, head) >= 0) return (head, tail);
        if (Aliases.TryGetValue(head, out var alias)) return (alias.Page, tail ?? alias.Anchor);
        return (null, null);
    }
}
