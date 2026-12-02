using System.Net;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Client.Tests;

public sealed class UpscaleTests
{
    private static Task<bool> Done(Task t) => t.ContinueWith(_ => true, TaskScheduler.Default);

    private const string UpscaleId = "gen_9b2e4c1a7f3d4e8b9a51c3d2e4f60123";
    private const string UploadId = "upl_1a2b3c4d5e6f7a8b9c0d1e2f3a4b5c6d";

    private static string UpscaleJob(string state) => AiHostJson.Serialize(new GenerationJob
    {
        Id = UpscaleId,
        Object = "generation.upscale",
        Kind = ModelKinds.Image,
        Model = "x4",
        State = state,
        Stage = state == GenerationJobStates.Running ? "upscaling" : null,
        Progress = state == GenerationJobStates.Succeeded ? 1 : 0.5,
        CreatedAt = DateTimeOffset.UtcNow,
        Result = state == GenerationJobStates.Succeeded
            ? new GenerationResultInfo
            {
                Url = $"{Routes.ImageUpscales}/{UpscaleId}/result",
                ContentType = "image/png",
                FileName = "upscaled.png",
                Bytes = 8,
            }
            : null,
    }, AiHostJsonContext.Default.GenerationJob);

    [Fact]
    public async Task Estimate_posts_request_with_token_and_reads_estimate()
    {
        using var host = new StubHost();
        host.Handler = (ctx, _) => ctx.Request.HttpMethod == "POST" && ctx.Request.Url!.AbsolutePath == "/host/image/upscales/estimate"
            ? Done(StubHost.WriteJsonAsync(ctx, 200, AiHostJson.Serialize(new UpscaleEstimate
            {
                Tier = "balanced",
                Device = "gpu",
                Available = true,
                SecondsPerImage = 16.4,
                Warning = UpscaleWarnings.Slow,
            }, AiHostJsonContext.Default.UpscaleEstimate)))
            : Task.FromResult(false);
        using var client = TestKit.Client(host);

        var est = await client.EstimateImageUpscaleAsync(new UpscaleRequest
        {
            Source = new UpscaleSource { Upload = UploadId },
            Tier = "balanced",
            Scale = 4,
            Device = "gpu",
        });

        Assert.Equal("balanced", est.Tier);
        Assert.Equal("gpu", est.Device);
        Assert.True(est.Available);
        Assert.Equal(16.4, est.SecondsPerImage);
        Assert.Equal(UpscaleWarnings.Slow, est.Warning);

        var seen = host.Requests.Single(r => r.PathAndQuery == "/host/image/upscales/estimate");
        Assert.Equal("Bearer " + TestKit.Token, seen.Headers["Authorization"]);
        Assert.Contains($"\"upload\":\"{UploadId}\"", seen.Body, StringComparison.Ordinal);
        Assert.Contains("\"scale\":4", seen.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_list_wait_download_and_cancel_use_the_image_upscales_routes()
    {
        using var host = new StubHost();
        var polls = 0;
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        host.Handler = (ctx, _) =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            var method = ctx.Request.HttpMethod;
            if (method == "POST" && path == "/host/image/upscales")
            {
                return Done(StubHost.WriteJsonAsync(ctx, 202, UpscaleJob(GenerationJobStates.Queued)));
            }

            if (method == "GET" && path == "/host/image/upscales")
            {
                var list = AiHostJson.Serialize(new GenerationJobList
                {
                    Data = [AiHostJson.Deserialize(UpscaleJob(GenerationJobStates.Succeeded), AiHostJsonContext.Default.GenerationJob)!],
                }, AiHostJsonContext.Default.GenerationJobList);
                return Done(StubHost.WriteJsonAsync(ctx, 200, list));
            }

            if (method == "DELETE" && path == $"/host/image/upscales/{UpscaleId}")
            {
                return Done(StubHost.WriteJsonAsync(ctx, 200, UpscaleJob(GenerationJobStates.Cancelled)));
            }

            if (method == "GET" && path == $"/host/image/upscales/{UpscaleId}")
            {
                var state = Interlocked.Increment(ref polls) < 3 ? GenerationJobStates.Running : GenerationJobStates.Succeeded;
                return Done(StubHost.WriteJsonAsync(ctx, 200, UpscaleJob(state)));
            }

            if (method == "GET" && path == $"/host/image/upscales/{UpscaleId}/result")
            {
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "image/png";
                return Done(ctx.Response.OutputStream.WriteAsync(png).AsTask()
                    .ContinueWith(_ => ctx.Response.Close(), TaskScheduler.Default));
            }

            return Task.FromResult(false);
        };
        using var client = TestKit.Client(host);

        var created = await client.CreateImageUpscaleAsync(new UpscaleRequest
        {
            Source = new UpscaleSource { Job = UpscaleId },
            Tier = "fast",
            Scale = 2,
            Device = "cpu",
        });
        Assert.Equal(UpscaleId, created.Id);
        Assert.Equal("generation.upscale", created.Object);
        Assert.Equal(GenerationJobStates.Queued, created.State);

        var states = new List<string>();
        var done = await client.WaitForImageUpscaleAsync(UpscaleId, TimeSpan.FromMilliseconds(10),
            new SyncProgress(j => states.Add(j.State)));
        Assert.Equal(GenerationJobStates.Succeeded, done.State);
        Assert.Equal([GenerationJobStates.Running, GenerationJobStates.Running, GenerationJobStates.Succeeded], states);

        var listResult = await client.ListImageUpscalesAsync();
        Assert.Single(listResult.Data);
        Assert.Equal(UpscaleId, listResult.Data[0].Id);

        using var ms = new MemoryStream();
        Assert.Equal(png.Length, await client.DownloadImageUpscaleResultAsync(UpscaleId, ms));
        Assert.Equal(png, ms.ToArray());

        var cancelled = await client.CancelImageUpscaleAsync(UpscaleId);
        Assert.Equal(GenerationJobStates.Cancelled, cancelled.State);
    }

    [Fact]
    public async Task Capabilities_helpers_read_upscale_availability_and_endpoint_name()
    {
        using var host = new StubHost();
        var enabled = true;
        host.Handler = (ctx, _) =>
        {
            if (ctx.Request.Url!.AbsolutePath != Routes.Capabilities)
            {
                return Task.FromResult(false);
            }

            var caps = new HostCapabilities
            {
                Endpoints = enabled ? [EndpointNames.ImageUpscales] : [],
                Generation = new GenerationAvailability
                {
                    Upscale = new UpscaleAvailability
                    {
                        Image = enabled,
                        Detail = enabled ? "ready" : "no_model",
                        Tiers = new Dictionary<string, string>
                        {
                            ["fast"] = enabled ? "ready" : "no_model",
                            ["balanced"] = enabled ? "ready" : "no_model",
                            ["best"] = "needs_download",
                        },
                    },
                },
            };
            return Done(StubHost.WriteJsonAsync(ctx, 200, AiHostJson.Serialize(caps, AiHostJsonContext.Default.HostCapabilities)));
        };
        using var client = TestKit.Client(host);

        Assert.True(await client.HasImageUpscalesAsync());
        var avail = await client.GetUpscaleAvailabilityAsync();
        Assert.NotNull(avail);
        Assert.True(avail!.Image);
        Assert.Equal("ready", avail.Detail);
        Assert.Equal("needs_download", avail.Tiers["best"]);

        enabled = false;
        Assert.False(await client.HasImageUpscalesAsync());
        var unavailable = await client.GetUpscaleAvailabilityAsync();
        Assert.NotNull(unavailable);
        Assert.False(unavailable!.Image);
        Assert.Equal("no_model", unavailable.Detail);
    }

    [Fact]
    public async Task Host_errors_surface_with_their_codes()
    {
        using var host = new StubHost();
        host.Handler = (ctx, _) => ctx.Request.Url!.AbsolutePath switch
        {
            "/host/image/upscales" => Done(StubHost.WriteErrorAsync(ctx, ErrorCodes.EngineMissing)),
            "/host/image/upscales/estimate" => Done(StubHost.WriteErrorAsync(ctx, ErrorCodes.UnsupportedParameter)),
            _ => Done(StubHost.WriteErrorAsync(ctx, ErrorCodes.NotFound)),
        };
        using var client = TestKit.Client(host);

        var missing = await Assert.ThrowsAsync<AiHostException>(() =>
            client.CreateImageUpscaleAsync(new UpscaleRequest { Source = new UpscaleSource { Upload = UploadId } }));
        Assert.Equal(ErrorCodes.EngineMissing, missing.Code);
        Assert.Equal((int)HttpStatusCode.ServiceUnavailable, missing.HttpStatus);

        var badParam = await Assert.ThrowsAsync<AiHostException>(() =>
            client.EstimateImageUpscaleAsync(new UpscaleRequest { Source = new UpscaleSource { Upload = UploadId }, Scale = 3 }));
        Assert.Equal(ErrorCodes.UnsupportedParameter, badParam.Code);
    }

    [Fact]
    public async Task Bad_upscale_ids_are_refused_without_a_request()
    {
        using var host = new StubHost();
        using var client = TestKit.Client(host);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetImageUpscaleAsync("../../host/status"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.CancelImageUpscaleAsync(""));
        using var ms = new MemoryStream();
        await Assert.ThrowsAsync<ArgumentException>(() => client.DownloadImageUpscaleResultAsync("bad/id", ms));
        Assert.Equal(0, host.Count("/host/image/upscales"));
    }

    private sealed class SyncProgress(Action<GenerationJob> report) : IProgress<GenerationJob>
    {
        public void Report(GenerationJob value) => report(value);
    }
}
