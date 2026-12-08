using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Scheduling;
using Portal.AiHost.Engine;

namespace Portal.AiHost.Server.Tests;

public sealed class UmaPlacementAndRetryTests
{
    private const long GiB = 1L << 30;

    private sealed class MockUmaProbe(HardwareProfile profile, MemorySnapshot memory) : IHardwareProbe
    {
        public Task<HardwareProfile> ProbeAsync(CancellationToken ct) => Task.FromResult(profile);
        public MemorySnapshot GetMemory() => memory;
        public bool IsOnBattery => false;
    }

    private sealed class RecordingSupervisor : IEngineSupervisor
    {
        public string Kind => ModelKinds.Chat;
        public EngineState State { get; private set; } = EngineState.Stopped;
        public EngineLaunchSpec? Current { get; private set; }
        public string? LastErrorDetails { get; set; }
        public event EventHandler<EngineStateChange>? StateChanged;

        public int StartAttempts { get; private set; }
        public List<EngineLaunchSpec> Specs { get; } = [];
        public Func<EngineLaunchSpec, Task>? OnStartAsync { get; init; }

        public async Task StartAsync(EngineLaunchSpec spec, CancellationToken ct)
        {
            StartAttempts++;
            Specs.Add(spec);
            Current = spec;
            State = EngineState.Loading;
            StateChanged?.Invoke(this, new EngineStateChange(Kind, EngineState.Loading));
            if (OnStartAsync is not null)
            {
                try
                {
                    await OnStartAsync(spec).ConfigureAwait(false);
                }
                catch (EngineException ex)
                {
                    LastErrorDetails = ex.Details ?? ex.Message;
                    State = EngineState.Failed;
                    StateChanged?.Invoke(this, new EngineStateChange(Kind, EngineState.Failed, 0, ex.Message));
                    throw;
                }
            }

            State = EngineState.Ready;
            StateChanged?.Invoke(this, new EngineStateChange(Kind, EngineState.Ready, 1.0));
        }

        public Task StopAsync(CancellationToken ct)
        {
            State = EngineState.Stopped;
            Current = null;
            StateChanged?.Invoke(this, new EngineStateChange(Kind, EngineState.Stopped));
            return Task.CompletedTask;
        }

        public Task<ChatCompletionResponse> ChatAsync(ChatCompletionRequest request, CancellationToken ct) => throw new NotSupportedException();
        public IAsyncEnumerable<ChatCompletionChunk> StreamChatAsync(ChatCompletionRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<EmbeddingsResponse> EmbedAsync(EmbeddingsRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> CountTokensAsync(TokenizeRequest request, CancellationToken ct) => Task.FromResult(1);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task AutoLoad_pauses_after_failure_until_explicit_user_retry_or_settings_change()
    {
        using var root = new TestRoot();
        using var registry = new ClientRegistry(new ClientRegistryOptions { DataDirectory = root.Path }, new TestKeyProtector());
        using var scheduler = new FairScheduler(new FairSchedulerOptions { DefaultSlots = 1 });

        var sup = new RecordingSupervisor
        {
            OnStartAsync = _ => throw new EngineException(ErrorCodes.InsufficientMemory, "VRAM OOM", details: "VK_ERROR_OUT_OF_DEVICE_MEMORY"),
        };
        var ram = (long)(31.6 * GiB);
        var gpu = new GpuProfile("AMD Radeon(TM) 8060S Graphics", "amd", "0x1", "25.3", 96 * GiB, 94 * GiB, 15 * GiB, IsIntegrated: true, VulkanVramBytes: 96 * GiB, VulkanFreeBytes: 94 * GiB);
        var hw = new HardwareProfile("windows", "x64", 32, ram, [gpu], [], "uma");
        var settings = new HostSettings { ChatBackend = "vulkan" };
        var logs = new List<(string Cat, string Line)>();

        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = registry,
            Scheduler = scheduler,
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = sup },
            Hardware = new MockUmaProbe(hw, new MemorySnapshot(ram, 20 * GiB, [94 * GiB])),
            Settings = () => settings,
            EngineLog = (cat, line) => logs.Add((cat, line)),
        });

