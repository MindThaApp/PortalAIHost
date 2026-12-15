using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Backends;

public sealed class ExternalBackendOptions
{
    public required IScheduler Scheduler { get; init; }

    /// <summary>True when this caller may use external models (the per-app grant; never tool tokens or paired devices).</summary>
    public required Func<ClientPrincipal?, bool> IsAllowed { get; init; }
    /// <summary>Context-aware check (sees both Principal and Caller.Remote for paired devices).</summary>
    public Func<ApiContext, bool>? IsContextAllowed { get; init; }

    /// <summary>Per-app counts for the activity page. Null: not counted.</summary>
    public ActivityTracker? Activity { get; init; }

    /// <summary>Cap on max_tokens sent to the other app (its context is often unknown).</summary>
    public int MaxOutputTokens { get; init; } = 8192;

    public int MaxBatchInputs { get; init; } = 64;

    public int MaxReplyBytes { get; init; } = 16 * 1024 * 1024;
    public int MaxEmbeddingBytes { get; init; } = 64 * 1024 * 1024;
    public int MaxEventBytes { get; init; } = 1024 * 1024;
    /// <summary>Most tool calls one reply may carry, and the most argument text one call may carry (a cap, never a rewrite).</summary>
    public int MaxToolCalls { get; init; } = 64;
    public int MaxToolArgumentBytes { get; init; } = 64 * 1024;
    public long MaxStreamBytes { get; init; } = 64L * 1024 * 1024;

    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromSeconds(ApiLimits.ProgressCommentIntervalSeconds);
}

/// <summary>
/// Serves chat and embeddings for <c>&lt;backend&gt;/&lt;id&gt;</c> models by forwarding them to the other app on this
/// PC (docs/design/external-backends.md 2.1). The request is validated by the host's own rules first; only the fields the
/// host documents are forwarded; the answer is read with size caps, normalised to the host's shape and written through the
/// host's own SSE writer. The request takes a place in the same per-app queue as any other (pause and batch rules apply).
/// It never loads or unloads a host model and never falls back to another model.
/// </summary>
public sealed class ExternalBackend(ExternalBackendHub hub, ExternalBackendOptions options) : IInferenceBackend
{
    /// <summary>The scheduler kind of a backend's requests: each backend has its own slot.</summary>
    public static string SchedulerKind(string backendId) => "external:" + backendId;

    public Task HandleAsync(InferenceRoute route, ApiContext context) => route switch
    {
        InferenceRoute.ChatCompletions => ChatAsync(context),
        InferenceRoute.Embeddings => EmbeddingsAsync(context),
        InferenceRoute.Models => ListModelsAsync(context),
        _ => throw new ApiException(ErrorCodes.NotFound, "Unknown route."),
    };

    private void RequireAllowed(ApiContext context)
    {
        if (!(options.IsContextAllowed?.Invoke(context) ?? options.IsAllowed(context.Principal)))
        {
            throw new ApiException(ErrorCodes.ExternalModelsNotAllowed,
                "This app may not use models from other apps. The user can allow it in Portal AI Host.", "model");
        }
    }

    private async Task ListModelsAsync(ApiContext context)
    {
        var list = new ModelList();
        if (options.IsContextAllowed?.Invoke(context) ?? options.IsAllowed(context.Principal))
        {
            await hub.EnsureFreshAsync(context.Aborted).ConfigureAwait(false);
            list.Data.AddRange(hub.ModelEntries());
        }

        await context.WriteJsonAsync(200, list, AiHostJsonContext.Default.ModelList).ConfigureAwait(false);
    }

    // ---- chat ----------------------------------------------------------------------------------------------------

