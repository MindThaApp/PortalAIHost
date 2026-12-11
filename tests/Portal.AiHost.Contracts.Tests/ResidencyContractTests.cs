using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Contracts.Tests;

/// <summary>Wire contracts of the multi-model residency pool (docs/specs/host-multi-model.md section 5).</summary>
public class ResidencyContractTests
{
    private static readonly AiHostJsonContext Ctx = AiHostJsonContext.Default;

    private static ResidentModelInfo Chat() => new()
    {
        Slot = "chat", ModelId = "qwen3-14b-q4km", DisplayName = "Qwen3 14B", Kind = ModelKinds.Chat,
        State = LoadedModelStates.Ready, VramBytes = 11811160064, RamBytes = 0,
        LoadedSince = DateTimeOffset.Parse("2026-12-07T15:00:00Z"), LastUsedAt = DateTimeOffset.Parse("2026-12-07T15:24:10Z"),
        ActiveRequests = 0, Pinned = false,
    };

    [Fact]
    public void Resident_model_uses_the_spec_wire_names_and_always_writes_counts()
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(Chat(), Ctx.ResidentModelInfo))!.AsObject();
        foreach (var key in new[] { "slot", "model_id", "display_name", "kind", "state", "vram_bytes", "ram_bytes", "loaded_since",
                     "last_used_at", "active_requests", "pinned" })
        {
            Assert.True(node.ContainsKey(key), key);
        }

        Assert.Equal(0, node["ram_bytes"]!.GetValue<long>());
        Assert.False(node["pinned"]!.GetValue<bool>());
    }

    [Fact]
    public void Status_round_trips_loaded_models_and_gpu_budget_and_older_payloads_still_read()
    {
        var status = new HostStatus
        {
            Memory = new MemoryBudgetStatus { RamLimitBytes = 64, GpuBudgetPercent = 70, VramBudgetBytes = 5, VramBudgetFreeBytes = 1, GpuBudgetEnforced = false },
            LoadedModels = [Chat()],
        };
        var json = JsonSerializer.Serialize(status, Ctx.HostStatus);
        Assert.Contains("\"loaded_models\"", json, StringComparison.Ordinal);
        Assert.Contains("\"gpu_budget_percent\":70", json, StringComparison.Ordinal);
        Assert.Contains("\"vram_budget_bytes\":5", json, StringComparison.Ordinal);
        var back = JsonSerializer.Deserialize(json, Ctx.HostStatus)!;
        Assert.Equal("qwen3-14b-q4km", Assert.Single(back.LoadedModels!).ModelId);
        Assert.Equal(70, back.Memory!.GpuBudgetPercent);
        Assert.False(back.Memory.GpuBudgetEnforced);

        // An older host sends neither field: both read as missing, not as zero.
        var old = JsonSerializer.Deserialize("""{ "state": "ready", "memory": { "ram_limit_bytes": 1 } }""", Ctx.HostStatus)!;
        Assert.Null(old.LoadedModels);
        Assert.Null(old.Memory!.GpuBudgetPercent);
        Assert.Null(old.Memory.VramBudgetBytes);

        // Nothing resident: the key is left out.
        Assert.DoesNotContain("loaded_models", JsonSerializer.Serialize(new HostStatus(), Ctx.HostStatus), StringComparison.Ordinal);
    }

    [Fact]
    public void Performance_info_and_ranges_carry_the_budget_additively()
    {
        var info = new PerformanceInfo
        {
            GpuMemoryBudgetPercent = 70, GpuMemoryBudgetBytes = 6012954214, LoadedModels = [Chat()],
            Ranges = new PerformanceRanges { GpuAvailable = true, GpuMemoryBudgetPercent = new NumberRange { Min = 25, Max = 90, Step = 5 } },
        };
        var json = JsonSerializer.Serialize(info, Ctx.PerformanceInfo);
        var node = JsonNode.Parse(json)!;
        Assert.Equal(70, node["gpu_memory_budget_percent"]!.GetValue<int>());
        Assert.Equal(25, node["ranges"]!["gpu_memory_budget_percent"]!["min"]!.GetValue<long>());
        var back = JsonSerializer.Deserialize(json, Ctx.PerformanceInfo)!;
        Assert.Equal(6012954214, back.GpuMemoryBudgetBytes);
        Assert.Single(back.LoadedModels!);

        var none = JsonSerializer.Serialize(new PerformanceInfo(), Ctx.PerformanceInfo);
        Assert.DoesNotContain("gpu_memory_budget", none, StringComparison.Ordinal);
    }

    [Fact]
    public void Residency_status_round_trips()
    {
        var r = new ResidencyStatus
        {
            GpuBudgetPercent = 70, VramBudgetBytes = 100, VramEffectiveTotalBytes = 200, VramPlannedBytes = 50, RamLimitBytes = 300,
            RamPlannedBytes = 10, IsUnifiedMemory = true, GpuBudgetEnforced = true, LoadedModels = [Chat()],
        };
        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(r, Ctx.ResidencyStatus), Ctx.ResidencyStatus)!;
        Assert.Equal(200, back.VramEffectiveTotalBytes);
        Assert.True(back.IsUnifiedMemory);
        Assert.True(back.GpuBudgetEnforced);
        Assert.Equal("chat", Assert.Single(back.LoadedModels).Slot);
    }

    [Fact]
    public void Pipe_commands_and_answers_round_trip()
    {
        Assert.Equal("models.unload", ControlTypes.UnloadModel);
        Assert.Equal("models.residency", ControlTypes.GetResidency);
        Assert.Equal("memory.set_budget_percent", ControlTypes.SetMemoryBudgetPercent);

        var unload = JsonSerializer.Deserialize("""{ "slot": "embedding", "force": true }""", Ctx.UnloadModelCommand)!;
        Assert.Equal("embedding", unload.Slot);
        Assert.True(unload.Force);
        Assert.Null(unload.ModelId);
        var byId = JsonSerializer.Deserialize(JsonSerializer.Serialize(new UnloadModelCommand { ModelId = "m" }, Ctx.UnloadModelCommand), Ctx.UnloadModelCommand)!;
        Assert.Equal("m", byId.ModelId);
        Assert.False(byId.Force);

        var set = JsonSerializer.Deserialize("""{ "percent": 50 }""", Ctx.SetMemoryBudgetPercentCommand)!;
        Assert.Equal(50, set.Percent);

        var result = new MemoryBudgetUpdatedResult { Percent = 50, BudgetBytes = 4294967296, EvictedModelIds = ["a", "b"] };
        var json = JsonSerializer.Serialize(result, Ctx.MemoryBudgetUpdatedResult);
        Assert.Contains("\"evicted_model_ids\":[\"a\",\"b\"]", json, StringComparison.Ordinal);
        Assert.Equal(["a", "b"], JsonSerializer.Deserialize(json, Ctx.MemoryBudgetUpdatedResult)!.EvictedModelIds);
    }

    [Fact]
    public void Settings_keep_the_budget_percent_and_older_files_leave_it_unset()
    {
        Assert.Null(JsonSerializer.Deserialize("""{ "gpu_memory_limit_bytes": 6442450944 }""", Ctx.HostSettings)!.GpuMemoryBudgetPercent);
        var s = JsonSerializer.Deserialize("""{ "gpu_memory_budget_percent": 55 }""", Ctx.HostSettings)!;
        Assert.Equal(55, s.GpuMemoryBudgetPercent);
        Assert.Contains("\"gpu_memory_budget_percent\":55", JsonSerializer.Serialize(s, Ctx.HostSettings), StringComparison.Ordinal);
    }
}
