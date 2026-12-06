using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Vision;

namespace Portal.AiHost.Server.Tests;

/// <summary>POST /host/faces/embed over the real loopback server, with a stand-in face engine that finds two faces.</summary>
public sealed class FaceEmbedTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private TestHost _host = null!;
    private UploadService _uploads = null!;
    private StubFaceAnalyser _faces = null!;
    private VisionService _vision = null!;

    private static FaceInfo Face(float x, float y, float w, float h, float score, byte marker) => new()
    {
        Box = [x, y, w, h],
        Score = score,
        Landmarks = [[1, 2], [3, 4], [5, 6], [7, 8], [9, 10]],
        Quality = 0.6f,
        Embedding = Convert.ToBase64String(Enumerable.Repeat(marker, 512).ToArray()),
    };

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
        _faces = new StubFaceAnalyser
        {
            Handler = (_, _, _) => Task.FromResult(new FaceAnalyseResponse
            {
                Model = new FaceModelRef { Id = "sface-2021dec", Version = "2021dec", Dim = 128 },
                Faces = [Face(100, 100, 80, 100, 0.95f, 1), Face(400, 120, 90, 110, 0.9f, 2)],
                Width = 640,
                Height = 480,
            }),
        };
        _vision = new VisionService(new VisionServiceOptions { Faces = _faces, Uploads = _uploads, RetryAfterMs = 1500 });
        _vision.MapRoutes(_host.Runtime.Pipeline);
    }

    public async ValueTask DisposeAsync()
    {
        _uploads.Dispose();
        await _host.DisposeAsync();
    }

    private async Task<string> UploadAsync(string token)
    {
        var msg = _host.Authed(HttpMethod.Post, Routes.Uploads, token);
        msg.Content = new ByteArrayContent(Png);
        msg.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        using var r = await _host.Http.SendAsync(msg);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> EmbedAsync(string token, string json)
    {
        using var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.FacesEmbed, token, json));
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private static void AssertError(HttpStatusCode status, JsonElement body, HttpStatusCode expected, string code)
    {
        Assert.Equal(expected, status);
        Assert.Equal(code, body.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Each_of_two_faces_is_chosen_by_its_box_and_the_answer_has_the_documented_shape()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token);

        var (s1, first) = await EmbedAsync(token, $$"""{"upload_id":"{{id}}","box":[105,95,75,105]}""");
        Assert.Equal(HttpStatusCode.OK, s1);
        Assert.Equal("sface-2021dec", first.GetProperty("model").GetProperty("id").GetString());
        Assert.Equal(128, first.GetProperty("model").GetProperty("dim").GetInt32());
        Assert.Equal(640, first.GetProperty("width").GetInt32());
        Assert.Equal(480, first.GetProperty("height").GetInt32());
        var f1 = first.GetProperty("face");
        Assert.Equal(100, f1.GetProperty("box")[0].GetDouble()); // The detected box, not the requested one.
        Assert.Equal(5, f1.GetProperty("landmarks").GetArrayLength());
        Assert.Equal(0.6, f1.GetProperty("quality").GetDouble(), 3);
        Assert.Equal(0.95, f1.GetProperty("score").GetDouble(), 3);
        Assert.Equal((byte)1, Convert.FromBase64String(f1.GetProperty("embedding").GetString()!)[0]);
        Assert.False(first.TryGetProperty("faces", out _));

        var (s2, second) = await EmbedAsync(token, $$"""{"upload_id":"{{id}}","box":[400,120,90,110]}""");
        Assert.Equal(HttpStatusCode.OK, s2);
        Assert.Equal((byte)2, Convert.FromBase64String(second.GetProperty("face").GetProperty("embedding").GetString()!)[0]);
        Assert.Equal(400, second.GetProperty("face").GetProperty("box")[0].GetDouble());
    }

    [Fact]
    public async Task A_box_that_overlaps_no_face_is_face_not_found_and_never_another_face()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token);
        var (s1, b1) = await EmbedAsync(token, $$"""{"upload_id":"{{id}}","box":[250,300,60,60]}""");
        AssertError(s1, b1, HttpStatusCode.NotFound, ErrorCodes.FaceNotFound);
        Assert.Equal("box", b1.GetProperty("error").GetProperty("param").GetString());

        // Overlaps a face, but with an IoU below 0.5: a box far bigger than the face.
        var (s2, b2) = await EmbedAsync(token, $$"""{"upload_id":"{{id}}","box":[0,0,300,300]}""");
        AssertError(s2, b2, HttpStatusCode.NotFound, ErrorCodes.FaceNotFound);
    }

    [Theory]
    [InlineData("""[1,2,3]""")]
    [InlineData("""[1,2,3,4,5]""")]
    [InlineData("""[1,2,0,10]""")]
    [InlineData("""[1,2,10,-5]""")]
    [InlineData("""[1,2,10,1e9]""")]
    [InlineData("""[-100,10,50,50]""")]
    [InlineData("""[600,10,100,50]""")]
    [InlineData("""[0,0,5000,5000]""")]
    [InlineData("""null""")]
    [InlineData("""["a",1,2,3]""")]
    public async Task Bad_box_values_are_invalid_requests(string box)
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token);
        var (s, b) = await EmbedAsync(token, $$"""{"upload_id":"{{id}}","box":{{box}}}""");
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest);
    }

    [Fact]
    public async Task Another_apps_upload_and_a_bad_id_are_refused()
    {
        var mine = await _host.GetTokenAsync();
        var other = await _host.GetTokenAsync("com.mindthaapp.otherapp");
        var id = await UploadAsync(other);
        var (s1, b1) = await EmbedAsync(mine, $$"""{"upload_id":"{{id}}","box":[100,100,80,100]}""");
        AssertError(s1, b1, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var (s2, b2) = await EmbedAsync(mine, """{"upload_id":"C:\\x.jpg","box":[100,100,80,100]}""");
        AssertError(s2, b2, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest);
        Assert.Empty(_faces.Paths);
    }

    [Fact]
    public async Task Without_a_face_model_the_route_answers_model_not_installed_like_analyse()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token);
        _faces.Handler = (_, _, _) => throw new ApiException(ErrorCodes.ModelNotInstalled, "No face model with that id is installed on this PC.", "model");
        var (s, b) = await EmbedAsync(token, $$"""{"upload_id":"{{id}}","box":[100,100,80,100]}""");
        AssertError(s, b, HttpStatusCode.NotFound, ErrorCodes.ModelNotInstalled);
    }

    [Fact]
    public async Task The_named_model_is_passed_on_and_a_busy_line_answers_queue_full()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        string? seenModel = null;
        var inner = _faces.Handler!;
        _faces.Handler = async (path, model, ct) =>
        {
            seenModel = model;
            Interlocked.Increment(ref started);
            await release.Task.WaitAsync(ct);
            return await inner(path, model, ct);
        };

        var body = $$"""{"upload_id":"{{id}}","box":[100,100,80,100],"model":"sface-2021dec"}""";
        var first = EmbedAsync(token, body);
        while (Volatile.Read(ref started) == 0)
        {
            await Task.Delay(10);
        }

        var waiting = new[] { EmbedAsync(token, body), EmbedAsync(token, body) };
        for (var i = 0; i < 500 && _vision.Admitted < 3; i++)
        {
            await Task.Delay(10);
        }

        var (s, b) = await EmbedAsync(token, body);
        AssertError(s, b, (HttpStatusCode)429, ErrorCodes.QueueFull);
        Assert.Equal("sface-2021dec", seenModel);

        release.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await first).Status);
        foreach (var w in waiting)
        {
            Assert.Equal(HttpStatusCode.OK, (await w).Status);
        }
    }

    [Fact]
    public async Task Without_a_token_the_route_refuses()
    {
        using var r = await _host.Http.PostAsync(Routes.FacesEmbed, TestHost.Json("{}"));
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