        var entry = new CatalogueEntry
        {
            Id = "qwen3.5-122b-a10b-q4km",
            DisplayName = "Qwen3.5-122B",
            Kind = ModelKinds.Chat,
            Files = [new CatalogueFile { Name = "part1.gguf", Size = (long)(70.0 * GiB) }],
            Memory = new ModelMemory { WeightsBytes = (long)(70.0 * GiB), NonExpertBytes = 5_000_000_000, ExpertBytes = (long)(65.0 * GiB), NLayers = 48 },
        };
        await runtime.SetActiveAsync(ModelKinds.Chat, new ActiveModel(ModelKinds.Chat, entry.Id, entry.DisplayName, ["part1.gguf"], entry), CancellationToken.None);
        await runtime.ApplyPerformanceAsync(CancellationToken.None);

        // First auto-load fails and pauses auto-load; resume/second auto-load must NOT crash-loop.
        await runtime.AutoLoadAsync([ModelKinds.Chat], CancellationToken.None);
        Assert.Equal(1, sup.StartAttempts);
        Assert.False(sup.Specs[0].AllowCpuFallback);
        Assert.Equal("vulkan", sup.Specs[0].PreferredBackend);
        Assert.False(sup.Specs[0].Placement.NoMmap);
        Assert.Equal("mmap", sup.Specs[0].Placement.LoadMode);
        Assert.Contains(logs, l => l.Cat == "pre-check" && l.Line.Contains("loadMode=mmap", StringComparison.Ordinal));

        await runtime.AutoLoadAsync([ModelKinds.Chat], CancellationToken.None);
        await runtime.CheckEnginesAfterResumeAsync(CancellationToken.None);
        Assert.Equal(1, sup.StartAttempts);

        var status = runtime.BuildStatus(null, hw);
        Assert.Equal(ModelStates.Failed, status.Models[ModelKinds.Chat].State);
        Assert.Contains("VK_ERROR_OUT_OF_DEVICE_MEMORY", status.Models[ModelKinds.Chat].ErrorDetails);

        // Explicit user retry unpauses and attempts load once more.
        await Assert.ThrowsAsync<EngineException>(() => runtime.EnsureLoadedAsync(ModelKinds.Chat, CancellationToken.None, userInitiated: true));
        Assert.Equal(2, sup.StartAttempts);
    }

    [Fact]
    public async Task Missing_split_part_and_insufficient_memory_fail_pre_spawn_with_readable_status()
    {
        using var root = new TestRoot();
        using var registry = new ClientRegistry(new ClientRegistryOptions { DataDirectory = root.Path }, new TestKeyProtector());
        using var scheduler = new FairScheduler(new FairSchedulerOptions { DefaultSlots = 1 });

        var part1 = Path.Combine(root.Path, "model-00001-of-00003.gguf");
        await File.WriteAllBytesAsync(part1, [1, 2, 3]);

        var sup = new RecordingSupervisor();
        var hw = new HardwareProfile("windows", "x64", 8, 16 * GiB, [], [], "cpu-only");
        await using var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = registry,
            Scheduler = scheduler,
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = sup },
            Hardware = new MockUmaProbe(hw, new MemorySnapshot(16 * GiB, 10 * GiB, [])),
        });

        await runtime.SetActiveAsync(ModelKinds.Chat,
            new ActiveModel(ModelKinds.Chat, "split-test", "Split Test", [part1]),
            CancellationToken.None);

        var ex = await Assert.ThrowsAsync<ApiException>(() => runtime.EnsureLoadedAsync(ModelKinds.Chat, CancellationToken.None, userInitiated: true));
        Assert.Equal(ErrorCodes.ModelNotInstalled, ex.Code);
        Assert.Contains("part 2 of 3", ex.Message);
        Assert.Equal(0, sup.StartAttempts);

        var status = runtime.BuildStatus(null, hw);
        Assert.Equal(ModelStates.Failed, status.Models[ModelKinds.Chat].State);
        Assert.Contains("part 2 of 3", status.Models[ModelKinds.Chat].Error);
        Assert.NotNull(status.Models[ModelKinds.Chat].ErrorDetails);
    }
}
