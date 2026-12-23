using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Music;
using Portal.AiHost.FakeEngine;
using Portal.AiHost.Server.Tests.MusicContract;

namespace Portal.AiHost.Server.Tests;

/// <summary>The music and stems routes over the real loopback server, with the fake worker (no model, headless).</summary>
public sealed class MusicJobTests : IAsyncLifetime
{
    private const string App = "com.mindthaapp.voiceportal";
    private static readonly (string, string) Owner = (App, ClientPrincipal.LocalDevice);

    private TestHost _host = null!;
    private UploadService _uploads = null!;
    private FakeMusicWorker _worker = null!;
    private MusicService _music = null!;
    private MusicOutputFolder _output = null!;
    private string _token = null!;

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
        _worker = new FakeMusicWorker();
        _output = new MusicOutputFolder(_host.RootPath);
        _music = NewService();
        _music.MapRoutes(_host.Runtime.Pipeline);
        _host.Runtime.MusicInfo = _music.Availability;
        _token = await _host.GetTokenAsync(App);
    }

    private MusicService NewService(IMusicWorker? worker = null, bool packaged = false, Func<string, long?>? free = null,
        Func<int, CancellationToken, Task>? afterSave = null, Func<CancellationToken, Task>? afterSourceChunk = null,
        Action? beforeJobStarts = null, Action<string>? log = null, Func<long?>? freeMemory = null, Func<string, bool>? paused = null,
        IMediaTools? media = null) => new(new MusicServiceOptions
        {
            Scheduler = _host.Scheduler,
            Output = _output,
            Worker = worker ?? _worker,
            IsPackaged = packaged,
            Uploads = _uploads,
            Media = media,
            FreeSpace = free ?? (_ => 1L << 40),
            AfterSaveStep = afterSave,
            AfterSourceChunk = afterSourceChunk,
            BeforeJobStarts = beforeJobStarts,
            Log = log,
            FreeMemoryBytes = freeMemory,
            IsAppPaused = paused,
        });

    public async ValueTask DisposeAsync()
    {
        _worker.Release.TrySetResult();
        await _music.DisposeAsync();
        _uploads.Dispose();
        await _host.DisposeAsync();
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseHeaders Headers)> SendAsync(HttpMethod method, string path,
        string? json = null, string? token = null)
    {
        using var r = await _host.Http.SendAsync(_host.Authed(method, path, token ?? _token, json));
        var text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone(), r.Headers);
    }

    private async Task<string> UploadAsync(byte[] bytes, string type = "audio/wav", string? token = null)
    {
        var msg = _host.Authed(HttpMethod.Post, Routes.Uploads, token ?? _token);
        msg.Content = new ByteArrayContent(bytes);
        msg.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
        using var r = await _host.Http.SendAsync(msg);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.Created, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task A_flac_job_is_encoded_by_ffmpeg_gets_its_type_and_peaks_and_the_rate_is_learned()
    {
        var media = new FakeMediaTools();
        var rates = new MusicRateStore(_host.RootPath);
        await using var service = new MusicService(new MusicServiceOptions
        {
            Scheduler = _host.Scheduler, Output = _output, Worker = _worker, Uploads = _uploads, FreeSpace = _ => 1L << 40,
            Media = media, Formats = ["wav", "flac"], Rates = rates,
        });
        var owner = (App, ClientPrincipal.LocalDevice);
        var created = await service.CreateMusicAsync(owner, new MusicJobRequest { Prompt = "calm", DurationS = 6, Format = "flac", Seed = 1 }, default);
        MusicJob job;
        var until = DateTime.UtcNow.AddSeconds(20);
        while ((job = service.Get(false, owner, created.Id)).State is "queued" or "running")
        {
            Assert.True(DateTime.UtcNow < until, "Timed out");
            await Task.Delay(30);
        }

        Assert.Equal("succeeded", job.State);
        var o = Assert.Single(job.Result!.Outputs);
        Assert.Equal("audio/flac", o.ContentType);
        Assert.EndsWith(".flac", o.Path, StringComparison.Ordinal);
        Assert.Equal(["flac"], media.AudioEncoded);
        Assert.InRange(o.DurationS, 5.9, 6.1);
        Assert.Equal(MusicAudio.PeakCount, o.Peaks!.Count);
        Assert.All(o.Peaks, p => Assert.InRange(p, 0f, 1f));
        Assert.Contains(o.Peaks, p => p > 0.1f);
        Assert.Null(rates.Median("ace-step-v1")); // one sample is not enough yet
        var again = await service.CreateMusicAsync(owner, new MusicJobRequest { Prompt = "calm", DurationS = 6, Format = "wav" }, default);
        while (service.Get(false, owner, again.Id).State is "queued" or "running")
        {
            await Task.Delay(30);
        }

        Assert.All(service.Get(false, owner, again.Id).Result!.Outputs, x => Assert.Equal("audio/wav", x.ContentType));
        // A flac job without ffmpeg is refused before anything runs.
        await using var bare = new MusicService(new MusicServiceOptions { Scheduler = _host.Scheduler, Output = _output, Worker = _worker, Formats = ["wav"] });
        await Assert.ThrowsAsync<ApiException>(() => bare.CreateMusicAsync(owner, new MusicJobRequest { Prompt = "x", DurationS = 6, Format = "flac" }, default));
    }

    private async Task<string> CreateAsync(string root, string json)
    {
        var (status, body, headers) = await SendAsync(HttpMethod.Post, root, json);
        Assert.True(status == HttpStatusCode.Accepted, body.ToString());
        var id = body.GetProperty("id").GetString()!;
        Assert.Equal(root + "/" + id, headers.Location?.OriginalString);
        return id;
    }

    private async Task<JsonElement> WaitAsync(string root, string id, string state)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (true)
        {
            var (_, job, _) = await SendAsync(HttpMethod.Get, root + "/" + id);
            if (job.GetProperty("state").GetString() == state)
            {
                return job;
            }

            Assert.True(DateTime.UtcNow < until, "Timed out waiting for " + state + ": " + job);
            await Task.Delay(30);
        }
    }

    private static void AssertError((HttpStatusCode Status, JsonElement Body, HttpResponseHeaders _) r, HttpStatusCode status, string code, string? param = null)
    {
        Assert.True(r.Status == status, r.Body.ToString());
        var e = r.Body.GetProperty("error");
        Assert.Equal(code, e.GetProperty("code").GetString());
        if (param is not null)
        {
            Assert.Equal(param, e.GetProperty("param").GetString());
        }
    }

    private string[] ResultFiles() =>
        [.. new[] { _output.MusicFolder, _output.StemsFolder }.Where(Directory.Exists).SelectMany(Directory.EnumerateFiles)];

    private string[] WorkFolders() => Directory.Exists(_output.WorkRoot) ? [.. Directory.EnumerateDirectories(_output.WorkRoot)] : [];

    // ---- capabilities and models -------------------------------------------------------------------

    [Fact]
    public async Task Capabilities_report_both_kinds_with_models_inside_and_list_the_endpoints()
    {
        var (_, caps, _) = await SendAsync(HttpMethod.Get, Routes.Capabilities);
        var gen = caps.GetProperty("generation");
        var music = ContractJson.Parse<HostCapability>(gen.GetProperty("music"));
        var stems = ContractJson.Parse<HostCapability>(gen.GetProperty("stems"));
        Assert.True(music.Available);
        Assert.Equal("ready", music.Detail);
        Assert.Equal(["wav"], music.Formats!);
        Assert.Equal(240, music.MaxDurationS);
        var ace = Assert.Single(music.Models!);
        Assert.Equal(("ace-step-v1", "music", "non_commercial"), (ace.Id, ace.Kind, ace.LicenceClass));
        Assert.True(ace.Supports!["lyrics"]);
        Assert.True(stems.Available);
        Assert.Equal(1200, stems.MaxDurationS);
        Assert.Equal(["htdemucs", "htdemucs_6s"], stems.Models!.Select(m => m.Id));
        var endpoints = caps.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains(EndpointNames.MusicJobs, endpoints);
        Assert.Contains(EndpointNames.StemsJobs, endpoints);

        var (status, models, _) = await SendAsync(HttpMethod.Get, Routes.MusicModels);
        Assert.Equal(HttpStatusCode.OK, status);
        var list = models.EnumerateArray().ToList();
        Assert.Equal(3, list.Count);
        Assert.Equal(("ace-step-v1", "catalogue", true), (list[0].GetProperty("id").GetString(), list[0].GetProperty("source").GetString(), list[0].GetProperty("default").GetBoolean()));
        Assert.Equal(("htdemucs", "custom", true), (list[1].GetProperty("id").GetString(), list[1].GetProperty("source").GetString(), list[1].GetProperty("default").GetBoolean()));
        Assert.False(list[2].GetProperty("default").GetBoolean());
    }

    [Fact]
    public void Without_a_worker_a_personal_Host_reports_no_engine()
    {
        var bare = new MusicService(new MusicServiceOptions { Scheduler = _host.Scheduler, Output = _output });
        var a = bare.Availability();
        Assert.Equal((false, "no_engine"), (a.Music.Available, a.Music.Detail));
        Assert.Equal((false, "no_engine"), (a.Stems.Available, a.Stems.Detail));
        Assert.Empty(a.Music.Formats);
    }

    [Fact]
    public async Task A_packaged_Host_ignores_the_addon_and_custom_models_even_with_both_variables_set()
    {
        // Store gate test 6: the packaged flag forced, PORTAL_MUSIC_ADDON and PORTAL_CUSTOM_MODELS pointing at real folders.
        var addonDir = Directory.CreateDirectory(Path.Combine(_host.RootPath, "addon")).FullName;
        var customDir = Directory.CreateDirectory(Path.Combine(_host.RootPath, "custom")).FullName;
        string? Env(string name) => name switch
        {
            MusicAddon.AddonVariable => addonDir,
            MusicAddon.CustomModelsVariable => customDir,
            _ => null,
        };
        var created = 0;
        IMusicWorker? Create(string folder, string? custom)
        {
            created++;
            return _worker;
        }

        Assert.Null(MusicAddon.Resolve(isPackaged: true, Env, Create));
        Assert.Equal(0, created);
        Assert.Null(MusicAddon.CustomModelsFolder(isPackaged: true, Env));
        Assert.Same(_worker, MusicAddon.Resolve(isPackaged: false, Env, Create));
        Assert.Equal(customDir, MusicAddon.CustomModelsFolder(isPackaged: false, Env));

        // Even when an add-on worker is handed to a packaged Host, it is not used.
        await using var packaged = NewService(_worker, packaged: true);
        var a = packaged.Availability();
        Assert.Equal((false, "no_model"), (a.Music.Available, a.Music.Detail));
        Assert.Equal((false, "no_model"), (a.Stems.Available, a.Stems.Detail));
        Assert.Empty(a.Music.Models);
        Assert.Empty(packaged.ListModels());
        var ex = await Assert.ThrowsAsync<ApiException>(() => packaged.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "x" }, default));
        Assert.Equal(ErrorCodes.ModelNotInstalled, ex.Code);

        // A native engine with a cleared catalogue model is offered; its non-commercial and custom models are not.
        var native = new FakeMusicWorker { IsAddon = false };
        native.Models.Add(FakeMusicWorker.AceStep with { Id = "cleared-music", LicenceClass = MusicLicenceClasses.CommercialOk });
        await using var store = NewService(native, packaged: true);
        var b = store.Availability();
        Assert.True(b.Music.Available);
        Assert.Equal("cleared-music", Assert.Single(b.Music.Models).Id);
        Assert.Equal("no_model", b.Stems.Detail);
    }

    // ---- jobs --------------------------------------------------------------------------------------

    [Fact]
    public async Task A_generate_job_runs_to_two_outputs_that_match_the_client_contract()
    {
        var id = await CreateAsync(Routes.MusicJobs, """{ "kind": "generate", "prompt": "calm piano", "duration_s": 6, "count": 2, "seed": 7, "key": "F# minor", "bpm": 90 }""");
        Assert.StartsWith("mus_", id, StringComparison.Ordinal);
        var done = await WaitAsync(Routes.MusicJobs, id, "succeeded");
        var job = ContractJson.Parse<HostJob>(done);
        Assert.Equal(("generation.music", "ace-step-v1", 1.0), (job.Object, job.Model, job.Progress));
        Assert.Null(job.Error);
        Assert.Equal(7, done.GetProperty("seed").GetInt64());
        var outputs = job.Result!.Outputs;
        Assert.Equal(["mix", "variation_2"], outputs.Select(o => o.Role));
        for (var i = 0; i < outputs.Count; i++)
        {
            var o = outputs[i];
            Assert.Equal($"out_{i + 1}", o.Id);
            Assert.Equal($"{Routes.MusicJobs}/{id}/result/out_{i + 1}", o.Url);
            Assert.Equal("audio/wav", o.ContentType);
            Assert.InRange(o.DurationS, 5.9, 6.1);
            Assert.True(File.Exists(o.Path));
            Assert.Equal(new FileInfo(o.Path!).Length, o.Bytes);
            Assert.True(MusicOutputFolder.IsResultName(Path.GetFileName(o.Path!)), o.Path);
            Assert.Equal(_output.MusicFolder, Path.GetDirectoryName(o.Path));
            Assert.Equal(24, MusicAudio.ReadWavInfo(o.Path!)!.Value.BitsPerSample);
        }

        using (var r = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, outputs[1].Url!, _token)))
        {
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Equal("audio/wav", r.Content.Headers.ContentType!.MediaType);
            var bytes = await r.Content.ReadAsByteArrayAsync();
            Assert.Equal(await File.ReadAllBytesAsync(outputs[1].Path!), bytes);
        }

        using (var first = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, $"{Routes.MusicJobs}/{id}/result", _token)))
        {
            Assert.Equal(await File.ReadAllBytesAsync(outputs[0].Path!), await first.Content.ReadAsByteArrayAsync());
        }

        AssertError(await SendAsync(HttpMethod.Get, $"{Routes.MusicJobs}/{id}/result/out_3"), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var request = Assert.Single(_worker.Requests);
        Assert.Equal(("generate", 2, 7L, "F# minor"), (request.Op, request.Count, request.Seed, request.Key));
        Assert.Empty(WorkFolders());

        // A finished job is returned unchanged by DELETE; the list shows it.
        var (status, again, _) = await SendAsync(HttpMethod.Delete, $"{Routes.MusicJobs}/{id}");
        Assert.Equal((HttpStatusCode.OK, "succeeded"), (status, again.GetProperty("state").GetString()));
        var (_, list, _) = await SendAsync(HttpMethod.Get, Routes.MusicJobs);
        Assert.Equal("list", list.GetProperty("object").GetString());
        Assert.Equal(id, Assert.Single(list.GetProperty("data").EnumerateArray()).GetProperty("id").GetString());
    }

    [Fact]
    public async Task Extend_and_stems_work_on_a_copy_of_the_upload_and_never_change_it()
    {
        var wav = FakeMusicWorker.Wav(3);
        var upload = await UploadAsync(wav);
        var (_, info, _) = await SendAsync(HttpMethod.Get, Routes.Uploads + "/" + upload);
        Assert.Equal(3, info.GetProperty("duration_s").GetDouble(), 2);
        var uploadFile = Directory.EnumerateFiles(Path.Combine(_host.RootPath, "uploads"), "upl_*.wav").Single();
        var before = SHA256.HashData(await File.ReadAllBytesAsync(uploadFile));

        var ext = await CreateAsync(Routes.MusicJobs, $$"""{ "kind": "extend", "source": { "upload": "{{upload}}" }, "extend_s": 5 }""");
        var extended = ContractJson.Parse<HostJob>(await WaitAsync(Routes.MusicJobs, ext, "succeeded"));
        Assert.InRange(Assert.Single(extended.Result!.Outputs).DurationS, 7.9, 8.1);
        Assert.NotEqual(uploadFile, _worker.Requests[0].SourcePath);
        Assert.StartsWith(_output.WorkRoot, _worker.Requests[0].SourcePath!, StringComparison.OrdinalIgnoreCase);

        var stm = await CreateAsync(Routes.StemsJobs, $$"""{ "source": { "upload": "{{upload}}" }, "stems": ["drums", "vocals"] }""");
        Assert.StartsWith("stm_", stm, StringComparison.Ordinal);
        var stemsJob = await WaitAsync(Routes.StemsJobs, stm, "succeeded");
        var stems = ContractJson.Parse<HostJob>(stemsJob);
        Assert.Equal("generation.stems", stems.Object);
        Assert.False(stemsJob.TryGetProperty("seed", out _));
        Assert.Equal(["drums", "vocals"], stems.Result!.Outputs.Select(o => o.Role));
        Assert.Equal($"{Routes.StemsJobs}/{stm}/result/out_2", stems.Result.Outputs[1].Url);
        Assert.Equal(_output.StemsFolder, Path.GetDirectoryName(stems.Result.Outputs[0].Path));
        Assert.Equal("separate", _worker.Requests[1].Op);

        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(uploadFile)));
        Assert.Empty(WorkFolders());
    }

    [Fact]
    public async Task Every_validation_rule_answers_its_code_and_param()
    {
        var audio = await UploadAsync(FakeMusicWorker.Wav(2));
        var picture = await UploadAsync([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4], "image/png");
        var cases = new (string Root, string Json, HttpStatusCode Status, string Code, string? Param)[]
        {
            (Routes.MusicJobs, """{ "kind": "remix", "prompt": "x" }""", HttpStatusCode.BadRequest, "invalid_request", "kind"),
            (Routes.MusicJobs, """{ "prompt": "" }""", HttpStatusCode.BadRequest, "invalid_request", "prompt"),
            (Routes.MusicJobs, """{ "prompt": "x", "duration_s": 4.9 }""", HttpStatusCode.BadRequest, "invalid_request", "duration_s"),
            (Routes.MusicJobs, """{ "prompt": "x", "duration_s": 241 }""", HttpStatusCode.BadRequest, "invalid_request", "duration_s"),
            (Routes.MusicJobs, """{ "prompt": "x", "bpm": 39 }""", HttpStatusCode.BadRequest, "invalid_request", "bpm"),
            (Routes.MusicJobs, """{ "prompt": "x", "count": 5 }""", HttpStatusCode.BadRequest, "invalid_request", "count"),
            (Routes.MusicJobs, """{ "prompt": "x", "key": "H major" }""", HttpStatusCode.BadRequest, "invalid_request", "key"),
            (Routes.MusicJobs, """{ "kind": "extend" }""", HttpStatusCode.BadRequest, "invalid_request", "source"),
            (Routes.MusicJobs, """{ "prompt": "x", "extend_s": 10 }""", HttpStatusCode.BadRequest, "unsupported_parameter", "extend_s"),
            (Routes.MusicJobs, """{ "prompt": "x", "bars": 4 }""", HttpStatusCode.BadRequest, "unsupported_parameter", "bars"),
            (Routes.MusicJobs, """{ "kind": "loop", "bars": 33, "bpm": 100 }""", HttpStatusCode.BadRequest, "invalid_request", "bars"),
            (Routes.MusicJobs, """{ "kind": "loop", "bars": 4 }""", HttpStatusCode.BadRequest, "invalid_request", "bpm"),
            (Routes.MusicJobs, """{ "prompt": "x", "lyrics": "la la" }""", HttpStatusCode.BadRequest, "unsupported_parameter", "lyrics"),
            (Routes.MusicJobs, """{ "prompt": "x", "format": "mp3" }""", HttpStatusCode.BadRequest, "unsupported_parameter", "format"),
            (Routes.MusicJobs, """{ "prompt": "x", "format": "ogg" }""", HttpStatusCode.BadRequest, "invalid_request", "format"),
            (Routes.MusicJobs, """{ "prompt": "x", "model": "not-here" }""", HttpStatusCode.NotFound, "model_not_installed", "model"),
            (Routes.MusicJobs, """{ "prompt": "x", "model": "htdemucs" }""", HttpStatusCode.BadRequest, "unsupported_parameter", "model"),
            (Routes.MusicJobs, $$"""{ "kind": "extend", "source": { "upload": "{{picture}}" } }""", HttpStatusCode.BadRequest, "unsupported_media", "source"),
            (Routes.MusicJobs, """{ "kind": "extend", "source": { "upload": "upl_00000000000000000000000000000000" } }""", HttpStatusCode.NotFound, "not_found", "source"),
            (Routes.MusicJobs, $$"""{ "prompt": "x", "source": { "upload": "{{audio}}" } }""", HttpStatusCode.BadRequest, "unsupported_parameter", "source"),
            (Routes.StemsJobs, """{ }""", HttpStatusCode.BadRequest, "invalid_request", "source"),
            (Routes.StemsJobs, $$"""{ "source": { "upload": "{{audio}}" }, "stems": ["vocals", "kazoo"] }""", HttpStatusCode.BadRequest, "invalid_request", "stems"),
            (Routes.StemsJobs, $$"""{ "source": { "upload": "{{audio}}" }, "stems": ["piano"], "model": "htdemucs" }""", HttpStatusCode.BadRequest, "unsupported_parameter", "stems"),
            (Routes.StemsJobs, $$"""{ "source": { "upload": "{{audio}}" }, "format": "mp3" }""", HttpStatusCode.BadRequest, "unsupported_parameter", "format"),
        };
        foreach (var (root, json, status, code, param) in cases)
        {
            var r = await SendAsync(HttpMethod.Post, root, json);
            Assert.True(r.Status == status && r.Body.GetProperty("error").GetProperty("code").GetString() == code &&
                (param is null || r.Body.GetProperty("error").GetProperty("param").GetString() == param), json + " -> " + r.Body);
        }

        var missing = await SendAsync(HttpMethod.Post, Routes.MusicJobs, """{ "prompt": "x", "model": "not-here" }""");
        Assert.Equal("music", missing.Body.GetProperty("error").GetProperty("details").GetProperty("kind").GetString());

        // A 6-stem model is picked by default when piano is asked for; the estimate makes the same checks and queues nothing.
        var six = await CreateAsync(Routes.StemsJobs, $$"""{ "source": { "upload": "{{audio}}" }, "stems": ["piano", "vocals"] }""");
        Assert.Equal("htdemucs_6s", (await WaitAsync(Routes.StemsJobs, six, "succeeded")).GetProperty("model").GetString());
        var (estStatus, est, _) = await SendAsync(HttpMethod.Post, Routes.MusicEstimate, """{ "prompt": "x", "duration_s": 30, "count": 2 }""");
        Assert.Equal(HttpStatusCode.OK, estStatus);
        Assert.Equal(("generation.music.estimate", "ace-step-v1", "hardware"), (est.GetProperty("object").GetString(), est.GetProperty("model").GetString(), est.GetProperty("estimate_source").GetString()));
        Assert.Equal(30 * MusicService.OutputBytesPerSecond * 2, est.GetProperty("output_bytes").GetInt64());
        AssertError(await SendAsync(HttpMethod.Post, Routes.MusicEstimate, """{ "prompt": "x", "bpm": 300 }"""), HttpStatusCode.BadRequest, "invalid_request", "bpm");
        Assert.Single(_worker.Requests);
    }

    [Fact]
    public async Task A_source_over_the_limit_is_audio_too_long_with_the_limits_in_details()
    {
        var longFile = await UploadAsync(FakeMusicWorker.Wav(600.1));
        var r = await SendAsync(HttpMethod.Post, Routes.MusicJobs, $$"""{ "kind": "extend", "source": { "upload": "{{longFile}}" } }""");
        AssertError(r, HttpStatusCode.BadRequest, ErrorCodes.AudioTooLong, "source");
        var details = r.Body.GetProperty("error").GetProperty("details");
        Assert.Equal(600, details.GetProperty("max_s").GetDouble());
        Assert.Equal(600.1, details.GetProperty("source_s").GetDouble(), 2);

        // The same file is fine for stems (up to 1200 s); 1200.1 s is not.
        var ok = await CreateAsync(Routes.StemsJobs, $$"""{ "source": { "upload": "{{longFile}}" }, "stems": ["vocals"] }""");
        await WaitAsync(Routes.StemsJobs, ok, "succeeded");
        var tooLong = await UploadAsync(FakeMusicWorker.Wav(1200.1));
        AssertError(await SendAsync(HttpMethod.Post, Routes.StemsJobs, $$"""{ "source": { "upload": "{{tooLong}}" } }"""),
            HttpStatusCode.BadRequest, ErrorCodes.AudioTooLong, "source");
    }

    [Fact]
    public async Task Jobs_belong_to_the_app_that_made_them()
    {
        var id = await CreateAsync(Routes.MusicJobs, """{ "prompt": "mine", "duration_s": 5 }""");
        await WaitAsync(Routes.MusicJobs, id, "succeeded");
        var other = await _host.GetTokenAsync("com.mindthaapp.other");
        foreach (var path in new[] { $"{Routes.MusicJobs}/{id}", $"{Routes.MusicJobs}/{id}/result", $"{Routes.MusicJobs}/{id}/result/out_1", $"{Routes.StemsJobs}/{id}" })
        {
            AssertError(await SendAsync(HttpMethod.Get, path, token: other), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }

        AssertError(await SendAsync(HttpMethod.Delete, $"{Routes.MusicJobs}/{id}", token: other), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var (_, list, _) = await SendAsync(HttpMethod.Get, Routes.MusicJobs, token: other);
        Assert.Empty(list.GetProperty("data").EnumerateArray());
        using var anonymous = await _host.Http.GetAsync(Routes.MusicJobs);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Progress_never_goes_back_even_when_the_worker_reports_backwards_with_four_outputs()
    {
        var seen = new List<(string? Stage, double Progress)>();
        string? id = null;
        _worker.BackwardFractions = true;
        _worker.AfterReport = () =>
        {
            if (id is not null)
            {
                var j = _music.Get(false, Owner, id);
                lock (seen)
                {
                    seen.Add((j.Stage, j.Progress));
                }
            }
        };
        _worker.HoldAt = MusicStages.Loading;
        id = await CreateAsync(Routes.MusicJobs, """{ "prompt": "four", "duration_s": 5, "count": 4 }""");
        await _worker.Reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
        _worker.Release.TrySetResult();
        var done = await WaitAsync(Routes.MusicJobs, id, "succeeded");
        Assert.Equal(4, done.GetProperty("result").GetProperty("outputs").GetArrayLength());
        Assert.True(seen.Count > 10);
        for (var i = 1; i < seen.Count; i++)
        {
            Assert.True(seen[i].Progress >= seen[i - 1].Progress, $"{seen[i - 1]} -> {seen[i]}");
        }

        Assert.DoesNotContain(seen, s => s.Stage == MusicStages.Separating);
        Assert.Contains(seen, s => s.Stage == MusicStages.Generating);
        Assert.InRange(seen[^1].Progress, 0.15, 0.85);
    }

    [Fact]
    public async Task Cancelling_while_queued_loading_or_generating_leaves_no_file()
    {
        foreach (var stage in new[] { MusicStages.Loading, MusicStages.Generating })
        {
            _worker.ResetHold();
            _worker.HoldAt = stage;
            var running = await CreateAsync(Routes.MusicJobs, """{ "prompt": "held", "duration_s": 5 }""");
            await _worker.Reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
            var queued = await CreateAsync(Routes.MusicJobs, """{ "prompt": "waits", "duration_s": 5 }""");
            var (_, q, _) = await SendAsync(HttpMethod.Get, $"{Routes.MusicJobs}/{queued}");
            Assert.Equal("queued", q.GetProperty("state").GetString());
            Assert.True(q.GetProperty("queue_position").GetInt32() >= 1);

            var (_, c1, _) = await SendAsync(HttpMethod.Delete, $"{Routes.MusicJobs}/{queued}");
            Assert.Equal("cancelled", c1.GetProperty("state").GetString());
            var (_, r, _) = await SendAsync(HttpMethod.Get, $"{Routes.MusicJobs}/{running}");
            Assert.Equal(("running", stage), (r.GetProperty("state").GetString(), r.GetProperty("stage").GetString()));
            var (_, c2, _) = await SendAsync(HttpMethod.Delete, $"{Routes.MusicJobs}/{running}");
            Assert.Equal("cancelled", c2.GetProperty("state").GetString());
            Assert.False(c2.TryGetProperty("result", out _));
            Assert.False(c2.TryGetProperty("error", out _));
            AssertError(await SendAsync(HttpMethod.Get, $"{Routes.MusicJobs}/{running}/result"), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }

        Assert.Empty(ResultFiles());
        Assert.Empty(WorkFolders());
    }

    [Fact]
    public async Task Cancelling_while_saving_removes_the_files_already_moved()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var music = NewService(afterSave: async (i, ct) =>
        {
            reached.TrySetResult();
            await gate.Task.WaitAsync(ct);
        });
        var job = await music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "save", DurationS = 5, Count = 3 }, default);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Single(ResultFiles()); // The first of three is in place.
        Assert.Equal(MusicStages.Saving, music.Get(false, Owner, job.Id).Stage);
        var cancelled = await music.CancelAsync(false, Owner, job.Id);
        Assert.Equal("cancelled", cancelled.State);
        Assert.Null(cancelled.Result);
        Assert.Empty(ResultFiles());
        Assert.Empty(WorkFolders());
    }

    [Fact]
    public async Task Worker_failures_and_bad_output_names_fail_the_job_without_files()
    {
        _worker.FailWith = ErrorCodes.EngineRestarting;
        var a = await CreateAsync(Routes.MusicJobs, """{ "prompt": "x", "duration_s": 5 }""");
        var failed = ContractJson.Parse<HostJob>(await WaitAsync(Routes.MusicJobs, a, "failed"));
        Assert.Equal(ErrorCodes.EngineRestarting, failed.Error!.Code);
        Assert.Null(failed.Result);

        _worker.FailWith = null;
        _worker.BadOutputName = true;
        var b = await CreateAsync(Routes.MusicJobs, """{ "prompt": "x", "duration_s": 5 }""");
        Assert.Equal(ErrorCodes.EngineError, ContractJson.Parse<HostJob>(await WaitAsync(Routes.MusicJobs, b, "failed")).Error!.Code);
        Assert.Empty(ResultFiles());
        Assert.Empty(WorkFolders());
        Assert.False(File.Exists(Path.Combine(_output.WorkRoot, "escape.wav")));
    }

    [Fact]
    public async Task The_ninth_open_job_is_queue_full_and_a_full_disk_is_insufficient_storage()
    {
        _worker.HoldAt = MusicStages.Loading;
        for (var i = 0; i < MusicLimits.MaxOpenJobsPerApp; i++)
        {
            await CreateAsync(i % 2 == 0 ? Routes.MusicJobs : Routes.StemsJobs, i % 2 == 0
                ? """{ "prompt": "x", "duration_s": 5 }"""
                : $$"""{ "source": { "upload": "{{await UploadOnceAsync()}}" } }""");
        }

        var full = await SendAsync(HttpMethod.Post, Routes.MusicJobs, """{ "prompt": "x", "duration_s": 5 }""");
        AssertError(full, HttpStatusCode.TooManyRequests, ErrorCodes.QueueFull);
        Assert.True(full.Body.GetProperty("error").GetProperty("retry_after_ms").GetInt32() > 0);
        _worker.Release.TrySetResult();

        await using var small = NewService(free: _ => 1000);
        var ex = await Assert.ThrowsAsync<ApiException>(() => small.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "x" }, default));
        Assert.Equal(ErrorCodes.InsufficientStorage, ex.Code);
        Assert.Equal(507, ErrorCatalog.Get(ex.Code).HttpStatus);
        Assert.True(ex.Details!["needed_bytes"].GetInt64() > 1L << 30);
    }

    private string? _sharedUpload;

    private async Task<string> UploadOnceAsync() => _sharedUpload ??= await UploadAsync(FakeMusicWorker.Wav(1));

    [Fact]
    public async Task A_paired_device_and_a_quitting_Host_are_refused()
    {
        var device = ("com.mindthaapp.aiportal", "dev_0123456789abcdef");
        foreach (var call in new Func<Task>[]
        {
            () => _music.CreateMusicAsync(device, new MusicJobRequest { Prompt = "x" }, default),
            () => _music.CreateStemsAsync(device, new StemsJobRequest(), default),
            () => _music.EstimateAsync(device, new MusicJobRequest { Prompt = "x" }, default),
            () => Task.FromResult(_music.List(false, device)),
            () => _music.CancelAsync(true, device, "stm_00000000000000000000000000000000"),
        })
        {
            var ex = await Assert.ThrowsAsync<ApiException>(call);
            Assert.Equal(ErrorCodes.FeatureDisabled, ex.Code);
            Assert.Equal(404, ErrorCatalog.Get(ex.Code).HttpStatus);
        }

        // Quitting: the running job ends cancelled with host_stopping, and new jobs are refused.
        _worker.HoldAt = MusicStages.Generating;
        var id = await CreateAsync(Routes.MusicJobs, """{ "prompt": "x", "duration_s": 5 }""");
        await _worker.Reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
        await _music.DisposeAsync();
        var job = _music.Get(false, Owner, id);
        Assert.Equal("cancelled", job.State);
        Assert.Equal(ErrorCodes.HostStopping, job.Error!.Code);
        var stop = await Assert.ThrowsAsync<ApiException>(() => _music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "x" }, default));
        Assert.Equal(ErrorCodes.HostStopping, stop.Code);
        Assert.Empty(ResultFiles());
    }

    // ---- review fixes ------------------------------------------------------------------------------

    private static async Task<MusicJob> WaitStateAsync(MusicService music, bool stems, string id, string state)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (true)
        {
            var job = music.Get(stems, Owner, id);
            if (job.State == state)
            {
                return job;
            }

            Assert.True(DateTime.UtcNow < until, $"Timed out waiting for {state}: {job.State}");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Open_jobs_claim_disk_space_together_and_release_it_when_cancelled_failed_or_done()
    {
        const long reserve = 1L << 30;
        var one = MusicService.DiskNeedBytes(0, 5, 1);
        Assert.True(one > (long)(5 * MusicService.OutputBytesPerSecond * (1 + MusicService.WorkingFloatFactor)));
        var free = reserve + (2 * one) + (one / 2);
        _worker.HoldAt = MusicStages.Loading;
        await using var music = NewService(free: _ => free);

        var a = await music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "a", DurationS = 5 }, default);
        await _worker.Reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
        var b = await music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "b", DurationS = 5 }, default);
        Assert.Equal(2 * one, music.ClaimedBytes);

        // A third job would overcommit the drive: the claims of the running and the queued job count.
        var ex = await Assert.ThrowsAsync<ApiException>(() => music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "c", DurationS = 5 }, default));
        Assert.Equal(ErrorCodes.InsufficientStorage, ex.Code);
        Assert.Equal((3 * one) + reserve, ex.Details!["needed_bytes"].GetInt64());
        var est = await Assert.ThrowsAsync<ApiException>(() => music.EstimateAsync(Owner, new MusicJobRequest { Prompt = "c", DurationS = 5 }, default));
        Assert.Equal(ErrorCodes.InsufficientStorage, est.Code);
        Assert.Equal(2 * one, music.ClaimedBytes);

        // Cancelled while queued: released.
        Assert.Equal("cancelled", (await music.CancelAsync(false, Owner, b.Id)).State);
        Assert.Equal(one, music.ClaimedBytes);

        // Failed while running: released.
        _worker.FailWith = ErrorCodes.EngineError;
        _worker.Release.TrySetResult();
        await WaitStateAsync(music, false, a.Id, "failed");
        Assert.Equal(0, music.ClaimedBytes);

        // Done: released.
        _worker.FailWith = null;
        _worker.HoldAt = null;
        var c = await music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "c", DurationS = 5 }, default);
        await WaitStateAsync(music, false, c.Id, "succeeded");
        Assert.Equal(0, music.ClaimedBytes);
    }

    [Fact]
    public async Task A_stems_claim_counts_the_source_copy_and_the_drive_is_checked_again_when_the_job_starts()
    {
        var upload = await UploadAsync(FakeMusicWorker.Wav(2));
        var uploadFile = Directory.EnumerateFiles(Path.Combine(_host.RootPath, "uploads"), "upl_*.wav").Single();
        var need = MusicService.DiskNeedBytes(new FileInfo(uploadFile).Length, 2, 4);
        Assert.True(need - MusicService.DiskNeedBytes(0, 2, 4) >= new FileInfo(uploadFile).Length);

        // Enough at POST, then the drive fills before the job gets the lane: the job fails insufficient_storage, nothing left.
        long free = 1L << 40;
        _worker.HoldAt = MusicStages.Loading;
        var blocker = await _music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "first", DurationS = 5 }, default);
        await _worker.Reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
        await using var music = NewService(free: _ => Interlocked.Read(ref free));
        var job = await music.CreateStemsAsync(Owner, new StemsJobRequest { Source = new MusicSource { Upload = upload } }, default);
        Assert.Equal(need, music.ClaimedBytes);
        Interlocked.Exchange(ref free, 1000);
        _worker.HoldAt = null;
        _worker.Release.TrySetResult();
        await WaitAsync(Routes.MusicJobs, blocker.Id, "succeeded");
        var failed = await WaitStateAsync(music, true, job.Id, "failed");
        Assert.Equal(ErrorCodes.InsufficientStorage, failed.Error!.Code);
        Assert.Equal(0, music.ClaimedBytes);
        Assert.Empty(WorkFolders());
        Assert.Single(_worker.Requests);
    }

    [Fact]
    public async Task The_source_copy_runs_in_the_job_and_a_cancel_mid_copy_removes_the_partial_file()
    {
        var wav = FakeMusicWorker.Wav(30); // About 480 KB: several copy blocks.
        var upload = await UploadAsync(wav);
        var uploadFile = Directory.EnumerateFiles(Path.Combine(_host.RootPath, "uploads"), "upl_*.wav").Single();
        var before = SHA256.HashData(await File.ReadAllBytesAsync(uploadFile));
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? partial = null;
        await using var music = NewService(afterSourceChunk: async ct =>
        {
            partial = Directory.EnumerateFiles(Assert.Single(WorkFolders())).Single();
            reached.TrySetResult();
            await gate.Task.WaitAsync(ct);
        });

        // The POST returns while the copy is still held (it never finishes in this test).
        var job = await music.CreateStemsAsync(Owner, new StemsJobRequest { Source = new MusicSource { Upload = upload } }, default);
        Assert.NotEqual("succeeded", job.State);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal("source.wav", Path.GetFileName(partial));
        Assert.True(File.Exists(partial));
        Assert.True(music.ClaimedBytes > 0);

        var cancelled = await music.CancelAsync(true, Owner, job.Id);
        Assert.Equal("cancelled", cancelled.State);
        Assert.False(File.Exists(partial));
        Assert.Empty(WorkFolders());
        Assert.Equal(0, music.ClaimedBytes);
        Assert.Empty(_worker.Requests);
        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(uploadFile)));
        Assert.False(gate.Task.IsCompleted);
    }

    [Fact]
    public async Task Capabilities_survive_a_throwing_worker_and_report_worker_error()
    {
        _worker.CheckThrows = new InvalidOperationException(@"C:\secret\addon failed");
        foreach (var round in new[] { "check", "list" })
        {
            var (status, caps, _) = await SendAsync(HttpMethod.Get, Routes.Capabilities);
            Assert.True(status == HttpStatusCode.OK, round + ": " + caps);
            var gen = caps.GetProperty("generation");
            foreach (var kind in new[] { "music", "stems" })
            {
                Assert.False(gen.GetProperty(kind).GetProperty("available").GetBoolean());
                Assert.Equal(GenerationDetailStates.WorkerError, gen.GetProperty(kind).GetProperty("detail").GetString());
            }

            Assert.DoesNotContain(EndpointNames.MusicJobs, caps.GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()));
            var create = await SendAsync(HttpMethod.Post, Routes.MusicJobs, """{ "prompt": "x", "duration_s": 5 }""");
            AssertError(create, HttpStatusCode.InternalServerError, ErrorCodes.EngineError);
            Assert.DoesNotContain("secret", create.Body.ToString(), StringComparison.Ordinal);
            var (modelsStatus, models, _) = await SendAsync(HttpMethod.Get, Routes.MusicModels);
            Assert.Equal((HttpStatusCode.OK, 0), (modelsStatus, models.GetArrayLength()));
            _worker.CheckThrows = null;
            _worker.ListThrows = new IOException(@"D:\models unreadable");
        }

        // A healthy worker is asked once for its check and once for its models per capabilities request.
        _worker.ListThrows = null;
        var (checks, lists) = (_worker.CheckCalls, _worker.ListCalls);
        await SendAsync(HttpMethod.Get, Routes.Capabilities);
        Assert.Equal((checks + 1, lists + 1), (_worker.CheckCalls, _worker.ListCalls));
    }

    [Fact]
    public async Task Worker_messages_never_reach_a_client_and_are_logged_without_paths()
    {
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var music = NewService(log: log.Enqueue);
        _worker.FailWith = "python_traceback";
        _worker.FailMessage = @"Traceback: C:\Users\someone\addon\run.py line 3 failed";
        var a = await music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "x", DurationS = 5 }, default);
        var failed = await WaitStateAsync(music, false, a.Id, "failed");
        Assert.Equal((ErrorCodes.EngineError, MusicService.WorkerText(ErrorCodes.EngineError)), (failed.Error!.Code, failed.Error.Message));
        Assert.Contains(log, l => l.Contains(a.Id, StringComparison.Ordinal) && l.Contains("<path>", StringComparison.Ordinal));

        _worker.FailWith = ErrorCodes.EngineRestarting;
        var b = await music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "x", DurationS = 5 }, default);
        var restarting = await WaitStateAsync(music, false, b.Id, "failed");
        Assert.Equal((ErrorCodes.EngineRestarting, MusicService.WorkerText(ErrorCodes.EngineRestarting)), (restarting.Error!.Code, restarting.Error.Message));

        _worker.FailWith = null;
        _worker.Present = false;
        _worker.CheckReason = @"Python was not found at D:\tools\py\python.exe";
        var missing = await Assert.ThrowsAsync<ApiException>(() => music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "x" }, default));
        Assert.Equal((ErrorCodes.EngineMissing, MusicService.WorkerText(ErrorCodes.EngineMissing)), (missing.Code, missing.Message));
        Assert.Contains(log, l => l.StartsWith("Music worker unavailable", StringComparison.Ordinal));
        Assert.DoesNotContain(log, l => l.Contains(@"C:\Users", StringComparison.Ordinal) || l.Contains(@"D:\tools", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Loop_and_extend_lengths_are_checked_against_the_model_limit()
    {
        _worker.Models.Clear();
        _worker.Models.Add(FakeMusicWorker.AceStep with { MaxDurationS = 20 });
        var audio = await UploadAsync(FakeMusicWorker.Wav(2));
        AssertError(await SendAsync(HttpMethod.Post, Routes.MusicJobs, """{ "kind": "loop", "bars": 16, "bpm": 60 }"""),
            HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "bars"); // 64 s
        AssertError(await SendAsync(HttpMethod.Post, Routes.MusicEstimate, """{ "kind": "loop", "bars": 16, "bpm": 60 }"""),
            HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "bars");
        AssertError(await SendAsync(HttpMethod.Post, Routes.MusicJobs, $$"""{ "kind": "extend", "source": { "upload": "{{audio}}" }, "extend_s": 30 }"""),
            HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "extend_s");
        AssertError(await SendAsync(HttpMethod.Post, Routes.MusicJobs, $$"""{ "kind": "extend", "source": { "upload": "{{audio}}" } }"""),
            HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "extend_s"); // The default 30 s is over the limit too.
        Assert.Empty(_worker.Requests);

        var loop = await CreateAsync(Routes.MusicJobs, """{ "kind": "loop", "bars": 4, "bpm": 120 }"""); // 8 s
        await WaitAsync(Routes.MusicJobs, loop, "succeeded");
        var ext = await CreateAsync(Routes.MusicJobs, $$"""{ "kind": "extend", "source": { "upload": "{{audio}}" }, "extend_s": 20 }""");
        await WaitAsync(Routes.MusicJobs, ext, "succeeded");
    }

    [Fact]
    public async Task A_job_whose_task_starts_after_dispose_ends_cancelled_instead_of_staying_queued()
    {
        MusicService? music = null;
        music = NewService(beforeJobStarts: () => music!.DisposeAsync().AsTask().GetAwaiter().GetResult());
        await using (music)
        {
            var job = await music.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "late", DurationS = 5 }, default);
            var end = await WaitStateAsync(music, false, job.Id, "cancelled");
            Assert.Equal(ErrorCodes.HostStopping, end.Error!.Code);
            Assert.Equal(0, music.ClaimedBytes);
            Assert.Empty(_worker.Requests);
        }
    }

    [Fact]
    public async Task MemoryFitAndPausedAppAreCheckedBeforeAnythingIsQueued()
    {
        _worker.Models[0] = FakeMusicWorker.AceStep with { SizeBytes = 4L << 30 };
        var need = MusicService.MemoryNeedBytes(_worker.Models[0]);
        Assert.Equal((long)(4L * (1L << 30) * 1.25) + (1L << 30), need);

        await using (var tight = NewService(freeMemory: () => need - 1))
        {
            var models = tight.ListModels();
            Assert.False(models.First(m => m.Id == "ace-step-v1").FitsThisPc);
            var ex = await Assert.ThrowsAsync<ApiException>(() => tight.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "x" }, default));
            Assert.Equal(ErrorCodes.InsufficientMemory, ex.Code);
            var est = await Assert.ThrowsAsync<ApiException>(() => tight.EstimateAsync(Owner, new MusicJobRequest { Prompt = "x" }, default));
            Assert.Equal(ErrorCodes.InsufficientMemory, est.Code);
        }

        await using (var roomy = NewService(freeMemory: () => need))
        {
            Assert.True(roomy.ListModels().First(m => m.Id == "ace-step-v1").FitsThisPc);
            Assert.True((await roomy.EstimateAsync(Owner, new MusicJobRequest { Prompt = "x" }, default)).FitsThisPc);
        }

        await using (var unknown = NewService(freeMemory: () => null))
        {
            Assert.True(unknown.ListModels().First(m => m.Id == "ace-step-v1").FitsThisPc);
        }

        await using var paused = NewService(paused: id => id == App);
        var p = await Assert.ThrowsAsync<ApiException>(() => paused.CreateMusicAsync(Owner, new MusicJobRequest { Prompt = "x" }, default));
        Assert.Equal(ErrorCodes.AppPaused, p.Code);
    }

    [Fact]
    public async Task Remake_reads_source_copy_passes_strength_and_writes_unique_outputs()
    {
        var upload = await UploadAsync(FakeMusicWorker.Wav(3));
        var uploadFile = Directory.EnumerateFiles(Path.Combine(_host.RootPath, "uploads"), "upl_*.wav").Single();
        var before = SHA256.HashData(await File.ReadAllBytesAsync(uploadFile));

        var (estStatus, est, _) = await SendAsync(HttpMethod.Post, Routes.MusicEstimate,
            $$"""{ "kind": "remake", "source": { "upload": "{{upload}}" }, "prompt": "80s synth-pop", "strength": 0.7, "count": 2 }""");
        Assert.Equal(HttpStatusCode.OK, estStatus);
        Assert.Equal(3 * MusicService.OutputBytesPerSecond * 2, est.GetProperty("output_bytes").GetInt64());
        Assert.Empty(_worker.Requests);

        var id1 = await CreateAsync(Routes.MusicJobs,
            $$"""{ "kind": "remake", "source": { "upload": "{{upload}}" }, "prompt": "80s synth-pop", "lyrics": "neon lights", "instrumental": false, "strength": 0.7, "count": 2, "seed": 11 }""");
        var done1 = ContractJson.Parse<HostJob>(await WaitAsync(Routes.MusicJobs, id1, "succeeded"));
        Assert.Equal("generation.music", done1.Object);
        Assert.Equal(["mix", "variation_2"], done1.Result!.Outputs.Select(o => o.Role));
        foreach (var o in done1.Result.Outputs)
        {
            Assert.InRange(o.DurationS, 2.9, 3.1);
            Assert.True(File.Exists(o.Path));
        }

        var req1 = Assert.Single(_worker.Requests);
        Assert.Equal(MusicJobKinds.Remake, req1.Op);
        Assert.Equal(0.7, req1.Strength!.Value, 6);
        Assert.Equal("neon lights", req1.Lyrics);
        Assert.False(req1.Instrumental);
        Assert.NotEqual(uploadFile, req1.SourcePath);
        Assert.StartsWith(_output.WorkRoot, req1.SourcePath!, StringComparison.OrdinalIgnoreCase);

        // A second remake with default strength produces distinct files and never overwrites the first.
        var id2 = await CreateAsync(Routes.MusicJobs,
            $$"""{ "kind": "remake", "source": { "upload": "{{upload}}" }, "prompt": "acoustic folk" }""");
        var done2 = ContractJson.Parse<HostJob>(await WaitAsync(Routes.MusicJobs, id2, "succeeded"));
        var req2 = _worker.Requests[1];
        Assert.Equal(MusicLimits.DefaultRemakeStrength, req2.Strength!.Value, 6);
        Assert.NotEqual(done1.Result.Outputs[0].Path, done2.Result!.Outputs[0].Path);
        Assert.True(File.Exists(done1.Result.Outputs[0].Path));
        Assert.True(File.Exists(done2.Result.Outputs[0].Path));

        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(uploadFile)));
        Assert.Empty(WorkFolders());
    }

    [Fact]
    public async Task Remake_validates_inputs_and_refuses_models_that_cannot_remake()
    {
        var audio = await UploadAsync(FakeMusicWorker.Wav(2));
        var picture = await UploadAsync([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4], "image/png");
        var cases = new (string Json, HttpStatusCode Status, string Code, string? Param)[]
        {
            ("""{ "kind": "remake", "prompt": "x" }""", HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "source"),
            ($$"""{ "kind": "remake", "source": { "upload": "{{audio}}" }, "prompt": "   " }""", HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "prompt"),
            ($$"""{ "kind": "remake", "source": { "upload": "{{audio}}" }, "prompt": "x", "duration_s": 10 }""", HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter, "duration_s"),
            ($$"""{ "kind": "remake", "source": { "upload": "{{audio}}" }, "prompt": "x", "extend_s": 10 }""", HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter, "extend_s"),
            ($$"""{ "kind": "remake", "source": { "upload": "{{audio}}" }, "prompt": "x", "bars": 4 }""", HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter, "bars"),
            ($$"""{ "kind": "remake", "source": { "upload": "{{audio}}" }, "prompt": "x", "strength": -0.1 }""", HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "strength"),
            ($$"""{ "kind": "remake", "source": { "upload": "{{audio}}" }, "prompt": "x", "strength": 1.1 }""", HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "strength"),
            ("""{ "kind": "generate", "prompt": "x", "strength": 0.5 }""", HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter, "strength"),
            ($$"""{ "kind": "remake", "source": { "upload": "{{picture}}" }, "prompt": "x" }""", HttpStatusCode.BadRequest, ErrorCodes.UnsupportedMedia, "source"),
            ("""{ "kind": "remake", "source": { "upload": "upl_00000000000000000000000000000000" }, "prompt": "x" }""", HttpStatusCode.NotFound, ErrorCodes.NotFound, "source"),
        };
        foreach (var (json, status, code, param) in cases)
        {
            AssertError(await SendAsync(HttpMethod.Post, Routes.MusicJobs, json), status, code, param);
        }

        // Source longer than the model's max duration is refused with audio_too_long.
        _worker.Models.Clear();
        _worker.Models.Add(FakeMusicWorker.AceStep with { MaxDurationS = 20 });
        var tooLong = await UploadAsync(FakeMusicWorker.Wav(20.5));
        var lenErr = await SendAsync(HttpMethod.Post, Routes.MusicJobs,
            $$"""{ "kind": "remake", "source": { "upload": "{{tooLong}}" }, "prompt": "x" }""");
        AssertError(lenErr, HttpStatusCode.BadRequest, ErrorCodes.AudioTooLong, "source");
        Assert.Equal(20, lenErr.Body.GetProperty("error").GetProperty("details").GetProperty("max_s").GetDouble());

        // A model that cannot remake is refused with a clear reason (both when named and when chosen by default).
        var genOnly = new MusicModel("gen-only", "Gen Only", MusicModelKinds.Music, MusicLicenceClasses.NonCommercial, "catalogue", 240,
            new Dictionary<string, bool> { ["generate"] = true, ["extend"] = true, ["loop"] = true });
        _worker.Models.Clear();
        _worker.Models.Add(genOnly);

        var namedRefusal = await SendAsync(HttpMethod.Post, Routes.MusicJobs,
            $$"""{ "kind": "remake", "source": { "upload": "{{audio}}" }, "prompt": "x", "model": "gen-only" }""");
        AssertError(namedRefusal, HttpStatusCode.BadRequest, ErrorCodes.UnsupportedParameter, "model");
        Assert.Contains("remake", namedRefusal.Body.GetProperty("error").GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);

        var defaultRefusal = await SendAsync(HttpMethod.Post, Routes.MusicJobs,
            $$"""{ "kind": "remake", "source": { "upload": "{{audio}}" }, "prompt": "x" }""");
        AssertError(defaultRefusal, HttpStatusCode.NotFound, ErrorCodes.ModelNotInstalled);
        Assert.Contains("remake", defaultRefusal.Body.GetProperty("error").GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_worker.Requests);
    }

    [Fact]
    public async Task Remake_refuses_source_under_minimum_length_with_clear_error()
    {
        var tiny = await UploadAsync(FakeMusicWorker.Wav(0.5));
        var est = await SendAsync(HttpMethod.Post, Routes.MusicEstimate,
            $$"""{ "kind": "remake", "source": { "upload": "{{tiny}}" }, "prompt": "x" }""");
        AssertError(est, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "source");
        Assert.Contains("1 second", est.Body.GetProperty("error").GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);

        var create = await SendAsync(HttpMethod.Post, Routes.MusicJobs,
            $$"""{ "kind": "remake", "source": { "upload": "{{tiny}}" }, "prompt": "x" }""");
        AssertError(create, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "source");
        Assert.Contains("1 second", create.Body.GetProperty("error").GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_worker.Requests);
    }

    [Theory]
    [InlineData("audio/mpeg", new byte[] { (byte)'I', (byte)'D', (byte)'3', 1, 2, 3 })]
    [InlineData("audio/flac", new byte[] { (byte)'f', (byte)'L', (byte)'a', (byte)'C', 1, 2, 3 })]
    [InlineData("audio/ogg", new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 1, 2, 3 })]
    [InlineData("audio/mp4", new byte[] { 0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'M', (byte)'4', (byte)'A', (byte)' ' })]
    [InlineData("audio/aac", new byte[] { 0xFF, 0xF1, 0x50, 0x80, 0, 0, 0 })]
    public async Task Non_wav_sources_decode_before_queuing_keep_original_and_clean_temp_wav(string contentType, byte[] payload)
    {
        var media = new FakeMediaTools { DecodedAudioDurationS = 2.0 };
        await using var service = NewService(media: media);
        var upload = await UploadAsync(payload, contentType);
        var uploadFile = Directory.EnumerateFiles(Path.Combine(_host.RootPath, "uploads"), "upl_*").Single();
        var before = SHA256.HashData(await File.ReadAllBytesAsync(uploadFile));

        // Estimate succeeds and writes no temp file.
        var est = await service.EstimateAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
            Strength = 0.6,
        }, default);
        Assert.Equal(2 * MusicService.OutputBytesPerSecond, est.OutputBytes);
        Assert.Empty(WorkFolders());

        // Create decodes before queuing and cleans up on success.
        var job = await service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
            Strength = 0.6,
        }, default);
        var done = await WaitStateAsync(service, false, job.Id, "succeeded");
        Assert.Equal("succeeded", done.State);
        Assert.Single(media.AudioDecoded);
        var req = Assert.Single(_worker.Requests);
        Assert.EndsWith("source.wav", req.SourcePath, StringComparison.Ordinal);
        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(uploadFile)));
        Assert.Empty(WorkFolders());
    }

    [Fact]
    public async Task Non_wav_temp_file_is_removed_after_failure_cancel_decode_error_and_restart()
    {
        var media = new FakeMediaTools { DecodedAudioDurationS = 2.0 };
        await using var service = NewService(media: media);
        var upload = await UploadAsync("ID3xxxx"u8.ToArray(), "audio/mpeg");

        // 1. Failure removes temp WAV.
        _worker.FailWith = ErrorCodes.EngineError;
        var failed = await service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default);
        Assert.Equal("failed", (await WaitStateAsync(service, false, failed.Id, "failed")).State);
        Assert.Empty(WorkFolders());
        _worker.FailWith = null;

        // 2. Cancel removes temp WAV.
        _worker.ResetHold();
        _worker.HoldAt = MusicStages.Loading;
        var cancelling = await service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default);
        await _worker.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var cancelled = await service.CancelAsync(false, Owner, cancelling.Id);
        Assert.Equal("cancelled", cancelled.State);
        Assert.Empty(WorkFolders());
        _worker.HoldAt = null;
        _worker.Release.TrySetResult();

        // 3. Corrupt audio fails before queuing and leaves no temp WAV.
        media.FailAudioDecode = true;
        var bad = await Assert.ThrowsAsync<ApiException>(() => service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.UnsupportedMedia, bad.Code);
        Assert.Equal("source", bad.Param);
        Assert.Empty(WorkFolders());
        media.FailAudioDecode = false;

        // 4. Restart sweep removes leftover decoded temp WAVs.
        var leftoverDir = _output.CreateWorkFolder("mus_0123456789abcdef0123456789abcdef");
        await File.WriteAllBytesAsync(Path.Combine(leftoverDir, "source.wav"), FakeMusicWorker.Wav(1));
        Assert.Equal(1, _output.SweepWork());
        Assert.Empty(WorkFolders());

        // 5. Missing decoder refuses non-WAV at both estimate and create.
        await using var noMedia = NewService(media: new FakeMediaTools { Present = false });
        var estErr = await Assert.ThrowsAsync<ApiException>(() => noMedia.EstimateAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.UnsupportedMedia, estErr.Code);
        Assert.Equal("source", estErr.Param);
        var createErr = await Assert.ThrowsAsync<ApiException>(() => noMedia.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.UnsupportedMedia, createErr.Code);
        Assert.Equal("source", createErr.Param);
    }

    [Fact]
    public async Task Older_worker_client_message_is_surfaced_by_music_service()
    {
        var oldWorker = new FakeMusicWorker();
        await using var service = NewService(worker: new ClientMessageThrowingWorker(oldWorker));
        var upload = await UploadAsync(FakeMusicWorker.Wav(2));
        var job = await service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default);
        var failed = await WaitStateAsync(service, false, job.Id, "failed");
        Assert.Equal(ErrorCodes.EngineMissing, failed.Error!.Code);
        Assert.Contains("needs an update", failed.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Non_wav_decode_reserves_slot_and_disk_claim_and_limits_concurrent_decodes()
    {
        var upload = await UploadAsync("ID3xxxx"u8.ToArray(), "audio/mpeg");

        // 1. First decode's disk claim is visible while blocked, so a second job sees insufficient_storage.
        const long reserve = 1L << 30;
        var estimatedBytes = (long)Math.Ceiling(2.0 * MusicService.DecodedSourceBytesPerSecond) + 44;
        var oneClaim = MusicService.DiskNeedBytes(estimatedBytes, 2.0, 1);
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var media = new FakeMediaTools
        {
            DecodedAudioDurationS = 2.0,
            OnDecodeAudio = async (_, _, _, ct) =>
            {
                firstEntered.TrySetResult();
                await gate.Task.WaitAsync(ct);
            },
        };

        await using (var tight = NewService(free: _ => reserve + oneClaim + (oneClaim / 2), media: media))
        {
            var firstTask = tight.CreateMusicAsync(Owner, new MusicJobRequest
            {
                Kind = MusicJobKinds.Remake,
                Source = new MusicSource { Upload = upload },
                Prompt = "restyle",
            }, default);
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(oneClaim, tight.ClaimedBytes);

            var secondErr = await Assert.ThrowsAsync<ApiException>(() => tight.CreateMusicAsync(Owner, new MusicJobRequest
            {
                Kind = MusicJobKinds.Remake,
                Source = new MusicSource { Upload = upload },
                Prompt = "restyle",
            }, default));
            Assert.Equal(ErrorCodes.InsufficientStorage, secondErr.Code);

            var estErr = await Assert.ThrowsAsync<ApiException>(() => tight.EstimateAsync(Owner, new MusicJobRequest
            {
                Kind = MusicJobKinds.Remake,
                Source = new MusicSource { Upload = upload },
                Prompt = "restyle",
            }, default));
            Assert.Equal(ErrorCodes.InsufficientStorage, estErr.Code);

            gate.TrySetResult();
            var job = await firstTask;
            await WaitStateAsync(tight, false, job.Id, "succeeded");
            Assert.Equal(0, tight.ClaimedBytes);
            Assert.Empty(WorkFolders());
        }

        // 2. Open-job slots are reserved during decode and concurrent decodes are bounded.
        var inFlight = 0;
        var maxInFlight = 0;
        var reachedTwo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var media2 = new FakeMediaTools
        {
            DecodedAudioDurationS = 2.0,
            OnDecodeAudio = async (_, _, _, ct) =>
            {
                var cur = Interlocked.Increment(ref inFlight);
                int prev;
                while (cur > (prev = Volatile.Read(ref maxInFlight)))
                {
                    Interlocked.CompareExchange(ref maxInFlight, cur, prev);
                }

                if (cur >= 2)
                {
                    reachedTwo.TrySetResult();
                }

                try
                {
                    await gate2.Task.WaitAsync(ct);
                }
                finally
                {
                    Interlocked.Decrement(ref inFlight);
                }
            },
        };

        await using var service = NewService(media: media2);
        var pending = Enumerable.Range(0, MusicLimits.MaxOpenJobsPerApp).Select(_ =>
            service.CreateMusicAsync(Owner, new MusicJobRequest
            {
                Kind = MusicJobKinds.Remake,
                Source = new MusicSource { Upload = upload },
                Prompt = "restyle",
            }, default)).ToList();

        await reachedTwo.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(100);
        Assert.InRange(Volatile.Read(ref maxInFlight), 1, 2);

        // The 9th request sees queue_full immediately while the 8 are decoding/waiting.
        var full = await Assert.ThrowsAsync<ApiException>(() => service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.QueueFull, full.Code);

        gate2.TrySetResult();
        var created = await Task.WhenAll(pending);
        foreach (var j in created)
        {
            await WaitStateAsync(service, false, j.Id, "succeeded");
        }

        Assert.Equal(0, service.ClaimedBytes);
        Assert.Empty(WorkFolders());
    }

    [Fact]
    public async Task Decode_failures_report_real_cause_and_release_reservation()
    {
        var upload = await UploadAsync("ID3xxxx"u8.ToArray(), "audio/mpeg");
        long free = 1L << 40;
        var media = new FakeMediaTools { DecodedAudioDurationS = 2.0 };
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var service = NewService(free: _ => Interlocked.Read(ref free), media: media, log: log.Enqueue);

        // 1. Disk fills during decode -> insufficient_storage.
        media.OnDecodeAudio = (_, _, _, _) =>
        {
            Interlocked.Exchange(ref free, 1000);
            throw new EngineException(ErrorCodes.EngineError, "ffmpeg failed (exit code 1).");
        };
        var full = await Assert.ThrowsAsync<ApiException>(() => service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.InsufficientStorage, full.Code);
        Assert.Equal(0, service.ClaimedBytes);
        Assert.Empty(WorkFolders());
        Interlocked.Exchange(ref free, 1L << 40);
        media.OnDecodeAudio = null;

        // 2. Timeout -> engine_error naming timeout (not unsupported_media).
        media.AudioDecodeException = new EngineException(ErrorCodes.EngineError, "ffmpeg ran too long and was stopped.", details: "timeout");
        var timeout = await Assert.ThrowsAsync<ApiException>(() => service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.EngineError, timeout.Code);
        Assert.Contains("timed out", timeout.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, service.ClaimedBytes);

        // 3. Start failure -> engine_error naming start failure.
        media.AudioDecodeException = new EngineException(ErrorCodes.EngineError, "ffmpeg did not start.", details: "start_failed");
        var startErr = await Assert.ThrowsAsync<ApiException>(() => service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.EngineError, startErr.Code);
        Assert.Contains("start", startErr.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, service.ClaimedBytes);

        // 4. Blocked by Windows -> engine_blocked_by_windows.
        media.AudioDecodeException = new EngineException(ErrorCodes.EngineBlockedByWindows, "blocked");
        var blocked = await Assert.ThrowsAsync<ApiException>(() => service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.EngineBlockedByWindows, blocked.Code);
        Assert.Equal(0, service.ClaimedBytes);

        // 5. Real non-zero ffmpeg exit with free space -> unsupported_media.
        media.AudioDecodeException = new EngineException(ErrorCodes.EngineError, "ffmpeg failed (exit code 1).");
        var bad = await Assert.ThrowsAsync<ApiException>(() => service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default));
        Assert.Equal(ErrorCodes.UnsupportedMedia, bad.Code);
        Assert.Equal("source", bad.Param);
        Assert.Equal(0, service.ClaimedBytes);
        Assert.NotEmpty(log);
    }

    [Fact]
    public async Task Disconnect_and_host_stop_during_decode_cancel_cleanly_and_release_resources()
    {
        var upload = await UploadAsync("ID3xxxx"u8.ToArray(), "audio/mpeg");

        // 1. Client disconnect during decode.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var media = new FakeMediaTools
        {
            OnDecodeAudio = async (_, _, _, ct) =>
            {
                entered.TrySetResult();
                await gate.Task.WaitAsync(ct);
            },
        };
        await using (var service = NewService(media: media))
        {
            using var clientCts = new CancellationTokenSource();
            var task = service.CreateMusicAsync(Owner, new MusicJobRequest
            {
                Kind = MusicJobKinds.Remake,
                Source = new MusicSource { Upload = upload },
                Prompt = "restyle",
            }, clientCts.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(service.ClaimedBytes > 0);
            await clientCts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
            Assert.Equal(0, service.ClaimedBytes);
            Assert.Empty(WorkFolders());
            Assert.Empty(_worker.Requests);
        }

        // 2. Host stop (DisposeAsync) during decode.
        var entered2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var media2 = new FakeMediaTools
        {
            OnDecodeAudio = async (_, _, _, ct) =>
            {
                entered2.TrySetResult();
                await gate2.Task.WaitAsync(ct);
            },
        };
        var stoppingService = NewService(media: media2);
        var stopTask = stoppingService.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default);
        await entered2.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await stoppingService.DisposeAsync();
        var ex = await Assert.ThrowsAsync<ApiException>(() => stopTask);
        Assert.Equal(ErrorCodes.HostStopping, ex.Code);
        Assert.Equal(0, stoppingService.ClaimedBytes);
        Assert.Empty(WorkFolders());
        Assert.Empty(_worker.Requests);
    }

    [Fact]
    public async Task Decoded_audio_length_limits_are_enforced_after_decode()
    {
        var upload = await UploadAsync("ID3xxxx"u8.ToArray(), "audio/mpeg");
        _worker.Models[0] = FakeMusicWorker.AceStep with { MaxDurationS = 20 };

        // 1. Under minimum length after decode -> invalid_request on source.
        var tooShortMedia = new FakeMediaTools { DecodedAudioDurationS = 0.5 };
        await using (var s1 = NewService(media: tooShortMedia))
        {
            var err = await Assert.ThrowsAsync<ApiException>(() => s1.CreateMusicAsync(Owner, new MusicJobRequest
            {
                Kind = MusicJobKinds.Remake,
                Source = new MusicSource { Upload = upload },
                Prompt = "restyle",
            }, default));
            Assert.Equal(ErrorCodes.InvalidRequest, err.Code);
            Assert.Equal("source", err.Param);
            Assert.Equal(0, s1.ClaimedBytes);
            Assert.Empty(WorkFolders());
        }

        // 2. Over maximum length after decode -> audio_too_long on source.
        var tooLongMedia = new FakeMediaTools { DecodedAudioDurationS = 25.0 };
        await using (var s2 = NewService(media: tooLongMedia))
        {
            var err = await Assert.ThrowsAsync<ApiException>(() => s2.CreateMusicAsync(Owner, new MusicJobRequest
            {
                Kind = MusicJobKinds.Remake,
                Source = new MusicSource { Upload = upload },
                Prompt = "restyle",
            }, default));
            Assert.Equal(ErrorCodes.AudioTooLong, err.Code);
            Assert.Equal("source", err.Param);
            Assert.Equal(20, err.Details!["max_s"].GetDouble());
            Assert.Equal(0, s2.ClaimedBytes);
            Assert.Empty(WorkFolders());
        }

        // 3. Zero frames after decode -> unsupported_media on source.
        var emptyMedia = new FakeMediaTools { DecodedAudioDurationS = 0.0 };
        await using (var s3 = NewService(media: emptyMedia))
        {
            var err = await Assert.ThrowsAsync<ApiException>(() => s3.CreateMusicAsync(Owner, new MusicJobRequest
            {
                Kind = MusicJobKinds.Remake,
                Source = new MusicSource { Upload = upload },
                Prompt = "restyle",
            }, default));
            Assert.Equal(ErrorCodes.UnsupportedMedia, err.Code);
            Assert.Equal("source", err.Param);
            Assert.Equal(0, s3.ClaimedBytes);
            Assert.Empty(WorkFolders());
        }
    }

    [Fact]
    public async Task Decoded_source_claims_actual_decoded_wav_disk_space()
    {
        var upload = await UploadAsync("ID3xxxx"u8.ToArray(), "audio/mpeg");
        var media = new FakeMediaTools { DecodedAudioDurationS = 10.0 };
        var expectedDecodedBytes = FakeMusicWorker.Wav(10.0, 44100).Length;
        var expectedClaim = MusicService.DiskNeedBytes(expectedDecodedBytes, 10.0, 1);

        _worker.HoldAt = MusicStages.Loading;
        await using var service = NewService(media: media);
        var job = await service.CreateMusicAsync(Owner, new MusicJobRequest
        {
            Kind = MusicJobKinds.Remake,
            Source = new MusicSource { Upload = upload },
            Prompt = "restyle",
        }, default);

        await _worker.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(expectedClaim, service.ClaimedBytes);

        _worker.HoldAt = null;
        _worker.Release.TrySetResult();
        await WaitStateAsync(service, false, job.Id, "succeeded");
        Assert.Equal(0, service.ClaimedBytes);
    }

    private sealed class ClientMessageThrowingWorker(FakeMusicWorker inner) : IMusicWorker
    {
        public bool IsAddon => true;
        public MusicWorkerCheck Check() => inner.Check();
        public IReadOnlyList<MusicModel> ListModels() => inner.ListModels();
        public Task<IReadOnlyList<MusicWorkerOutput>> RunAsync(MusicWorkRequest request, IProgress<MusicWorkerProgress> progress, CancellationToken ct) =>
            throw new MusicWorkerException(ErrorCodes.EngineMissing, "The music add-on on this PC needs an update before it can run remake.", clientMessage: true);
    }
}
