using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Platform.Windows.Pipes;

namespace Portal.AiHost.Server.Tests;

/// <summary>The admin pipe side of model negotiation (docs/specs/model-negotiation.md 2.4, 3.3), end to end.</summary>
public sealed class NegotiationPipeTests
{
    [Fact]
    public async Task Owner_sees_leases_with_holders_force_releases_them_and_unload_ends_them()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root);
        var negotiation = harness.Shell.Negotiation!;
        Assert.True(harness.Shell.Runtime.Pipeline.HasRoute("POST", Routes.ModelsNegotiate));
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);

        var a = negotiation.Leases.Acquire("com.example.a", "App A", null, "m", ModelKinds.Chat, PriorityValues.Interactive, 300);
        negotiation.Leases.Acquire("com.example.b", "App B", null, "m", ModelKinds.Chat, PriorityValues.Batch, 300);
        Assert.Equal(2, harness.Shell.Runtime.Residency.ActiveLeases(ModelKinds.Chat));

        var list = (await client.ExchangeAsync(ControlTypes.LeasesList, null)).Payload!.Value.Deserialize(AiHostJsonContext.Default.ModelLeaseList)!;
        Assert.Equal(2, list.Leases.Count);
        Assert.Contains(list.Leases, l => l.AppId == "com.example.a" && l.AppName == "App A");

        await client.ExchangeAsync(ControlTypes.LeasesForceRelease,
            JsonSerializer.SerializeToElement(new ForceReleaseLeaseCommand { LeaseId = a.LeaseId }, AiHostJsonContext.Default.ForceReleaseLeaseCommand));
        var again = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.LeasesForceRelease,
            JsonSerializer.SerializeToElement(new ForceReleaseLeaseCommand { LeaseId = a.LeaseId }, AiHostJsonContext.Default.ForceReleaseLeaseCommand)));
        Assert.Equal(ErrorCodes.NotFound, again.Code);
        Assert.Equal(1, harness.Shell.Runtime.Residency.ActiveLeases(ModelKinds.Chat));

        // The owner's unload of the slot ends the remaining lease.
        Assert.Equal(1, negotiation.OnSlotUnloadedByOwner(ModelKinds.Chat));
        Assert.Equal(0, harness.Shell.Runtime.Residency.ActiveLeases(ModelKinds.Chat));

        var snapshot = (await client.ExchangeAsync(ControlTypes.NegotiationList, null)).Payload!.Value.Deserialize(AiHostJsonContext.Default.NegotiationSnapshot)!;
        Assert.Empty(snapshot.Negotiations);
        var unknown = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.NegotiationCancel,
            JsonSerializer.SerializeToElement(new CancelNegotiationCommand { NegotiationId = "neg_x" }, AiHostJsonContext.Default.CancelNegotiationCommand)));
        Assert.Equal(ErrorCodes.NotFound, unknown.Code);
    }

    [Fact]
    public async Task A_leased_model_is_kept_past_its_idle_unload_time()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root);
        Assert.NotNull(harness.Shell.IdleUnloadFor(ModelKinds.Chat)); // the default policy unloads idle chat models
        var hold = harness.Shell.Runtime.Residency.HoldLease(ModelKinds.Chat);
        Assert.Null(harness.Shell.IdleUnloadFor(ModelKinds.Chat));
        hold.Dispose();
        Assert.Null(harness.Shell.IdleUnloadFor(ModelKinds.Chat)); // the idle countdown starts again when the lease ends
    }
}
