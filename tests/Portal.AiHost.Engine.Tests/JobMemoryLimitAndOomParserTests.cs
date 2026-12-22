using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Tests;

public sealed class JobMemoryLimitAndOomParserTests
{
    private const long GiB = 1L << 30;

    [Fact]
    public void ResolveEffectiveJobMemoryLimit_does_not_clamp_full_gpu_vulkan_below_model_size()
    {
        using var dir = new TempDir();
        // Simulate a 32 GB RAM / 96 GB DEVICE_LOCAL UMA scenario where a 71.3 GiB split model
        // is offloaded 99/99 layers to Vulkan, and a raw 25.3 GiB OS-RAM limit was supplied.
        var part1 = dir.WriteDummy("Model-00001-of-00003.gguf", 4096);
        var spec = new EngineLaunchSpec
        {
            Kind = ModelKinds.Chat,
            ModelId = "large-moe-model",
            ModelFiles = [part1],
            Placement = new Placement
            {
                Backend = "vulkan",
                GpuLayers = 99,
                TotalLayers = 99,
            },
            MemoryLimitBytes = (long)(25.3 * GiB),
        };

        // Pass 72 GiB as measured model bytes (using a small file on disk for the rest of the test isn't needed
        // because ResolveEffectiveJobMemoryLimit takes totalModelBytes directly).
        long modelBytes = 72 * GiB;
        var resolved = EngineSupervisor.ResolveEffectiveJobMemoryLimit(spec, RuntimeProbe.Vulkan, modelBytes);

        Assert.NotNull(resolved);
        Assert.True(resolved!.Value > modelBytes, $"Expected JobObject commit limit > {modelBytes}, got {resolved}");
        Assert.True(resolved.Value >= (long)(25.3 * GiB) + modelBytes);
    }

    [Fact]
    public void ResolveEffectiveJobMemoryLimit_keeps_pre_raised_uma_limit_untouched()
    {
        var spec = new EngineLaunchSpec
        {
            Kind = ModelKinds.Chat,
            ModelId = "large-moe-model",
            Placement = new Placement
            {
                Backend = "vulkan",
                GpuLayers = 99,
                TotalLayers = 99,
            },
            MemoryLimitBytes = 108 * GiB,
        };

        var resolved = EngineSupervisor.ResolveEffectiveJobMemoryLimit(spec, RuntimeProbe.Vulkan, 72 * GiB);
        Assert.Equal(108 * GiB, resolved);
    }

    [Fact]
    public void ResolveEffectiveJobMemoryLimit_preserves_cpu_partial_and_uncapped_specs()
    {
        var cpuSpec = new EngineLaunchSpec
        {
            Placement = new Placement { Backend = "cpu", GpuLayers = 0, TotalLayers = 64 },
            MemoryLimitBytes = 20 * GiB,
        };
        Assert.Equal(20 * GiB, EngineSupervisor.ResolveEffectiveJobMemoryLimit(cpuSpec, RuntimeProbe.Cpu, 72 * GiB));

        var partialSpec = new EngineLaunchSpec
        {
            Placement = new Placement { Backend = "vulkan", GpuLayers = 16, TotalLayers = 64 },
            MemoryLimitBytes = 20 * GiB,
        };
        Assert.Equal(20 * GiB, EngineSupervisor.ResolveEffectiveJobMemoryLimit(partialSpec, RuntimeProbe.Vulkan, 72 * GiB));

        var uncappedSpec = new EngineLaunchSpec
        {
            Placement = new Placement { Backend = "vulkan", GpuLayers = 99, TotalLayers = 99 },
            MemoryLimitBytes = null,
        };
        Assert.Null(EngineSupervisor.ResolveEffectiveJobMemoryLimit(uncappedSpec, RuntimeProbe.Vulkan, 72 * GiB));
    }

