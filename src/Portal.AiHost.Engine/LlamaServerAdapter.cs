using System.Globalization;
using Portal.AiHost.Core.PromptCache;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Engine;

/// <summary>Optional extras for the llama-server argument list.</summary>
public sealed record LlamaServerArgsOptions
{
    /// <summary>Value for --override-tensor (for example "exps=CPU"), for MoE models on small GPUs.</summary>
    public string? OverrideTensor { get; init; }

    /// <summary>Optional BNF/GBNF grammar passed via --grammar when supported.</summary>
    public string? Grammar { get; init; }

    /// <summary>Extra flags appended last. They may not change the bind address or the key.</summary>
    public IReadOnlyList<string> ExtraArgs { get; init; } = Array.Empty<string>();
}

/// <summary>Adapter for the bundled llama.cpp llama-server.</summary>
public sealed class LlamaServerAdapter : IEngineAdapter
{
    private readonly LlamaServerArgsOptions _options;
    private readonly ILlamaCapabilitiesProvider _capabilities;

    public LlamaServerAdapter(LlamaServerArgsOptions? options = null, ILlamaCapabilitiesProvider? capabilities = null)
    {
        _options = options ?? new LlamaServerArgsOptions();
        _capabilities = capabilities ?? LlamaCapabilitiesCache.Shared;
    }

    public string EngineKind => EngineKinds.LlamaServer;
    public string HealthPath => "/health";
    public string ChatPath => "/v1/chat/completions";
    public string EmbeddingsPath => "/v1/embeddings";
    public string RerankPath => "/v1/rerank";
    public string TokenizePath => "/tokenize";
    public string ApplyTemplatePath => "/apply-template";

    public Task<LlamaEngineCapabilities?> ResolveCapabilitiesAsync(string exePath, CancellationToken ct) =>
        _capabilities.GetCapabilitiesAsync(exePath, ct);

    public IReadOnlyList<string> BuildArgs(EngineLaunchSpec spec, EngineEndpoint endpoint) =>
        LlamaServerArgs.Build(spec, endpoint, _options);

    public IReadOnlyList<string> BuildArgs(EngineLaunchSpec spec, EngineEndpoint endpoint, LlamaEngineCapabilities? capabilities) =>
        LlamaServerArgs.Build(spec, endpoint, _options, capabilities);

    public IReadOnlyDictionary<string, string>? BuildEnvironment(EngineLaunchSpec spec, EngineEndpoint endpoint) =>
        LlamaServerArgs.BuildEnvironment(endpoint);
}

/// <summary>Builds and validates the llama-server command line.</summary>
public static class LlamaServerArgs
{
    /// <summary>Environment variable read by llama-server for its bearer key (keeps the secret off argv).</summary>
    public const string ApiKeyEnvVar = "LLAMA_API_KEY";

    /// <summary>Upper bound on total <c>--ctx-size</c> passed by default across parallel slots.</summary>
    public const int MaxDefaultContextTokens = 524_288;

    /// <summary>
    /// llama-server refuses --slot-save-path when the folder does not exist (build 12600 and later), so the host makes its own
    /// folder inside its data root first. When that is not possible the option is left out and the model still loads.
    /// </summary>
    private static bool EnsureSlotDirectory(string slotDir)
    {
        try
        {
            Directory.CreateDirectory(slotDir);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    private static readonly string[] ForbiddenValues = { "0.0.0.0", "::", "[::]", "*" };
    private static readonly string[] ProtectedFlags = { "--host", "--port", "-m", "--model", "--mmproj", "-mm", "--models-dir", "--model-draft", "--spec-draft-model", "-md" };
    private static readonly string[] ForbiddenFlags = { "--api-key", "--api-key-file" };

    public static IReadOnlyDictionary<string, string> BuildEnvironment(EngineEndpoint endpoint) =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ApiKeyEnvVar] = endpoint.ApiKey,
        };

    public static IReadOnlyList<string> Build(
        EngineLaunchSpec spec,
        EngineEndpoint endpoint,
        LlamaServerArgsOptions? options = null) =>
        Build(spec, endpoint, options, capabilities: null);