    private async Task ChatAsync(ApiContext context)
    {
        var body = context.ReadJson(AiHostJsonContext.Default.ChatCompletionRequest);
        RequestValidator.ValidateChat(body);
        RequireAllowed(context);
        var model = await hub.ResolveAsync(body.Model ?? "", context.Aborted).ConfigureAwait(false);
        RefuseLocalOnlyForGateway(context, model);
        CheckChatFeatures(body, model);
        var payload = JsonSerializer.SerializeToUtf8Bytes(Forwarded(body, model.Model.RawId, options.MaxOutputTokens),
            AiHostJsonContext.Default.ChatCompletionRequest);
        context.ResponseHeaders[HeaderNames.Model] = model.Id;

        using var deadline = Deadline(context);
        using var activity = context.Principal is { } p ? options.Activity?.Begin(p.AppId) : null;
        var responseId = "chatcmpl-" + TokenFormat.NewId("", 12);

        if (body.Stream != true)
        {
            await using var lease = await AcquireAsync(context, model, deadline, null).ConfigureAwait(false);
            context.SetQueueWait(lease.QueueWait);
            activity?.StartGeneration();
            var reply = await CallAsync(model, model.Profile.ChatPath, payload, options.MaxReplyBytes, deadline).ConfigureAwait(false);
            var answer = ParseChat(reply, model.Id, responseId);
            activity?.AddTokens(answer.Usage?.CompletionTokens ?? 0);
            await context.WriteJsonAsync(200, answer, AiHostJsonContext.Default.ChatCompletionResponse).ConfigureAwait(false);
            return;
        }

        // Streaming: like the host's own chats, headers go out once the request is accepted; later failures are in-stream errors.
        await context.StartStreamAsync().ConfigureAwait(false);
        await using var pump = new ProgressPump(context, options.ProgressInterval);
        await using (var lease = await AcquireAsync(context, model, deadline, pump).ConfigureAwait(false))
        {
            await pump.StopAsync(new PortalProgressEvent { Event = ProgressEvents.Started }).ConfigureAwait(false);
            activity?.StartGeneration();
            var streamed = await StreamAsync(context, model, payload, responseId, deadline).ConfigureAwait(false);
            activity?.AddTokens(streamed);
        }

        await context.WriteSseDoneAsync().ConfigureAwait(false);
        await context.CompleteAsync().ConfigureAwait(false);
    }

    /// <summary>Tools, json_schema and pictures need a "yes"; unknown is refused rather than ignored by the other app.</summary>
    private static void CheckChatFeatures(ChatCompletionRequest body, ResolvedExternalModel model)
    {
        if (model.Kind == ModelKinds.Embedding)
        {
            throw NotSupported($"{model.BackendName} reports this model as an embedding model; it cannot chat.", "model");
        }

        if (body.Tools is { Count: > 0 } && model.Features.Tools != FeatureSupport.Yes)
        {
            throw NotSupported($"{model.BackendName} does not report tool calling for this model.", "tools");
        }

        if (body.ResponseFormat?.Type == "json_schema" && model.Features.JsonSchema != FeatureSupport.Yes)
        {
            throw NotSupported($"{model.BackendName} does not report JSON schema output for this model.", "response_format");
        }

        if (body.Messages.Any(m => m.Content?.ImageCount > 0) && model.Features.Vision != FeatureSupport.Yes)
        {
            throw NotSupported($"{model.BackendName} does not report that this model reads pictures.", "messages");
        }
    }

    /// <summary>A gateway app may forward a request online, so a request that must stay on this PC is refused (409, like a paired-PC route).</summary>
    private static void RefuseLocalOnlyForGateway(ApiContext context, ResolvedExternalModel model)
    {
        if (model.Profile.Gateway && context.Request.Headers.TryGetValue(HeaderNames.LocalOnly, out var value) &&
            string.Equals(value.Trim(), "1", StringComparison.Ordinal))
        {
            throw new ApiException(ErrorCodes.RemoteRouteRefused,
                $"This request may only run on this PC, and {model.BackendName} may pass requests on to online services.", "model");
        }
    }

    private static ApiException NotSupported(string message, string param) => new(ErrorCodes.FeatureNotSupported, message, param);

