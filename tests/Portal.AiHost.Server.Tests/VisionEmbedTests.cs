using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Vision;

namespace Portal.AiHost.Server.Tests;

/// <summary>Stand-in for the embedding engine: answers through a handler the test sets.</summary>
internal sealed class StubVisionEmbedder : IVisionEmbedder
{
    public string? Blocker { get; set; }
    public List<(IReadOnlyList<EmbedInput> Items, string? Model)> Calls { get; } = [];
    public Func<IReadOnlyList<EmbedInput>, string?, CancellationToken, Task<EmbedResponse>>? Handler { get; set; }

    public IReadOnlyList<VisionModelInfo> ListModels() =>
    [
        new() { Id = "siglip2-base-p16-224", Version = "1", Task = VisionTasks.Embed, Dim = 768, LicenceClass = VisionLicenceClasses.CommercialOk, Source = "catalogue" },
    ];

    public Task<EmbedResponse> EmbedAsync(IReadOnlyList<EmbedInput> items, string? modelId, CancellationToken ct)
    {
        lock (Calls)
        {
            Calls.Add((items, modelId));
        }

        return Handler?.Invoke(items, modelId, ct) ?? Task.FromResult(Answer(items.Count));
    }

    /// <summary>One vector of 768 zero floats per item (a stand-in value: the route only passes it on).</summary>
    public static EmbedResponse Answer(int count) => new()
    {
        Model = new EmbedModelRef { Id = "siglip2-base-p16-224", Version = "1", Dim = 768 },
        Vectors = [.. Enumerable.Range(0, count).Select(i => new EmbedVector { Index = i, Embedding = Convert.ToBase64String(new byte[768 * 4]) })],
    };
}

