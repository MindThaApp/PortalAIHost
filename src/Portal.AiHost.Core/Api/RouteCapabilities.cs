using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Api;

/// <summary>The class of a route, for tool scopes and for the capabilities of paired devices.</summary>
public enum RouteClass
{
    /// <summary>Not in the table: refused for tools and for paired devices (fail closed).</summary>
    Unlisted,

    /// <summary>Read-only status and model information.</summary>
    Status,

    Chat,
    Embeddings,
    Images,
    Video,

    /// <summary>Uploads and the encoder list: inputs and outputs of picture and video jobs.</summary>
    Media,

    /// <summary>Voice library and speech jobs.</summary>
    Voice,

    /// <summary>Speech to text.</summary>
    Transcription,

    /// <summary>Faces, picture embeddings, captions and OCR (apps on this PC only; the routes refuse devices themselves).</summary>
    Vision,

    /// <summary>Music and stems (apps on this PC only; the routes refuse devices themselves).</summary>
    Music,

    /// <summary>Model control of a device (its own grant, docs/client-mode-v1.md 4.7).</summary>
    ModelControl,

    /// <summary>
    /// Capability negotiation and model leases (docs/specs/model-negotiation.md). Never for tools. A paired device needs
    /// Model control and the capability of the kind it negotiates; the negotiation service checks both on every call.
    /// </summary>
    ModelNegotiation,

    /// <summary>The ease-off signal and the backend list.</summary>
    HostControl,

    /// <summary>Titles-only reads of the caller's own jobs and the events feed.</summary>
    Feeds,

    /// <summary>Asking for a token and revoking one's own.</summary>
    Auth,
}

/// <summary>
/// The one table that says which routes exist for tools and paired devices and what each needs
/// (docs/design/tool-tokens.md, docs/client-mode-v1.md 5.7). A route that is not listed here is refused for both, so a
/// new route stays closed until it is added. Apps on this PC with a normal token are not limited by this table.
/// </summary>
public static class RouteCapabilities
{
    public static RouteClass Classify(string method, string path)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(path);

        if (method == "GET" && path is Routes.Status or Routes.Capabilities or Routes.Models or Routes.Health
                or Routes.Performance or Routes.Ping or Routes.LoadedModels)
        {
            return RouteClass.Status;
        }

        if (method == "POST" && path is Routes.ChatCompletions or Routes.Tokenize or Routes.Warmup)
        {
            return RouteClass.Chat;
        }

        if (method == "POST" && path is Routes.Embeddings or Routes.Rerank)
        {
            return RouteClass.Embeddings;
        }

        if (path.StartsWith("/host/image/", StringComparison.Ordinal))
        {
            return RouteClass.Images;
        }

        if (path.StartsWith("/host/video/", StringComparison.Ordinal))
        {
            return RouteClass.Video;
        }

        if (path == Routes.MediaEncoders || Under(path, Routes.Uploads))
        {
            return RouteClass.Media;
        }

        if (Under(path, Routes.Voices) || Under(path, Routes.SpeechJobs))
        {
            return RouteClass.Voice;
        }

        if (method == "POST" && path == Routes.AudioTranscriptions)
        {
            return RouteClass.Transcription;
        }

        if (path.StartsWith("/host/vision/", StringComparison.Ordinal) || path.StartsWith("/host/faces/", StringComparison.Ordinal))
        {
            return RouteClass.Vision;
        }

        if (Under(path, "/host/music") || Under(path, "/host/stems"))
        {
            return RouteClass.Music;
        }

        if (Under(path, Routes.ModelsNegotiate) || Under(path, Routes.ModelLeases))
        {
            return RouteClass.ModelNegotiation;
        }

        // Any method, so a paused device still gets device_paused here; the pipeline answers unknown methods itself.
        if (path is Routes.DeviceModels or Routes.DeviceModelLoad or Routes.DeviceModelUnload or Routes.DevicePlacement)
        {
            return RouteClass.ModelControl;
        }

        if ((method is "POST" or "DELETE" && path == Routes.EaseOff) || (method == "GET" && path == Routes.Backends))
        {
            return RouteClass.HostControl;
        }

        if (method == "GET" && path is Routes.Inbox or Routes.EventsFeed)
        {
            return RouteClass.Feeds;
        }

        if ((method == "POST" && path == Routes.AuthRequests) ||
            (method == "GET" && path.StartsWith(Routes.AuthRequests + "/", StringComparison.Ordinal)) ||
            (method == "DELETE" && path == Routes.AuthToken))
        {
            return RouteClass.Auth;
        }

        return RouteClass.Unlisted;
    }

    /// <summary>True when a tool token with these scopes may call the route. Default deny.</summary>
    public static bool ToolMayCall(IReadOnlyCollection<string> scopes, string method, string path)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        bool Has(string scope) => scopes.Contains(scope, StringComparer.Ordinal);
        return Classify(method, path) switch
        {
            RouteClass.Status => true,
            RouteClass.Chat => Has(ToolScopes.Chat),
            RouteClass.Embeddings => Has(ToolScopes.Embeddings),
            RouteClass.Images => Has(ToolScopes.Images),
            RouteClass.Video => Has(ToolScopes.Video),
            RouteClass.Media => Has(ToolScopes.Images) || Has(ToolScopes.Video),
            RouteClass.Voice => Has(ToolScopes.Speech),

            // Speech to text, vision, music, model control, ease-off, feeds, auth routes and anything new: never for tools.
            _ => false,
        };
    }

    /// <summary>
    /// The device capabilities a route class needs; the call may go on when at least one of them is allowed. Empty: no
    /// capability is needed (the route has its own rule).
    /// </summary>
    public static IReadOnlyList<string> DeviceNeeds(RouteClass route) => route switch
    {
        RouteClass.Chat => [DeviceCapabilities.Chat],
        RouteClass.Embeddings => [DeviceCapabilities.Embeddings],
        RouteClass.Images or RouteClass.Vision => [DeviceCapabilities.Images],
        RouteClass.Video => [DeviceCapabilities.Video],
        RouteClass.Media => [DeviceCapabilities.Images, DeviceCapabilities.Video],
        RouteClass.Voice or RouteClass.Transcription or RouteClass.Music => [DeviceCapabilities.Voice],
        _ => [],
    };

    /// <summary>
    /// The capability that a paired device lacks for the route, or null when the call may go on. Callers refuse
    /// <see cref="RouteClass.Unlisted"/> routes before asking.
    /// </summary>
    public static string? DeviceLacks(RouteClass route, IReadOnlyCollection<string>? denied)
    {
        var needs = DeviceNeeds(route);
        if (needs.Count == 0 || denied is null || denied.Count == 0)
        {
            return null;
        }

        return needs.All(c => denied.Contains(c, StringComparer.Ordinal)) ? needs[0] : null;
    }

    /// <summary>True when a device with these denied capabilities may use the capability.</summary>
    public static bool DeviceAllows(IReadOnlyCollection<string>? denied, string capability) =>
        denied is null || !denied.Contains(capability, StringComparer.Ordinal);

    private static bool Under(string path, string root) =>
        path == root || path.StartsWith(root + "/", StringComparison.Ordinal);
}
