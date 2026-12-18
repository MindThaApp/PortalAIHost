using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Backends.ComfyUi;

/// <summary>Known ComfyUI WebSocket event types.</summary>
public enum ComfyUiWsMessageKind
{
    Status,
    Executing,
    Progress,
    Executed,
    ExecutionError,
    ExecutionInterrupted,
}

/// <summary>Parsed ComfyUI WebSocket progress or execution event.</summary>
public sealed record ComfyUiWsMessage(
    ComfyUiWsMessageKind Kind,
    string? PromptId = null,
    string? NodeId = null,
    string? NodeType = null,
    int? QueueRemaining = null,
    int? Step = null,
    int? Steps = null,
    double? Fraction = null,
    string? ErrorMessage = null)
{
    /// <summary>True when ComfyUI sends <c>executing</c> with a null/empty node, signalling prompt completion.</summary>
    public bool IsExecutionFinished => Kind == ComfyUiWsMessageKind.Executing && string.IsNullOrEmpty(NodeId);
}

/// <summary>
/// ComfyUI WebSocket progress listener and message parser (adapted from SwarmUI's MIT-licensed C# pattern).
/// Parses <c>status</c>, <c>executing</c>, <c>progress</c>, <c>executed</c>, <c>execution_error</c>,
/// and <c>execution_interrupted</c> frames and maps them to host progress types.
/// </summary>
public static class ComfyUiWebSocketProgress
{
    public const int DefaultMaxMessageBytes = 2 * 1024 * 1024;
    private const int ReceiveBufferBytes = 4096;

