using System.Text;

namespace Portal.AppDirectory;

/// <summary>
/// Optional silent, non-blocking background refresh from a single strict-HTTPS endpoint.
/// Any network, timeout, HTTP, or schema validation failure falls back silently to the embedded catalog.
/// </summary>
public sealed class AppDirectoryRefreshService
{
    public const int MaxResponseBytes = 256 * 1024;
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly string _endpoint;
    private readonly bool _restrictToMindThaAppHost;

    public AppDirectoryRefreshService(
        HttpClient? httpClient = null,
        string endpoint = AppDirectoryConstants.DefaultRefreshEndpoint,
        bool restrictToMindThaAppHost = true)
    {
        _http = httpClient ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            Timeout = DefaultTimeout,
        };
        _endpoint = endpoint;
        _restrictToMindThaAppHost = restrictToMindThaAppHost;
    }

    /// <summary>True when <paramref name="uri"/> is an absolute HTTPS URL meeting host policy.</summary>
    public bool IsAllowedEndpoint(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        if (_restrictToMindThaAppHost
            && !string.Equals(uri.Host, "mindthaapp.github.io", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(uri.Host);
    }

    /// <summary>
    /// Attempts to fetch and validate a refreshed catalog. Never throws; returns <paramref name="fallback"/>
    /// whenever offline, rejected, or invalid.
    /// </summary>
    public async Task<AppDirectoryCatalog> RefreshAsync(AppDirectoryCatalog fallback, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        if (!Uri.TryCreate(_endpoint, UriKind.Absolute, out var uri) || !IsAllowedEndpoint(uri))
        {
            return fallback;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return fallback;
            }

            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                return fallback;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var buffer = new byte[MaxResponseBytes + 1];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            if (total > MaxResponseBytes || total == 0)
            {
                return fallback;
            }

            var json = Encoding.UTF8.GetString(buffer, 0, total);
            return AppDirectoryCatalog.TryParse(json, out var parsed, out _) && parsed is not null
                ? parsed
                : fallback;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException or UriFormatException)
        {
            return fallback;
        }
    }
}
