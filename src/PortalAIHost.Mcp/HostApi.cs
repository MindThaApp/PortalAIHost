using System.Net.Http.Headers;
using Portal.AiHost.Contracts;

namespace PortalAIHost.Mcp;

/// <summary>What the Host answered: the status and the (size-capped) body.</summary>
internal sealed record HostReply(int Status, byte[] Body);

/// <summary>The Host could not be reached, answered too much, or took too long. The message is safe to show.</summary>
internal sealed class HostCallException(string message) : Exception(message);

/// <summary>Calls the Host's local API with a tool token. Everything the Host returns is treated as untrusted text.</summary>
internal sealed class HostApi(HttpClient http, HostLocator locator, string token)
{
    public const int MaxReplyBytes = 8 * 1024 * 1024;
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(120);

    /// <summary>The application name the Host shows for this caller.</summary>
    public const string AppName = "mcp";

    private Uri? _baseAddress;

    public async Task<HostReply> SendAsync(HttpMethod method, string path, byte[]? json, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(CallTimeout);
        try
        {
            _baseAddress ??= await locator.FindAsync(deadline.Token).ConfigureAwait(false);
            if (_baseAddress is null)
            {
                throw new HostCallException("Portal AI Host is not running or could not be found on this PC. Start it and try again.");
            }

            using var request = new HttpRequestMessage(method, new Uri(_baseAddress, path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.UserAgent.ParseAdd(AppName + "/1.0");
            if (json is not null)
            {
                request.Content = new ByteArrayContent(json);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, deadline.Token).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxReplyBytes)
                {
                    throw new HostCallException("The Host's answer was larger than this server accepts.");
                }

                buffer.Write(chunk, 0, read);
            }

            return new HostReply((int)response.StatusCode, buffer.ToArray());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HostCallException($"Portal AI Host did not answer within {(int)CallTimeout.TotalSeconds} seconds.");
        }
        catch (HttpRequestException)
        {
            _baseAddress = null;
            throw new HostCallException("Portal AI Host is not answering. Start it and try again.");
        }
    }

    /// <summary>The Host's error code and message for a non-success reply, never more than a short line.</summary>
    public static string DescribeError(HostReply reply)
    {
        string code = "http_" + reply.Status.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string message = "The Host refused the request.";
        try
        {
            if (AiHostJson.Deserialize(reply.Body, AiHostJsonContext.Default.ApiError) is { Error: { } error })
            {
                code = Shorten(error.Code, 64);
                if (!string.IsNullOrWhiteSpace(error.Message))
                {
                    message = Shorten(error.Message, 500);
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }

        return $"Portal AI Host error {code}: {message}";
    }

    internal static string Shorten(string? text, int max) =>
        string.IsNullOrEmpty(text) ? "" : text.Length <= max ? text : text[..max] + "...";
}
