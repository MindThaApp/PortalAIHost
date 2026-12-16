using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Abstractions;

/// <summary>Lifecycle of one supervised engine (architecture section 1).</summary>
public enum EngineState
{
    Stopped,
    Starting,
    Loading,
    Ready,
    Stopping,
    Failed,
}

/// <summary>
/// Where a model runs. Produced by the placement planner, consumed by an engine adapter.
/// Phase 1 fills one device; the list leaves room for multi-GPU later.
/// </summary>
public sealed record Placement
{
    /// <summary>vulkan or cpu (open string).</summary>
    public string Backend { get; init; } = "cpu";

    public IReadOnlyList<PlacementDevice> Devices { get; init; } = Array.Empty<PlacementDevice>();
    public int GpuLayers { get; init; }
    public int TotalLayers { get; init; }

    /// <summary>MoE expert layers kept on the CPU (--n-cpu-moe), null for dense models.</summary>
    public int? CpuMoeLayers { get; init; }

    public int ContextTokens { get; init; }
    public int ParallelSlots { get; init; } = 1;

    /// <summary>True when <see cref="ContextTokens"/> already holds the total context across all <see cref="ParallelSlots"/>.</summary>
    public bool ContextIsTotal { get; init; }

    /// <summary>KV cache type, for example f16 or q8_0.</summary>
    public string KvType { get; init; } = "f16";

    /// <summary>True when llama-server should disable mmap (emit <c>--load-mode none</c> or legacy <c>--no-mmap</c>).</summary>
    public bool NoMmap { get; init; }

    /// <summary>
    /// Explicit <c>llama-server --load-mode</c> selection (for example <c>"dio"</c>, <c>"none"</c>, <c>"mmap"</c>, or <c>"auto"</c>).
    /// When null and <see cref="NoMmap"/> is false, the engine adapter prefers <c>dio</c>, then <c>none</c>, then <c>mmap</c>/<c>auto</c> when supported.
    /// </summary>
    public string? LoadMode { get; init; }
}

public sealed record PlacementDevice(string Name, string Vendor, int Layers);

/// <summary>Everything an engine needs to start one model.</summary>
public sealed record EngineLaunchSpec
{
    /// <summary>Engine kind, see <see cref="EngineKinds"/>.</summary>
    public string Engine { get; init; } = EngineKinds.LlamaServer;

    /// <summary>Model kind, see <see cref="ModelKinds"/>.</summary>
    public string Kind { get; init; } = ModelKinds.Chat;

    public string ModelId { get; init; } = "";
    public string DisplayName { get; init; } = "";

    /// <summary>Model files in load order; for split GGUFs the first part comes first.</summary>
    public IReadOnlyList<string> ModelFiles { get; init; } = Array.Empty<string>();

    public Placement Placement { get; init; } = new();
    public bool SupportsTools { get; init; }
    public bool SupportsReasoning { get; init; }

    /// <summary>Picture projector of a vision chat model (llama-server --mmproj), or null. Never listed in <see cref="ModelFiles"/>.</summary>
    public string? MmprojFile { get; init; }

    /// <summary>True to emit --mmproj when <see cref="MmprojFile"/> is set and supported by the engine binary.</summary>
    public bool EnableVisionMmproj { get; init; } = true;

    /// <summary>True to enable Jinja tool calling and grammar/JSON-schema output (--jinja, --grammar).</summary>
    public bool EnableToolCalling { get; init; } = true;

    /// <summary>Optional BNF/GBNF grammar passed via --grammar when supported.</summary>
    public string? Grammar { get; init; }

    /// <summary>True to emit --embeddings for embedding-kind models when supported.</summary>
    public bool EnableEmbeddings { get; init; } = true;

    /// <summary>True to emit --reranking for embedding/rerank models when supported.</summary>
    public bool EnableRerank { get; init; } = true;

    /// <summary>True to launch llama-server in multi-model router mode (--models-dir, --models-max).</summary>
    public bool RouterMode { get; init; }

    /// <summary>Directory containing models when <see cref="RouterMode"/> is true.</summary>
    public string? ModelsDirectory { get; init; }

    /// <summary>Host data root used by <c>PromptCachePolicy.SlotSaveDirectory</c> to pass <c>--slot-save-path</c> when supported.</summary>
    public string? PromptCacheDataDirectory { get; init; }

    /// <summary>Maximum simultaneous models in router mode (--models-max).</summary>
    public int? RouterMaxModels { get; init; }

    /// <summary>MiB of device memory to keep free per device in router mode (--models-memory-margin).</summary>
    public int? RouterMemoryMarginMb { get; init; }

    /// <summary>Optional draft model GGUF path for speculative decoding (--model-draft / -md).</summary>
    public string? DraftModelFile { get; init; }

    /// <summary>Processor threads for generation (llama-server --threads), or null for the engine's own choice.</summary>
    public int? Threads { get; init; }

    /// <summary>Cap on the memory the engine process may commit (Windows job object), or null for none.</summary>
    public long? MemoryLimitBytes { get; init; }

    /// <summary>Preferred backend override from Settings (auto, cuda, vulkan, cpu).</summary>
    public string PreferredBackend { get; init; } = "auto";

