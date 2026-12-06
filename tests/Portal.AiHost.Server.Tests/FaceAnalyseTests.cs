using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Vision;

namespace Portal.AiHost.Server.Tests;

/// <summary>Stand-in for the face engine: answers through a handler the test sets.</summary>
internal sealed class StubFaceAnalyser : IFaceAnalyser
{
    public string? Blocker { get; set; }
    public List<string> Paths { get; } = [];
    public Func<string, string?, CancellationToken, Task<FaceAnalyseResponse>>? Handler { get; set; }

    public IReadOnlyList<VisionModelInfo> ListModels() =>
    [
        new() { Id = "yunet-2023mar", Version = "2023mar", Task = VisionTasks.FaceDetect, LicenceClass = VisionLicenceClasses.CommercialOk, Source = "catalogue" },
        new() { Id = "sface-2021dec", Version = "2021dec", Task = VisionTasks.Face, Dim = 128, LicenceClass = VisionLicenceClasses.NonCommercial, Source = "catalogue" },
    ];

    public Task<FaceAnalyseResponse> AnalyseAsync(string imagePath, string? modelId, CancellationToken ct)
    {
        lock (Paths)
        {
            Paths.Add(imagePath);
        }

        return Handler?.Invoke(imagePath, modelId, ct) ?? Task.FromResult(One());
    }

    public static FaceAnalyseResponse One() => new()
    {
        Model = new FaceModelRef { Id = "sface-2021dec", Version = "2021dec", Dim = 128 },
        Faces =
        [
            new FaceInfo
            {
                Box = [10, 20, 30, 40],
                Score = 0.9f,
                Landmarks = [[1, 2], [3, 4], [5, 6], [7, 8], [9, 10]],
                Quality = 0.5f,
                Embedding = Convert.ToBase64String(new byte[512]),
            },
        ],
        Width = 640,
        Height = 480,
    };
}