    public static IReadOnlyList<string> Build(
        EngineLaunchSpec spec,
        EngineEndpoint endpoint,
        LlamaServerArgsOptions? options,
        LlamaEngineCapabilities? capabilities)
    {
        options ??= new LlamaServerArgsOptions();
        var useRouterMode = spec.RouterMode
            && !string.IsNullOrWhiteSpace(spec.ModelsDirectory)
            && (capabilities is null || capabilities.SupportsRouterMode);
        if (spec.ModelFiles.Count == 0 && !useRouterMode)
        {
            throw new ArgumentException("A model file is required.", nameof(spec));
        }

        var p = spec.Placement;
        var cpu = string.Equals(p.Backend, "cpu", StringComparison.OrdinalIgnoreCase);
        var slots = Math.Max(1, p.ParallelSlots);
        var ngl = cpu
            ? 0
            : p.TotalLayers > 0 && p.GpuLayers >= p.TotalLayers
                ? Math.Max(99, p.GpuLayers)
                : Math.Max(0, p.GpuLayers);
        var totalCtx = p.ContextIsTotal
            ? Math.Max(0, p.ContextTokens)
            : Math.Max(0, p.ContextTokens) * slots;
        totalCtx = Math.Min(totalCtx, MaxDefaultContextTokens);

        var hostFlag = capabilities?.FirstSupported("--host") ?? "--host";
        var portFlag = capabilities?.FirstSupported("--port") ?? "--port";
        var modelFlag = capabilities?.FirstSupported("-m", "--model") ?? "-m";
        var args = new List<string>
        {
            hostFlag, EngineEndpoint.Host,
            portFlag, endpoint.Port.ToString(CultureInfo.InvariantCulture),
        };

        if (capabilities is null)
        {
            args.Add("--no-webui");
        }
        else if (capabilities.FirstSupported("--no-webui", "--no-ui") is { } noWebUiFlag)
        {
            args.Add(noWebUiFlag);
        }

        if (useRouterMode)
        {
            args.Add("--models-dir");
            args.Add(spec.ModelsDirectory!);
            if (spec.RouterMaxModels is int maxModels && maxModels >= 0
                && (capabilities is null || capabilities.Supports("--models-max")))
            {
                args.Add("--models-max");
                args.Add(maxModels.ToString(CultureInfo.InvariantCulture));
            }

            if (spec.RouterMemoryMarginMb is int marginMb && marginMb > 0
                && (capabilities is null || capabilities.Supports("--models-memory-margin")))
            {
                args.Add("--models-memory-margin");
                args.Add(marginMb.ToString(CultureInfo.InvariantCulture));
            }

            if (capabilities is null || capabilities.Supports("--models-autoload"))
            {
                args.Add("--models-autoload");
            }
        }
        else
        {
            // Only the first part of a split GGUF is passed; llama.cpp finds the other parts itself.
            args.Add(modelFlag);
            args.Add(SplitGguf.SelectPrimaryModelFile(spec.ModelFiles));
        }

        if (capabilities is null || capabilities.FirstSupported("--ctx-size", "-c") is not null)
        {
            // llama-server divides --ctx-size across the parallel slots, so pass the total context.
            args.Add(capabilities?.FirstSupported("--ctx-size", "-c") ?? "--ctx-size");
            args.Add(totalCtx.ToString(CultureInfo.InvariantCulture));
        }

        if (capabilities is null || capabilities.FirstSupported("--parallel", "-np") is not null)
        {
            args.Add(capabilities?.FirstSupported("--parallel", "-np") ?? "--parallel");
            args.Add(slots.ToString(CultureInfo.InvariantCulture));
        }

        if (capabilities is null || capabilities.FirstSupported("--n-gpu-layers", "--gpu-layers", "-ngl") is not null)
        {
            args.Add(capabilities?.FirstSupported("--n-gpu-layers", "--gpu-layers", "-ngl") ?? "--n-gpu-layers");
            args.Add(ngl.ToString(CultureInfo.InvariantCulture));
        }

        if (!cpu)
        {
            if (p.NoMmap)
            {
                if (capabilities is null)
                {
                    args.Add("--no-mmap");
                }
                else if (capabilities.SupportsLoadMode("none"))
                {
                    args.Add(capabilities.FirstSupported("--load-mode", "-lm") ?? "--load-mode");
                    args.Add("none");
                }
                else if (capabilities.Supports("--no-mmap"))
                {
                    args.Add("--no-mmap");
                }
            }
            else if (capabilities is not null && capabilities.Supports("--load-mode"))
            {
                // On b12600+ UMA systems (e.g. 32 GB OS RAM + 96 GB DEVICE_LOCAL), dio (28.3s, 1.15 GB WS) and
                // none (34.3s, 0.96 GB WS) load 3.4x-4.5x faster than mmap (117-128s, 21.9 GB WS) with clean teardown.
                // Prefer dio -> none -> mmap -> auto, skipping dio on network/UNC paths, while honoring explicit modes like mmap.
                var allowDirectIo = !IsNetworkModelPath(spec.ModelFiles);
                var selectedMode = capabilities.SelectLoadMode(p.LoadMode, allowDirectIo);
                if (selectedMode is not null)
                {
                    args.Add(capabilities.FirstSupported("--load-mode", "-lm") ?? "--load-mode");
                    args.Add(selectedMode);
                }
            }
        }

        if (spec.Threads is int threads && threads > 0
            && (capabilities is null || capabilities.SupportsAny("--threads", "-t")))
        {
            args.Add(capabilities?.FirstSupported("--threads", "-t") ?? "--threads");
            args.Add(threads.ToString(CultureInfo.InvariantCulture));
        }

        if (p.CpuMoeLayers is int moe && moe > 0
            && (capabilities is null || capabilities.SupportsAny("--n-cpu-moe", "-ncmoe")))
        {
            args.Add(capabilities?.FirstSupported("--n-cpu-moe", "-ncmoe") ?? "--n-cpu-moe");
            args.Add(moe.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(options.OverrideTensor)
            && (capabilities is null || capabilities.SupportsAny("--override-tensor", "-ot")))
        {
            args.Add(capabilities?.FirstSupported("--override-tensor", "-ot") ?? "--override-tensor");
            args.Add(options.OverrideTensor!);
        }

        if (!string.IsNullOrWhiteSpace(p.KvType) && !string.Equals(p.KvType, "f16", StringComparison.OrdinalIgnoreCase))
        {
            if (capabilities is null || capabilities.SupportsAny("--cache-type-k", "-ctk"))
            {
                args.Add(capabilities?.FirstSupported("--cache-type-k", "-ctk") ?? "--cache-type-k");
                args.Add(p.KvType);
            }

            if (capabilities is null || capabilities.SupportsAny("--cache-type-v", "-ctv"))
            {
                args.Add(capabilities?.FirstSupported("--cache-type-v", "-ctv") ?? "--cache-type-v");
                args.Add(p.KvType);
            }
        }

        if (!string.IsNullOrWhiteSpace(spec.PromptCacheDataDirectory)
            && !string.IsNullOrWhiteSpace(spec.ModelId)
            && (capabilities is null || capabilities.SupportsAny("--slot-save-path")))
        {
            var slotDir = PromptCachePolicy.SlotSaveDirectory(spec.PromptCacheDataDirectory, spec.ModelId);
            if (EnsureSlotDirectory(slotDir))
            {
                args.Add("--slot-save-path");
                args.Add(slotDir);
            }
        }

        if (spec.Kind == ModelKinds.Embedding)
        {
            if (spec.EnableEmbeddings
                && (capabilities is null || capabilities.SupportsAny("--embeddings", "--embedding")))
            {
                args.Add(capabilities?.FirstSupported("--embeddings", "--embedding") ?? "--embeddings");
            }

            if (spec.EnableRerank
                && (capabilities is null || capabilities.SupportsAny("--reranking", "--rerank")))
            {
                args.Add(capabilities?.FirstSupported("--reranking", "--rerank") ?? "--reranking");
            }
        }

        if (spec.EnableVisionMmproj
            && !useRouterMode
            && !string.IsNullOrWhiteSpace(spec.MmprojFile)
            && (capabilities is null || capabilities.SupportsAny("--mmproj", "-mm")))
        {
            // A vision model: the projector turns pictures into tokens. Pictures only ever arrive as base64 in the request;
            // llama-server is not given a media folder and never fetches web addresses (no --media-path, no private URLs).
            args.Add(capabilities?.FirstSupported("--mmproj", "-mm") ?? "--mmproj");
            args.Add(spec.MmprojFile!);
        }

        if (spec.EnableToolCalling
            && (spec.SupportsTools || spec.SupportsReasoning)
            && (capabilities is null || capabilities.Supports("--jinja")))
        {
            args.Add("--jinja");
        }

        var grammar = !string.IsNullOrWhiteSpace(spec.Grammar) ? spec.Grammar : options.Grammar;
        if (spec.EnableToolCalling
            && !string.IsNullOrWhiteSpace(grammar)
            && (capabilities is null || capabilities.Supports("--grammar")))
        {
            args.Add("--grammar");
            args.Add(grammar!);
        }

        if (!useRouterMode
            && !string.IsNullOrWhiteSpace(spec.DraftModelFile)
            && !IsSameModelPath(spec.DraftModelFile!, spec.ModelFiles)
            && (capabilities is null || capabilities.SupportsAny("--model-draft", "--spec-draft-model", "-md")))
        {
            args.Add(capabilities?.FirstSupported("--model-draft", "--spec-draft-model", "-md") ?? "--model-draft");
            args.Add(spec.DraftModelFile!);
        }

        foreach (var extra in options.ExtraArgs)
        {
            args.Add(extra);
        }

        AssertLoopbackOnly(args);
        return args;
    }

    private static bool IsSameModelPath(string candidate, IReadOnlyList<string> modelFiles)
    {
        if (modelFiles.Count == 0)
        {
            return false;
        }

        try
        {
            var fullCandidate = Path.GetFullPath(candidate);
            var fullPrimary = Path.GetFullPath(SplitGguf.SelectPrimaryModelFile(modelFiles));
            return string.Equals(fullCandidate, fullPrimary, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(candidate, modelFiles[0], StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static bool IsNetworkModelPath(IReadOnlyList<string> modelFiles)
    {
        foreach (var file in modelFiles)
        {
            if (string.IsNullOrWhiteSpace(file))
            {
                continue;
            }

            if (file.StartsWith(@"\\", StringComparison.Ordinal) || file.StartsWith("//", StringComparison.Ordinal))
            {
                return true;
            }

            if (Uri.TryCreate(file, UriKind.Absolute, out var uri) && uri.IsUnc)
            {
                return true;
            }

            try
            {
                var root = Path.GetPathRoot(file);
                if (!string.IsNullOrWhiteSpace(root)
                    && root.Length >= 2
                    && root[1] == ':'
                    && new DriveInfo(root).DriveType == DriveType.Network)
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
            {
            }
        }

        return false;
    }

    /// <summary>
    /// Throws unless the argument list binds 127.0.0.1 exactly once and carries no wildcard
    /// address, no repeated bind or key flag and no environment override of them.
    /// </summary>
    public static void AssertLoopbackOnly(IReadOnlyList<string> args)
    {
        var hostCount = 0;
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            foreach (var bad in ForbiddenValues)
            {
                if (string.Equals(a, bad, StringComparison.Ordinal) || a.EndsWith("=" + bad, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Engine arguments must not contain the wildcard address '{bad}'.");
                }
            }

            if (a == "--host" || a.StartsWith("--host=", StringComparison.Ordinal))
            {
                hostCount++;
                var value = a.StartsWith("--host=", StringComparison.Ordinal) ? a[7..] : (i + 1 < args.Count ? args[i + 1] : "");
                if (value != EngineEndpoint.Host)
                {
                    throw new InvalidOperationException("Engine must bind 127.0.0.1 only.");
                }
            }
        }

        if (hostCount != 1)
        {
            throw new InvalidOperationException("Engine arguments must contain exactly one --host 127.0.0.1.");
        }

        foreach (var flag in ProtectedFlags)
        {
            var n = args.Count(x => x == flag || x.StartsWith(flag + "=", StringComparison.Ordinal));
            if (n > 1)
            {
                throw new InvalidOperationException($"Engine argument {flag} may appear only once.");
            }
        }

        foreach (var flag in ForbiddenFlags)
        {
            if (args.Any(x => x == flag || x.StartsWith(flag + "=", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"Engine argument {flag} must not be passed on the command line.");
            }
        }
    }
}
