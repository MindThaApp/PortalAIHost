using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Server.WebUi;

/// <summary>
/// Serves the home-network browser interface static shell and JSON state endpoints inside <see cref="LanServer"/>.
/// Reuses the existing <see cref="PairingService"/> and <see cref="AiHostRuntime"/> without opening a second listener.
/// </summary>
internal sealed class WebUiHandler
{
    public const string UiRootPath = "/ui";
    public const string UiCssPath = "/ui/app.css";
    public const string UiJsPath = "/ui/app.js";
    public const string ApiPrefix = "/web/api/";
    public const string PairingStatePath = "/web/api/state/pairing";
    public const string JobsStatePath = "/web/api/state/jobs";
    public const string DownloadsStatePath = "/web/api/state/downloads";
    public const string HealthStatePath = "/web/api/state/health";
    public const string GuestSessionPath = "/web/api/session/guest";
    public const string SignOutPath = "/web/api/session/signout";

    private const string GuestCookieName = "portal_web_guest";
    private const string CspHeader = "default-src 'self'; script-src 'self'; style-src 'self'; frame-ancestors 'none'";

    private static readonly byte[] IndexBytes = Encoding.UTF8.GetBytes(WebUiAssets.IndexHtml);
    private static readonly byte[] CssBytes = Encoding.UTF8.GetBytes(WebUiAssets.AppCss);
    private static readonly byte[] JsBytes = Encoding.UTF8.GetBytes(WebUiAssets.AppJs);

    private readonly AiHostRuntime _runtime;
    private readonly PairingService _pairing;
    private readonly LanServerOptions _options;
    private readonly Func<int> _getPort;

    public WebUiHandler(AiHostRuntime runtime, PairingService pairing, LanServerOptions options, Func<int> getPort)
    {
        _runtime = runtime;
        _pairing = pairing;
        _options = options;
        _getPort = getPort;
    }

    public static bool IsWebUiPath(string path) =>
        path is UiRootPath or "/ui/" or UiCssPath or UiJsPath
        || path.StartsWith(ApiPrefix, StringComparison.Ordinal);

    public async Task HandleAsync(HttpContext http, string path, bool viaBridge)
    {
        if (!IsSameOriginAllowed(http.Request))
        {
            await AiHostServer.WriteErrorAsync(http, ErrorCodes.ForbiddenOrigin, "Cross-origin browser requests are not accepted.")
                .ConfigureAwait(false);
            return;
        }

        // Home network only: refuse relay-bridged connections on browser UI routes.
        if (viaBridge)
        {
            if (string.Equals(path, PairingStatePath, StringComparison.Ordinal) &&
                string.Equals(http.Request.Method, "GET", StringComparison.Ordinal))
            {
                var blocked = WebPairingStateModel.Evaluate(new WebPairingInput(
                    IsHomeNetwork: false,
                    SessionMode: WebSessionMode.Unauthenticated,
                    PairingCodeOpen: false,
                    GuestModeAllowed: false,
                    HostName: _options.HostName));
                await WriteJsonAsync(http, blocked, WebUiJsonContext.Default.WebPairingState).ConfigureAwait(false);
                return;
            }

            await AiHostServer.WriteErrorAsync(http, ErrorCodes.ForbiddenOrigin,
                "The browser interface is only available on your home network.").ConfigureAwait(false);
            return;
        }

        ApplySecurityHeaders(http.Response);

        if (string.Equals(http.Request.Method, "GET", StringComparison.Ordinal))
        {
            switch (path)
            {
                case UiRootPath:
                case "/ui/":
                    await WriteStaticAsync(http, IndexBytes, "text/html; charset=utf-8").ConfigureAwait(false);
                    return;
                case UiCssPath:
                    await WriteStaticAsync(http, CssBytes, "text/css; charset=utf-8").ConfigureAwait(false);
                    return;
                case UiJsPath:
                    await WriteStaticAsync(http, JsBytes, "application/javascript; charset=utf-8").ConfigureAwait(false);
                    return;
                case PairingStatePath:
                    await WriteJsonAsync(http, EvaluatePairing(http), WebUiJsonContext.Default.WebPairingState).ConfigureAwait(false);
                    return;
                case JobsStatePath:
                    await WriteJsonAsync(http, EvaluateJobs(http), WebUiJsonContext.Default.WebJobsPageState).ConfigureAwait(false);
                    return;
                case DownloadsStatePath:
                    await WriteJsonAsync(http, EvaluateDownloads(http), WebUiJsonContext.Default.WebDownloadsPageState).ConfigureAwait(false);
                    return;
                case HealthStatePath:
                    await WriteJsonAsync(http, EvaluateHealth(http), WebUiJsonContext.Default.WebHealthPageState).ConfigureAwait(false);
                    return;
            }
        }
        else if (string.Equals(http.Request.Method, "POST", StringComparison.Ordinal))
        {
            if (string.Equals(path, GuestSessionPath, StringComparison.Ordinal))
            {
                await HandleGuestSessionAsync(http).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, SignOutPath, StringComparison.Ordinal))
            {
                await HandleSignOutAsync(http).ConfigureAwait(false);
                return;
            }
        }

