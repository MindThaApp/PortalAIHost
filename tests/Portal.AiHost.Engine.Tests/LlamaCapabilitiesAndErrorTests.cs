using System.Runtime.InteropServices;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Tests;

public class LlamaCapabilitiesAndErrorTests
{
    private const string HelpBuild12600 = """
        ----- common params -----

        -h,    --help, --usage                  print usage and exit
        -t,    --threads N                      number of CPU threads to use during generation (default: -1)
        -c,    --ctx-size N                     size of the prompt context (default: 0)
        -ctk,  --cache-type-k TYPE              KV cache data type for K
        -ctv,  --cache-type-v TYPE              KV cache data type for V
        -lm,   --load-mode MODE                 model loading mode (default: auto)
                                                - auto: mmap, unless a device does not support it
                                                - none: no special loading mode
                                                - mmap: memory-map model
                                                - mlock: force system to keep model in RAM
        -ot,   --override-tensor <tensor>=<buf> override tensor buffer type
        -ncmoe, --n-cpu-moe N                   keep MoE weights of first N layers in CPU
        -ngl,  --gpu-layers, --n-gpu-layers N   max. number of layers to store in VRAM
        -m,    --model FNAME                    model path to load

        ----- example-specific params -----

        -np,   --parallel N                     number of server slots (default: -1)
        -mm,   --mmproj FILE                    path to a multimodal projector file
        --host HOST                             IP addresses to listen on
        --port PORT                             port to listen
        --ui,  --webui, --no-ui, --no-webui     whether to enable Llama Chat
        --embedding, --embeddings               restrict to only support embedding use case
        --jinja, --no-jinja                     whether to use jinja template engine for chat
        """;

    private const string HelpLegacyNoMmap = """
        ----- common params -----

        -h,    --help, --usage                  print usage and exit
        -t,    --threads N                      number of CPU threads
        -c,    --ctx-size N                     size of the prompt context
        -ctk,  --cache-type-k TYPE              KV cache data type for K
        -ctv,  --cache-type-v TYPE              KV cache data type for V
        --no-mmap                               do not memory-map model
        -ot,   --override-tensor <tensor>=<buf> override tensor buffer type
        -ncmoe, --n-cpu-moe N                   keep MoE weights of first N layers in CPU
        -ngl,  --gpu-layers, --n-gpu-layers N   max. number of layers to store in VRAM
        -m,    --model FNAME                    model path to load
        -np,   --parallel N                     number of server slots
        -mm,   --mmproj FILE                    path to a multimodal projector file
        --host HOST                             IP addresses to listen on
        --port PORT                             port to listen
        --no-webui                              disable built-in web UI
        --embeddings                            enable embeddings
        --jinja                                 use jinja template engine
        """;

    private static EngineLaunchSpec RichGpuSpec() => new()
    {
        Kind = ModelKinds.Chat,
        ModelId = "qwen3.5-122b-a10b-q4km",
        DisplayName = "Qwen3.5-122B",
        ModelFiles = [@"C:\models\qwen-00001-of-00003.gguf", @"C:\models\qwen-00002-of-00003.gguf"],
        Threads = 8,
        SupportsTools = true,
        SupportsReasoning = true,
        MmprojFile = @"C:\models\mmproj.gguf",
        Placement = new Placement
        {
            Backend = "vulkan",
            GpuLayers = 48,
            TotalLayers = 48,
            CpuMoeLayers = 4,
            ContextTokens = 131072 * 4,
            ParallelSlots = 4,
            ContextIsTotal = true,
            KvType = "q8_0",
            NoMmap = true,
        },
    };