    /// <summary>Builds the ComfyUI <c>/ws?clientId=...</c> WebSocket URI from a validated HTTP backend address.</summary>
    public static Uri BuildWebSocketUri(BackendAddress address, string clientId)
    {
        ArgumentNullException.ThrowIfNull(address);
        var httpUri = address.Resolve("/ws?clientId=" + Uri.EscapeDataString(clientId ?? ""));
        var builder = new UriBuilder(httpUri)
        {
            Scheme = string.Equals(httpUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? "wss" : "ws",
        };
        return builder.Uri;
    }

    /// <summary>Clamps a ComfyUI <c>value / max</c> progress ratio into <c>[0.0, 1.0]</c>.</summary>
    public static double ClampProgress(double value, double max)
    {
        if (!double.IsFinite(value) || !double.IsFinite(max) || max <= 0)
        {
            return 0.0;
        }

        var ratio = value / max;
        if (!double.IsFinite(ratio))
        {
            return 0.0;
        }

        return Math.Clamp(ratio, 0.0, 1.0);
    }

    /// <summary>Parses a ComfyUI WebSocket JSON text message.</summary>
    public static bool TryParseMessage(string? json, out ComfyUiWsMessage? message)
    {
        message = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        return TryParseMessage(Encoding.UTF8.GetBytes(json), out message);
    }

    /// <summary>Parses a UTF-8 encoded ComfyUI WebSocket JSON text message without throwing on malformed input.</summary>
    public static bool TryParseMessage(ReadOnlySpan<byte> utf8Json, out ComfyUiWsMessage? message)
    {
        message = null;
        if (utf8Json.IsEmpty)
        {
            return false;
        }

        try
        {
            var reader = new Utf8JsonReader(utf8Json);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("type", out var typeEl) ||
                typeEl.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var typeName = typeEl.GetString();
            if (string.IsNullOrEmpty(typeName))
            {
                return false;
            }

            var hasData = root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object;
            if (!hasData)
            {
                return false;
            }

            switch (typeName)
            {
                case "status":
                {
                    int? queueRemaining = null;
                    if (data.TryGetProperty("status", out var statusObj) &&
                        statusObj.ValueKind == JsonValueKind.Object &&
                        statusObj.TryGetProperty("exec_info", out var execInfo) &&
                        execInfo.ValueKind == JsonValueKind.Object &&
                        execInfo.TryGetProperty("queue_remaining", out var qrEl) &&
                        TryReadInt(qrEl, out var qr))
                    {
                        queueRemaining = Math.Max(0, qr);
                    }

                    message = new ComfyUiWsMessage(ComfyUiWsMessageKind.Status, QueueRemaining: queueRemaining);
                    return true;
                }

                case "executing":
                {
                    var nodeId = ReadOptionalString(data, "node");
                    var promptId = ReadOptionalString(data, "prompt_id");
                    message = new ComfyUiWsMessage(ComfyUiWsMessageKind.Executing, PromptId: promptId, NodeId: nodeId);
                    return true;
                }

                case "progress":
                {
                    double rawValue = 0; var hasValue = data.TryGetProperty("value", out var valueEl) && TryReadDouble(valueEl, out rawValue);
                    double rawMax = 0; var hasMax = data.TryGetProperty("max", out var maxEl) && TryReadDouble(maxEl, out rawMax);
                    if (!hasValue || !hasMax)
                    {
                        return false;
                    }

                    var fraction = ClampProgress(rawValue, rawMax);
                    var maxSteps = double.IsFinite(rawMax) && rawMax > 0 ? (int)Math.Clamp(Math.Round(rawMax), 0, int.MaxValue) : 0;
                    var step = double.IsFinite(rawValue)
                        ? (maxSteps > 0
                            ? (int)Math.Clamp(Math.Round(rawValue), 0, maxSteps)
                            : Math.Max(0, (int)Math.Clamp(Math.Round(rawValue), 0, int.MaxValue)))
                        : 0;

                    var promptId = ReadOptionalString(data, "prompt_id");
                    var nodeId = ReadOptionalString(data, "node");
                    message = new ComfyUiWsMessage(
                        ComfyUiWsMessageKind.Progress,
                        PromptId: promptId,
                        NodeId: nodeId,
                        Step: step,
                        Steps: maxSteps,
                        Fraction: fraction);
                    return true;
                }

                case "executed":
                {
                    var nodeId = ReadOptionalString(data, "node");
                    var promptId = ReadOptionalString(data, "prompt_id");
                    message = new ComfyUiWsMessage(ComfyUiWsMessageKind.Executed, PromptId: promptId, NodeId: nodeId);
                    return true;
                }

                case "execution_error":
                {
                    var promptId = ReadOptionalString(data, "prompt_id");
                    var nodeId = ReadOptionalString(data, "node_id") ?? ReadOptionalString(data, "node");
                    var nodeType = ReadOptionalString(data, "node_type");
                    var errorText = ReadOptionalString(data, "exception_message")
                        ?? ReadOptionalString(data, "exception_type")
                        ?? "ComfyUI reported an execution error.";
                    message = new ComfyUiWsMessage(
                        ComfyUiWsMessageKind.ExecutionError,
                        PromptId: promptId,
                        NodeId: nodeId,
                        NodeType: nodeType,
                        ErrorMessage: errorText);
                    return true;
                }

                case "execution_interrupted":
                {
                    var promptId = ReadOptionalString(data, "prompt_id");
                    var nodeId = ReadOptionalString(data, "node_id") ?? ReadOptionalString(data, "node");
                    var nodeType = ReadOptionalString(data, "node_type");
                    message = new ComfyUiWsMessage(
                        ComfyUiWsMessageKind.ExecutionInterrupted,
                        PromptId: promptId,
                        NodeId: nodeId,
                        NodeType: nodeType);
                    return true;
                }

                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Maps a parsed ComfyUI WebSocket message to a <see cref="GenerationProgress"/> update, when applicable.</summary>
    public static GenerationProgress? ToGenerationProgress(ComfyUiWsMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.Kind switch
        {
            ComfyUiWsMessageKind.Progress => new GenerationProgress(
                GenerationStages.Sampling,
                message.Step ?? 0,
                message.Steps ?? 0,
                Math.Clamp(message.Fraction ?? 0.0, 0.0, 1.0)),
            ComfyUiWsMessageKind.Executing when !message.IsExecutionFinished => new GenerationProgress(
                GenerationStages.Sampling, 0, 0, 0.0),
            ComfyUiWsMessageKind.Executing when message.IsExecutionFinished => new GenerationProgress(
                GenerationStages.Saving, 0, 0, 1.0),
            ComfyUiWsMessageKind.Executed => new GenerationProgress(
                GenerationStages.Saving, 0, 0, 1.0),
            _ => null,
        };
    }

    /// <summary>Maps a parsed ComfyUI WebSocket message to a <see cref="PortalProgressEvent"/> for <c>ProgressPump</c>.</summary>
    public static PortalProgressEvent? ToPortalProgressEvent(ComfyUiWsMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.Kind switch
        {
            ComfyUiWsMessageKind.Status when message.QueueRemaining is { } qr => new PortalProgressEvent
            {
                Event = ProgressEvents.Queued,
                Position = Math.Max(0, qr),
            },
            ComfyUiWsMessageKind.Executing when !message.IsExecutionFinished => new PortalProgressEvent
            {
                Event = ProgressEvents.Started,
            },
            ComfyUiWsMessageKind.Progress => new PortalProgressEvent
            {
                Event = ProgressEvents.Loading,
                Progress = Math.Clamp(message.Fraction ?? 0.0, 0.0, 1.0),
            },
            _ => null,
        };
    }

    /// <summary>
    /// Reads ComfyUI WebSocket messages from <paramref name="socket"/> until the prompt finishes, fails,
    /// is interrupted, the socket closes, or <paramref name="ct"/> is cancelled.
    /// </summary>
    public static async Task ListenAsync(
        WebSocket socket,
        string? expectedPromptId,
        Action<ComfyUiWsMessage> onMessage,
        CancellationToken ct,
        int maxMessageBytes = DefaultMaxMessageBytes)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(onMessage);
        if (maxMessageBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxMessageBytes));
        }

        var buffer = ArrayPool<byte>.Shared.Rent(ReceiveBufferBytes);
        using var messageBuffer = new MemoryStream();
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                messageBuffer.SetLength(0);
                var oversized = false;
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, 0, ReceiveBufferBytes), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    if (result.MessageType == WebSocketMessageType.Text && !oversized)
                    {
                        if (messageBuffer.Length + result.Count > maxMessageBytes)
                        {
                            oversized = true;
                            messageBuffer.SetLength(0);
                        }
                        else if (result.Count > 0)
                        {
                            messageBuffer.Write(buffer, 0, result.Count);
                        }
                    }
                }
                while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text || oversized || messageBuffer.Length == 0)
                {
                    continue;
                }

                var span = messageBuffer.GetBuffer().AsSpan(0, (int)messageBuffer.Length);
                if (!TryParseMessage(span, out var msg) || msg is null)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(expectedPromptId) &&
                    !string.IsNullOrEmpty(msg.PromptId) &&
                    !string.Equals(msg.PromptId, expectedPromptId, StringComparison.Ordinal))
                {
                    continue;
                }

                onMessage(msg);

                if (msg.IsExecutionFinished ||
                    msg.Kind is ComfyUiWsMessageKind.ExecutionError or ComfyUiWsMessageKind.ExecutionInterrupted)
                {
                    return;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Best-effort WebSocket connection and listener for <see cref="ComfyUiBackend"/>.
    /// Never fails the parent job if the ComfyUI server does not expose <c>/ws</c> or drops the socket.
    /// </summary>
    internal static async Task ConnectAndListenAsync(
        BackendAddress address,
        string clientId,
        string? expectedPromptId,
        Action<ComfyUiWsMessage> onMessage,
        TimeSpan connectTimeout,
        CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(connectTimeout);
            await socket.ConnectAsync(BuildWebSocketUri(address, clientId), connectCts.Token).ConfigureAwait(false);
            await ListenAsync(socket, expectedPromptId, onMessage, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Connect timeout elapsed; fall back to HTTP history polling.
        }
        catch (OperationCanceledException)
        {
            // Caller cancelled the job or stopped the listener after history polling completed.
        }
        catch (WebSocketException)
        {
            // Server does not support /ws or closed unexpectedly; HTTP history polling handles completion.
        }
        finally
        {
            if (socket.State == WebSocketState.Open)
            {
                try
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", closeCts.Token).ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }
    }

    private static string? ReadOptionalString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = el.GetString();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static bool TryReadInt(JsonElement el, out int value)
    {
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryReadDouble(JsonElement el, out double value)
    {
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out value))
        {
            return true;
        }

        value = 0;
        return false;
    }
}
