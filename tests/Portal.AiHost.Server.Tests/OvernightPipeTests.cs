using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Platform.Windows.Pipes;

namespace Portal.AiHost.Server.Tests;

/// <summary>The overnight queue over the admin pipe: every message answers the queue report, never a prompt.</summary>
public sealed class OvernightPipeTests
{
    private const string Prompt = "a quiet harbour under a copper moon";

    private static OvernightQueueReport Read(ControlEnvelope answer) =>
        answer.Payload!.Value.Deserialize(AiHostJsonContext.Default.OvernightQueueReport)!;

    private static JsonElement Json<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        JsonSerializer.SerializeToElement(value, info);

    [Fact]
    public async Task ControlPipe_ManagesTheOvernightQueue()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root);
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);

        // An empty quiet-hours window and quiet-only: nothing starts during the test, whatever the time of day.
        var schedule = new OvernightSchedule { Mode = OvernightScheduleModes.QuietOnly, QuietStartLocal = "03:00", QuietEndLocal = "03:00", IdleMinutes = 20 };
        var report = Read(await client.ExchangeAsync(ControlTypes.OvernightSaveSchedule, Json(schedule, AiHostJsonContext.Default.OvernightSchedule)));
        Assert.Equal(20, report.Schedule.IdleMinutes);

        foreach (var title in new[] { "Render #1", "Render #2" })
        {
            report = Read(await client.ExchangeAsync(ControlTypes.OvernightEnqueue, Json(new OvernightEnqueueCommand
            {
                Kind = OvernightJobKinds.ImageRender,
                Title = title,
                Payload = new OvernightJobPayload { Generation = new GenerationJobRequest { Prompt = Prompt } },
            }, AiHostJsonContext.Default.OvernightEnqueueCommand)));
        }

        Assert.Equal(["Render #1", "Render #2"], report.Items.Select(i => i.Title));
        // The runner evaluates the schedule on its own tick, so the state follows the enqueue a moment later.
        var state = "";
        for (var attempt = 0; attempt < 100; attempt++)
        {
            state = Read(await client.ExchangeAsync(ControlTypes.OvernightGet, null)).State;
            if (state == OvernightQueueStates.WaitingQuietHours)
            {
                break;
            }
            await Task.Delay(50);
        }

        Assert.Equal(OvernightQueueStates.WaitingQuietHours, state);
        Assert.False(report.KeepingAwake);
        Assert.DoesNotContain("copper", JsonSerializer.Serialize(report, AiHostJsonContext.Default.OvernightQueueReport));
        Assert.All(report.Items, i => Assert.Null(i.PayloadRef));

        var second = report.Items[1].Id;
        report = Read(await client.ExchangeAsync(ControlTypes.OvernightReorder,
            Json(new OvernightReorderCommand { Id = second, ToIndex = 0 }, AiHostJsonContext.Default.OvernightReorderCommand)));
        Assert.Equal(second, report.Items[0].Id);

        report = Read(await client.ExchangeAsync(ControlTypes.OvernightPause, null));
        Assert.Equal(OvernightScheduleModes.Paused, report.Schedule.Mode);
        report = Read(await client.ExchangeAsync(ControlTypes.OvernightResume, null));
        Assert.Equal(OvernightScheduleModes.QuietOnly, report.Schedule.Mode);

        report = Read(await client.ExchangeAsync(ControlTypes.OvernightRemove,
            Json(new OvernightItemCommand { Id = second }, AiHostJsonContext.Default.OvernightItemCommand)));
        Assert.Single(report.Items);

        report = Read(await client.ExchangeAsync(ControlTypes.OvernightClearFinished, null));
        Assert.Single(report.Items);
        Read(await client.ExchangeAsync(ControlTypes.OvernightMarkReportRead, null));

        // Titles only in the events feed.
        var feed = (await client.ExchangeAsync(ControlTypes.GetEventsFeed, null)).Payload!.Value
            .Deserialize(AiHostJsonContext.Default.EventsFeedReport)!;
        Assert.Contains("Render #1", feed.Titles);
        Assert.DoesNotContain(feed.Titles, t => t.Contains("copper", StringComparison.Ordinal));

        // Validation errors come back as pipe errors.
        var bad = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.OvernightEnqueue, Json(new OvernightEnqueueCommand
        {
            Kind = OvernightJobKinds.ImageRender,
            Title = Prompt,
            Payload = new OvernightJobPayload { Generation = new GenerationJobRequest { Prompt = Prompt } },
        }, AiHostJsonContext.Default.OvernightEnqueueCommand)));
        Assert.Equal(ErrorCodes.InvalidRequest, bad.Code);
        var missing = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.OvernightRemove,
            Json(new OvernightItemCommand { Id = "ovn_missing" }, AiHostJsonContext.Default.OvernightItemCommand)));
        Assert.Equal(ErrorCodes.NotFound, missing.Code);
    }
}