    [Fact]
    public void HelpParser_supports_build_12600_load_mode_and_emits_load_mode_none_instead_of_no_mmap()
    {
        var caps = LlamaHelpParser.Parse(HelpBuild12600);

        Assert.True(caps.Supports("--load-mode"));
        Assert.True(caps.Supports("-lm"));
        Assert.True(caps.SupportsLoadMode("none"));
        Assert.False(caps.Supports("--no-mmap"));

        var args = LlamaServerArgs.Build(
            RichGpuSpec(),
            new EngineEndpoint(45001, "k"),
            new LlamaServerArgsOptions { OverrideTensor = "exps=CPU" },
            caps);

        var idx = args.ToList().IndexOf("--load-mode");
        Assert.True(idx >= 0);
        Assert.Equal("none", args[idx + 1]);
        Assert.DoesNotContain("--no-mmap", args);
        Assert.Equal("524288", args[args.ToList().IndexOf("--ctx-size") + 1]);
        Assert.Equal("4", args[args.ToList().IndexOf("--parallel") + 1]);
        AssertAllEmittedFlagsSupported(args, caps);
    }

    [Fact]
    public void HelpParser_supports_legacy_no_mmap_variant_and_never_emits_unknown_flags()
    {
        var caps = LlamaHelpParser.Parse(HelpLegacyNoMmap);

        Assert.False(caps.Supports("--load-mode"));
        Assert.True(caps.Supports("--no-mmap"));

        var args = LlamaServerArgs.Build(
            RichGpuSpec(),
            new EngineEndpoint(45002, "k"),
            new LlamaServerArgsOptions { OverrideTensor = "exps=CPU" },
            caps);

        Assert.Contains("--no-mmap", args);
        Assert.DoesNotContain("--load-mode", args);
        AssertAllEmittedFlagsSupported(args, caps);
    }

    [Fact]
    public void LlamaServerArgs_prefers_dio_when_supported_falls_back_to_none_and_honours_explicit_mmap()
    {
        const string helpWithDio = """
            --host HOST
            --port PORT
            -m, --model FNAME
            -c, --ctx-size N
            -np, --parallel N
            -ngl, --n-gpu-layers N
            -ot, --override-tensor <tensor>=<buf>
            -ncmoe, --n-cpu-moe N
            -ctk, --cache-type-k TYPE
            -ctv, --cache-type-v TYPE
            -t, --threads N
            -mm, --mmproj FILE
            --no-webui
            --jinja
            -lm, --load-mode MODE
                                    - auto: mmap
                                    - none: no special loading mode
                                    - mmap: memory-map model
                                    - dio: use DirectIO if available
            """;

        var capsWithDio = LlamaHelpParser.Parse(helpWithDio);
        Assert.True(capsWithDio.SupportsLoadMode("dio"));
        Assert.True(capsWithDio.SupportsLoadMode("none"));
        Assert.True(capsWithDio.SupportsLoadMode("mmap"));

        // 1. Default placement (LoadMode = null or "dio", NoMmap = false) prefers dio when advertised.
        var baseSpec = RichGpuSpec();
        var dioSpec = baseSpec with { Placement = baseSpec.Placement with { NoMmap = false, LoadMode = null } };
        var dioArgs = LlamaServerArgs.Build(dioSpec, new EngineEndpoint(45004, "k"), options: null, capabilities: capsWithDio).ToList();
        Assert.Equal("dio", dioArgs[dioArgs.IndexOf("--load-mode") + 1]);
        AssertAllEmittedFlagsSupported(dioArgs, capsWithDio);

        // 2. When dio is absent from --help, falls back cleanly to --load-mode none instead of mmap.
        var capsWithoutDio = LlamaHelpParser.Parse(HelpBuild12600);
        Assert.False(capsWithoutDio.SupportsLoadMode("dio"));
        var noDioArgs = LlamaServerArgs.Build(dioSpec, new EngineEndpoint(45005, "k"), options: null, capabilities: capsWithoutDio).ToList();
        Assert.Equal("none", noDioArgs[noDioArgs.IndexOf("--load-mode") + 1]);
        AssertAllEmittedFlagsSupported(noDioArgs, capsWithoutDio);

        // 3. Network/UNC model paths skip dio and fall back cleanly to --load-mode none.
        var uncSpec = dioSpec with { ModelFiles = [@"\\fileserver\models\qwen.gguf"] };
        var uncArgs = LlamaServerArgs.Build(uncSpec, new EngineEndpoint(45006, "k"), options: null, capabilities: capsWithDio).ToList();
        Assert.Equal("none", uncArgs[uncArgs.IndexOf("--load-mode") + 1]);

        // 4. Explicit LoadMode = "mmap" is honoured when supported.
        var explicitMmapSpec = baseSpec with { Placement = baseSpec.Placement with { NoMmap = false, LoadMode = "mmap" } };
        var mmapArgs = LlamaServerArgs.Build(explicitMmapSpec, new EngineEndpoint(45007, "k"), options: null, capabilities: capsWithDio).ToList();
        Assert.Equal("mmap", mmapArgs[mmapArgs.IndexOf("--load-mode") + 1]);

        // 5. Legacy builds without --load-mode use --no-mmap when NoMmap = true.
        var legacyCaps = LlamaHelpParser.Parse(HelpLegacyNoMmap);
        var legacyArgs = LlamaServerArgs.Build(baseSpec, new EngineEndpoint(45008, "k"), options: null, capabilities: legacyCaps).ToList();
        Assert.Contains("--no-mmap", legacyArgs);
        Assert.DoesNotContain("--load-mode", legacyArgs);
    }

