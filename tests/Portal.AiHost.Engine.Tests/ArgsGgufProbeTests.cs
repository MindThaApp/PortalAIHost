using System.Runtime.InteropServices;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine;

namespace Portal.AiHost.Engine.Tests;

public class ArgsTests
{
    private static EngineLaunchSpec Spec(Placement? p = null, params string[] files) => new()
    {
        ModelId = "m",
        ModelFiles = files.Length == 0 ? new[] { @"C:\models\a-00001-of-00003.gguf", @"C:\models\a-00002-of-00003.gguf" } : files,
        Placement = p ?? new Placement { Backend = "vulkan", GpuLayers = 30, TotalLayers = 40, ContextTokens = 8192, ParallelSlots = 2 },
    };

    private static readonly EngineEndpoint Ep = new(45123, "key123");

    [Fact]
    public void ThreadsAreOnlyPassedWhenSet()
    {
        Assert.DoesNotContain("--threads", LlamaServerArgs.Build(Spec(), Ep));
        var args = LlamaServerArgs.Build(Spec() with { Threads = 10 }, Ep).ToList();
        Assert.Equal("10", args[args.IndexOf("--threads") + 1]);
    }

    [Fact]
    public void VisionModelPassesItsProjectorAndNothingElseAboutMedia()
    {
        var spec = Spec(null, @"C:\models\vl.gguf") with { MmprojFile = @"C:\models\mmproj-vl.gguf" };
        var args = LlamaServerArgs.Build(spec, Ep).ToList();
        Assert.Equal(@"C:\models\mmproj-vl.gguf", args[args.IndexOf("--mmproj") + 1]);
        Assert.Equal(@"C:\models\vl.gguf", args[args.IndexOf("-m") + 1]);
        Assert.DoesNotContain("--media-path", args);
        Assert.DoesNotContain("--media-allow-private-urls", args);
    }

    [Fact]
    public void TextModelGetsNoProjector() =>
        Assert.DoesNotContain("--mmproj", LlamaServerArgs.Build(Spec(), Ep));

    [Fact]
    public void ExtraArgsCannotSwapTheProjector()
    {
        var spec = Spec(null, @"C:\models\vl.gguf") with { MmprojFile = @"C:\models\mmproj-vl.gguf" };
        Assert.Throws<InvalidOperationException>(() => LlamaServerArgs.Build(spec, Ep,
            new LlamaServerArgsOptions { ExtraArgs = ["--mmproj", @"C:\other.gguf"] }));
    }

    [Fact]
    public void CpuPlacementForcesZeroGpuLayers()
    {
        var args = LlamaServerArgs.Build(Spec(new Placement { Backend = "cpu", GpuLayers = 30, TotalLayers = 40, ContextTokens = 4096 }), Ep).ToList();
        Assert.Equal("0", args[args.IndexOf("--n-gpu-layers") + 1]);
    }

    [Fact]
    public void BindsLoopbackOnly_NeverWildcard()
    {
        var args = LlamaServerArgs.Build(Spec(), Ep);
        var i = args.ToList().IndexOf("--host");
        Assert.True(i >= 0);
        Assert.Equal("127.0.0.1", args[i + 1]);
        Assert.DoesNotContain("0.0.0.0", args);
        Assert.DoesNotContain("::", args);
        Assert.Equal(1, args.Count(a => a == "--host"));
        Assert.Contains("--no-webui", args);
        Assert.DoesNotContain("--api-key", args);
        Assert.DoesNotContain("key123", args);
        var env = LlamaServerArgs.BuildEnvironment(Ep);
        Assert.Equal("key123", env[LlamaServerArgs.ApiKeyEnvVar]);
    }

    [Theory]
    [InlineData("--api-key", "secret")]
    [InlineData("--api-key-file", "C:\\secret.txt")]
    public void ApiKeyFlagIsForbiddenOnCommandLine(string flag, string value)
    {
        var opts = new LlamaServerArgsOptions { ExtraArgs = new[] { flag, value } };
        Assert.Throws<InvalidOperationException>(() => LlamaServerArgs.Build(Spec(), Ep, opts));
    }