    [Fact]
    public void Classify_treats_vulkan_device_oom_before_split_load_failure_as_insufficient_memory()
    {
        string[] stderr =
        [
            "ggml_vulkan: Device memory allocation of size 1006632960 failed.",
            "ggml_vulkan: vk::Device::allocateMemory: ErrorOutOfDeviceMemory",
            @"0.11.514.939 E cmn  common_init_: failed to load model 'C:\Models\TestModel-122B\TestModel-122B-A10B-Q4_K_M-00001-of-00003.gguf'",
        ];

        var classified = LlamaLoadErrorParser.Classify(stderr, 1);

        Assert.Equal(ErrorCodes.InsufficientMemory, classified.ErrorCode);
        Assert.DoesNotContain("Split model file is missing", classified.UserMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Classify_still_reports_model_not_installed_for_real_missing_split_without_oom()
    {
        string[] stderr =
        [
            @"gguf_init_from_file: failed to open C:\Models\TestModel-122B\TestModel-122B-A10B-Q4_K_M-00002-of-00003.gguf: no such file",
            @"common_init_: failed to load model 'C:\Models\TestModel-122B\TestModel-122B-A10B-Q4_K_M-00001-of-00003.gguf'",
        ];

        var classified = LlamaLoadErrorParser.Classify(stderr, 1);

        Assert.Equal(ErrorCodes.ModelNotInstalled, classified.ErrorCode);
        Assert.Contains("part 2 of 3", classified.UserMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("ggml_vulkan: Device memory allocation of size 1006632960 failed.")]
    [InlineData("ggml_vulkan: vk::Device::allocateMemory: ErrorOutOfDeviceMemory")]
    [InlineData("vk::Device::allocateMemory: ErrorOutOfHostMemory")]
    [InlineData("VK_ERROR_OUT_OF_DEVICE_MEMORY")]
    [InlineData("CUDA error: out of memory")]
    public void IsOutOfMemoryLine_detects_vulkan_and_device_allocation_failures(string line)
    {
        Assert.True(LlamaLoadErrorParser.IsOutOfMemoryLine(line));
    }

    [Fact]
    public void DidJobMemoryCapRejectAllocation_distinguishes_job_cap_from_true_vram_exhaustion()
    {
        string[] stderr =
        [
            "ggml_vulkan: Device memory allocation of size 1006632960 failed.",
            "ggml_vulkan: vk::Device::allocateMemory: ErrorOutOfDeviceMemory",
        ];

        var tightCap = (long)(25.3 * GiB);
        var peakAtCap = tightCap - 512L * 1024 * 1024;
        Assert.True(EngineSupervisor.DidJobMemoryCapRejectAllocation(tightCap, peakAtCap, stderr));

        // When the job cap is 108 GiB and peak commit only reached 32 GiB before OOM, it is true VRAM exhaustion.
        Assert.False(EngineSupervisor.DidJobMemoryCapRejectAllocation(108 * GiB, 32 * GiB, stderr));
        Assert.False(EngineSupervisor.DidJobMemoryCapRejectAllocation(null, 32 * GiB, stderr));
    }

    [Fact]
    public void TryExtractFailedAllocationBytes_returns_largest_positive_size_or_null()
    {
        string[] stderr =
        [
            "ggml_vulkan: Device memory allocation of size 536870912 failed.",
            "ggml_vulkan: Device memory allocation of size 1006632960 failed.",
            "ggml_vulkan: Device memory allocation of size 0 failed.",
        ];

        Assert.Equal(1006632960L, LlamaLoadErrorParser.TryExtractFailedAllocationBytes(stderr));
        Assert.Null(LlamaLoadErrorParser.TryExtractFailedAllocationBytes(["normal startup line", "model loaded"]));
    }

    [Theory]
    [InlineData("VK_ERROR_OUT_OF_HOST_MEMORY", true)]
    [InlineData("ggml_vulkan: buffer alloc failed", true)]
    [InlineData("unable to allocate 4096 MiB for KV cache", true)]
    [InlineData("ggml_vulkan: Found 1 Vulkan devices", false)]
    [InlineData("llama_model_load: loaded meta data with 24 key-value pairs", false)]
    public void IsOutOfMemoryLine_handles_additional_oom_and_non_oom_lines(string line, bool expected)
    {
        Assert.Equal(expected, LlamaLoadErrorParser.IsOutOfMemoryLine(line));
    }

    [Fact]
    public void JobObject_memory_limit_and_peak_memory_query_lifecycle()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Job objects are Windows-only.");

        using var job = new JobObject();
        Assert.Null(job.MemoryLimitBytes);

        var peakBefore = job.TryGetPeakMemoryUsed();
        Assert.NotNull(peakBefore);
        Assert.True(peakBefore!.Value >= 0);

        Assert.True(job.SetMemoryLimit(4L * GiB));
        Assert.Equal(4L * GiB, job.MemoryLimitBytes);

        Assert.True(job.SetMemoryLimit(null));
        Assert.Null(job.MemoryLimitBytes);

        job.Dispose();
        Assert.Null(job.TryGetPeakMemoryUsed());
        Assert.Throws<ObjectDisposedException>(() => job.SetMemoryLimit(4L * GiB));
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PortalAiHost-Tests-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public string WriteDummy(string name, int bytes)
        {
            var full = System.IO.Path.Combine(Path, name);
            File.WriteAllBytes(full, new byte[bytes]);
            return full;
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
