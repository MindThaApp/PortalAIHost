using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Runtime;

/// <summary>Pure logic of the residency pool (docs/specs/host-multi-model.md 3.2, 4.1, 4.2, 8.1 to 8.4).</summary>
public sealed class ResidencyPoolTests
{
    private const long GiB = 1L << 30;
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

    private static HardwareProfile Unified96() => new("windows", "x64", 32, 128 * GiB,
        [new GpuProfile("Radeon 8060S", "amd", "0x1", "1", 64 * GiB, 0, SharedMemoryBytes: 32 * GiB, IsIntegrated: true)], [], "fp");

    private static HardwareProfile Discrete8() => new("windows", "x64", 12, 32 * GiB,
        [new GpuProfile("Radeon RX 6600", "amd", "0x1", "1", 8 * GiB, 0)], [], "fp");

    private static ResidentModel At(string slot, int lastUsedSeconds, long vramGib = 1, int active = 0, int loadedSeconds = 0,
        bool pinned = false, bool evictable = true, long ramBytes = 0) =>
        new(slot, slot + "-model", vramGib * GiB, ramBytes, T0.AddSeconds(loadedSeconds), T0.AddSeconds(lastUsedSeconds), active,
            Pinned: pinned, Evictable: evictable);

    // ---- 8.1 budget cap -----------------------------------------------------------------------------

    [Fact]
    public void Default_budget_is_70_percent_and_not_enforced()
    {
        var b = GpuResidencyBudget.Compute(Discrete8(), null, null, 25 * GiB)!;
        Assert.Equal(70, b.Percent);
        Assert.False(b.Explicit);
        Assert.Equal((long)(8 * GiB * 0.70m), b.BudgetBytes);
        Assert.False(b.IsUnified);
    }

    [Theory]
    [InlineData(10, 25)]
    [InlineData(25, 25)]
    [InlineData(55, 55)]
    [InlineData(90, 90)]
    [InlineData(99, 90)]
    public void Percent_is_clamped_to_25_through_90(int asked, int expected)
    {
        Assert.Equal(expected, GpuResidencyBudget.ClampPercent(asked));
        var b = GpuResidencyBudget.Compute(Discrete8(), asked, null, 25 * GiB)!;
        Assert.Equal(expected, b.Percent);
        Assert.True(b.Explicit);
    }

    [Fact]
    public void Ceiling_keeps_at_least_ten_percent_and_floor_is_one_gigabyte()
    {
        // 90% of 8 GB = 7.2 GB, within the reserve of max(0.5 GB, 10%).
        var top = GpuResidencyBudget.BytesFor(8 * GiB, 90, false, 0);
        Assert.Equal((long)(8 * GiB * 0.90m), top);
        Assert.True(top <= 8 * GiB - (long)(8 * GiB * 0.10));

        // On a 4 GB card the 0.5 GB reserve is larger than 10%: 90% (3.6 GB) is cut to 3.5 GB.
        Assert.Equal(4 * GiB - GiB / 2, GpuResidencyBudget.BytesFor(4 * GiB, 90, false, 0));

        // 25% of 2 GB is 0.5 GB: raised to the 1 GB floor.
        Assert.Equal(GiB, GpuResidencyBudget.BytesFor(2 * GiB, 25, false, 0));
        Assert.Equal(0, GpuResidencyBudget.BytesFor(0, 70, false, 0));
    }

    [Fact]
    public void Older_byte_limit_reads_as_its_share_until_a_percent_is_chosen()
    {
        // 6 GB of an 8 GB card: 75%.
        Assert.Equal(75, GpuResidencyBudget.ResolvePercent(null, 6 * GiB, 8 * GiB));

        // 1 GB of 8 GB is 12.5%: clamped to the floor.
        Assert.Equal(25, GpuResidencyBudget.ResolvePercent(null, GiB, 8 * GiB));

        // A chosen percent wins over the legacy bytes.
        Assert.Equal(50, GpuResidencyBudget.ResolvePercent(50, 6 * GiB, 8 * GiB));
        Assert.Equal(70, GpuResidencyBudget.ResolvePercent(null, null, 8 * GiB));
    }