    /// <summary>Only the fields the host documents, with the app's raw model id; host-only switches are not sent.</summary>
    internal static ChatCompletionRequest Forwarded(ChatCompletionRequest body, string rawModel, int maxOutputTokens) => new()
    {
        Model = rawModel,
        Messages = body.Messages.Select(m => new ChatMessage
        {
            Role = m.Role, Content = m.Content, Name = m.Name, ToolCalls = m.ToolCalls, ToolCallId = m.ToolCallId,
        }).ToList(),
        Stream = body.Stream == true ? true : null,
        StreamOptions = body.Stream == true ? body.StreamOptions : null,
        MaxTokens = Math.Min(body.MaxTokens ?? body.MaxCompletionTokens ?? maxOutputTokens, maxOutputTokens),
        Temperature = body.Temperature,
        TopP = body.TopP,
        Stop = body.Stop,
        Seed = body.Seed,
        PresencePenalty = body.PresencePenalty,
        FrequencyPenalty = body.FrequencyPenalty,
        ResponseFormat = body.ResponseFormat,
        ReasoningEffort = body.ReasoningEffort,
        Tools = body.Tools is { Count: > 0 } ? body.Tools : null,
        ToolChoice = body.Tools is { Count: > 0 } ? body.ToolChoice : null,
        ParallelToolCalls = body.Tools is { Count: > 0 } ? body.ParallelToolCalls : null,
    };

    private ChatCompletionResponse ParseChat(BackendReply reply, string modelId, string responseId)
    {
        ChatCompletionResponse? answer;
        try
        {
            var node = JsonNode.Parse(reply.Body);
            if (node is not JsonObject obj || obj.ContainsKey("error"))
            {
                throw AppFailed();
            }

            if (obj["choices"] is JsonArray choices)
            {
                foreach (var choice in choices.OfType<JsonObject>())
                {
                    NormaliseReasoning(choice["message"] as JsonObject);
                }
            }

            answer = obj.Deserialize(AiHostJsonContext.Default.ChatCompletionResponse);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw AppFailed();
        }

        if (answer is null || answer.Choices.Count == 0)
        {
            throw AppFailed();
        }

        var guard = new ToolGuard(options);
        foreach (var choice in answer.Choices)
        {
            if (choice?.Message is null)
            {
                throw AppFailed();
            }

            guard.Check(choice.Message.ToolCalls, positional: true);
        }

        answer.Id = responseId;
        answer.Object = "chat.completion";
        answer.Model = modelId;
        return answer;
    }

    /// <summary>Relays the other app's events one by one in the host's chunk shape. Returns the number of content pieces.</summary>
    private async Task<long> StreamAsync(ApiContext context, ResolvedExternalModel model, byte[] payload, string responseId,
        DeadlineScope deadline)
    {
        using var request = BackendHttp.Request(HttpMethod.Post, model.Address.Resolve(model.Profile.ChatPath), hub.KeyFor(model.BackendId),
            payload);
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("text/event-stream");
        HttpResponseMessage response;
        try
        {
            response = await BackendHttp.OpenAsync(hub.Http, request, deadline.Token).ConfigureAwait(false);
        }
        catch (BackendCallException ex)
        {
            throw Failure(model, ex);
        }
        catch (OperationCanceledException) when (deadline.IsDeadline)
        {
            throw DeadlinePassed();
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (status != 200)
            {
                throw Failure(model, BackendHttp.StatusFailure(status));
            }

            try
            {
                var type = response.Content.Headers.ContentType?.MediaType ?? "";
                if (!type.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase))
                {
                    // The app answered in one piece: send it as one chunk.
                    var body = await BackendHttp.ReadCappedAsync(response.Content, options.MaxReplyBytes, deadline.Token).ConfigureAwait(false);
                    var whole = ParseChat(new BackendReply(status, type, body), model.Id, responseId);
                    var message = whole.Choices[0].Message;
                    await context.WriteSseDataAsync(new ChatCompletionChunk
                    {
                        Id = responseId, Model = model.Id, Created = whole.Created, Usage = whole.Usage,
                        Choices =
                        [
                            new ChatChunkChoice
                            {
                                Delta = new ChatDeltaMessage
                                {
                                    Role = ChatRoles.Assistant, Content = message.Content, ReasoningContent = message.ReasoningContent,
                                    ToolCalls = message.ToolCalls,
                                },
                                FinishReason = whole.Choices[0].FinishReason,
                            },
                        ],
                    }, AiHostJsonContext.Default.ChatCompletionChunk).ConfigureAwait(false);
                    return string.IsNullOrEmpty(message.Content) ? 0 : 1;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                var reader = new SseEventReader(stream, options.MaxEventBytes, options.MaxStreamBytes);
                long pieces = 0;
                var toolGuard = new ToolGuard(options);
                while (await reader.ReadEventAsync(deadline.Token).ConfigureAwait(false) is { } data)
                {
                    if (data.Trim() == "[DONE]")
                    {
                        break;
                    }

                    if (ParseChunk(data, model.Id, responseId) is not { } chunk)
                    {
                        continue;
                    }

                    foreach (var choice in chunk.Choices)
                    {
                        toolGuard.Check(choice.Delta.ToolCalls, positional: false);
                    }

                    await context.WriteSseDataAsync(chunk, AiHostJsonContext.Default.ChatCompletionChunk).ConfigureAwait(false);
                    if (chunk.Choices.Any(c => !string.IsNullOrEmpty(c.Delta.Content) || !string.IsNullOrEmpty(c.Delta.ReasoningContent)))
                    {
                        pieces++;
                    }
                }

                return pieces;
            }
            catch (BackendCallException ex)
            {
                throw Failure(model, ex);
            }
            catch (OperationCanceledException) when (deadline.IsDeadline)
            {
                throw DeadlinePassed();
            }
        }
    }

