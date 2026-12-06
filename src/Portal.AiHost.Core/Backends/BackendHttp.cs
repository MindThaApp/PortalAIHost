using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Core.Backends;

/// <summary>Why a backend call failed: a <see cref="BackendStatuses"/> value plus a fixed detail word.</summary>
public sealed class BackendCallException(string status, string reason) : Exception("The app did not answer as expected.")
{
    /// <summary>not_running, needs_key or error.</summary>
    public string Status { get; } = status;

    /// <summary>A fixed word: connect, timeout, auth, redirect, http_status, too_large, not_loopback, bad_reply.</summary>
    public string Reason { get; } = reason;

    /// <summary>The HTTP status the app answered, when it answered.</summary>
    public int? HttpStatus { get; init; }
}

/// <summary>A complete, size-capped answer from a backend.</summary>
public sealed record BackendReply(int Status, string? ContentType, byte[] Body);

/// <summary>
/// The calls the host makes to a backend. Every answer is read with a size cap, redirects are refused (the handler does
/// not follow them, and a 3xx is an error here), and failures become <see cref="BackendCallException"/> with fixed
/// text, so neither a reply body, an address nor a key can reach a log line or an error message.
/// </summary>
internal static class BackendHttp
{
    public static HttpRequestMessage Request(HttpMethod method, Uri uri, string? key, ReadOnlyMemory<byte>? json = null)
    {
        var message = new HttpRequestMessage(method, uri) { Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
        message.Headers.Accept.ParseAdd("application/json");
        if (!string.IsNullOrEmpty(key))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        if (json is { } body)
        {
            var content = new ReadOnlyMemoryContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            message.Content = content;
        }

        return message;
    }

    /// <summary>Sends and reads the whole answer (at most <paramref name="maxBytes"/>) within <paramref name="timeout"/>.</summary>
    public static async Task<BackendReply> SendAsync(HttpClient http, HttpRequestMessage request, int maxBytes, TimeSpan timeout,
        CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var response = await OpenAsync(http, request, cts.Token).ConfigureAwait(false);
            var body = await ReadCappedAsync(response.Content, maxBytes, cts.Token).ConfigureAwait(false);
            return new BackendReply((int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new BackendCallException(BackendStatuses.NotRunning, "timeout");
        }
    }

    /// <summary>Sends and returns once the headers arrived. A redirect is refused here; the caller reads the body.</summary>
    public static async Task<HttpResponseMessage> OpenAsync(HttpClient http, HttpRequestMessage request, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (FindRefusal(ex) is not null)
        {
            throw new BackendCallException(BackendStatuses.Error, "not_loopback");
        }
        catch (LoopbackRefusedException)
        {
            throw new BackendCallException(BackendStatuses.Error, "not_loopback");
        }
        catch (HttpRequestException)
        {
            throw new BackendCallException(BackendStatuses.NotRunning, "connect");
        }

        var status = (int)response.StatusCode;
        if (status is >= 300 and < 400)
        {
            response.Dispose();
            throw new BackendCallException(BackendStatuses.Error, "redirect") { HttpStatus = status };
        }

        return response;
    }

    private static LoopbackRefusedException? FindRefusal(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is LoopbackRefusedException refused)
            {
                return refused;
            }
        }

        return null;
    }

    /// <summary>Reads at most <paramref name="maxBytes"/>; a longer answer (or a longer Content-Length) is refused.</summary>
    public static async Task<byte[]> ReadCappedAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        if (content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new BackendCallException(BackendStatuses.Error, "too_large");
        }

        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                throw new BackendCallException(BackendStatuses.Error, "bad_reply");
            }
            catch (HttpRequestException)
            {
                throw new BackendCallException(BackendStatuses.Error, "bad_reply");
            }

            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > maxBytes)
            {
                throw new BackendCallException(BackendStatuses.Error, "too_large");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>Turns a non-2xx status into the matching failure.</summary>
    public static BackendCallException StatusFailure(int status) => status is 401 or 403
        ? new BackendCallException(BackendStatuses.NeedsKey, "auth") { HttpStatus = status }
        : new BackendCallException(BackendStatuses.Error, "http_status") { HttpStatus = status };
}

/// <summary>
/// Reads server-sent events from a backend stream: one data payload at a time, with a cap on each event and on the
/// whole stream. Comments and other fields are skipped.
/// </summary>
internal sealed class SseEventReader(Stream stream, int maxEventBytes, long maxTotalBytes)
{
    private readonly byte[] _buffer = new byte[16 * 1024];
    private int _start;
    private int _end;
    private long _total;
    private bool _eof;

    /// <summary>The next event's data (lines joined with "\n"), or null at the end of the stream.</summary>
    public async Task<string?> ReadEventAsync(CancellationToken ct)
    {
        StringBuilder? data = null;
        while (true)
        {
            var line = await ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                return data?.ToString();
            }

            if (line.Length == 0)
            {
                if (data is not null)
                {
                    return data.ToString();
                }

                continue;
            }

            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                var value = line.AsSpan(5);
                if (value.Length > 0 && value[0] == ' ')
                {
                    value = value[1..];
                }

                if (data is null)
                {
                    data = new StringBuilder();
                }
                else
                {
                    data.Append('\n');
                }

                data.Append(value);
                if (data.Length > maxEventBytes)
                {
                    throw new BackendCallException(BackendStatuses.Error, "too_large");
                }
            }
        }
    }

    private async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        using var line = new MemoryStream();
        while (true)
        {
            var newline = Array.IndexOf(_buffer, (byte)'\n', _start, _end - _start);
            if (newline >= 0)
            {
                line.Write(_buffer, _start, newline - _start);
                _start = newline + 1;
                return Decode(line);
            }

            line.Write(_buffer, _start, _end - _start);
            _start = _end = 0;
            if (line.Length > maxEventBytes)
            {
                throw new BackendCallException(BackendStatuses.Error, "too_large");
            }

            if (_eof)
            {
                return line.Length == 0 ? null : Decode(line);
            }

            int read;
            try
            {
                read = await stream.ReadAsync(_buffer, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                throw new BackendCallException(BackendStatuses.Error, "bad_reply");
            }
            catch (HttpRequestException)
            {
                throw new BackendCallException(BackendStatuses.Error, "bad_reply");
            }

            _total += read;
            if (_total > maxTotalBytes)
            {
                throw new BackendCallException(BackendStatuses.Error, "too_large");
            }

            _eof = read == 0;
            _end = read;
        }
    }

    private static string Decode(MemoryStream line)
    {
        var bytes = line.GetBuffer().AsSpan(0, (int)line.Length);
        if (bytes.Length > 0 && bytes[^1] == '\r')
        {
            bytes = bytes[..^1];
        }

        return Encoding.UTF8.GetString(bytes);
    }
}
