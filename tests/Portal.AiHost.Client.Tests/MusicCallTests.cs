using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Client.Tests;

public sealed class MusicCallTests
{
    private static Task<bool> Done(Task t) => t.ContinueWith(_ => true, TaskScheduler.Default);

    private const string JobId = "mus_0123456789abcdef0123456789abcdef";
    private const string UploadId = "upl_0123456789abcdef0123456789abcdef";

    private static string MusicJobJson(string state) => AiHostJson.Serialize(new MusicJob
    {
        Id = JobId,
        Object = "generation.music",
        State = state,
        Progress = state == GenerationJobStates.Succeeded ? 1 : 0.5,
        Model = "ace-step-v1",
        CreatedAt = DateTimeOffset.UtcNow,
        Result = state == GenerationJobStates.Succeeded
            ? new MusicResult
            {
                Outputs =
                [
                    new MusicOutput
                    {
                        Id = "out_1",
                        Role = "mix",
                        Url = $"/host/music/jobs/{JobId}/result/out_1",
                        ContentType = "audio/wav",
                        DurationS = 3.0,
                        Bytes = 4,
                    },
                ],
            }
            : null,
    }, AiHostJsonContext.Default.MusicJob);

    [Fact]
    public async Task Capabilities_and_models_read_music_and_stems_availability()
    {
        using var host = new StubHost();
        host.Handler = (ctx, _) => ctx.Request.Url!.AbsolutePath switch
        {
            "/host/capabilities" => Done(StubHost.WriteJsonAsync(ctx, 200,
                """{ "api_version": "1", "generation": { "music": { "available": true, "detail": "ready", "max_duration_s": 240, "formats": ["wav"], "models": [{ "id": "ace-step-v1", "name": "ACE-Step", "kind": "music", "licence_class": "non_commercial", "max_duration_s": 240, "supports": { "generate": true, "remake": true } }] }, "stems": { "available": false, "detail": "no_model", "max_duration_s": 1200, "formats": [], "models": [] } } }""")),
            "/host/music/models" => Done(StubHost.WriteJsonAsync(ctx, 200,
                """[{ "id": "ace-step-v1", "name": "ACE-Step", "kind": "music", "licence_class": "non_commercial", "max_duration_s": 240, "supports": { "generate": true, "remake": true }, "default": true }]""")),
            _ => Task.FromResult(false),
        };
        using var client = TestKit.Client(host);

        var musicCap = await client.GetMusicCapabilityAsync();
        Assert.NotNull(musicCap);
        Assert.True(musicCap!.Available);
        Assert.True(musicCap.Models[0].Supports["remake"]);

        var stemsCap = await client.GetStemsCapabilityAsync();
        Assert.NotNull(stemsCap);
        Assert.False(stemsCap!.Available);

        var models = await client.ListMusicModelsAsync();
        Assert.Equal("ace-step-v1", Assert.Single(models).Id);
    }

    [Fact]
    public async Task UploadAudioAsync_posts_binary_audio_without_closing_caller_stream_and_deletes_upload()
    {
        using var host = new StubHost();
        byte[]? receivedBytes = null;
        string? receivedType = null;
        host.Handler = async (ctx, body) =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            if (ctx.Request.HttpMethod == "POST" && path == "/host/uploads")
            {
                receivedType = ctx.Request.ContentType;
                receivedBytes = System.Text.Encoding.UTF8.GetBytes(body);
                await StubHost.WriteJsonAsync(ctx, 201, AiHostJson.Serialize(new UploadInfo
                {
                    Id = UploadId,
                    Bytes = 4,
                    ContentType = "audio/wav",
                    DurationS = 2.5,
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(24),
                }, AiHostJsonContext.Default.UploadInfo));
                return true;
            }

            if (ctx.Request.HttpMethod == "DELETE" && path == $"/host/uploads/{UploadId}")
            {
                ctx.Response.StatusCode = 204;
                ctx.Response.Close();
                return true;
            }

            return false;
        };
        using var client = TestKit.Client(host);

        await using var stream = new MemoryStream("RIFF"u8.ToArray());
        var uploaded = await client.UploadAudioAsync(stream, "audio/wav");
        Assert.Equal(UploadId, uploaded.Id);
        Assert.Equal(2.5, uploaded.DurationS);
        Assert.Equal("audio/wav", receivedType);
        Assert.Equal("RIFF"u8.ToArray(), receivedBytes);
        Assert.True(stream.CanRead);

