using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Scheduling;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// The residency pool inside the real load path (docs/specs/host-multi-model.md 3.3, 4.1, 4.2, 4.3 OOM, 8.2, 8.3, 8.5):
/// fake engines and a fake hardware probe, no sockets.
/// </summary>
public sealed class ResidencyPoolRuntimeTests
{
    private const long GiB = 1L << 30;
    private const string BigChat = "qwen3-14b-q4km";
    private const string MidModel = "qwen3-8b-q4km";

    private sealed class Probe(long ramBytes, params GpuProfile[] gpus) : IHardwareProbe
    {
        public Task<HardwareProfile> ProbeAsync(CancellationToken ct) =>
            Task.FromResult(new HardwareProfile("windows", "x64", 12, ramBytes, gpus, [], "fp"));

        public MemorySnapshot GetMemory() => new(ramBytes, ramBytes - GiB, [.. gpus.Select(g => g.VramBytes)]);

        public bool IsOnBattery => false;
    }

    private static CatalogueEntry Model(string id)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "catalogue", "catalogue.json");
            if (File.Exists(Path.Combine(dir.FullName, "PortalAIHost.slnx")) && File.Exists(path))
            {
                return CatalogueValidator.Parse(File.ReadAllBytes(path)).Catalogue!.Models.Single(m => m.Id == id);
            }
        }

        throw new InvalidOperationException("catalogue not found");
    }

    /// <summary>
    /// A processor-only PC whose RAM fits the big chat model alone but not next to the mid model: found with the same
    /// planner the host uses, so the test follows catalogue changes.
    /// </summary>
    private static long RamWhereChatFitsOnlyAlone()
    {
        var chat = Model(BigChat);
        var mid = Model(MidModel);
        for (var ram = 8 * GiB; ram <= 96 * GiB; ram += GiB / 2)
        {
            var probe = new Probe(ram);
            var hw = probe.ProbeAsync(default).Result;
            var mem = probe.GetMemory();
            var midAlone = PlacementPlanner.Plan(mid, hw, mem, new PlannerSettings(), CommittedMemory.None);
            var chatAlone = PlacementPlanner.Plan(chat, hw, mem, new PlannerSettings(), CommittedMemory.None);
            if (!midAlone.Fits || !chatAlone.Fits)
            {
                continue;
            }

            var together = PlacementPlanner.Plan(chat, hw, mem, new PlannerSettings(),
                new CommittedMemory(midAlone.CpuBytes, midAlone.GpuBytes > 0 ? [midAlone.GpuBytes] : []));
            if (!together.Fits)
            {
                return ram;
            }
        }

        throw new InvalidOperationException("no RAM size separates the two models");
    }

    private sealed class Harness : IAsyncDisposable
    {
        public required AiHostRuntime Runtime { get; init; }
        public required FakeEngineSupervisor Chat { get; init; }
        public required FakeEngineSupervisor Embedding { get; init; }

        public ValueTask DisposeAsync() => Runtime.DisposeAsync();
    }

    private sealed class FakeTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private static async Task<Harness> StartAsync(IHardwareProbe probe, string chatModel, string embeddingSlotModel,
        Func<string, (bool, int)>? idle = null, FakeEngineOptions? chatOptions = null, TimeProvider? time = null)
    {
        using var root = new TestRoot();
        var chat = new FakeEngineSupervisor(ModelKinds.Chat, chatOptions);
        var embedding = new FakeEngineSupervisor(ModelKinds.Embedding);
        var runtime = await AiHostRuntime.StartAsync(new AiHostRuntimeOptions
        {
            Registry = new Core.Auth.ClientRegistry(new() { DataDirectory = root.Path }, new TestKeyProtector()),
            Scheduler = new FairScheduler(),
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chat, [ModelKinds.Embedding] = embedding },
            Hardware = probe,
            IdlePolicy = idle,
            Time = time ?? TimeProvider.System,
        });
        var c = Model(chatModel);
        var e = Model(embeddingSlotModel);
        await runtime.SetActiveAsync(ModelKinds.Chat, new ActiveModel(ModelKinds.Chat, c.Id, c.DisplayName, ["a.gguf"], c), default);
        await runtime.SetActiveAsync(ModelKinds.Embedding, new ActiveModel(ModelKinds.Embedding, e.Id, e.DisplayName, ["b.gguf"], e), default);
        return new Harness { Runtime = runtime, Chat = chat, Embedding = embedding };
    }

    [Fact]
    public async Task A_model_that_does_not_fit_unloads_the_idle_least_recently_used_engine_and_loads()
    {
        await using var h = await StartAsync(new Probe(RamWhereChatFitsOnlyAlone()), BigChat, MidModel);
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default);
        Assert.Equal(EngineState.Ready, h.Embedding.State);

        await h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default);

        Assert.Equal(EngineState.Ready, h.Chat.State);
        Assert.Equal(EngineState.Stopped, h.Embedding.State); // engine stopped only; nothing else changes
        Assert.Equal(1, h.Runtime.Residency.Evictions);
        var resident = Assert.Single(h.Runtime.BuildLoadedModels());
        Assert.Equal(ModelKinds.Chat, resident.Slot);
        Assert.Equal(LoadedModelStates.Ready, resident.State);

        // The evicted model loads again on demand (and now the chat engine is the one that makes room).
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default);
        Assert.Equal(EngineState.Ready, h.Embedding.State);
        Assert.Equal(EngineState.Stopped, h.Chat.State);
    }

    [Fact]
    public async Task The_owners_own_pick_is_protected_from_an_apps_negotiated_load_for_the_cooldown()
    {
        var time = new FakeTime(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        await using var h = await StartAsync(new Probe(RamWhereChatFitsOnlyAlone()), BigChat, MidModel, time: time);
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default);
        h.Runtime.Residency.MarkOwnerChoice(ModelKinds.Chat); // the owner picked and loaded it in the host window

        // An app's negotiated load needs the memory the owner's model holds: refused inside the cooldown.
        time.Advance(TimeSpan.FromSeconds(5));
        h.Runtime.Residency.SetLoadRequester(ModelKinds.Embedding, Core.Negotiation.NegotiationFairness.ForegroundRank);
        await Assert.ThrowsAsync<ApiException>(() => h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default));
        Assert.Equal(EngineState.Ready, h.Chat.State);
        Assert.Equal(0, h.Runtime.Residency.Evictions);

        // After the cooldown the same negotiated load may replace it.
        time.Advance(TimeSpan.FromSeconds(60));
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default);
        Assert.Equal(EngineState.Ready, h.Embedding.State);
        Assert.Equal(EngineState.Stopped, h.Chat.State);
        h.Runtime.Residency.SetLoadRequester(ModelKinds.Embedding, null);
    }

    [Fact]
    public void Marking_the_owners_choice_never_marks_a_second_slot()
    {
        var pool = new ModelResidencyPool(TimeProvider.System);
        pool.MarkOwnerChoice(ModelSlots.Second(ModelKinds.Chat));
        pool.MarkOwnerChoice(ModelKinds.Chat);
        Assert.Null(pool.HolderOf(ModelSlots.Second(ModelKinds.Chat)));
        Assert.Equal(Core.Negotiation.NegotiationFairness.OwnerRank, pool.HolderOf(ModelKinds.Chat)!.Value.Rank);
    }

    [Fact]
    public async Task A_busy_engine_is_never_evicted_and_the_refusal_stays_clean()
    {
        await using var h = await StartAsync(new Probe(RamWhereChatFitsOnlyAlone()), BigChat, MidModel);
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default);
        using (h.Runtime.Residency.BeginRequest(ModelKinds.Embedding))
        {
            var ex = await Assert.ThrowsAsync<ApiException>(() => h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default));
            Assert.Equal(ErrorCodes.InsufficientMemory, ex.Code);
            Assert.Equal(EngineState.Ready, h.Embedding.State);
            Assert.Equal(0, h.Runtime.Residency.Evictions);
            Assert.Equal(EngineState.Stopped, h.Chat.State);

            // No reservation is left behind: only the embedding engine counts as committed for the chat slot.
            var status = h.Runtime.BuildResidency();
            Assert.Equal(LoadedModelStates.Busy, Assert.Single(status.LoadedModels).State);
        }
    }

    [Fact]
    public async Task A_kept_loaded_engine_is_not_evicted()
    {
        await using var h = await StartAsync(new Probe(RamWhereChatFitsOnlyAlone()), BigChat, MidModel,
            idle: kind => (kind == ModelKinds.Embedding, 600));
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default);
        var ex = await Assert.ThrowsAsync<ApiException>(() => h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default));
        Assert.Equal(ErrorCodes.InsufficientMemory, ex.Code);
        Assert.Equal(EngineState.Ready, h.Embedding.State);
        Assert.True(Assert.Single(h.Runtime.BuildLoadedModels()).Pinned);
    }

    [Fact]
    public async Task A_model_too_big_even_alone_evicts_nothing()
    {
        // Half the RAM where the big chat model fits alone: it never fits, so the mid model must stay.
        var ram = RamWhereChatFitsOnlyAlone();
        var small = Model("qwen3-4b-q4km");
        var probe = new Probe(ram / 2);
        var hw = await probe.ProbeAsync(default);
        Assert.True(PlacementPlanner.Plan(small, hw, probe.GetMemory(), new PlannerSettings(), CommittedMemory.None).Fits);
        await using var h = await StartAsync(probe, BigChat, "qwen3-4b-q4km");
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default);

        var ex = await Assert.ThrowsAsync<ApiException>(() => h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default));
        Assert.Equal(ErrorCodes.InsufficientMemory, ex.Code);
        Assert.Equal(EngineState.Ready, h.Embedding.State);
        Assert.Equal(0, h.Runtime.Residency.Evictions);
    }

    [Fact]
    public async Task Out_of_memory_start_evicts_the_next_idle_engine_records_a_margin_and_retries_once()
    {
        var gpu = new GpuProfile("Radeon RX 6600", "amd", "0x1", "1", 8 * GiB, 0);
        var options = new FakeEngineOptions { FailLoadWithCode = ErrorCodes.InsufficientMemory };
        await using var h = await StartAsync(new Probe(64 * GiB, gpu), "qwen3-4b-q4km", "qwen3-embedding-0.6b-q8", chatOptions: options);
        h.Chat.StateChanged += (_, c) =>
        {
            if (c.State == EngineState.Failed)
            {
                options.FailLoadWithCode = null; // the driver allocation fails once
            }
        };
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default);

        await h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default);

        Assert.Equal(EngineState.Ready, h.Chat.State);
        Assert.Equal(EngineState.Stopped, h.Embedding.State);
        Assert.Equal(1, h.Runtime.Residency.OomRetries);
        Assert.True(h.Runtime.Residency.OomMargin("qwen3-4b-q4km") >= ModelResidencyPool.MinOomMarginBytes);
    }

    [Fact]
    public async Task Out_of_memory_start_with_nothing_to_evict_fails_cleanly()
    {
        var gpu = new GpuProfile("Radeon RX 6600", "amd", "0x1", "1", 8 * GiB, 0);
        var options = new FakeEngineOptions { FailLoadWithCode = ErrorCodes.InsufficientMemory };
        await using var h = await StartAsync(new Probe(64 * GiB, gpu), "qwen3-4b-q4km", "qwen3-embedding-0.6b-q8", chatOptions: options);

        var ex = await Assert.ThrowsAsync<EngineException>(() => h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default));
        Assert.Equal(ErrorCodes.InsufficientMemory, ex.ErrorCode);
        Assert.Equal(EngineState.Failed, h.Chat.State);
        Assert.Empty(h.Runtime.BuildLoadedModels()); // the reservation was given back
        Assert.Equal(CommittedMemory.None, h.Runtime.CommittedExcept(ModelKinds.Embedding));
    }

    [Fact]
    public async Task Unload_by_model_refuses_a_busy_model_unless_forced_and_reports_unknown_models()
    {
        var gpu = new GpuProfile("Radeon RX 6600", "amd", "0x1", "1", 8 * GiB, 0);
        await using var h = await StartAsync(new Probe(64 * GiB, gpu), "qwen3-4b-q4km", "qwen3-embedding-0.6b-q8");
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default);

        var missing = await Assert.ThrowsAsync<ApiException>(() => h.Runtime.UnloadModelAsync(null, "nope", false, default));
        Assert.Equal(ErrorCodes.NotFound, missing.Code);
        var notLoaded = await Assert.ThrowsAsync<ApiException>(() => h.Runtime.UnloadModelAsync(ModelKinds.Embedding, null, false, default));
        Assert.Equal(ErrorCodes.NotFound, notLoaded.Code);

        using (h.Runtime.Residency.BeginRequest(ModelKinds.Chat))
        {
            var busy = await Assert.ThrowsAsync<ApiException>(() => h.Runtime.UnloadModelAsync(null, "qwen3-4b-q4km", false, default));
            Assert.Equal(ErrorCodes.ModelConflict, busy.Code);
            Assert.Equal(EngineState.Ready, h.Chat.State);
            Assert.Equal(LoadedModelStates.Busy, Assert.Single(h.Runtime.BuildLoadedModels()).State);
        }

        Assert.Equal(ModelKinds.Chat, await h.Runtime.UnloadModelAsync(null, "qwen3-4b-q4km", false, default));
        Assert.Equal(EngineState.Stopped, h.Chat.State);
        Assert.Empty(h.Runtime.BuildLoadedModels());
    }

    [Fact]
    public async Task A_lower_gpu_budget_unloads_idle_models_least_recently_used_first()
    {
        var gpu = new GpuProfile("Radeon RX 6600", "amd", "0x1", "1", 8 * GiB, 0);
        await using var h = await StartAsync(new Probe(64 * GiB, gpu), "qwen3-4b-q4km", "qwen3-embedding-0.6b-q8");
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Embedding, default);
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default);
        var loaded = h.Runtime.BuildLoadedModels();
        Assert.Equal(2, loaded.Count);
        Assert.All(loaded, m => Assert.True(m.VramBytes > 0, m.Slot));
        var planned = loaded.Sum(m => m.VramBytes);

        // Still within budget: nothing goes.
        Assert.Empty(await h.Runtime.EnforceGpuBudgetAsync(planned, default));

        // One byte short: the embedding model (loaded first, never used since) goes; chat stays.
        var evicted = await h.Runtime.EnforceGpuBudgetAsync(planned - 1, default);
        Assert.Equal(["qwen3-embedding-0.6b-q8"], evicted);
        Assert.Equal(EngineState.Ready, h.Chat.State);
        Assert.Equal(EngineState.Stopped, h.Embedding.State);

        // A busy chat model survives any budget.
        using (h.Runtime.Residency.BeginRequest(ModelKinds.Chat))
        {
            Assert.Empty(await h.Runtime.EnforceGpuBudgetAsync(1, default));
            Assert.Equal(EngineState.Ready, h.Chat.State);
        }
    }

    [Fact]
    public async Task Status_and_residency_report_the_budget_and_the_resident_models()
    {
        var gpu = new GpuProfile("Radeon RX 6600", "amd", "0x1", "1", 8 * GiB, 0);
        var probe = new Probe(32 * GiB, gpu);
        await using var h = await StartAsync(probe, "qwen3-4b-q4km", "qwen3-embedding-0.6b-q8");
        Assert.Null(h.Runtime.BuildStatus(null).LoadedModels);
        await h.Runtime.EnsureLoadedAsync(ModelKinds.Chat, default);

        var hw = await probe.ProbeAsync(default);
        var status = h.Runtime.BuildStatus(null, hw);
        var chat = Assert.Single(status.LoadedModels!);
        Assert.Equal("qwen3-4b-q4km", chat.ModelId);
        Assert.Equal(ModelKinds.Chat, chat.Kind);
        Assert.NotNull(chat.LoadedSince);
        Assert.Equal(chat.LoadedSince, chat.LastUsedAt);
        Assert.Equal(70, status.Memory!.GpuBudgetPercent);
        Assert.Equal((long)(8 * GiB * 0.70m), status.Memory.VramBudgetBytes);
        Assert.False(status.Memory.GpuBudgetEnforced);

        var residency = h.Runtime.BuildResidency(hw);
        Assert.Equal(8 * GiB, residency.VramEffectiveTotalBytes);
        Assert.Equal(chat.VramBytes, residency.VramPlannedBytes);
        Assert.False(residency.IsUnifiedMemory);

        var caps = h.Runtime.BuildCapabilities();
        Assert.Contains(EndpointNames.LoadedModels, caps.Endpoints);
    }
}