    [Fact]
    public async Task EngineSupervisor_falls_back_from_load_mode_dio_to_none_when_dio_open_fails()
    {
        var launches = new List<IReadOnlyList<string>>();
        var adapter = new RecordingLoadModeAdapter(launches);
        var opts = Stub.Options((_, _) => new EngineBinary(RuntimeProbe.Vulkan, Stub.Exe));
        await using var supervisor = new EngineSupervisor(ModelKinds.Chat, adapter, opts);
        var spec = Stub.Spec("vulkan") with
        {
            PreferredBackend = "vulkan",
            AllowCpuFallback = false,
            Placement = new Placement
            {
                Backend = "vulkan",
                GpuLayers = 32,
                TotalLayers = 32,
                ContextTokens = 4096,
                ParallelSlots = 1,
                NoMmap = false,
                LoadMode = "dio",
            },
        };

        await supervisor.StartAsync(spec, CancellationToken.None);

        Assert.Equal(EngineState.Ready, supervisor.State);
        Assert.Equal(2, launches.Count);
        Assert.Equal("dio", launches[0][launches[0].ToList().IndexOf("--load-mode") + 1]);
        Assert.Equal("none", launches[1][launches[1].ToList().IndexOf("--load-mode") + 1]);
    }

    private sealed class RecordingLoadModeAdapter(List<IReadOnlyList<string>> launches) : IEngineAdapter
    {
        public string EngineKind => EngineKinds.LlamaServer;
        public string HealthPath => "/health";
        public string ChatPath => "/v1/chat/completions";
        public string EmbeddingsPath => "/v1/embeddings";
        public string TokenizePath => "/tokenize";
        public string ApplyTemplatePath => "/apply-template";

        public IReadOnlyList<string> BuildArgs(EngineLaunchSpec spec, EngineEndpoint endpoint)
        {
            var mode = string.IsNullOrWhiteSpace(spec.Placement.LoadMode) ? "dio" : spec.Placement.LoadMode!;
            var args = new List<string>
            {
                "--host", EngineEndpoint.Host,
                "--port", endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--load-mode", mode,
            };
            if (string.Equals(mode, "dio", StringComparison.OrdinalIgnoreCase))
            {
                args.Add("--fail-stderr");
                args.Add("llama_model_load: error: DirectIO open failed on volume");
            }

            launches.Add(args);
            return args;
        }

        public IReadOnlyDictionary<string, string>? BuildEnvironment(EngineLaunchSpec spec, EngineEndpoint endpoint) =>
            LlamaServerArgs.BuildEnvironment(endpoint);
    }