        await client.DeleteUploadAsync(UploadId);
        Assert.Contains(host.Requests, r => r.Method == "DELETE" && r.PathAndQuery == $"/host/uploads/{UploadId}");
    }

    [Fact]
    public async Task Create_estimate_wait_cancel_and_download_music_remake_job()
    {
        using var host = new StubHost();
        var polls = 0;
        host.Handler = (ctx, _) =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            if (ctx.Request.HttpMethod == "POST" && path == "/host/music/jobs/estimate")
            {
                return Done(StubHost.WriteJsonAsync(ctx, 200, AiHostJson.Serialize(new MusicEstimate
                {
                    Model = "ace-step-v1",
                    EstimatedSeconds = 12,
                    EstimateSource = "hardware",
                    FitsThisPc = true,
                    OutputBytes = 1000,
                }, AiHostJsonContext.Default.MusicEstimate)));
            }

            if (ctx.Request.HttpMethod == "POST" && path == "/host/music/jobs")
            {
                return Done(StubHost.WriteJsonAsync(ctx, 202, MusicJobJson(GenerationJobStates.Queued)));
            }

            if (ctx.Request.HttpMethod == "DELETE" && path == $"/host/music/jobs/{JobId}")
            {
                return Done(StubHost.WriteJsonAsync(ctx, 200, MusicJobJson(GenerationJobStates.Cancelled)));
            }

            if (path == $"/host/music/jobs/{JobId}")
            {
                var state = Interlocked.Increment(ref polls) < 2 ? GenerationJobStates.Running : GenerationJobStates.Succeeded;
                return Done(StubHost.WriteJsonAsync(ctx, 200, MusicJobJson(state)));
            }

            if (path == $"/host/music/jobs/{JobId}/result/out_1")
            {
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "audio/wav";
                return Done(ctx.Response.OutputStream.WriteAsync("WAVE"u8.ToArray()).AsTask()
                    .ContinueWith(_ => ctx.Response.Close(), TaskScheduler.Default));
            }

            return Task.FromResult(false);
        };
        using var client = TestKit.Client(host);

        var req = new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Prompt = "lofi beats",
            Source = new MusicSource { Upload = UploadId },
            Strength = 0.6,
        };
        var est = await client.EstimateMusicJobAsync(req);
        Assert.Equal("ace-step-v1", est.Model);

        var created = await client.CreateMusicJobAsync(req);
        Assert.Equal(JobId, created.Id);
        var post = host.Requests.Single(r => r.Method == "POST" && r.PathAndQuery == "/host/music/jobs");
        using (var doc = JsonDocument.Parse(post.Body))
        {
            Assert.Equal("remake", doc.RootElement.GetProperty("kind").GetString());
            Assert.Equal(0.6, doc.RootElement.GetProperty("strength").GetDouble(), 6);
            Assert.Equal(UploadId, doc.RootElement.GetProperty("source").GetProperty("upload").GetString());
        }

        var seen = new List<string>();
        var done = await client.WaitForMusicJobAsync(JobId, TimeSpan.FromMilliseconds(10),
            new Progress<MusicJob>(j => seen.Add(j.State)));
        Assert.Equal(GenerationJobStates.Succeeded, done.State);

        using var audio = new MemoryStream();
        Assert.Equal(4, await client.DownloadMusicResultAsync(JobId, audio, "out_1"));
        Assert.Equal("WAVE"u8.ToArray(), audio.ToArray());

        var cancelled = await client.CancelMusicJobAsync(JobId);
        Assert.Equal(GenerationJobStates.Cancelled, cancelled.State);
    }

    [Fact]
    public async Task Bad_ids_are_refused_without_a_request_and_host_errors_surface()
    {
        using var host = new StubHost();
        host.Handler = (ctx, _) => Done(StubHost.WriteErrorAsync(ctx, ErrorCodes.UnsupportedParameter));
        using var client = TestKit.Client(host);

        await Assert.ThrowsAsync<ArgumentException>(() => client.GetMusicJobAsync("../../host/status"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DownloadMusicResultAsync(JobId, new MemoryStream(), "../secret"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DeleteUploadAsync("../upl_1"));
        Assert.Empty(host.Requests);

        var ex = await Assert.ThrowsAsync<AiHostException>(() => client.CreateMusicJobAsync(new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Prompt = "x",
            Source = new MusicSource { Upload = UploadId },
        }));
        Assert.Equal(ErrorCodes.UnsupportedParameter, ex.Code);
        Assert.Equal((int)HttpStatusCode.BadRequest, ex.HttpStatus);
    }
}
