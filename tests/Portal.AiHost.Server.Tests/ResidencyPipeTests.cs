using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Platform.Windows.Pipes;

namespace Portal.AiHost.Server.Tests;

/// <summary>The admin pipe commands of the residency pool, end to end through the per-user pipe (spec 5.2).</summary>
public sealed class ResidencyPipeTests
{
    private static Task SetActiveAsync(ShellHarness h) => h.Shell.Runtime.SetActiveAsync(ModelKinds.Chat,
        new ActiveModel(ModelKinds.Chat, "m", "M", ["x.gguf"]), default);

    [Fact]
    public async Task Residency_lists_the_loaded_model_and_unload_by_model_id_stops_only_its_engine()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root);
        await SetActiveAsync(harness);
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);
        await client.ExchangeAsync(ControlTypes.LoadEngine, null);

        var answer = await client.ExchangeAsync(ControlTypes.GetResidency, null);
        var residency = answer.Payload!.Value.Deserialize(AiHostJsonContext.Default.ResidencyStatus)!;
        var chat = Assert.Single(residency.LoadedModels);
        Assert.Equal("m", chat.ModelId);
        Assert.Equal(LoadedModelStates.Ready, chat.State);

        var unknown = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.UnloadModel,
            JsonSerializer.SerializeToElement(new UnloadModelCommand { ModelId = "other" }, AiHostJsonContext.Default.UnloadModelCommand)));
        Assert.Equal(ErrorCodes.NotFound, unknown.Code);
        Assert.Equal(EngineState.Ready, harness.Chat.State);

        using (harness.Shell.Runtime.Residency.BeginRequest(ModelKinds.Chat))
        {
            var busy = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.UnloadModel,
                JsonSerializer.SerializeToElement(new UnloadModelCommand { ModelId = "m" }, AiHostJsonContext.Default.UnloadModelCommand)));
            Assert.Equal(ErrorCodes.ModelConflict, busy.Code);
            Assert.Equal(EngineState.Ready, harness.Chat.State);
        }

        await client.ExchangeAsync(ControlTypes.UnloadModel,
            JsonSerializer.SerializeToElement(new UnloadModelCommand { ModelId = "m" }, AiHostJsonContext.Default.UnloadModelCommand));
        Assert.Equal(EngineState.Stopped, harness.Chat.State);
        Assert.Equal("m", harness.Shell.Runtime.GetActive(ModelKinds.Chat)?.ModelId); // the choice stays; only the engine stopped
        answer = await client.ExchangeAsync(ControlTypes.GetResidency, null);
        Assert.Empty(answer.Payload!.Value.Deserialize(AiHostJsonContext.Default.ResidencyStatus)!.LoadedModels);
    }

    [Fact]
    public async Task Budget_percent_is_clamped_and_saved()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root);
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);

        var answer = await client.ExchangeAsync(ControlTypes.SetMemoryBudgetPercent,
            JsonSerializer.SerializeToElement(new SetMemoryBudgetPercentCommand { Percent = 10 }, AiHostJsonContext.Default.SetMemoryBudgetPercentCommand));
        var result = answer.Payload!.Value.Deserialize(AiHostJsonContext.Default.MemoryBudgetUpdatedResult)!;
        Assert.Equal(GpuResidencyBudget.MinPercent, result.Percent);
        Assert.Empty(result.EvictedModelIds);
        Assert.Equal(GpuResidencyBudget.MinPercent, harness.Shell.Settings.Current.GpuMemoryBudgetPercent);

        answer = await client.ExchangeAsync(ControlTypes.SetMemoryBudgetPercent,
            JsonSerializer.SerializeToElement(new SetMemoryBudgetPercentCommand { Percent = 95 }, AiHostJsonContext.Default.SetMemoryBudgetPercentCommand));
        Assert.Equal(GpuResidencyBudget.MaxPercent, answer.Payload!.Value.Deserialize(AiHostJsonContext.Default.MemoryBudgetUpdatedResult)!.Percent);
        Assert.Equal(GpuResidencyBudget.MaxPercent, harness.Shell.Settings.Current.GpuMemoryBudgetPercent);
    }
}