    [Theory]
    [InlineData("--host", "0.0.0.0")]
    [InlineData("--host", "::")]
    [InlineData("--host", "192.168.1.5")]
    public void ExtraArgsCannotRebind(string flag, string value)
    {
        var opts = new LlamaServerArgsOptions { ExtraArgs = new[] { flag, value } };
        Assert.Throws<InvalidOperationException>(() => LlamaServerArgs.Build(Spec(), Ep, opts));
    }

    [Theory]
    [InlineData("--host=0.0.0.0")]
    [InlineData("--host=::")]
    public void EqualsFormIsRejected(string arg)
    {
        Assert.Throws<InvalidOperationException>(() =>
            LlamaServerArgs.AssertLoopbackOnly(new[] { "--host", "127.0.0.1", arg }));
    }

    [Fact]
    public void MissingHostIsRejected() =>
        Assert.Throws<InvalidOperationException>(() => LlamaServerArgs.AssertLoopbackOnly(new[] { "--port", "1" }));

    [Fact]
    public void SplitGgufPassesFirstPartOnly()
    {
        var args = LlamaServerArgs.Build(Spec(), Ep);
        Assert.Equal(@"C:\models\a-00001-of-00003.gguf", args[args.ToList().IndexOf("-m") + 1]);
        Assert.DoesNotContain(@"C:\models\a-00002-of-00003.gguf", args);
    }

    [Fact]
    public void ContextIsTotalAcrossSlots_AndGpuLayersPassed()
    {
        var args = LlamaServerArgs.Build(Spec(), Ep).ToList();
        Assert.Equal("16384", args[args.IndexOf("--ctx-size") + 1]);
        Assert.Equal("2", args[args.IndexOf("--parallel") + 1]);
        Assert.Equal("30", args[args.IndexOf("--n-gpu-layers") + 1]);
    }

    [Fact]
    public void CpuBackendForcesZeroGpuLayers()
    {
        var p = new Placement { Backend = "cpu", GpuLayers = 30, ContextTokens = 4096 };
        var args = LlamaServerArgs.Build(Spec(p), Ep).ToList();
        Assert.Equal("0", args[args.IndexOf("--n-gpu-layers") + 1]);
    }

    [Fact]
    public void MoeAndOverrideTensorAndKvAndEmbeddings()
    {
        var p = new Placement { Backend = "vulkan", GpuLayers = 99, CpuMoeLayers = 12, ContextTokens = 4096, KvType = "q8_0" };
        var spec = Spec(p) with { Kind = ModelKinds.Embedding, SupportsTools = true };
        var args = LlamaServerArgs.Build(spec, Ep, new LlamaServerArgsOptions { OverrideTensor = "exps=CPU" }).ToList();
        Assert.Equal("12", args[args.IndexOf("--n-cpu-moe") + 1]);
        Assert.Equal("exps=CPU", args[args.IndexOf("--override-tensor") + 1]);
        Assert.Equal("q8_0", args[args.IndexOf("--cache-type-k") + 1]);
        Assert.Contains("--embeddings", args);
        Assert.Contains("--jinja", args);
    }

    [Fact]
    public void NoModelFileThrows() =>
        Assert.Throws<ArgumentException>(() => LlamaServerArgs.Build(new EngineLaunchSpec(), Ep));
}

public class GgufTests
{
    private static byte[] Str(string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        return BitConverter.GetBytes((ulong)b.Length).Concat(b).ToArray();
    }

