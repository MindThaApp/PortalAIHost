using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Voice;

/// <summary>
/// Reads the recording out of a transcription request. Three shapes are accepted: JSON (<c>audio_base64</c>), the bare
/// audio file as the body (<c>audio/*</c> or <c>application/octet-stream</c>) and an OpenAI-style multipart form whose
/// <c>file</c> part holds the audio and whose optional <c>language</c> part names the language.
/// </summary>
public static class TranscriptionInput
{
    public static (byte[] Audio, string? Language) Read(ApiRequest request)
    {
        if (request.Body.IsEmpty)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The request needs a recording.");
        }

        request.Headers.TryGetValue("Content-Type", out var contentType);
        contentType ??= "";
        var mediaType = contentType.Split(';')[0].Trim().ToLowerInvariant();
        if (mediaType == "application/json")
        {
            return ReadJson(request.Body.Span);
        }

        if (mediaType == "multipart/form-data")
        {
            return ReadMultipart(request.Body.Span, Boundary(contentType));
        }

        if (mediaType.StartsWith("audio/", StringComparison.Ordinal) || mediaType == "application/octet-stream")
        {
            request.Query.TryGetValue("language", out var lang);
            return (request.Body.ToArray(), Clean(lang));
        }

        throw new ApiException(ErrorCodes.InvalidRequest,
            "Content-Type must be application/json, multipart/form-data or audio/wav.", "Content-Type");
    }

    private static (byte[], string?) ReadJson(ReadOnlySpan<byte> body)
    {
        TranscriptionRequest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(body, AiHostJsonContext.Default.TranscriptionRequest);
        }
        catch (JsonException)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The request body is not valid JSON for this endpoint.");
        }

        if (parsed is null || string.IsNullOrEmpty(parsed.AudioBase64))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "audio_base64 is required.", "audio_base64");
        }

        try
        {
            return (Convert.FromBase64String(parsed.AudioBase64), Clean(parsed.Language));
        }
        catch (FormatException)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "audio_base64 is not valid base64.", "audio_base64");
        }
    }

    private static string Boundary(string contentType)
    {
        foreach (var part in contentType.Split(';').Skip(1))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0].Trim().Equals("boundary", StringComparison.OrdinalIgnoreCase))
            {
                var b = kv[1].Trim().Trim('"');
                if (b.Length is > 0 and <= 200)
                {
                    return b;
                }
            }
        }

        throw new ApiException(ErrorCodes.InvalidRequest, "The multipart form has no boundary.", "Content-Type");
    }

    private static (byte[], string?) ReadMultipart(ReadOnlySpan<byte> body, string boundary)
    {
        var delimiter = Encoding.ASCII.GetBytes("--" + boundary);
        byte[]? file = null;
        string? language = null;
        var pos = body.IndexOf(delimiter);
        while (pos >= 0)
        {
            var start = pos + delimiter.Length;
            if (start + 2 > body.Length || (body[start] == '-' && body[start + 1] == '-'))
            {
                break; // The closing delimiter.
            }

            start += 2; // CRLF after the delimiter.
            var next = body[start..].IndexOf(delimiter);
            var end = next < 0 ? body.Length : start + next;
            var part = body[start..end];
            var split = part.IndexOf("\r\n\r\n"u8);
            if (split >= 0)
            {
                var headers = Encoding.UTF8.GetString(part[..split]);
                var content = part[(split + 4)..];
                if (content.Length >= 2 && content[^2] == '\r' && content[^1] == '\n')
                {
                    content = content[..^2];
                }

                var name = FieldName(headers);
                if (name == "file")
                {
                    file = content.ToArray();
                }
                else if (name == "language")
                {
                    language = Clean(Encoding.UTF8.GetString(content));
                }
            }

            pos = next < 0 ? -1 : start + next;
        }

        return file is { Length: > 0 }
            ? (file, language)
            : throw new ApiException(ErrorCodes.InvalidRequest, "The form needs a \"file\" part with the recording.", "file");
    }

    private static string? FieldName(string partHeaders)
    {
        foreach (var line in partHeaders.Split("\r\n"))
        {
            if (!line.StartsWith("Content-Disposition", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Parameters are separated by ";". "name" may be quoted or not; "filename" is a different parameter.
            foreach (var parameter in line.Split(';').Skip(1))
            {
                var kv = parameter.Split('=', 2);
                if (kv.Length == 2 && kv[0].Trim().Equals("name", StringComparison.OrdinalIgnoreCase))
                {
                    return kv[1].Trim().Trim('"');
                }
            }
        }

        return null;
    }

    private static string? Clean(string? language)
    {
        var l = language?.Trim().ToLowerInvariant();
        return l is { Length: > 0 and <= 12 } && l.All(c => char.IsAsciiLetter(c) || c == '-') ? l : null;
    }
}