/// <summary>POST /host/vision/embed over the real loopback server, with a stub engine.</summary>
public sealed class VisionEmbedTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly byte[] Mp4 = [0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D];

    private TestHost _host = null!;
    private UploadService _uploads = null!;
    private StubVisionEmbedder _embed = null!;
    private VisionService _vision = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        _uploads = new UploadService(new UploadServiceOptions
        {
            Folder = Path.Combine(_host.RootPath, "uploads"),
            Media = new UploadProbeTools(),
            SweepInterval = TimeSpan.Zero,
        });
        _uploads.MapRoutes(_host.Runtime.Pipeline);
        _embed = new StubVisionEmbedder();
        _vision = new VisionService(new VisionServiceOptions { Embedder = _embed, Uploads = _uploads, RetryAfterMs = 1500 });
        _vision.MapRoutes(_host.Runtime.Pipeline);
        _host.Runtime.EmbedAvailable = () => _vision.EmbedAvailable;
    }

    public async ValueTask DisposeAsync()
    {
        _uploads.Dispose();
        await _host.DisposeAsync();
    }

    private async Task<string> UploadAsync(string token, string type, byte[] bytes)
    {
        var msg = _host.Authed(HttpMethod.Post, Routes.Uploads, token);
        msg.Content = new ByteArrayContent(bytes);
        msg.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
        using var r = await _host.Http.SendAsync(msg);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> EmbedAsync(string token, string json)
    {
        var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.VisionEmbed, token, json));
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone(), r);
    }

    private static void AssertError(HttpStatusCode status, JsonElement body, HttpStatusCode expected, string code, string? param = null)
    {
        Assert.Equal(expected, status);
        var error = body.GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        if (param is not null)
        {
            Assert.Equal(param, error.GetProperty("param").GetString());
        }
    }

    [Fact]
    public async Task Pictures_and_texts_are_embedded_in_order_and_the_answer_has_the_documented_shape()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        var (status, body, _) = await EmbedAsync(token,
            $$"""{"model":"siglip2-base-p16-224","items":[{"text":"a dog on a beach"},{"upload_id":"{{id}}"},{"text":"ein Hund"}]}""");
        Assert.Equal(HttpStatusCode.OK, status);
        var model = body.GetProperty("model");
        Assert.Equal(("siglip2-base-p16-224", "1", 768), (model.GetProperty("id").GetString(), model.GetProperty("version").GetString(), model.GetProperty("dim").GetInt32()));
        var vectors = body.GetProperty("vectors");
        Assert.Equal(3, vectors.GetArrayLength());
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(i, vectors[i].GetProperty("index").GetInt32());
            Assert.Equal(768 * 4, Convert.FromBase64String(vectors[i].GetProperty("embedding").GetString()!).Length);
        }

        var call = Assert.Single(_embed.Calls);
        Assert.Equal("siglip2-base-p16-224", call.Model);
        Assert.Equal([new EmbedInput(null, "a dog on a beach"), new EmbedInput(Path.Combine(_uploads.Folder, id + ".png"), null), new EmbedInput(null, "ein Hund")], call.Items); // The host's own copy, never a caller path.
    }

    [Fact]
    public async Task One_to_thirty_two_items_are_taken_and_more_are_invalid()
    {
        var token = await _host.GetTokenAsync();
        string Items(int n) => string.Join(",", Enumerable.Range(0, n).Select(i => $$"""{"text":"t{{i}}"}"""));

        var (s32, b32, _) = await EmbedAsync(token, $$"""{"items":[{{Items(32)}}]}""");
        Assert.Equal(HttpStatusCode.OK, s32);
        Assert.Equal(32, b32.GetProperty("vectors").GetArrayLength());
        Assert.Equal(32, _embed.Calls.Single().Items.Count);
        Assert.Null(_embed.Calls.Single().Model); // No model named: the engine's default.

        var (s33, b33, _) = await EmbedAsync(token, $$"""{"items":[{{Items(33)}}]}""");
        AssertError(s33, b33, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "items");
        var (s0, b0, _) = await EmbedAsync(token, """{"items":[]}""");
        AssertError(s0, b0, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "items");
        var (sn, bn, _) = await EmbedAsync(token, "{}");
        AssertError(sn, bn, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "items");
        Assert.Single(_embed.Calls); // Only the 32-item request reached the engine.
    }

    [Theory]
    [InlineData("""{"upload_id":"upl_00000000000000000000000000000000","text":"x"}""", "items[1]")]
    [InlineData("""{}""", "items[1]")]
    [InlineData("""{"text":""}""", "items[1].text")]
    [InlineData("""{"text":"   "}""", "items[1].text")]
    [InlineData("""{"upload_id":"C:\\Users\\x.jpg"}""", "items[1].upload_id")]
    [InlineData("""{"upload_id":"../upl_00000000000000000000000000000000"}""", "items[1].upload_id")]
    [InlineData("null", "items[1]")]
    public async Task A_bad_item_is_invalid_and_names_itself(string item, string param)
    {
        var token = await _host.GetTokenAsync();
        var (s, b, _) = await EmbedAsync(token, $$"""{"items":[{"text":"fine"},{{item}}]}""");
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, param);
        Assert.Empty(_embed.Calls);
    }

    [Fact]
    public async Task A_text_over_2000_characters_is_invalid_and_2000_is_taken()
    {
        var token = await _host.GetTokenAsync();
        var (ok, _, _) = await EmbedAsync(token, $$"""{"items":[{"text":"{{new string('a', 2000)}}"}]}""");
        Assert.Equal(HttpStatusCode.OK, ok);
        var (s, b, _) = await EmbedAsync(token, $$"""{"items":[{"text":"{{new string('a', 2001)}}"}]}""");
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "items[0].text");
        Assert.Single(_embed.Calls);
    }

    [Fact]
    public async Task Unknown_or_another_apps_upload_is_not_found_and_a_video_is_the_wrong_kind()
    {
        var mine = await _host.GetTokenAsync();
        var other = await _host.GetTokenAsync("com.mindthaapp.otherapp");
        var theirs = await UploadAsync(other, "image/png", Png);
        var video = await UploadAsync(mine, "video/mp4", Mp4);
        var own = await UploadAsync(mine, "image/png", Png);

        var (s1, b1, _) = await EmbedAsync(mine, $$"""{"items":[{"upload_id":"{{own}}"},{"upload_id":"{{theirs}}"}]}""");
        AssertError(s1, b1, HttpStatusCode.NotFound, ErrorCodes.NotFound, "items[1].upload_id");
        var (s2, b2, _) = await EmbedAsync(mine, """{"items":[{"upload_id":"upl_00000000000000000000000000000000"}]}""");
        AssertError(s2, b2, HttpStatusCode.NotFound, ErrorCodes.NotFound, "items[0].upload_id");
        var (s3, b3, _) = await EmbedAsync(mine, $$"""{"items":[{"text":"x"},{"upload_id":"{{video}}"}]}""");
        AssertError(s3, b3, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedMedia, "items[1].upload_id");
        Assert.Empty(_embed.Calls); // Nothing ran: every upload is resolved first.
    }

    [Theory]
    [InlineData(ErrorCodes.DecodeFailed, HttpStatusCode.BadRequest)]
    [InlineData(ErrorCodes.RequestTooLarge, HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(ErrorCodes.ModelNotInstalled, HttpStatusCode.NotFound)]
    [InlineData(ErrorCodes.UnsupportedParameter, HttpStatusCode.BadRequest)]
    [InlineData(ErrorCodes.EngineMissing, HttpStatusCode.ServiceUnavailable)]
    public async Task Engine_errors_reach_the_caller_with_their_code_and_param(string code, HttpStatusCode status)
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        _embed.Handler = (_, _, _) => throw new ApiException(code, "x", "items[0].upload_id");
        var (s, b, _) = await EmbedAsync(token, $$"""{"items":[{"upload_id":"{{id}}"}]}""");
        AssertError(s, b, status, code, "items[0].upload_id");
    }

    [Fact]
    public async Task Without_an_engine_the_route_answers_engine_missing()
    {
        var token = await _host.GetTokenAsync();
        var bare = new VisionService(new VisionServiceOptions { Uploads = _uploads });
        Assert.False(bare.EmbedAvailable);
        // The same checks run first, then the missing engine is reported.
        var ex = await Assert.ThrowsAsync<ApiException>(() => bare.EmbedAsync(("app", "dev"), new EmbedRequest { Items = [new EmbedItemRequest { Text = "x" }] }, CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineMissing, ex.Code);
        var bad = await Assert.ThrowsAsync<ApiException>(() => bare.EmbedAsync(("app", "dev"), new EmbedRequest { Items = [] }, CancellationToken.None));
        Assert.Equal(ErrorCodes.InvalidRequest, bad.Code);
        Assert.NotNull(token);
    }

    [Fact]
    public async Task One_runs_two_wait_and_the_next_is_told_to_retry()
    {
        var token = await _host.GetTokenAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        _embed.Handler = async (items, _, ct) =>
        {
            Interlocked.Increment(ref started);
            await release.Task.WaitAsync(ct);
            return StubVisionEmbedder.Answer(items.Count);
        };

        const string Body = """{"items":[{"text":"x"}]}""";
        var first = EmbedAsync(token, Body);
        while (Volatile.Read(ref started) == 0)
        {
            await Task.Delay(10);
        }

        var waiting = new[] { EmbedAsync(token, Body), EmbedAsync(token, Body) };
        for (var i = 0; i < 500 && _vision.Admitted < 3; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(3, _vision.Admitted);
        var (s, b, r) = await EmbedAsync(token, Body);
        AssertError(s, b, (HttpStatusCode)429, ErrorCodes.QueueFull);
        Assert.Equal(1500, b.GetProperty("error").GetProperty("retry_after_ms").GetInt32());
        Assert.Equal("2", r.Headers.GetValues("Retry-After").Single());
        Assert.Equal(1, Volatile.Read(ref started));

        release.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await first).Status);
        foreach (var w in waiting)
        {
            Assert.Equal(HttpStatusCode.OK, (await w).Status);
        }

        Assert.Equal(3, Volatile.Read(ref started));
    }

    [Fact]
    public async Task The_model_list_shows_the_embedding_model_and_capabilities_list_vision_embed()
    {
        var token = await _host.GetTokenAsync();
        using var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.VisionModels, token));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var list = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        var m = list.EnumerateArray().Single(x => x.GetProperty("id").GetString() == "siglip2-base-p16-224");
        Assert.Equal(("embed", 768, "commercial_ok", "catalogue"),
            (m.GetProperty("task").GetString(), m.GetProperty("dim").GetInt32(), m.GetProperty("licence_class").GetString(), m.GetProperty("source").GetString()));

        using var caps = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.Capabilities, token));
        var endpoints = JsonDocument.Parse(await caps.Content.ReadAsStringAsync()).RootElement.GetProperty("endpoints");
        Assert.Contains(endpoints.EnumerateArray(), e => e.GetString() == EndpointNames.VisionEmbed);
        Assert.Equal("vision.embed", EndpointNames.VisionEmbed);
        Assert.DoesNotContain(endpoints.EnumerateArray(), e => e.GetString() == EndpointNames.FacesAnalyse); // No face engine here.

        _embed.Blocker = ErrorCodes.ModelNotInstalled;
        using var caps2 = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.Capabilities, token));
        var endpoints2 = JsonDocument.Parse(await caps2.Content.ReadAsStringAsync()).RootElement.GetProperty("endpoints");
        Assert.DoesNotContain(endpoints2.EnumerateArray(), e => e.GetString() == EndpointNames.VisionEmbed);
    }

    [Fact]
    public async Task Without_a_token_the_route_refuses()
    {
        using var r = await _host.Http.PostAsync(Routes.VisionEmbed, TestHost.Json("""{"items":[{"text":"x"}]}"""));
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