    [Fact]
    public void ReadsArchitectureLayersContextAndExperts()
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(0x46554747u);
            w.Write(3u);
            w.Write(0UL);
            w.Write(7UL);
            w.Write(Str("general.architecture")); w.Write(8u); w.Write(Str("qwen3moe"));
            w.Write(Str("general.file_type")); w.Write(4u); w.Write(15u);
            w.Write(Str("qwen3moe.block_count")); w.Write(4u); w.Write(48u);
            w.Write(Str("qwen3moe.context_length")); w.Write(4u); w.Write(40960u);
            w.Write(Str("qwen3moe.expert_count")); w.Write(4u); w.Write(128u);
            w.Write(Str("qwen3moe.rope.dimension_sections")); w.Write(9u); w.Write(5u); w.Write(2UL); w.Write(1); w.Write(2);
            w.Write(Str("tokenizer.ggml.tokens")); w.Write(9u); // never read past here
        }

        ms.Position = 0;
        var info = GgufReader.Read(ms);
        Assert.Equal("qwen3moe", info.Architecture);
        Assert.Equal(48, info.BlockCount);
        Assert.Equal(40960, info.ContextLength);
        Assert.Equal(128, info.ExpertCount);
        Assert.Equal(3u, info.Version);
    }

    [Fact]
    public void DenseModelHasNoExperts_AndBadMagicThrows()
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(0x46554747u); w.Write(3u); w.Write(0UL); w.Write(2UL);
            w.Write(Str("general.architecture")); w.Write(8u); w.Write(Str("llama"));
            w.Write(Str("llama.block_count")); w.Write(4u); w.Write(32u);
        }

        ms.Position = 0;
        var info = GgufReader.Read(ms);
        Assert.Null(info.ExpertCount);
        Assert.Equal(32, info.BlockCount);
        Assert.Throws<InvalidDataException>(() => GgufReader.Read(new MemoryStream(new byte[16])));
    }

    [Fact]
    public void ReadsHeaderWhileOtherProcessHoldsReadWriteAndDeleteShare()
    {
        var dir = Path.Combine(Path.GetTempPath(), "portalaihost-gguf-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "locked.gguf");
            using (var w = new BinaryWriter(File.Create(path), Encoding.UTF8))
            {
                w.Write(0x46554747u); w.Write(3u); w.Write(0UL); w.Write(2UL);
                w.Write(Str("general.architecture")); w.Write(8u); w.Write(Str("llama"));
                w.Write(Str("llama.block_count")); w.Write(4u); w.Write(32u);
            }

            using var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
            var info = GgufReader.Read(path);
            Assert.Equal("llama", info.Architecture);
            Assert.Equal(32, info.BlockCount);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}

public class ProbeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "portalaihost-wp2-probe-" + Guid.NewGuid().ToString("N"));

    public ProbeTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "vulkan"));
        Directory.CreateDirectory(Path.Combine(_root, "cpu"));
        File.WriteAllText(Path.Combine(_root, "vulkan", RuntimeProbe.ExeName), "x");
        File.WriteAllText(Path.Combine(_root, "cpu", RuntimeProbe.ExeName), "x");
    }

    public void Dispose()
    {
        // Only the temp folder created by this test class.
        if (Directory.Exists(_root) && _root.Contains("portalaihost-wp2-probe-", StringComparison.Ordinal))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void ParsesListDevices()
    {
        var r = RuntimeProbe.ParseListDevices("Available devices:\n  Vulkan0: AMD Radeon RX 7900 XTX (24560 MiB, 24000 MiB free)\n  Vulkan1: Intel(R) UHD (128 MiB, 100 MiB free)\n", 0);
        Assert.True(r.Ok);
        Assert.Equal(24560, r.TotalMiB);
        Assert.Contains("7900", r.DeviceName);
    }

    [Fact]
    public void ZeroMemoryOrNonZeroExitOrNoDeviceFails()
    {
        Assert.False(RuntimeProbe.ParseListDevices("  Vulkan0: X (0 MiB, 0 MiB free)", 0).Ok);
        Assert.False(RuntimeProbe.ParseListDevices("", 0).Ok);
        Assert.False(RuntimeProbe.ParseListDevices("  Vulkan0: X (8000 MiB, 7000 MiB free)", 1).Ok);
    }

    private static readonly VulkanProbeResult Good = new(true, "GPU", 8000, 7000, null);

    [Fact]
    public void AutoPicksVulkanWhenProbeOk()
    {
        var b = RuntimeProbe.Select(_root, BackendPreference.Auto, Good, false, Architecture.X64);
        Assert.Equal("vulkan", b.Flavour);
    }

    [Theory]
    [InlineData(true, false)]   // probe failed
    [InlineData(false, true)]   // marked bad
    public void FallsBackToCpu(bool probeFails, bool markedBad)
    {
        var probe = probeFails ? new VulkanProbeResult(false, null, 0, 0, "x") : Good;
        Assert.Equal("cpu", RuntimeProbe.Select(_root, BackendPreference.Auto, probe, markedBad, Architecture.X64).Flavour);
    }

    [Fact]
    public void CpuPreferenceArm64AndMissingFolderAllMeanCpu()
    {
        Assert.Equal("cpu", RuntimeProbe.Select(_root, BackendPreference.Cpu, Good, false, Architecture.X64).Flavour);
        Assert.Equal("cpu", RuntimeProbe.Select(_root, BackendPreference.Auto, Good, false, Architecture.Arm64).Flavour);
        File.Delete(Path.Combine(_root, "vulkan", RuntimeProbe.ExeName));
        Assert.Equal("cpu", RuntimeProbe.Select(_root, BackendPreference.Auto, Good, false, Architecture.X64).Flavour);
    }

    [Fact]
    public void LlamaServerArgs_emits_full_gpu_layers_and_no_mmap_when_planned()
    {
        var spec = new EngineLaunchSpec
        {
            Kind = "chat",
            ModelId = "qwen3.5-122b-a10b-q4km",
            DisplayName = "Qwen3.5-122B",
            ModelFiles = [@"C:\models\qwen-00001-of-00003.gguf", @"C:\models\qwen-00002-of-00003.gguf"],
            Placement = new Placement
            {
                Backend = "vulkan",
                GpuLayers = 48,
                TotalLayers = 48,
                ContextTokens = 8192,
                ParallelSlots = 1,
                NoMmap = true,
            },
        };

        var args = LlamaServerArgs.Build(spec, new EngineEndpoint(42100, "secret-key"));
        var ngIdx = args.ToList().IndexOf("--n-gpu-layers");
        Assert.True(ngIdx >= 0);
        Assert.Equal("99", args[ngIdx + 1]);
        Assert.Contains("--no-mmap", args);
        Assert.DoesNotContain("secret-key", args);
    }

    [Fact]
    public void EngineLogWriter_rotates_and_caps_at_five_files_without_writing_prompts()
    {
        var logsDir = Path.Combine(Path.GetTempPath(), "pah-logrot-" + Guid.NewGuid().ToString("N"));
        try
        {
            var writer = new EngineLogWriter(logsDir, maxFileBytes: 1024, maxFiles: 5);
            writer.WriteLine("pre-check", "model=qwen gpu=96GB");
            writer.WriteCommand("launch", "llama-server.exe", ["-m", "model.gguf", "--api-key", "supersecret", "--n-gpu-layers", "99"]);
            writer.WriteLine("stderr", "\"content\": \"secret user message\"");

            for (var i = 0; i < 120; i++)
            {
                writer.WriteLine("stderr", $"loading tensor {i} of model with padding {new string('a', 120)}");
            }

            var files = Directory.GetFiles(logsDir, "engine-*.log");
            Assert.InRange(files.Length, 2, 5);
            Assert.True(File.Exists(Path.Combine(logsDir, "engine-1.log")));
            var allText = string.Join("\n", files.Select(File.ReadAllText));
            Assert.DoesNotContain("supersecret", allText);
            Assert.DoesNotContain("secret user message", allText);
        }
        finally
        {
            if (Directory.Exists(logsDir))
            {
                Directory.Delete(logsDir, true);
            }
        }
    }

    [Fact]
    public void LlamaLoadErrorParser_maps_unknown_arch_missing_split_and_oom()
    {
        var arch = LlamaLoadErrorParser.Classify(["llama_model_load: error loading model: unknown model architecture: 'qwen35moe'"], 1);
        Assert.Contains("doesn't support qwen35moe yet", arch.UserMessage);

        var split = LlamaLoadErrorParser.Classify(["gguf_init_from_file: failed to open C:\\m\\model-00002-of-00003.gguf: no such file"], 1);
        Assert.Contains("part 2 of 3", split.UserMessage);

        var oom = LlamaLoadErrorParser.Classify(["ggml_vulkan: ErrorOutOfDeviceMemory"], 1);
        Assert.Equal(Portal.AiHost.Contracts.ErrorCodes.InsufficientMemory, oom.ErrorCode);
    }
}
