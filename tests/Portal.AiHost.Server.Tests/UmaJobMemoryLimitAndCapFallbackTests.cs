using System.Diagnostics;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Scheduling;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

public sealed class UmaJobMemoryLimitAndCapFallbackTests
{
    private const long GiB = 1L << 30;

    private sealed class UmaProbe(long ramGb = 32, long deviceLocalGb = 96, long deviceLocalFreeGb = 91, long sharedGb = 16) : IHardwareProbe
    {
        public Task<HardwareProfile> ProbeAsync(CancellationToken ct) => Task.FromResult(new HardwareProfile(
            "windows",
            "x64",
            16,
            ramGb * GiB,
            [
                new GpuProfile(
                    Name: "UMA Graphics Device",
                    Vendor: "amd",
                    LuidOrId: "0x1",
                    Driver: "1",
                    VramBytes: deviceLocalGb * GiB,
                    VramBudgetBytes: deviceLocalFreeGb * GiB,
                    SharedMemoryBytes: sharedGb * GiB,
                    IsIntegrated: true,
                    VulkanVramBytes: deviceLocalGb * GiB,
                    VulkanFreeBytes: deviceLocalFreeGb * GiB,
                    SharedBudgetBytes: sharedGb * GiB),
            ],
            [],
            "uma-fp"));

        public MemorySnapshot GetMemory() => new(ramGb * GiB, ramGb * GiB * 3 / 4, [deviceLocalFreeGb * GiB]);

        public bool IsOnBattery => false;
    }

    private sealed class DiscreteProbe(long ramGb = 64, long vramGb = 8) : IHardwareProbe
    {
        public Task<HardwareProfile> ProbeAsync(CancellationToken ct) => Task.FromResult(new HardwareProfile(
            "windows",
            "x64",
            12,
            ramGb * GiB,
            [new GpuProfile("Discrete GPU", "amd", "0x2", "1", vramGb * GiB, (long)(vramGb * 0.95 * GiB))],
            [],
            "discrete-fp"));

        public MemorySnapshot GetMemory() => new(ramGb * GiB, ramGb * GiB * 3 / 4, [(long)(vramGb * 0.95 * GiB)]);

        public bool IsOnBattery => false;
    }

    /// <summary>
    /// Intercepts <see cref="StartAsync"/> to simulate an engine throwing <see cref="ErrorCodes.InsufficientMemory"/>
    /// either only while a Job Object memory cap is active, or unconditionally.
    /// </summary>
    private sealed class CapTestingSupervisor(string kind = ModelKinds.Chat) : IEngineSupervisor
    {
        private readonly FakeEngineSupervisor _inner = new(kind);
        public List<long?> ObservedMemoryLimits { get; } = [];
        public bool FailWithMemoryCapHitUnderCap { get; set; }
        public bool FailWithInsufficientMemoryAlways { get; set; }
        public bool FailWithTrueVramOomUnderCap { get; set; }

        public string Kind => _inner.Kind;
        public EngineState State => _inner.State;
        public EngineLaunchSpec? Current => _inner.Current;
        public ProcessPriorityClass? RequestedPriority => _inner.RequestedPriority;
        public int? RequestedCpuCeiling => _inner.RequestedCpuCeiling;

        public event EventHandler<EngineStateChange>? StateChanged
        {
            add => _inner.StateChanged += value;
            remove => _inner.StateChanged -= value;
        }

        public async Task StartAsync(EngineLaunchSpec spec, CancellationToken ct)
        {
            ObservedMemoryLimits.Add(spec.MemoryLimitBytes);
            if (FailWithInsufficientMemoryAlways)
            {
                throw new EngineException(
                    ErrorCodes.InsufficientMemory,
                    "Not enough GPU or system memory to load this model.",
                    memoryCapHit: spec.MemoryLimitBytes is not null);
            }

            if (FailWithTrueVramOomUnderCap)
            {
                throw new EngineException(
                    ErrorCodes.InsufficientMemory,
                    "Not enough GPU or system memory to load this model.",
                    memoryCapHit: false);
            }

            if (FailWithMemoryCapHitUnderCap && spec.MemoryLimitBytes is not null)
            {
                throw new EngineException(
                    ErrorCodes.InsufficientMemory,
                    "Not enough GPU or system memory to load this model.",
                    memoryCapHit: true);
            }

            await _inner.StartAsync(spec, ct);
        }

