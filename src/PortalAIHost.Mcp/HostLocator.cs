using System.Net;
using Portal.AiHost.Contracts;

namespace PortalAIHost.Mcp;

/// <summary>
/// Finds the Host's local address: the PORTAL_AI_HOST_URL variable, then the Host's discovery file, then the default port.
/// Only loopback addresses are accepted, so the token can never be sent to another machine.
/// </summary>
internal sealed class HostLocator(HttpClient http, string? urlOverride, string? packagesRoot = null)
{
    private static readonly string[] PackageFamilyNames = ["MindThaApp.PortalAIHost_PLACEHOLDER", "PortalAIHost.Dev_PLACEHOLDER"];

    public static bool IsLoopback(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp && (uri.IsLoopback || (IPAddress.TryParse(uri.Host, out var ip) && IPAddress.IsLoopback(ip)));

    public async Task<Uri?> FindAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(urlOverride))
        {
            // An address that was asked for is the only one tried.
            return Uri.TryCreate(urlOverride, UriKind.Absolute, out var given) && IsLoopback(given) && await PingAsync(given, ct).ConfigureAwait(false)
                ? Normalize(given)
                : null;
        }

        var root = packagesRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        foreach (var family in PackageFamilyNames)
        {
            var file = Path.Combine(root, family, "LocalState", "discovery", "host.json");
            if (await ReadFileAsync(file, ct).ConfigureAwait(false) is { } found)
            {
                return found;
            }
        }

        var fallback = new Uri($"http://{ApiInfo.DefaultHost}:{ApiInfo.DefaultPort}/");
        return await PingAsync(fallback, ct).ConfigureAwait(false) ? fallback : null;
    }

    private async Task<Uri?> ReadFileAsync(string path, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 64 * 1024)
            {
                return null;
            }

            var file = AiHostJson.Deserialize(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false), AiHostJsonContext.Default.DiscoveryFile);
            if (file is null || file.Service != ApiInfo.ServiceName || !Uri.TryCreate(file.BaseUrl, UriKind.Absolute, out var uri) || !IsLoopback(uri))
            {
                return null;
            }

            return await PingAsync(uri, ct).ConfigureAwait(false) ? Normalize(uri) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private async Task<bool> PingAsync(Uri baseUri, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var response = await http.GetAsync(new Uri(Normalize(baseUri), "host/ping"), cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            await using var body = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            var buffer = new byte[4097];
            var length = 0;
            int read;
            while (length < buffer.Length && (read = await body.ReadAsync(buffer.AsMemory(length), cts.Token).ConfigureAwait(false)) > 0)
            {
                length += read;
            }

            if (length > 4096)
            {
                return false;
            }

            var text = System.Text.Encoding.UTF8.GetString(buffer, 0, length);
            return AiHostJson.Deserialize(text, AiHostJsonContext.Default.PingResponse) is { } ping &&
                ping.Service == ApiInfo.ServiceName;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private static Uri Normalize(Uri uri) => new(uri.GetLeftPart(UriPartial.Authority) + "/");
}