    [Fact]
    public void LlamaServerArgs_guards_every_optional_flag_when_help_omits_it()
    {
        const string minimalHelp = """
            --host HOST        listen host
            --port PORT        listen port
            -m, --model FNAME  model file
            -c, --ctx-size N   context size
            """;
        var caps = LlamaHelpParser.Parse(minimalHelp);
        var args = LlamaServerArgs.Build(
            RichGpuSpec() with { Kind = ModelKinds.Embedding },
            new EngineEndpoint(45003, "k"),
            new LlamaServerArgsOptions { OverrideTensor = "exps=CPU" },
            caps);

        AssertAllEmittedFlagsSupported(args, caps);
        Assert.DoesNotContain("--no-webui", args);
        Assert.DoesNotContain("--parallel", args);
        Assert.DoesNotContain("--n-gpu-layers", args);
        Assert.DoesNotContain("--no-mmap", args);
        Assert.DoesNotContain("--load-mode", args);
        Assert.DoesNotContain("--threads", args);
        Assert.DoesNotContain("--n-cpu-moe", args);
        Assert.DoesNotContain("--override-tensor", args);
        Assert.DoesNotContain("--cache-type-k", args);
        Assert.DoesNotContain("--cache-type-v", args);
        Assert.DoesNotContain("--embeddings", args);
        Assert.DoesNotContain("--mmproj", args);
        Assert.DoesNotContain("--jinja", args);
    }

    [Fact]
    public async Task LlamaCapabilitiesCache_probes_once_per_binary_build_and_reprobes_on_change()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pah-capcache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var marker = Path.Combine(dir, "invocations.txt");
            var cmd = Path.Combine(dir, "fake-llama.cmd");
            File.WriteAllText(cmd,
                $"@echo off\r\necho hit>>\"{marker}\"\r\necho --host HOST\r\necho --port PORT\r\necho -m, --model FNAME\r\necho -lm, --load-mode MODE\r\n");

            var cache = new LlamaCapabilitiesCache();
            var first = await cache.GetCapabilitiesAsync(cmd, CancellationToken.None);
            var second = await cache.GetCapabilitiesAsync(cmd, CancellationToken.None);

            Assert.NotNull(first);
            Assert.Same(first, second);
            Assert.True(first!.Supports("--load-mode"));
            Assert.Single(File.ReadAllLines(marker));

            // Modify size/mtime -> cache key changes and re-probes once.
            File.WriteAllText(cmd,
                $"@echo off\r\necho hit>>\"{marker}\"\r\necho --host HOST\r\necho --port PORT\r\necho -m, --model FNAME\r\necho --no-mmap\r\n");
            var third = await cache.GetCapabilitiesAsync(cmd, CancellationToken.None);
            Assert.NotNull(third);
            Assert.True(third!.Supports("--no-mmap"));
            Assert.False(third.Supports("--load-mode"));
            Assert.Equal(2, File.ReadAllLines(marker).Length);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void LlamaLoadErrorParser_extracts_invalid_argument_and_actionable_stderr_reasons()
    {
        var invalidArg = LlamaLoadErrorParser.Classify(
            ["main: build 12600", "error: invalid argument: --no-mmap"], 1);
        Assert.Equal(ErrorCodes.EngineError, invalidArg.ErrorCode);
        Assert.Contains("--no-mmap", invalidArg.UserMessage);
        Assert.DoesNotContain("exited during load", invalidArg.UserMessage);

        var loadErr = LlamaLoadErrorParser.Classify(
            [@"llama_model_load: error: failed to load model C:\Users\Someone\Private\m.gguf: bad magic"], 1);
        Assert.Equal(ErrorCodes.EngineError, loadErr.ErrorCode);
        Assert.Contains("bad magic", loadErr.UserMessage);
        Assert.DoesNotContain(@"C:\Users\Someone", loadErr.UserMessage);

        var empty = LlamaLoadErrorParser.Classify([], 1);
        Assert.Equal("Engine exited during load (code 1).", empty.UserMessage);
    }

    [Fact]
    public async Task EngineSupervisor_surfaces_real_stderr_reason_on_immediate_exit()
    {
        var adapter = new StubAdapter { Extra = _ => ["--fail-stderr", "error: invalid argument: --no-mmap"] };
        await using var supervisor = new EngineSupervisor(ModelKinds.Chat, adapter, Stub.Options());

        var spec = Stub.Spec("vulkan") with { PreferredBackend = "vulkan", AllowCpuFallback = false };
        var ex = await Assert.ThrowsAsync<EngineException>(() => supervisor.StartAsync(spec, CancellationToken.None));

        Assert.Equal(ErrorCodes.EngineError, ex.ErrorCode);
        Assert.Contains("--no-mmap", ex.Message);
        Assert.DoesNotContain("exited during load", ex.Message);
    }

