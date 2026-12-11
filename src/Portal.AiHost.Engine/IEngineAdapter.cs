using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine;

/// <summary>Loopback endpoint and key chosen for one engine launch.</summary>
public sealed record EngineEndpoint(int Port, string ApiKey)
{
    public const string Host = "127.0.0.1";
    public Uri BaseAddress => new($"http://{Host}:{Port}/");
}

/// <summary>
/// A resolved engine executable: flavour name (cuda, vulkan, cpu) and its path. <paramref name="PathPrepend"/> is a folder
/// put in front of the child's PATH so it finds the shared CUDA runtime (null for builds that carry everything).
/// </summary>
public sealed record EngineBinary(string Flavour, string ExePath, string? PathPrepend = null);

/// <summary>
/// Per engine kind knowledge: how to build the argument list and which HTTP routes the engine
/// serves. <see cref="EngineSupervisor"/> is generic over it, so a whisper.cpp engine is a new
/// adapter, not a new supervisor.
/// </summary>
public interface IEngineAdapter
{
    string EngineKind { get; }
    string HealthPath { get; }
    string ChatPath { get; }
    string EmbeddingsPath { get; }
    string RerankPath => "/v1/rerank";
    string TokenizePath { get; }
    string ApplyTemplatePath { get; }

    /// <summary>Resolves CLI capabilities for the chosen engine executable (for example via cached <c>--help</c>).</summary>
    Task<LlamaEngineCapabilities?> ResolveCapabilitiesAsync(string exePath, CancellationToken ct) =>
        Task.FromResult<LlamaEngineCapabilities?>(null);

    /// <summary>Argument list for one launch. Must bind loopback only and never carry secrets on argv.</summary>
    IReadOnlyList<string> BuildArgs(EngineLaunchSpec spec, EngineEndpoint endpoint);

    /// <summary>Argument list guarded by discovered <paramref name="capabilities"/> when available.</summary>
    IReadOnlyList<string> BuildArgs(EngineLaunchSpec spec, EngineEndpoint endpoint, LlamaEngineCapabilities? capabilities) =>
        BuildArgs(spec, endpoint);

    /// <summary>Optional child-process environment variables (for example per-launch API keys kept off argv).</summary>
    IReadOnlyDictionary<string, string>? BuildEnvironment(EngineLaunchSpec spec, EngineEndpoint endpoint) => null;
}