    /// <summary>
    /// Holds a reply's tool calls to the caps: call count, a call's index, and the UTF-8 size of its id, type, name and
    /// arguments (summed over a streamed call's fragments). Over a cap the reply is refused whole, never trimmed.
    /// </summary>
    private sealed class ToolGuard(ExternalBackendOptions options)
    {
        private const int MaxTextBytes = 256;
        private readonly Dictionary<int, int[]> _sizes = new();

        public void Check(List<ToolCall>? calls, bool positional)
        {
            if (calls is null)
            {
                return;
            }

            if (calls.Count > options.MaxToolCalls)
            {
                throw AppFailed();
            }

            for (var i = 0; i < calls.Count; i++)
            {
                var call = calls[i] ?? throw AppFailed();
                var index = call.Index ?? (positional ? i : 0);
                if (index < 0 || index >= options.MaxToolCalls)
                {
                    throw AppFailed();
                }

                if (!_sizes.TryGetValue(index, out var sizes))
                {
                    _sizes[index] = sizes = new int[4];
                }

                Add(sizes, 0, call.Id, MaxTextBytes);
                Add(sizes, 1, call.Type, MaxTextBytes);
                Add(sizes, 2, call.Function?.Name, MaxTextBytes);
                Add(sizes, 3, call.Function?.Arguments, options.MaxToolArgumentBytes);
            }
        }

        private static void Add(int[] sizes, int slot, string? text, int max)
        {
            if (text is null)
            {
                return;
            }

            var total = (long)sizes[slot] + System.Text.Encoding.UTF8.GetByteCount(text);
            if (total > max)
            {
                throw AppFailed();
            }

            sizes[slot] = (int)total;
        }
    }

    /// <summary>One event as a host chunk; null for events without choices or usage. An error event ends the stream.</summary>
    private static ChatCompletionChunk? ParseChunk(string data, string modelId, string responseId)
    {
        ChatCompletionChunk? chunk;
        try
        {
            if (JsonNode.Parse(data) is not JsonObject obj)
            {
                return null;
            }

            if (obj.ContainsKey("error"))
            {
                throw AppFailed();
            }

            if (obj["choices"] is JsonArray choices)
            {
                foreach (var choice in choices.OfType<JsonObject>())
                {
                    NormaliseReasoning(choice["delta"] as JsonObject);
                }
            }

            chunk = obj.Deserialize(AiHostJsonContext.Default.ChatCompletionChunk);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw AppFailed();
        }

        if (chunk is null || (chunk.Choices.Count == 0 && chunk.Usage is null))
        {
            return null;
        }

        if (chunk.Choices.Any(c => c?.Delta is null))
        {
            throw AppFailed();
        }

        chunk.Id = responseId;
        chunk.Object = "chat.completion.chunk";
        chunk.Model = modelId;
        return chunk;
    }

