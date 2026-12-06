using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Vision;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>POST /host/vision/caption and /host/vision/ocr over the real loopback server, with fake workers.</summary>
public sealed class CaptionOcrTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly byte[] Mp4 = [0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D];

    private TestHost _host = null!;
    private UploadService _uploads = null!;
    private FakeCaptionWorker _caption = null!;
    private FakeOcrWorker _ocr = null!;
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
        _caption = new FakeCaptionWorker();
        _ocr = new FakeOcrWorker();
        _vision = new VisionService(new VisionServiceOptions { Captioner = _caption, Ocr = _ocr, Uploads = _uploads, RetryAfterMs = 1500 });
        _vision.MapRoutes(_host.Runtime.Pipeline);
        _host.Runtime.VisionInfo = _vision.Capabilities;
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

    private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> PostAsync(string route, string token, string json)
    {
        var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, route, token, json));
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

    private async Task<HttpResponseMessage> CapabilitiesAsync(string token) =>
        await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.Capabilities, token));

    [Fact]
    public async Task Caption_happy_path_has_the_documented_shape_and_passes_the_hosts_own_copy_and_options()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        var (s, b, _) = await PostAsync(Routes.VisionCaption, token, $$"""{"upload_id":"{{id}}","style":"detailed","language":"de-DE","model":"fake-caption"}""");
        Assert.Equal(HttpStatusCode.OK, s);
        Assert.Equal(("fake-caption", "1"), (b.GetProperty("model").GetProperty("id").GetString(), b.GetProperty("model").GetProperty("version").GetString()));
        Assert.Contains("brown dog", b.GetProperty("text").GetString());
        var call = Assert.Single(_caption.Calls);
        Assert.Equal(new CaptionWork(Path.Combine(_uploads.Folder, id + ".png"), "detailed", "de-DE", "fake-caption"), call);

        var (s2, b2, _) = await PostAsync(Routes.VisionCaption, token, $$"""{"upload_id":"{{id}}"}""");
        Assert.Equal(HttpStatusCode.OK, s2);
        Assert.Equal("A dog on a beach.", b2.GetProperty("text").GetString());
        Assert.Equal(("short", null, null), (_caption.Calls[1].Style, _caption.Calls[1].Language, _caption.Calls[1].ModelId)); // Defaults.
    }

    [Fact]
    public async Task Ocr_happy_path_has_text_and_lines_with_boxes()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        var (s, b, _) = await PostAsync(Routes.VisionOcr, token, $$"""{"upload_id":"{{id}}","languages":["en","de"]}""");
        Assert.Equal(HttpStatusCode.OK, s);
        Assert.Equal("Invoice 42\nTotal 9.99", b.GetProperty("text").GetString());
        var lines = b.GetProperty("lines");
        Assert.Equal(2, lines.GetArrayLength());
        Assert.Equal("Total 9.99", lines[1].GetProperty("text").GetString());
        Assert.Equal([10f, 40f, 180f, 24f], lines[1].GetProperty("box").EnumerateArray().Select(x => x.GetSingle()).ToArray());
        var call = Assert.Single(_ocr.Calls);
        Assert.Equal(["en", "de"], call.Languages);
        Assert.Equal(Path.Combine(_uploads.Folder, id + ".png"), call.ImagePath);
    }

    [Fact]
    public async Task A_model_without_lines_answers_text_only()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        _ocr.Handler = (_, _) => Task.FromResult(new OcrResponse { Model = new VisionModelRef { Id = "m", Version = "2" }, Text = "just text" });
        var (s, b, _) = await PostAsync(Routes.VisionOcr, token, $$"""{"upload_id":"{{id}}"}""");
        Assert.Equal(HttpStatusCode.OK, s);
        Assert.False(b.TryGetProperty("lines", out _));
        Assert.Empty(_ocr.Calls.Single().Languages);
    }

    [Theory]
    [InlineData("""{}""", "upload_id")]
    [InlineData("""{"upload_id":""}""", "upload_id")]
    [InlineData("""{"upload_id":"C:\\Users\\x.jpg"}""", "upload_id")]
    [InlineData("""{"upload_id":"../upl_00000000000000000000000000000000"}""", "upload_id")]
    [InlineData("""{"upload_id":"upl_00000000000000000000000000000000","style":"poetic"}""", "style")]
    [InlineData("""{"upload_id":"upl_00000000000000000000000000000000","style":"SHORT"}""", "style")]
    [InlineData("""{"upload_id":"upl_00000000000000000000000000000000","language":"en US"}""", "language")]
    [InlineData("""{"upload_id":"upl_00000000000000000000000000000000","model":""}""", "model")]
    public async Task Caption_validation_names_the_bad_field(string body, string param)
    {
        var token = await _host.GetTokenAsync();
        var (s, b, _) = await PostAsync(Routes.VisionCaption, token, body);
        AssertError(s, b, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, param);
        Assert.Empty(_caption.Calls);
    }

    [Fact]
    public async Task Ocr_validation_rejects_a_huge_or_malformed_languages_list()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        var nine = string.Join(",", Enumerable.Range(0, 9).Select(_ => "\"en\""));
        var (s1, b1, _) = await PostAsync(Routes.VisionOcr, token, $$"""{"upload_id":"{{id}}","languages":[{{nine}}]}""");
        AssertError(s1, b1, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "languages");
        var huge = string.Join(",", Enumerable.Range(0, 5000).Select(_ => "\"en\""));
        var (s2, b2, _) = await PostAsync(Routes.VisionOcr, token, $$"""{"upload_id":"{{id}}","languages":[{{huge}}]}""");
        AssertError(s2, b2, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "languages");
        var (s3, b3, _) = await PostAsync(Routes.VisionOcr, token, $$"""{"upload_id":"{{id}}","languages":["en",""]}""");
        AssertError(s3, b3, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "languages[1]");
        var (s4, b4, _) = await PostAsync(Routes.VisionOcr, token, $$"""{"upload_id":"{{id}}","languages":["en","{{new string('x', 40)}}"]}""");
        AssertError(s4, b4, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "languages[1]");
        var (s5, b5, _) = await PostAsync(Routes.VisionOcr, token, """{"upload_id":"nope"}""");
        AssertError(s5, b5, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "upload_id");
        Assert.Empty(_ocr.Calls);
    }

    [Fact]
    public async Task Another_apps_upload_is_not_found_and_a_video_is_the_wrong_kind_on_both_routes()
    {
        var mine = await _host.GetTokenAsync();
        var other = await _host.GetTokenAsync("com.mindthaapp.otherapp");
        var theirs = await UploadAsync(other, "image/png", Png);
        var video = await UploadAsync(mine, "video/mp4", Mp4);
        foreach (var route in new[] { Routes.VisionCaption, Routes.VisionOcr })
        {
            var (s1, b1, _) = await PostAsync(route, mine, $$"""{"upload_id":"{{theirs}}"}""");
            AssertError(s1, b1, HttpStatusCode.NotFound, ErrorCodes.NotFound, "upload_id");
            var (s2, b2, _) = await PostAsync(route, mine, """{"upload_id":"upl_00000000000000000000000000000000"}""");
            AssertError(s2, b2, HttpStatusCode.NotFound, ErrorCodes.NotFound, "upload_id");
            var (s3, b3, _) = await PostAsync(route, mine, $$"""{"upload_id":"{{video}}"}""");
            AssertError(s3, b3, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedMedia, "upload_id");
        }

        Assert.Empty(_caption.Calls);
        Assert.Empty(_ocr.Calls);
    }

    [Fact]
    public async Task One_runs_two_wait_and_the_next_is_busy_with_a_retry_time_across_caption_and_ocr()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        _caption.Handler = async (_, ct) =>
        {
            Interlocked.Increment(ref started);
            await release.Task.WaitAsync(ct);
            return FakeCaptionWorker.Answer("ok");
        };
        _ocr.Handler = async (_, ct) =>
        {
            Interlocked.Increment(ref started);
            await release.Task.WaitAsync(ct);
            return FakeOcrWorker.Answer(("ok", [0f, 0f, 1f, 1f]));
        };

        var body = $$"""{"upload_id":"{{id}}"}""";
        var first = PostAsync(Routes.VisionCaption, token, body);
        while (Volatile.Read(ref started) == 0)
        {
            await Task.Delay(10);
        }

        var waiting = new[] { PostAsync(Routes.VisionOcr, token, body), PostAsync(Routes.VisionCaption, token, body) };
        for (var i = 0; i < 500 && _vision.Admitted < 3; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(3, _vision.Admitted);
        var (s, b, r) = await PostAsync(Routes.VisionOcr, token, body);
        AssertError(s, b, (HttpStatusCode)429, ErrorCodes.QueueFull);
        Assert.Equal(1500, b.GetProperty("error").GetProperty("retry_after_ms").GetInt32());
        Assert.Equal("2", r.Headers.GetValues("Retry-After").Single());

        release.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await first).Status);
        foreach (var w in waiting)
        {
            Assert.Equal(HttpStatusCode.OK, (await w).Status);
        }

        Assert.Equal(0, _vision.Admitted);
    }

    [Fact]
    public async Task Cancelling_a_waiting_request_frees_its_place_in_the_line()
    {
        var token = await _host.GetTokenAsync();
        var real = await UploadAsync(token, "image/png", Png);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _caption.Handler = async (_, ct) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return FakeCaptionWorker.Answer("never");
        };

        using var cts = new CancellationTokenSource();
        var run = _vision.CaptionAsync(("com.mindthaapp.voiceportal", Portal.AiHost.Core.Abstractions.ClientPrincipal.LocalDevice), new CaptionRequest { UploadId = real }, cts.Token);
        await entered.Task;
        Assert.Equal(1, _vision.Admitted);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal(0, _vision.Admitted);
    }

    [Fact]
    public async Task Worker_errors_reach_the_caller_with_their_code()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        foreach (var (code, status) in new[]
                 {
                     (ErrorCodes.DecodeFailed, HttpStatusCode.BadRequest),
                     (ErrorCodes.RequestTooLarge, HttpStatusCode.RequestEntityTooLarge),
                     (ErrorCodes.UnsupportedMedia, HttpStatusCode.BadRequest),
                     (ErrorCodes.ModelNotInstalled, HttpStatusCode.NotFound),
                     (ErrorCodes.EngineMissing, HttpStatusCode.ServiceUnavailable),
                 })
        {
            _caption.Handler = (_, _) => throw new Portal.AiHost.Core.Abstractions.ApiException(code, "x", "upload_id");
            _ocr.Handler = (_, _) => throw new Portal.AiHost.Core.Abstractions.ApiException(code, "x", "upload_id");
            foreach (var route in new[] { Routes.VisionCaption, Routes.VisionOcr })
            {
                var (s, b, _) = await PostAsync(route, token, $$"""{"upload_id":"{{id}}"}""");
                AssertError(s, b, status, code, "upload_id");
            }
        }

        Assert.Equal(0, _vision.Admitted);
    }

    [Fact]
    public async Task Hostile_caption_text_is_cleaned_and_capped()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        _caption.Handler = (_, _) => Task.FromResult(FakeCaptionWorker.Answer(
            "  A\u0000 dog\u001B[31m\r\nrunning\t\u202Efast\u200B \uD800 now " + new string('x', 9000)));
        var (s, b, _) = await PostAsync(Routes.VisionCaption, token, $$"""{"upload_id":"{{id}}"}""");
        Assert.Equal(HttpStatusCode.OK, s);
        var text = b.GetProperty("text").GetString()!;
        Assert.Equal(VisionText.MaxCaptionChars, text.Length);
        Assert.StartsWith("A dog[31m running fast � now xxx", text);
        Assert.DoesNotContain(text, ch => ch < ' ' || ch is '\u202E' or '\u200B');
    }

    [Fact]
    public async Task Hostile_or_huge_ocr_output_is_cleaned_capped_and_bad_lines_are_dropped()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        var lines = Enumerable.Range(0, 3000).Select(i => new OcrLine { Text = "line " + i + "\u0007", Box = [0f, i, 5f, 5f] }).ToList();
        lines.Add(new OcrLine { Text = "bad box", Box = [0f, float.NaN, 5f, 5f] });
        lines[1] = new OcrLine { Text = "short box", Box = [1f, 2f] };
        lines[2] = new OcrLine { Text = "\u0000\u0001", Box = [0f, 0f, 1f, 1f] };
        lines[3] = new OcrLine { Text = new string('y', 5000), Box = [0f, 0f, 1f, 1f] };
        _ocr.Handler = (_, _) => Task.FromResult(new OcrResponse
        {
            Model = new VisionModelRef { Id = "fake-ocr", Version = "1" },
            Text = "a\u0000b\nc\r\nd\u202Ee" + new string('z', 150_000),
            Lines = lines,
        });
        var (s, b, _) = await PostAsync(Routes.VisionOcr, token, $$"""{"upload_id":"{{id}}"}""");
        Assert.Equal(HttpStatusCode.OK, s);
        var text = b.GetProperty("text").GetString()!;
        Assert.Equal(VisionText.MaxOcrChars, text.Length);
        Assert.StartsWith("ab\nc\nde", text); // Line feeds stay in the text; controls and carriage returns go.
        var got = b.GetProperty("lines").EnumerateArray().ToArray();
        Assert.True(got.Length <= VisionText.MaxLines);
        Assert.DoesNotContain(got, l => l.GetProperty("text").GetString() is "short box" or "bad box");
        Assert.All(got, l => Assert.Equal(4, l.GetProperty("box").GetArrayLength()));
        Assert.Equal(VisionText.MaxLineChars, got.Single(l => l.GetProperty("text").GetString()!.StartsWith("yyy")).GetProperty("text").GetString()!.Length);
        Assert.DoesNotContain(got, l => l.GetProperty("text").GetString()!.Any(ch => ch < ' '));
    }

    [Fact]
    public async Task An_empty_caption_is_an_engine_error_and_the_models_and_capabilities_show_both_tasks()
    {
        var token = await _host.GetTokenAsync();
        var id = await UploadAsync(token, "image/png", Png);
        _caption.Handler = (_, _) => Task.FromResult(FakeCaptionWorker.Answer("\u0000 \u0001"));
        var (s, b, _) = await PostAsync(Routes.VisionCaption, token, $$"""{"upload_id":"{{id}}"}""");
        AssertError(s, b, HttpStatusCode.InternalServerError, ErrorCodes.EngineError);

        using var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.VisionModels, token));
        var list = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.EnumerateArray().ToArray();
        Assert.Contains(list, m => m.GetProperty("task").GetString() == "caption" && m.GetProperty("licence_class").GetString() == "commercial_ok");
        Assert.Contains(list, m => m.GetProperty("task").GetString() == "ocr" && m.GetProperty("licence_class").GetString() == "commercial_ok");

        using var caps = await CapabilitiesAsync(token);
        var root = JsonDocument.Parse(await caps.Content.ReadAsStringAsync()).RootElement;
        var vision = root.GetProperty("vision");
        Assert.True(vision.GetProperty("caption").GetProperty("available").GetBoolean());
        Assert.Equal("ready", vision.GetProperty("ocr").GetProperty("detail").GetString());
        Assert.Equal("fake-ocr", vision.GetProperty("ocr").GetProperty("models")[0].GetProperty("id").GetString());
        var endpoints = root.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Contains("vision.caption", endpoints);
        Assert.Contains("vision.ocr", endpoints);

        _caption.Detail = VisionDetailStates.NoModel;
        using var caps2 = await CapabilitiesAsync(token);
        var root2 = JsonDocument.Parse(await caps2.Content.ReadAsStringAsync()).RootElement;
        Assert.False(root2.GetProperty("vision").GetProperty("caption").GetProperty("available").GetBoolean());
        Assert.DoesNotContain("vision.caption", root2.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Without_a_token_the_routes_refuse()
    {
        foreach (var route in new[] { Routes.VisionCaption, Routes.VisionOcr })
        {
            using var r = await _host.Http.PostAsync(route, TestHost.Json("""{"upload_id":"upl_00000000000000000000000000000000"}"""));
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        }
    }
}