        public Task StopAsync(CancellationToken ct) => _inner.StopAsync(ct);
        public bool SetPriority(ProcessPriorityClass priority) => _inner.SetPriority(priority);
        public bool SetCpuCeiling(int percent) => _inner.SetCpuCeiling(percent);
        public Task<ChatCompletionResponse> ChatAsync(ChatCompletionRequest request, CancellationToken ct) => _inner.ChatAsync(request, ct);
        public IAsyncEnumerable<ChatCompletionChunk> StreamChatAsync(ChatCompletionRequest request, CancellationToken ct) => _inner.StreamChatAsync(request, ct);
        public Task<EmbeddingsResponse> EmbedAsync(EmbeddingsRequest request, CancellationToken ct) => _inner.EmbedAsync(request, ct);
        public Task<int> CountTokensAsync(TokenizeRequest request, CancellationToken ct) => _inner.CountTokensAsync(request, ct);
        public ValueTask DisposeAsync() => _inner.DisposeAsync();
    }

    private static CatalogueEntry MakeLargeUmaModel() => new()
    {
        Id = "large-moe-122b-q4km",
        DisplayName = "Large MoE 122B Q4_K_M",
        Kind = ModelKinds.Chat,
        ContextDefault = 32_768,
        ContextMax = 65_536,
        ParamsTotalB = 122,
        ParamsActiveB = 10,
        Files =
        [
            new CatalogueFile { Name = "part1.gguf", Size = 24 * GiB, Sha256 = new string('0', 64) },
            new CatalogueFile { Name = "part2.gguf", Size = 24 * GiB, Sha256 = new string('0', 64) },
            new CatalogueFile { Name = "part3.gguf", Size = 23 * GiB, Sha256 = new string('0', 64) },
        ],
        Memory = new ModelMemory
        {
            WeightsBytes = 71 * GiB,
            ComputeOverheadBytes = 2 * GiB,
            KvBytesPer1kCtx = 16L << 20,
            NLayers = 48,
            NonExpertBytes = 8 * GiB,
            ExpertBytes = 63 * GiB,
        },
    };

    private static CatalogueEntry MakeSmallDiscreteModel() => new()
    {
        Id = "small-8b-q4km",
        DisplayName = "Small 8B Q4_K_M",
        Kind = ModelKinds.Chat,
        ContextDefault = 8192,
        ContextMax = 32_768,
        Files = [new CatalogueFile { Name = "small.gguf", Size = 5 * GiB, Sha256 = new string('0', 64) }],
        Memory = new ModelMemory
        {
            WeightsBytes = 5 * GiB,
            ComputeOverheadBytes = 512L << 20,
            KvBytesPer1kCtx = 128L << 20,
            NLayers = 32,
        },
    };