    /// <summary>Apps name the reasoning text <c>reasoning</c> or <c>reasoning_content</c>; the host always sends <c>reasoning_content</c>.</summary>
    internal static void NormaliseReasoning(JsonObject? message)
    {
        if (message is null)
        {
            return;
        }

        if (message["reasoning"] is JsonValue reasoning && !message.ContainsKey("reasoning_content") &&
            reasoning.TryGetValue<string>(out var text))
        {
            message["reasoning_content"] = text;
        }

        message.Remove("reasoning");
    }

    // ---- embeddings ----------------------------------------------------------------------------------------------

    private async Task EmbeddingsAsync(ApiContext context)
    {
        var body = context.ReadJson(AiHostJsonContext.Default.EmbeddingsRequest);
        RequestValidator.ValidateEmbeddings(body, options.MaxBatchInputs);
        RequireAllowed(context);
        var model = await hub.ResolveAsync(body.Model ?? "", context.Aborted).ConfigureAwait(false);
        RefuseLocalOnlyForGateway(context, model);
        if (model.Kind != ModelKinds.Embedding || model.Features.Embeddings != FeatureSupport.Yes)
        {
            throw NotSupported($"{model.BackendName} does not report this model as an embedding model.", "model");
        }

        // Always asked as floats (not every app supports base64); converted below when the app asked for base64.
        var payload = JsonSerializer.SerializeToUtf8Bytes(new EmbeddingsRequest
        {
            Model = model.Model.RawId, Input = body.Input, EncodingFormat = "float",
        }, AiHostJsonContext.Default.EmbeddingsRequest);
        context.ResponseHeaders[HeaderNames.Model] = model.Id;
        using var deadline = Deadline(context);
        using var activity = context.Principal is { } p ? options.Activity?.Begin(p.AppId) : null;
        await using var lease = await AcquireAsync(context, model, deadline, null).ConfigureAwait(false);
        context.SetQueueWait(lease.QueueWait);
        activity?.StartGeneration();
        var reply = await CallAsync(model, model.Profile.EmbeddingsPath, payload, options.MaxEmbeddingBytes, deadline).ConfigureAwait(false);
        EmbeddingsResponse? answer;
        try
        {
            answer = JsonSerializer.Deserialize(reply.Body, AiHostJsonContext.Default.EmbeddingsResponse);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw AppFailed();
        }

        if (answer is null || answer.Data.Count != body.Input.Values.Count)
        {
            throw AppFailed();
        }

        var base64 = body.EncodingFormat == "base64";
        var data = new List<EmbeddingData>(answer.Data.Count);
        foreach (var item in answer.Data.OrderBy(d => d.Index))
        {
            float[] floats;
            try
            {
                floats = item.Embedding.ToFloats();
            }
            catch (FormatException)
            {
                throw AppFailed();
            }

            data.Add(new EmbeddingData
            {
                Index = item.Index,
                Embedding = base64 ? EmbeddingVector.FromFloatsAsBase64(floats) : EmbeddingVector.FromFloats(floats),
            });
        }

        await context.WriteJsonAsync(200, new EmbeddingsResponse { Data = data, Model = model.Id, Usage = answer.Usage },
            AiHostJsonContext.Default.EmbeddingsResponse).ConfigureAwait(false);
    }

    // ---- shared --------------------------------------------------------------------------------------------------