    /// <summary>
    /// False when the model is larger than available system RAM or when the user explicitly chose GPU/Vulkan,
    /// so the supervisor never falls back to <c>engine\cpu</c> into a CPU-OOM crash loop.
    /// </summary>
    public bool AllowCpuFallback { get; init; } = true;
}

public sealed record EngineStateChange(
    string Kind,
    EngineState State,
    double Progress = 0,
    string? Message = null,
    long BytesRead = 0,
    long BytesTotal = 0,
    bool TeardownStalled = false);

/// <summary>Raised when the engine dies while serving. In-flight requests see engine_restarting.</summary>
public sealed class EngineCrashedException : Exception
{
    public EngineCrashedException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>An engine-side failure that maps to a stable API error code.</summary>
public sealed class EngineException : Exception
{
    public EngineException(string errorCode, string message, Exception? inner = null, string? details = null, bool memoryCapHit = false)
        : base(message, inner)
    {
        ErrorCode = errorCode;
        Details = details;
        MemoryCapHit = memoryCapHit;
    }

    public string ErrorCode { get; }

    /// <summary>Sanitized multi-line diagnostic details (command line, placement summary, stderr tail, log path).</summary>
    public string? Details { get; }

    /// <summary>True when a Windows Job Object memory cap was reached during a failed load.</summary>
    public bool MemoryCapHit { get; }
}

/// <summary>
/// One supervised engine process for one model role (chat, embedding, later transcription).
/// The generic inference calls take and return contract types, so the host front-end is the same
/// whether the real child process (HTTP proxy) or a fake sits behind it.
/// Methods are safe to call concurrently; state changes are serialised internally.
/// </summary>
public interface IEngineSupervisor : IAsyncDisposable
{
    /// <summary>Model kind this supervisor serves.</summary>
    string Kind { get; }

    EngineState State { get; }

    /// <summary>Spec of the loaded or loading model, null when stopped.</summary>
    EngineLaunchSpec? Current { get; }

    /// <summary>Raised on every state change (admin pipe, /host/status).</summary>
    event EventHandler<EngineStateChange>? StateChanged;

    /// <summary>Starts the engine and completes when it is Ready. Fails with EngineException on error.</summary>
    Task StartAsync(EngineLaunchSpec spec, CancellationToken ct);

    /// <summary>Stops the engine and returns its memory. Idempotent.</summary>
    Task StopAsync(CancellationToken ct);

    /// <summary>Non-streaming chat. Throws EngineCrashedException if the engine dies mid-request.</summary>
    Task<ChatCompletionResponse> ChatAsync(ChatCompletionRequest request, CancellationToken ct);

    /// <summary>Streaming chat. Cancelling ct frees the engine slot promptly.</summary>
    IAsyncEnumerable<ChatCompletionChunk> StreamChatAsync(ChatCompletionRequest request, CancellationToken ct);

    Task<EmbeddingsResponse> EmbedAsync(EmbeddingsRequest request, CancellationToken ct);

    /// <summary>Reranks documents against a query (POST /v1/rerank).</summary>
    Task<RerankResponse> RerankAsync(RerankRequest request, CancellationToken ct) =>
        throw new NotSupportedException("Rerank is not supported by this engine supervisor.");

    /// <summary>Counts tokens exactly as the loaded model would.</summary>
    Task<int> CountTokensAsync(TokenizeRequest request, CancellationToken ct);

    /// <summary>
    /// Sets the operating-system priority of the engine process, now and for every later restart. Lets a host lower
    /// the engine (for example below normal while the user is working) or restore it. Returns false when there is no
    /// process to change or the system refused; the wanted value is still remembered for the next start.
    /// </summary>
    bool SetPriority(System.Diagnostics.ProcessPriorityClass priority) => false;

    /// <summary>
    /// Caps the engine's share of the processor (hard cap, 20 to 100 percent of the PC; 100 removes the cap), now and
    /// for every later restart. Returns false when there is no process to cap or the system refused; the wanted value
    /// is still remembered for the next start.
    /// </summary>
    bool SetCpuCeiling(int percent) => false;

    /// <summary>The processor ceiling last requested, or null when none was.</summary>
    int? RequestedCpuCeiling => null;

    /// <summary>The priority last requested, or null when none was.</summary>
    System.Diagnostics.ProcessPriorityClass? RequestedPriority => null;

    /// <summary>Sanitized multi-line diagnostic details for the last engine failure, if any.</summary>
    string? LastErrorDetails => null;

    /// <summary>True when a terminated engine process stalled in driver teardown (e.g. Threads.Count &lt;= 1 or exceeded 30s).</summary>
    bool TeardownStalled => false;

    /// <summary>PID of the engine process still stuck in kernel/driver teardown, if any.</summary>
    int? StalledTeardownPid => null;
}

/// <summary>An engine supervisor that can say which process it runs.</summary>
public interface IEngineProcess
{
    int? ProcessId { get; }
}

/// <summary>Shared user-visible messages surfaced across supervisor, core runtime, and error localization.</summary>
public static class EngineMessages
{
    public const string StalledTeardown =
        "The graphics driver is still freeing memory; restart Windows if it doesn't clear";
}