    [Fact]
    public async Task Uma_device_local_job_limit_does_not_clamp_below_planned_gpu_offload()
    {
        using var root = new TestRoot();
        var model = MakeLargeUmaModel();
        var settings = new HostSettings();
        var chat = new CapTestingSupervisor(ModelKinds.Chat);
        var embed = new FakeEngineSupervisor(ModelKinds.Embedding);
        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Core.Auth.ClientRegistry(new() { DataDirectory = root.Path }, new TestKeyProtector()),
            Scheduler = new FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chat, [ModelKinds.Embedding] = embed },
            Hardware = new UmaProbe(ramGb: 32, deviceLocalGb: 96, deviceLocalFreeGb: 91, sharedGb: 16),
            Settings = () => settings,
            Catalogue = [model],
        });
        await runtime.SetActiveAsync(ModelKinds.Chat,
            new ActiveModel(ModelKinds.Chat, model.Id, model.DisplayName, ["part1.gguf", "part2.gguf", "part3.gguf"], model), default);
        await runtime.ApplyPerformanceAsync(default);

        await runtime.EnsureLoadedAsync(ModelKinds.Chat, default);

        Assert.Equal(EngineState.Ready, chat.State);
        Assert.NotNull(chat.Current);
        // Raw 80% of 32 GiB OS RAM would be 25.6 GiB (CapFor = 28.16 GiB), which would fail a 73 GiB GPU load.
        var osRamOnlyCap = (long)(32 * GiB * 0.80 * 1.10);
        Assert.NotNull(chat.Current!.MemoryLimitBytes);
        Assert.True(chat.Current.MemoryLimitBytes!.Value > osRamOnlyCap,
            $"Expected UMA JobObject cap > {osRamOnlyCap}, got {chat.Current.MemoryLimitBytes}");
        Assert.True(chat.Current.MemoryLimitBytes.Value > 73 * GiB,
            $"Expected UMA JobObject cap > planned GPU offload (73 GiB), got {chat.Current.MemoryLimitBytes}");
    }

    [Fact]
    public async Task Discrete_gpu_keeps_os_ram_cap_for_job_object()
    {
        using var root = new TestRoot();
        var model = MakeSmallDiscreteModel();
        var settings = new HostSettings { MemoryLimitBytes = 30 * GiB };
        var chat = new CapTestingSupervisor(ModelKinds.Chat);
        var embed = new FakeEngineSupervisor(ModelKinds.Embedding);
        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Core.Auth.ClientRegistry(new() { DataDirectory = root.Path }, new TestKeyProtector()),
            Scheduler = new FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chat, [ModelKinds.Embedding] = embed },
            Hardware = new DiscreteProbe(ramGb: 64, vramGb: 8),
            Settings = () => settings,
            Catalogue = [model],
        });
        await runtime.SetActiveAsync(ModelKinds.Chat,
            new ActiveModel(ModelKinds.Chat, model.Id, model.DisplayName, ["small.gguf"], model), default);
        await runtime.ApplyPerformanceAsync(default);

        await runtime.EnsureLoadedAsync(ModelKinds.Chat, default);

        Assert.Equal(33 * GiB, chat.Current!.MemoryLimitBytes);
    }

    [Fact]
    public async Task StartWithCapFallbackAsync_retries_once_without_cap_on_memory_cap_hit_insufficient_memory()
    {
        using var root = new TestRoot();
        var model = MakeSmallDiscreteModel();
        var settings = new HostSettings { MemoryLimitBytes = 30 * GiB };
        var logs = new List<string>();
        var chat = new CapTestingSupervisor(ModelKinds.Chat) { FailWithMemoryCapHitUnderCap = true };
        var embed = new FakeEngineSupervisor(ModelKinds.Embedding);
        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Core.Auth.ClientRegistry(new() { DataDirectory = root.Path }, new TestKeyProtector()),
            Scheduler = new FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chat, [ModelKinds.Embedding] = embed },
            Hardware = new DiscreteProbe(ramGb: 64, vramGb: 8),
            Settings = () => settings,
            Catalogue = [model],
            Log = logs.Add,
        });
        await runtime.SetActiveAsync(ModelKinds.Chat,
            new ActiveModel(ModelKinds.Chat, model.Id, model.DisplayName, ["small.gguf"], model), default);
        await runtime.ApplyPerformanceAsync(default);

        await runtime.EnsureLoadedAsync(ModelKinds.Chat, default);

        Assert.Equal(EngineState.Ready, chat.State);
        Assert.Equal([33 * GiB, null], chat.ObservedMemoryLimits);
        Assert.Contains(logs, l => l.Contains("without the cap", StringComparison.Ordinal));
        var view = await runtime.BuildPerformanceViewAsync(null, false, default);
        Assert.False(view.Info.MemoryCapActive);
        Assert.False(string.IsNullOrEmpty(view.Info.MemoryCapReason));
    }

    [Fact]
    public async Task StartWithCapFallbackAsync_does_not_retry_true_vram_oom_and_enforces_desktop_reserve()
    {
        using var root = new TestRoot();
        var model = MakeSmallDiscreteModel();
        var settings = new HostSettings { MemoryLimitBytes = 30 * GiB };
        var chat = new CapTestingSupervisor(ModelKinds.Chat) { FailWithTrueVramOomUnderCap = true };
        var embed = new FakeEngineSupervisor(ModelKinds.Embedding);
        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Core.Auth.ClientRegistry(new() { DataDirectory = root.Path }, new TestKeyProtector()),
            Scheduler = new FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chat, [ModelKinds.Embedding] = embed },
            Hardware = new DiscreteProbe(ramGb: 64, vramGb: 8),
            Settings = () => settings,
            Catalogue = [model],
        });
        await runtime.SetActiveAsync(ModelKinds.Chat,
            new ActiveModel(ModelKinds.Chat, model.Id, model.DisplayName, ["small.gguf"], model), default);
        await runtime.ApplyPerformanceAsync(default);

        var ex = await Assert.ThrowsAsync<EngineException>(() => runtime.EnsureLoadedAsync(ModelKinds.Chat, default));
        Assert.Equal(ErrorCodes.InsufficientMemory, ex.ErrorCode);
        Assert.Equal([33 * GiB], chat.ObservedMemoryLimits);

        // When a cap-hit retry also fails with InsufficientMemory (uncapped still OOM), error propagates cleanly.
        using var rootAlways = new TestRoot();
        var chatAlways = new CapTestingSupervisor(ModelKinds.Chat) { FailWithInsufficientMemoryAlways = true };
        await using var runtimeAlways = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Core.Auth.ClientRegistry(new() { DataDirectory = rootAlways.Path }, new TestKeyProtector()),
            Scheduler = new FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chatAlways, [ModelKinds.Embedding] = new FakeEngineSupervisor(ModelKinds.Embedding) },
            Hardware = new DiscreteProbe(ramGb: 64, vramGb: 8),
            Settings = () => settings,
            Catalogue = [model],
        });
        await runtimeAlways.SetActiveAsync(ModelKinds.Chat,
            new ActiveModel(ModelKinds.Chat, model.Id, model.DisplayName, ["small.gguf"], model), default);
        await runtimeAlways.ApplyPerformanceAsync(default);

        var exAlways = await Assert.ThrowsAsync<EngineException>(() => runtimeAlways.EnsureLoadedAsync(ModelKinds.Chat, default));
        Assert.Equal(ErrorCodes.InsufficientMemory, exAlways.ErrorCode);
        Assert.Equal([33 * GiB, null], chatAlways.ObservedMemoryLimits);
        var view = await runtimeAlways.BuildPerformanceViewAsync(null, false, default);
        Assert.True(view.Info.MemoryCapActive);
        Assert.Null(view.Info.MemoryCapReason);

        // Desktop reserve guard still rejects plans before StartWithCapFallbackAsync is ever invoked.
        var tooTightUma = new UmaProbe(ramGb: 32, deviceLocalGb: 96, deviceLocalFreeGb: 12, sharedGb: 16);
        using var root2 = new TestRoot();
        var chat2 = new CapTestingSupervisor(ModelKinds.Chat);
        await using var runtime2 = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Core.Auth.ClientRegistry(new() { DataDirectory = root2.Path }, new TestKeyProtector()),
            Scheduler = new FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chat2, [ModelKinds.Embedding] = new FakeEngineSupervisor(ModelKinds.Embedding) },
            Hardware = tooTightUma,
            Settings = () => new HostSettings(),
            Catalogue = [MakeLargeUmaModel()],
        });
        var huge = MakeLargeUmaModel();
        await runtime2.SetActiveAsync(ModelKinds.Chat,
            new ActiveModel(ModelKinds.Chat, huge.Id, huge.DisplayName, ["part1.gguf", "part2.gguf", "part3.gguf"], huge), default);
        await runtime2.ApplyPerformanceAsync(default);

        var refused = await Assert.ThrowsAsync<ApiException>(() => runtime2.EnsureLoadedAsync(ModelKinds.Chat, default));
        Assert.Equal(ErrorCodes.InsufficientMemory, refused.Code);
        Assert.Empty(chat2.ObservedMemoryLimits);
    }
}