    [Fact]
    public void Pc_without_a_graphics_card_has_no_budget()
    {
        var hw = new HardwareProfile("windows", "x64", 8, 16 * GiB, [], [], "fp");
        Assert.Null(GpuResidencyBudget.Compute(hw, 70, null, 12 * GiB));
    }

    // ---- 8.4 hardware profiles ------------------------------------------------------------------------

    [Fact]
    public void Unified_96_gb_profile_gets_67_point_2_gb_and_holds_four_models_without_eviction()
    {
        var b = GpuResidencyBudget.Compute(Unified96(), null, null, 102 * GiB)!;
        Assert.True(b.IsUnified);
        Assert.Equal(96 * GiB, b.EffectiveTotalBytes);
        Assert.Equal((long)(96 * GiB * 0.70m), b.BudgetBytes); // 67.2 GiB

        // 24 + 16 + 1 + 2 = 43 GB planned: no deficit, nothing to evict.
        var residents = new[] { At("chat", 10, 24), At("chat.2", 20, 16), At("embedding", 30, 1), At("voice", 40, 2) };
        var planned = residents.Sum(r => r.VramBytes);
        Assert.True(planned <= b.BudgetBytes);
        Assert.Empty(LruEviction.SelectForDeficit(residents, "image", planned - b.BudgetBytes, 0, unified: true)!);
    }

    [Fact]
    public void Unified_budget_never_passes_the_ram_limit()
    {
        // A 24 GB RAM limit on the 96 GB unified profile caps the GPU budget at 24 GB (one pool, counted once).
        var b = GpuResidencyBudget.Compute(Unified96(), 90, null, 24 * GiB)!;
        Assert.Equal(24 * GiB, b.BudgetBytes);

        // Discrete memory is separate: the RAM limit does not cap it.
        Assert.Equal((long)(8 * GiB * 0.70m), GpuResidencyBudget.Compute(Discrete8(), null, null, GiB)!.BudgetBytes);
    }

    [Fact]
    public void Discrete_8_gb_profile_keeps_chat_and_embedding_and_an_image_job_evicts_only_the_idle_chat()
    {
        var budget = GpuResidencyBudget.Compute(Discrete8(), null, null, 25 * GiB)!.BudgetBytes; // 5.6 GiB
        var chat = new ResidentModel("chat", "chat-4.2", (long)(4.2 * GiB), 0, T0, T0.AddSeconds(10), 0);
        var embedding = new ResidentModel("embedding", "embed-0.6", (long)(0.6 * GiB), 0, T0, T0.AddSeconds(20), 0);
        var planned = chat.VramBytes + embedding.VramBytes;
        Assert.True(planned <= budget, "chat + embedding coexist");

        // A 4.5 GB image job: 0.6 + 4.5 <= 5.6, so only the chat model (least recently used) goes.
        var deficit = planned + (long)(4.5 * GiB) - budget;
        var victims = LruEviction.SelectForDeficit([chat, embedding], AiHostRuntime.GenerationSlot, deficit, 0, unified: false)!;
        Assert.Equal(["chat"], victims.Select(v => v.Slot));

        // A 5.5 GB job needs both.
        deficit = planned + (long)(5.5 * GiB) - budget;
        victims = LruEviction.SelectForDeficit([chat, embedding], AiHostRuntime.GenerationSlot, deficit, 0, unified: false)!;
        Assert.Equal(["chat", "embedding"], victims.Select(v => v.Slot));
    }

    // ---- 8.2 deterministic LRU ---------------------------------------------------------------------

    [Fact]
    public void Least_recently_used_goes_first_and_the_target_slot_is_never_a_candidate()
    {
        // A loaded at 0, B at 10, C at 20; A used again at 30.
        var residents = new[] { At("a", 30), At("b", 10, loadedSeconds: 10), At("c", 20, loadedSeconds: 20) };
        Assert.Equal(["b", "c", "a"], LruEviction.Candidates(residents, "d").Select(c => c.Slot));
        Assert.Equal(["b", "a"], LruEviction.Candidates(residents, "c").Select(c => c.Slot));

        // D needs one model's room: B goes, A and C stay.
        Assert.Equal(["b"], LruEviction.SelectForDeficit(residents, "d", GiB, 0, false)!.Select(v => v.Slot));

        // E needs two: B then C, A stays.
        Assert.Equal(["b", "c"], LruEviction.SelectForDeficit(residents, "e", 2 * GiB, 0, false)!.Select(v => v.Slot));
    }