        await AiHostServer.WriteErrorAsync(http, ErrorCodes.NotFound, "Unknown browser interface route.").ConfigureAwait(false);
    }

    private WebSessionMode ResolveSessionMode(HttpContext http)
    {
        if (_options.AllowGuestReadOnly &&
            http.Request.Cookies.TryGetValue(GuestCookieName, out var guest) &&
            string.Equals(guest, "1", StringComparison.Ordinal))
        {
            return WebSessionMode.GuestReadOnly;
        }

        return WebSessionMode.Unauthenticated;
    }

    private WebPairingState EvaluatePairing(HttpContext http)
    {
        var mode = ResolveSessionMode(http);
        return WebPairingStateModel.Evaluate(new WebPairingInput(
            IsHomeNetwork: true,
            SessionMode: mode,
            PairingCodeOpen: _pairing.Current is not null,
            GuestModeAllowed: _options.AllowGuestReadOnly,
            HostName: _options.HostName ?? Environment.MachineName));
    }

    private WebJobsPageState EvaluateJobs(HttpContext http)
    {
        var mode = ResolveSessionMode(http);
        return WebJobsPageStateModel.Evaluate(new WebJobsInput(
            SessionMode: mode,
            HostOnline: true,
            PausedByHost: false,
            PauseReason: null,
            ActiveJobCount: 0,
            QueuedJobCount: 0,
            CompletedJobCount: 0));
    }

    private WebDownloadsPageState EvaluateDownloads(HttpContext http)
    {
        var mode = ResolveSessionMode(http);
        return WebDownloadsPageStateModel.Evaluate(new WebDownloadsInput(
            SessionMode: mode,
            NetworkAvailable: true,
            DiskSpaceLow: false,
            ActiveDownloadCount: 0,
            PausedDownloadCount: 0,
            FailedDownloadCount: 0));
    }

    private WebHealthPageState EvaluateHealth(HttpContext http)
    {
        var mode = ResolveSessionMode(http);
        var loadedCount = 0;
        if (_runtime.GetActive(_runtime.SlotFor(ModelKinds.Chat, null)) is not null)
        {
            loadedCount++;
        }

        if (_runtime.GetActive(_runtime.SlotFor(ModelKinds.Embedding, null)) is not null)
        {
            loadedCount++;
        }

        return WebHealthPageStateModel.Evaluate(new WebHealthInput(
            SessionMode: mode,
            LanListening: true,
            LoadedModelCount: loadedCount,
            HostName: _options.HostName ?? Environment.MachineName,
            Port: _getPort()));
    }

    private async Task HandleGuestSessionAsync(HttpContext http)
    {
        if (!_options.AllowGuestReadOnly)
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            await WriteJsonAsync(
                http,
                new WebGuestSessionResponse(false, WebSessionMode.Unauthenticated, "Guest read-only mode is turned off on the host PC."),
                WebUiJsonContext.Default.WebGuestSessionResponse).ConfigureAwait(false);
            return;
        }

        http.Response.Cookies.Append(GuestCookieName, "1", new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = true,
            Path = "/",
        });

        await WriteJsonAsync(
            http,
            new WebGuestSessionResponse(true, WebSessionMode.GuestReadOnly, "Signed in as read-only guest."),
            WebUiJsonContext.Default.WebGuestSessionResponse).ConfigureAwait(false);
    }

    private async Task HandleSignOutAsync(HttpContext http)
    {
        http.Response.Cookies.Delete(GuestCookieName, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = true,
            Path = "/",
        });

        await WriteJsonAsync(
            http,
            new WebSignOutResponse(WebSessionMode.Unauthenticated, "Signed out."),
            WebUiJsonContext.Default.WebSignOutResponse).ConfigureAwait(false);
    }

    private static bool IsSameOriginAllowed(HttpRequest request)
    {
        if (request.Headers.TryGetValue("Sec-Fetch-Site", out var fetchSite) &&
            string.Equals(fetchSite.ToString(), "cross-site", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (request.Headers.TryGetValue("Origin", out var originValues))
        {
            var origin = originValues.ToString();
            var expected = "https://" + request.Host.Value;
            if (!string.Equals(origin, expected, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static void ApplySecurityHeaders(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["X-Frame-Options"] = "DENY";
        response.Headers["Content-Security-Policy"] = CspHeader;
    }

    private static async Task WriteStaticAsync(HttpContext http, byte[] content, string contentType)
    {
        http.Response.StatusCode = StatusCodes.Status200OK;
        http.Response.ContentType = contentType;
        await http.Response.Body.WriteAsync(content, http.RequestAborted).ConfigureAwait(false);
    }

    private static async Task WriteJsonAsync<T>(HttpContext http, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        if (http.Response.StatusCode == 0)
        {
            http.Response.StatusCode = StatusCodes.Status200OK;
        }

        http.Response.ContentType = "application/json; charset=utf-8";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        await http.Response.Body.WriteAsync(bytes, http.RequestAborted).ConfigureAwait(false);
    }
}