    [Fact]
    public async Task Bundled_engines_help_accepts_every_flag_Host_emits()
    {
        var engineRoot = FindRepoEngineRoot();
        Assert.SkipWhen(engineRoot is null, $"Could not find repo engine root from '{AppContext.BaseDirectory}' (run scripts\\fetch-engine.ps1 to enable).");

        var arch = RuntimeInformation.ProcessArchitecture;
        var flavours = arch == Architecture.Arm64
            ? new[] { "cpu-arm64" }
            : new[] { RuntimeProbe.Vulkan, RuntimeProbe.Cpu };

        var tested = 0;
        foreach (var flavour in flavours)
        {
            var exe = Path.Combine(engineRoot!, flavour, RuntimeProbe.ExeName);
            if (!File.Exists(exe))
            {
                continue;
            }

            tested++;
            var caps = await LlamaCapabilitiesCache.Shared.GetCapabilitiesAsync(exe, CancellationToken.None);
            Assert.NotNull(caps);
            Assert.True(caps!.SupportedFlags.Count > 20, $"Expected full --help flag list from {exe}");

            var isCpu = flavour.StartsWith(RuntimeProbe.Cpu, StringComparison.OrdinalIgnoreCase);
            var specs = new[]
            {
                RichGpuSpec() with
                {
                    Placement = RichGpuSpec().Placement with { Backend = isCpu ? RuntimeProbe.Cpu : RuntimeProbe.Vulkan },
                },
                RichGpuSpec() with
                {
                    Kind = ModelKinds.Embedding,
                    MmprojFile = null,
                    SupportsTools = false,
                    SupportsReasoning = false,
                    Placement = new Placement
                    {
                        Backend = isCpu ? RuntimeProbe.Cpu : RuntimeProbe.Vulkan,
                        GpuLayers = isCpu ? 0 : 32,
                        TotalLayers = 32,
                        ContextTokens = 8192,
                        ParallelSlots = 1,
                        ContextIsTotal = true,
                        NoMmap = !isCpu,
                    },
                },
            };

            foreach (var spec in specs)
            {
                var args = LlamaServerArgs.Build(spec, new EngineEndpoint(45010, "k"),
                    new LlamaServerArgsOptions { OverrideTensor = "exps=CPU" }, caps);
                AssertAllEmittedFlagsSupported(args, caps);
                if (!isCpu && spec.Placement.NoMmap)
                {
                    Assert.Contains("--load-mode", args);
                    Assert.DoesNotContain("--no-mmap", args);
                }
            }
        }

        Assert.SkipWhen(tested == 0, $"No runnable bundled {RuntimeProbe.ExeName} found under {engineRoot} (run scripts\\fetch-engine.ps1 to enable).");
    }

    private static void AssertAllEmittedFlagsSupported(IReadOnlyList<string> args, LlamaEngineCapabilities caps)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (token.StartsWith('-'))
            {
                var flag = token.Split('=')[0];
                Assert.True(caps.Supports(flag), $"Host emitted flag '{flag}' which is missing from llama-server --help");
            }
        }
    }

    private static string? FindRepoEngineRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "engine");
            if (File.Exists(Path.Combine(candidate, "engine.lock.json")))
            {
                if (Directory.Exists(Path.Combine(candidate, "vulkan")) || Directory.Exists(Path.Combine(candidate, "cpu")))
                {
                    return candidate;
                }

                // Worktrees share gitignored engine\ in the parent main repo folder.
                var parentRepoEngine = dir.Parent?.Parent is { } p
                    ? Path.Combine(p.FullName, "engine")
                    : null;
                if (parentRepoEngine is not null && Directory.Exists(parentRepoEngine))
                {
                    return parentRepoEngine;
                }
            }

            dir = dir.Parent;
        }

        return null;
    }
}