    [Fact]
    public void Ties_break_on_load_time_then_ordinal_slot_key()
    {
        var sameTime = new[] { At("zeta", 5), At("Alpha", 5), At("alpha", 5) };
        Assert.Equal(["Alpha", "alpha", "zeta"], LruEviction.Candidates(sameTime, "x").Select(c => c.Slot));

        var loadedEarlier = new[] { At("a", 5, loadedSeconds: 3), At("b", 5, loadedSeconds: 1) };
        Assert.Equal(["b", "a"], LruEviction.Candidates(loadedEarlier, "x").Select(c => c.Slot));
    }

    [Fact]
    public void A_model_too_big_for_the_whole_pool_evicts_nothing()
    {
        var residents = new[] { At("a", 1), At("b", 2) };
        Assert.Null(LruEviction.SelectForDeficit(residents, "z", 10 * GiB, 0, false));
        var asked = new List<int>();
        Assert.Null(LruEviction.SelectUntilFits(residents, "z", ignore =>
        {
            asked.Add(ignore.Count);
            return false;
        }));
        Assert.Equal([1, 2], asked); // every prefix was tried as a dry run, none fitted
    }

    [Fact]
    public void Dry_run_selection_returns_the_shortest_prefix_that_fits()
    {
        var residents = new[] { At("a", 30), At("b", 10), At("c", 20) };
        var victims = LruEviction.SelectUntilFits(residents, "d", ignore => ignore.Contains("c"))!;
        Assert.Equal(["b", "c"], victims.Select(v => v.Slot));
        Assert.Empty(LruEviction.SelectForDeficit(residents, "d", 0, 0, false)!);
    }

    // ---- 8.3 active-job protection --------------------------------------------------------------

    [Fact]
    public void Busy_pinned_loading_and_device_engines_are_never_candidates()
    {
        var residents = new[]
        {
            At("b", 10, active: 1), // streaming: oldest but protected
            At("c", 20),
            At("kept", 0, pinned: true),
            At("chat.2", 0, evictable: false),
            At("loading", 0) with { Ready = false },
        };
        Assert.Equal(["c"], LruEviction.Candidates(residents, "d").Select(c => c.Slot));
        Assert.Equal(["c"], LruEviction.SelectForDeficit(residents, "d", GiB, 0, false)!.Select(v => v.Slot));

        // Only the busy model holds enough room: nothing is chosen (the caller keeps its refusal).
        Assert.Null(LruEviction.SelectForDeficit(residents, "d", 2 * GiB, 0, false));
    }

    [Fact]
    public void Unified_memory_counts_ram_and_vram_as_one_pool()
    {
        var residents = new[] { At("a", 1, vramGib: 0, ramBytes: 2 * GiB), At("b", 2, vramGib: 1) };

        // Discrete: freeing RAM does not cover a VRAM deficit, so both go.
        Assert.Equal(["a", "b"], LruEviction.SelectForDeficit(residents, "x", GiB, 0, unified: false)!.Select(v => v.Slot));

        // Unified: the 2 GB the first frees covers the 1 GB deficit.
        Assert.Equal(["a"], LruEviction.SelectForDeficit(residents, "x", GiB, 0, unified: true)!.Select(v => v.Slot));
    }

    // ---- usage bookkeeping and learnt margins -------------------------------------------------