/// <summary>POST /host/faces/analyse and GET /host/vision/models over the real loopback server, with a stub engine.</summary>
public sealed class FaceAnalyseTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly byte[] Mp4 = [0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D];

    private TestHost _host = null!;
    private UploadService _uploads = null!;
    private StubFaceAnalyser _faces = null!;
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
        _faces = new StubFaceAnalyser();
        _vision = new VisionService(new VisionServiceOptions { Faces = _faces, Uploads = _uploads, RetryAfterMs = 1500 });
        _vision.MapRoutes(_host.Runtime.Pipeline);
        _host.Runtime.FacesAvailable = () => _vision.FacesAvailable;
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

    private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> AnalyseAsync(string token, string json)
    {
        var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.FacesAnalyse, token, json));
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone(), r);
    }

    private static void AssertError(HttpStatusCode status, JsonElement body, HttpStatusCode expected, string code)
    {
        Assert.Equal(expected, status);
        Assert.Equal(code, body.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_picture_upload_is_analysed_and_the_answer_has_the_documented_shape()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        var (status, body, _) = await AnalyseAsync(token, $$"""{"upload_id":"{{id}}"}""");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("sface-2021dec", body.GetProperty("model").GetProperty("id").GetString());
        Assert.Equal(128, body.GetProperty("model").GetProperty("dim").GetInt32());
        Assert.Equal(640, body.GetProperty("width").GetInt32());
        var face = body.GetProperty("faces")[0];
        Assert.Equal(4, face.GetProperty("box").GetArrayLength());
        Assert.Equal(5, face.GetProperty("landmarks").GetArrayLength());
        Assert.Equal(2, face.GetProperty("landmarks")[0].GetArrayLength());
        Assert.Equal(512, Convert.FromBase64String(face.GetProperty("embedding").GetString()!).Length);
        Assert.True(face.TryGetProperty("quality", out _));
        Assert.Equal(Path.Combine(_uploads.Folder, id + ".png"), Assert.Single(_faces.Paths)); // The host's own copy, never a caller path.
    }

    [Fact]
    public async Task Unknown_or_another_apps_upload_is_not_found_and_a_bad_id_is_invalid()
    {
        var mine = await _host.GetTokenAsync();
        var other = await _host.GetTokenAsync("com.mindthaapp.otherapp");
        var id = await UploadAsync(other, "image/png", Png);

        var (s1, b1, _) = await AnalyseAsync(mine, $$"""{"upload_id":"{{id}}"}""");
        AssertError(s1, b1, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var (s2, b2, _) = await AnalyseAsync(mine, """{"upload_id":"upl_00000000000000000000000000000000"}""");
        AssertError(s2, b2, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var (s3, b3, _) = await AnalyseAsync(mine, """{"upload_id":"C:\\Users\\x.jpg"}""");
        AssertError(s3, b3, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest);
        var (s4, b4, _) = await AnalyseAsync(mine, "{}");
        AssertError(s4, b4, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest);
        Assert.Empty(_faces.Paths);
    }

    [Fact]
    public async Task A_video_upload_is_the_wrong_kind()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "video/mp4", Mp4);
        var (s, b, _) = await AnalyseAsync(token, $$"""{"upload_id":"{{id}}"}""");
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedMedia);
    }

    [Theory]
    [InlineData(ErrorCodes.DecodeFailed, HttpStatusCode.BadRequest)]
    [InlineData(ErrorCodes.RequestTooLarge, HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(ErrorCodes.ModelNotInstalled, HttpStatusCode.NotFound)]
    [InlineData(ErrorCodes.EngineMissing, HttpStatusCode.ServiceUnavailable)]
    public async Task Engine_errors_reach_the_caller_with_their_code(string code, HttpStatusCode status)
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        _faces.Handler = (_, _, _) => throw new ApiException(code, "x");
        var (s, b, _) = await AnalyseAsync(token, $$"""{"upload_id":"{{id}}"}""");
        AssertError(s, b, status, code);
    }

    [Fact]
    public async Task One_runs_two_wait_and_the_next_is_told_to_retry()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        _faces.Handler = async (_, _, ct) =>
        {
            Interlocked.Increment(ref started);
            await release.Task.WaitAsync(ct);
            return StubFaceAnalyser.One();
        };

        var body = $$"""{"upload_id":"{{id}}"}""";
        var first = AnalyseAsync(token, body);
        while (Volatile.Read(ref started) == 0)
        {
            await Task.Delay(10);
        }

        var waiting = new[] { AnalyseAsync(token, body), AnalyseAsync(token, body) };
        for (var i = 0; i < 500 && _vision.Admitted < 3; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(3, _vision.Admitted); // One running, two waiting.
        var (s, b, r) = await AnalyseAsync(token, body);
        AssertError(s, b, (HttpStatusCode)429, ErrorCodes.QueueFull);
        Assert.Equal(1500, b.GetProperty("error").GetProperty("retry_after_ms").GetInt32());
        Assert.Equal("2", r.Headers.GetValues("Retry-After").Single());
        Assert.Equal(1, Volatile.Read(ref started)); // Only one at a time.

        release.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await first).Status);
        foreach (var w in waiting)
        {
            Assert.Equal(HttpStatusCode.OK, (await w).Status);
        }

        Assert.Equal(3, Volatile.Read(ref started));
    }

    [Fact]
    public async Task The_model_list_and_capabilities_show_face_analysis()
    {
        var token = await _host.GetTokenAsync();
        using var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.VisionModels, token));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var list = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(JsonValueKind.Array, list.ValueKind);
        var sface = list.EnumerateArray().Single(m => m.GetProperty("id").GetString() == "sface-2021dec");
        Assert.Equal("non_commercial", sface.GetProperty("licence_class").GetString());
        Assert.Equal("catalogue", sface.GetProperty("source").GetString());
        Assert.Equal(128, sface.GetProperty("dim").GetInt32());

        using var caps = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.Capabilities, token));
        var endpoints = JsonDocument.Parse(await caps.Content.ReadAsStringAsync()).RootElement.GetProperty("endpoints");
        Assert.Contains(endpoints.EnumerateArray(), e => e.GetString() == EndpointNames.FacesAnalyse);
        _faces.Blocker = ErrorCodes.ModelNotInstalled;
        using var caps2 = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.Capabilities, token));
        var endpoints2 = JsonDocument.Parse(await caps2.Content.ReadAsStringAsync()).RootElement.GetProperty("endpoints");
        Assert.DoesNotContain(endpoints2.EnumerateArray(), e => e.GetString() == EndpointNames.FacesAnalyse);
    }

    [Fact]
    public async Task Without_a_token_the_routes_refuse()
    {
        using var r = await _host.Http.PostAsync(Routes.FacesAnalyse, TestHost.Json("{}"));
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