    private async Task<BackendReply> CallAsync(ResolvedExternalModel model, string path, byte[] payload, int maxBytes, DeadlineScope deadline)
    {
        using var request = BackendHttp.Request(HttpMethod.Post, model.Address.Resolve(path), hub.KeyFor(model.BackendId), payload);
        BackendReply reply;
        try
        {
            using var response = await BackendHttp.OpenAsync(hub.Http, request, deadline.Token).ConfigureAwait(false);
            var body = await BackendHttp.ReadCappedAsync(response.Content, maxBytes, deadline.Token).ConfigureAwait(false);
            reply = new BackendReply((int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, body);
        }
        catch (BackendCallException ex)
        {
            throw Failure(model, ex);
        }
        catch (OperationCanceledException) when (deadline.IsDeadline)
        {
            throw DeadlinePassed();
        }

        if (reply.Status != 200)
        {
            throw Failure(model, BackendHttp.StatusFailure(reply.Status));
        }

        return reply;
    }

    /// <summary>Maps a failed call to the API error apps see. Never echoes the other app's text.</summary>
    private ApiException Failure(ResolvedExternalModel model, BackendCallException ex)
    {
        if (ex.Status is BackendStatuses.NotRunning or BackendStatuses.NeedsKey || ex.Reason is "redirect" or "not_loopback")
        {
            hub.MarkStale(model.BackendId, ex.Status == BackendStatuses.NotRunning ? BackendStatuses.NotRunning
                : ex.Status == BackendStatuses.NeedsKey ? BackendStatuses.NeedsKey : BackendStatuses.Error);
            return new ApiException(ErrorCodes.BackendUnavailable,
                $"{model.BackendName} is not answering. Start it, or pick another model.", retryAfterMs: hub.Options.RetryAfterMs)
            {
                Details = new()
                {
                    ["reason"] = JsonSerializer.SerializeToElement(ex.Status, AiHostJsonContext.Default.String),
                    ["backend"] = JsonSerializer.SerializeToElement(model.BackendId, AiHostJsonContext.Default.String),
                },
            };
        }

        if (ex.HttpStatus == 404)
        {
            hub.MarkStale(model.BackendId, BackendStatuses.Running);
            return new ApiException(ErrorCodes.ModelNotFound, $"{model.BackendName} no longer has this model.", "model");
        }

        if (ex.HttpStatus is >= 400 and < 500)
        {
            return new ApiException(ErrorCodes.InvalidRequest, $"{model.BackendName} refused this request.");
        }

        return ex.Reason == "too_large"
            ? new ApiException(ErrorCodes.EngineError, $"The answer from {model.BackendName} was too large.")
            : new ApiException(ErrorCodes.EngineError, $"{model.BackendName} failed to answer.");
    }

    private static ApiException AppFailed() => new(ErrorCodes.EngineError, "The other app did not answer in the expected form.");

    private static ApiException DeadlinePassed() =>
        new(ErrorCodes.DeadlineExceeded, "The request deadline passed.")
        {
            Details = new() { ["phase"] = JsonSerializer.SerializeToElement(DeadlinePhases.Generating, AiHostJsonContext.Default.String) },
        };

    private async Task<ISchedulerLease> AcquireAsync(ApiContext context, ResolvedExternalModel model, DeadlineScope deadline,
        ProgressPump? pump)
    {
        try
        {
            var progress = pump is null ? null : new Reporter(e =>
            {
                if (e.Kind == QueueEventKind.Queued)
                {
                    pump.Report(new PortalProgressEvent { Event = ProgressEvents.Queued, Position = e.Position });
                }
            });
            return await options.Scheduler.AcquireAsync(context.CreateSchedulingRequest(SchedulerKind(model.BackendId)), progress,
                deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsDeadline)
        {
            throw new ApiException(ErrorCodes.DeadlineExceeded, "The request deadline passed.")
            {
                Details = new() { ["phase"] = JsonSerializer.SerializeToElement(DeadlinePhases.Queued, AiHostJsonContext.Default.String) },
            };
        }
    }

    private static DeadlineScope Deadline(ApiContext context)
    {
        var remaining = context.Options.Deadline - context.Time.GetUtcNow();
        return new DeadlineScope(context.Aborted, remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining, context.Time);
    }

    private sealed class Reporter(Action<QueueEvent> report) : IProgress<QueueEvent>
    {
        public void Report(QueueEvent value) => report(value);
    }

    private sealed class DeadlineScope : IDisposable
    {
        private readonly CancellationTokenSource _timer;
        private readonly CancellationTokenSource _linked;

        public DeadlineScope(CancellationToken aborted, TimeSpan remaining, TimeProvider time)
        {
            _timer = new CancellationTokenSource(remaining, time);
            _linked = CancellationTokenSource.CreateLinkedTokenSource(aborted, _timer.Token);
        }

        public CancellationToken Token => _linked.Token;

        public bool IsDeadline => _timer.IsCancellationRequested;

        public void Dispose()
        {
            _linked.Dispose();
            _timer.Dispose();
        }
    }
}