/// <summary>The default host has no caption and no OCR model: the routes answer model_not_installed and capabilities say no_model.</summary>
public sealed class CaptionOcrUnavailableTests : IAsyncLifetime
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private TestHost _host = null!;
    private UploadService _uploads = null!;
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
        _vision = new VisionService(new VisionServiceOptions { Uploads = _uploads }); // No workers: the unavailable defaults.
        _vision.MapRoutes(_host.Runtime.Pipeline);
        _host.Runtime.VisionInfo = _vision.Capabilities;
    }

    public async ValueTask DisposeAsync()
    {
        _uploads.Dispose();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task Both_routes_answer_model_not_installed_after_the_upload_checks()
    {
        var token = await _host.GetTokenAsync();
        var msg = _host.Authed(HttpMethod.Post, Routes.Uploads, token);
        msg.Content = new ByteArrayContent(Png);
        msg.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        using var up = await _host.Http.SendAsync(msg);
        var id = JsonDocument.Parse(await up.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;

        foreach (var (route, text) in new[] { (Routes.VisionCaption, "No caption model is installed on this PC."), (Routes.VisionOcr, "No OCR model is installed on this PC.") })
        {
            using var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, route, token, $$"""{"upload_id":"{{id}}"}"""));
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            var error = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("error");
            Assert.Equal(ErrorCodes.ModelNotInstalled, error.GetProperty("code").GetString());
            Assert.Equal(text, error.GetProperty("message").GetString());

            using var bad = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, route, token, """{"upload_id":"x"}"""));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode); // Validation still comes first.
        }
    }

    [Fact]
    public async Task Capabilities_report_available_false_no_model_and_the_model_list_has_no_caption_or_ocr()
    {
        var token = await _host.GetTokenAsync();
        using var caps = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.Capabilities, token));
        var root = JsonDocument.Parse(await caps.Content.ReadAsStringAsync()).RootElement;
        foreach (var part in new[] { "caption", "ocr" })
        {
            var p = root.GetProperty("vision").GetProperty(part);
            Assert.False(p.GetProperty("available").GetBoolean());
            Assert.Equal("no_model", p.GetProperty("detail").GetString());
            Assert.Equal(0, p.GetProperty("models").GetArrayLength());
        }

        var endpoints = root.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.DoesNotContain("vision.caption", endpoints);
        Assert.DoesNotContain("vision.ocr", endpoints);

        using var models = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, Routes.VisionModels, token));
        Assert.DoesNotContain(JsonDocument.Parse(await models.Content.ReadAsStringAsync()).RootElement.EnumerateArray(),
            m => m.GetProperty("task").GetString() is "caption" or "ocr");
    }
}