    [Fact]
    public void Requests_count_while_running_and_update_last_use_on_start_and_end()
    {
        var clock = new ManualTimeProvider(T0);
        var pool = new ModelResidencyPool(clock);
        Assert.Null(pool.LastUsed("chat"));
        Assert.Equal(0, pool.ActiveRequests("chat"));

        var first = pool.BeginRequest("chat");
        var second = pool.BeginRequest("chat");
        Assert.Equal(2, pool.ActiveRequests("chat"));
        Assert.Equal(T0, pool.LastUsed("chat"));

        clock.Advance(TimeSpan.FromSeconds(30));
        first.Dispose();
        first.Dispose(); // a second dispose changes nothing
        Assert.Equal(1, pool.ActiveRequests("chat"));
        Assert.Equal(T0.AddSeconds(30), pool.LastUsed("chat"));

        second.Dispose();
        Assert.Equal(0, pool.ActiveRequests("chat"));

        clock.Advance(TimeSpan.FromSeconds(5));
        pool.Touch("embedding");
        Assert.Equal(T0.AddSeconds(35), pool.LastUsed("embedding"));
    }

    [Fact]
    public void Out_of_memory_margins_grow_bounded_and_live_in_memory_only()
    {
        var pool = new ModelResidencyPool(new ManualTimeProvider(T0));
        Assert.Equal(0, pool.OomMargin("m"));
        Assert.Equal(ModelResidencyPool.MinOomMarginBytes, pool.RecordOom("m", GiB)); // 10% of 1 GB is below the 512 MB floor
        Assert.Equal(ModelResidencyPool.MinOomMarginBytes + 2 * GiB, pool.RecordOom("m", 20 * GiB));
        for (var i = 0; i < 10; i++)
        {
            pool.RecordOom("m", 40 * GiB);
        }

        Assert.Equal(ModelResidencyPool.MaxOomMarginBytes, pool.OomMargin("m"));
        Assert.Equal(12, pool.OomRetries);

        // A new pool (a host restart) starts with nothing learnt.
        Assert.Equal(0, new ModelResidencyPool(new ManualTimeProvider(T0)).OomMargin("m"));
    }

    // ---- read-only route -----------------------------------------------------------------------

    [Fact]
    public void Loaded_models_route_is_read_only_status_for_devices_and_tools()
    {
        Assert.Equal(RouteClass.Status, RouteCapabilities.Classify("GET", Routes.LoadedModels));
        Assert.Empty(RouteCapabilities.DeviceNeeds(RouteClass.Status));
        Assert.True(RouteCapabilities.ToolMayCall([], "GET", Routes.LoadedModels));

        // Writes on the same path stay unlisted (closed).
        Assert.Equal(RouteClass.Unlisted, RouteCapabilities.Classify("POST", Routes.LoadedModels));
        Assert.Equal(RouteClass.Unlisted, RouteCapabilities.Classify("DELETE", Routes.LoadedModels));
    }

    [Fact]
    public void Pin_tracks_per_slot_state_independently()
    {
        var pool = new ModelResidencyPool(new ManualTimeProvider(T0));
        Assert.False(pool.IsPinned("chat"));
        Assert.False(pool.IsPinned("embedding"));

        pool.SetPinned("chat", true);
        Assert.True(pool.IsPinned("chat"));
        Assert.False(pool.IsPinned("embedding"));

        pool.SetPinned("chat", false);
        Assert.False(pool.IsPinned("chat"));
    }

    [Fact]
    public void Thrash_health_counts_recent_evictions_and_expires_after_window()
    {
        var clock = new ManualTimeProvider(T0);
        var pool = new ModelResidencyPool(clock);

        Assert.Equal(0, pool.RecentEvictions());
        Assert.False(pool.IsThrashing());

        pool.RecordEviction();
        clock.Advance(TimeSpan.FromMinutes(1));
        pool.RecordEviction();
        Assert.Equal(2, pool.RecentEvictions());
        Assert.False(pool.IsThrashing());

        clock.Advance(TimeSpan.FromMinutes(1));
        pool.RecordEviction();
        Assert.Equal(3, pool.RecentEvictions());
        Assert.True(pool.IsThrashing());

        // Shorter custom window only counts evictions within the last 30 seconds.
        Assert.Equal(1, pool.RecentEvictions(TimeSpan.FromSeconds(30)));

        // Advance past the 5-minute window from the first eviction: count drops below threshold.
        clock.Advance(TimeSpan.FromMinutes(3).Add(TimeSpan.FromSeconds(1)));
        Assert.Equal(2, pool.RecentEvictions());
        Assert.False(pool.IsThrashing());
    }
}
