using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Music;
using Portal.AiHost.Core.Tests.Models;

namespace Portal.AiHost.Core.Tests.Music;

/// <summary>
/// The add-on adapter against the real Python worker package with its self-test backend (tones, no model, no torch).
/// Needs a Python on PATH; otherwise the process tests are skipped.
/// </summary>
public sealed class AddonMusicWorkerTests : IDisposable
{
    private readonly TestRoot _root = new();
    private static readonly string? Python = FindPython();
    private static readonly string? WorkerDir = FindWorkerDir();

    public void Dispose() => _root.Dispose();

    private static string? FindPython()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var exe = Path.Combine(dir.Trim(), OperatingSystem.IsWindows() ? "python.exe" : "python3");
                if (File.Exists(exe) && !exe.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
                {
                    return exe;
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }

    private static string? FindWorkerDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var c = Path.Combine(d.FullName, "addons", "music");
            if (File.Exists(Path.Combine(c, "portal_music", "server.py")))
            {
                return c;
            }
        }

        return null;
    }

    private static void NeedPython() => Assert.SkipUnless(Python is not null && WorkerDir is not null, "No Python on PATH or no add-on sources.");

    private string AddonRoot()
    {
        var root = _root.Sub("addon");
        File.WriteAllText(Path.Combine(root, "install.json"),
            $$"""{ "python": {{Json(Python ?? "python")}}, "args": ["-m", "portal_music"], "worker_dir": {{Json(WorkerDir ?? root)}}, "device": "cpu" }""");
        return root;
    }

    private static string Json(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    private static string MakeModel(string modelsRoot, string id, string kind, string? sha = null, string[]? files = null, string? extraJson = null, string? supportsJson = null)
    {
        var folder = Path.Combine(modelsRoot, id);
        Directory.CreateDirectory(folder);
        var bytes = Encoding.ASCII.GetBytes(new string('x', 100));
        File.WriteAllBytes(Path.Combine(folder, "weights.bin"), bytes);
        sha ??= Convert.ToHexStringLower(SHA256.HashData(bytes));
        var list = string.Join(",", (files ?? ["weights.bin"]).Select(Json));
        File.WriteAllText(Path.Combine(folder, "model.json"),
            $$"""{ "id": "{{id}}", "version": "1", "kind": "{{kind}}", "licence_class": "non_commercial", "sha256": "{{sha}}", "files": [{{list}}], "supports": {{supportsJson ?? """{ "generate": true, "extend": true, "loop": true }"""}} {{extraJson}} }""");
        return folder;
    }

    private AddonMusicWorker Worker(string root, AddonMusicWorkerOptions? o = null) =>
        new(new MusicAddonInstall(root, null), o ?? Options());

    private static AddonMusicWorkerOptions Options(TimeSpan? progressTimeout = null) => new()
    {
        ProgressTimeout = progressTimeout ?? TimeSpan.FromSeconds(30),
        ReadyTimeout = TimeSpan.FromSeconds(30),
        CancelGrace = TimeSpan.FromSeconds(3),
        Environment = new Dictionary<string, string> { ["PORTAL_MUSIC_SELFTEST"] = "1" },
    };

    private MusicWorkRequest Request(AddonMusicWorker w, string id, string op = "generate", string prompt = "calm piano", string[]? roles = null,
        string? source = null, string[]? stems = null)
    {
        var model = w.ListModels().Single(m => m.Id == id);
        var work = _root.Sub("work", Guid.NewGuid().ToString("N"));
        return new MusicWorkRequest
        {
            Op = op,
            JobId = "mus_" + Guid.NewGuid().ToString("N"),
            WorkDir = work,
            Model = model,
            Prompt = prompt,
            DurationS = 2,
            Roles = roles ?? ["mix"],
            SourcePath = source is null ? null : CopyInto(source, work),
            Stems = stems ?? [],
            Count = (roles ?? ["mix"]).Length,
            Seed = 5,
            Bars = 2,
            Bpm = 120,
        };
    }

    private sealed class Collect : IProgress<MusicWorkerProgress>
    {
        public List<MusicWorkerProgress> Items { get; } = [];

        public void Report(MusicWorkerProgress value) => Items.Add(value);
    }

    // ---- install and model checks (no process) ----------------------------------------------------------------

    [Fact]
    public void A_missing_marker_or_python_is_reported_not_thrown()
    {
        var root = _root.Sub("empty");
        var install = new MusicAddonInstall(root, null);
        Assert.False(install.Check(out var launch).Present);
        Assert.Null(launch);
        File.WriteAllText(Path.Combine(root, "install.json"), """{ "python": "venv\\Scripts\\python.exe" }""");
        Assert.False(install.Check(out _).Present);
        foreach (var broken in new[] { "not json", "[]", """{ "python": "\uD800" }""", """{ "python": 1 }""", """{ "python": "a\u0000b" }""" })
        {
            File.WriteAllText(Path.Combine(root, "install.json"), broken);
            Assert.False(install.Check(out _).Present);
            Assert.False(new Portal.AiHost.Core.Vision.VisionAddonInstall(root, null).Check(out _));
        }
    }

    [Fact]
    public void Models_are_listed_only_when_the_folder_passes_the_checks()
    {
        var root = AddonRoot();
        var models = Path.Combine(root, "models");
        MakeModel(models, "ace-step-v1", "music");
        MakeModel(models, "bad-sha", "music", sha: "123");
        MakeModel(models, "escape", "music", files: ["..\\outside.bin"]);
        MakeModel(models, "missing-file", "music", files: ["nope.bin"]);
        var skipped = new List<string>();
        var install = new MusicAddonInstall(root, null, skipped.Add);
        var listed = install.ListModels();
        var one = Assert.Single(listed);
        Assert.Equal("ace-step-v1", one.Model.Id);
        Assert.Equal(MusicModelKinds.Music, one.Model.Kind);
        Assert.Equal(MusicLicenceClasses.NonCommercial, one.Model.Licence());
        Assert.Equal("custom", one.Model.Source);
        Assert.Equal(100, one.Model.SizeBytes);
        Assert.Equal(3, skipped.Count);
        Assert.All(skipped, s => Assert.DoesNotContain(root, s, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Custom_stems_models_and_other_custom_models_are_told_apart()
    {
        var root = AddonRoot();
        var custom = _root.Sub("custom");
        var stems = MakeModel(custom, "htdemucs", "stems", supportsJson: """{ "vocals": true, "drums": true }""");
        File.WriteAllText(Path.Combine(custom, "face-model.json"), "{}");
        Directory.CreateDirectory(Path.Combine(custom, "arcface"));
        File.WriteAllText(Path.Combine(custom, "arcface", "model.json"), """{ "id": "arcface", "task": "face" }""");
        var listed = new MusicAddonInstall(root, custom).ListModels();
        var m = Assert.Single(listed);
        Assert.Equal("htdemucs", m.Model.Id);
        Assert.Equal(stems, m.Folder);
        Assert.True(m.Model.Can("vocals"));
        Assert.False(m.Model.Can("piano"));
    }

    [Fact]
    public void A_packaged_Host_never_builds_the_add_on_worker()
    {
        var root = AddonRoot();
        var env = new Dictionary<string, string?> { [MusicAddon.AddonVariable] = root };
        var made = 0;
        Assert.Null(MusicAddon.Resolve(true, k => env.GetValueOrDefault(k), (_, _) => { made++; return Worker(root); }));
        Assert.Equal(0, made);
        using var w = Assert.IsType<AddonMusicWorker>(MusicAddon.Resolve(false, k => env.GetValueOrDefault(k),
            (r, c) => new AddonMusicWorker(new MusicAddonInstall(r, c))));
        Assert.True(w.IsAddon);
    }

    [Fact]
    public void The_command_carries_no_path_outside_the_job_and_the_model()
    {
        var w = new MusicWorkRequest
        {
            Op = "generate", JobId = "mus_1", WorkDir = "C:\\work\\mus_1", Roles = ["mix"], Prompt = "p", DurationS = 30,
            Model = new MusicModel("m", "m", "music", "non_commercial", "custom", 240, new Dictionary<string, bool>()),
        };
        var json = AddonMusicWorker.BuildCommand(w, "C:\\addon\\models\\m", "C:\\addon");
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal("generate", doc.RootElement.GetProperty("op").GetString());
        Assert.Equal("C:\\work\\mus_1", doc.RootElement.GetProperty("work_dir").GetString());
        Assert.DoesNotContain("source", json, StringComparison.Ordinal);
        Assert.DoesNotContain("strength", json, StringComparison.Ordinal);

        var remake = new MusicWorkRequest
        {
            Op = "remake", JobId = "mus_2", WorkDir = "C:\\work\\mus_2", Roles = ["mix"], Prompt = "synth", DurationS = 12,
            SourcePath = "C:\\work\\mus_2\\source.wav", Strength = 0.65,
            Model = new MusicModel("m", "m", "music", "non_commercial", "custom", 240, new Dictionary<string, bool> { ["remake"] = true }),
        };
        using var remakeDoc = System.Text.Json.JsonDocument.Parse(AddonMusicWorker.BuildCommand(remake, "C:\\addon\\models\\m", "C:\\addon"));
        Assert.Equal("remake", remakeDoc.RootElement.GetProperty("op").GetString());
        Assert.Equal(0.65, remakeDoc.RootElement.GetProperty("strength").GetDouble(), 6);
        Assert.Equal("C:\\work\\mus_2\\source.wav", remakeDoc.RootElement.GetProperty("source").GetString());
    }

    [Fact]
    public async Task Remake_reads_source_in_work_dir_and_matches_its_duration()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "selftest-music", "music", supportsJson: """{ "generate": true, "remake": true }""");
        await using var w = Worker(root);
        var gen = Request(w, "selftest-music");
        var src = Path.Combine(gen.WorkDir, (await w.RunAsync(gen, new Collect(), CancellationToken.None))[0].FileName);
        var srcBytes = File.ReadAllBytes(src);

        var req = Request(w, "selftest-music", "remake", source: src);
        req = new MusicWorkRequest
        {
            Op = MusicJobKinds.Remake,
            JobId = req.JobId,
            WorkDir = req.WorkDir,
            Model = req.Model,
            Prompt = "restyle",
            DurationS = 2,
            Strength = 0.4,
            SourcePath = req.SourcePath,
            Roles = ["mix"],
            Count = 1,
            Seed = 9,
        };
        var p = new Collect();
        var outputs = await w.RunAsync(req, p, CancellationToken.None);
        var outFile = Assert.Single(outputs);
        Assert.Equal("mix", outFile.Role);
        Assert.InRange(MusicAudio.ReadWavInfo(Path.Combine(req.WorkDir, outFile.FileName))!.Value.DurationS, 1.9, 2.1);
        Assert.Equal(srcBytes, File.ReadAllBytes(src));
        Assert.Contains(p.Items, x => x.Stage == "generating");

        // S1: two strengths produce distinct outputs from the same source.
        var reqLow = new MusicWorkRequest
        {
            Op = MusicJobKinds.Remake,
            JobId = "mus_" + Guid.NewGuid().ToString("N"),
            WorkDir = _root.Sub("work", Guid.NewGuid().ToString("N")),
            Model = req.Model,
            Prompt = "restyle",
            DurationS = 2,
            Strength = 0.2,
            SourcePath = CopyInto(src, _root.Sub("work", "s_low")),
            Roles = ["mix"],
            Count = 1,
            Seed = 9,
        };
        File.Copy(src, Path.Combine(reqLow.WorkDir, "source.wav"));
        reqLow = new MusicWorkRequest
        {
            Op = reqLow.Op, JobId = reqLow.JobId, WorkDir = reqLow.WorkDir, Model = reqLow.Model, Prompt = reqLow.Prompt,
            DurationS = reqLow.DurationS, Strength = reqLow.Strength, SourcePath = Path.Combine(reqLow.WorkDir, "source.wav"),
            Roles = reqLow.Roles, Count = reqLow.Count, Seed = reqLow.Seed,
        };
        var reqHigh = new MusicWorkRequest
        {
            Op = MusicJobKinds.Remake,
            JobId = "mus_" + Guid.NewGuid().ToString("N"),
            WorkDir = _root.Sub("work", Guid.NewGuid().ToString("N")),
            Model = req.Model,
            Prompt = "restyle",
            DurationS = 2,
            Strength = 0.85,
            SourcePath = CopyInto(src, _root.Sub("work", "s_high")),
            Roles = ["mix"],
            Count = 1,
            Seed = 9,
        };
        File.Copy(src, Path.Combine(reqHigh.WorkDir, "source.wav"));
        reqHigh = new MusicWorkRequest
        {
            Op = reqHigh.Op, JobId = reqHigh.JobId, WorkDir = reqHigh.WorkDir, Model = reqHigh.Model, Prompt = reqHigh.Prompt,
            DurationS = reqHigh.DurationS, Strength = reqHigh.Strength, SourcePath = Path.Combine(reqHigh.WorkDir, "source.wav"),
            Roles = reqHigh.Roles, Count = reqHigh.Count, Seed = reqHigh.Seed,
        };
        var lowFile = Assert.Single(await w.RunAsync(reqLow, new Collect(), CancellationToken.None)).FileName;
        var highFile = Assert.Single(await w.RunAsync(reqHigh, new Collect(), CancellationToken.None)).FileName;
        Assert.NotEqual(File.ReadAllBytes(Path.Combine(reqLow.WorkDir, lowFile)), File.ReadAllBytes(Path.Combine(reqHigh.WorkDir, highFile)));
    }

    [Fact]
    public async Task Older_worker_without_remake_is_refused_with_update_message()
    {
        NeedPython();
        var root = _root.Sub("old-addon");
        Directory.CreateDirectory(Path.Combine(root, "worker"));
        File.WriteAllText(Path.Combine(root, "install.json"),
            $$"""{ "python": {{Json(Python!)}}, "args": ["-u", "-c", "import sys,json; print(json.dumps({'event':'ready','version':1}), flush=True); sys.stdin.readline()"], "worker_dir": {{Json(Path.Combine(root, "worker"))}}, "device": "cpu" }""");
        MakeModel(Path.Combine(root, "models"), "ace-step-v1", "music", supportsJson: """{ "generate": true, "remake": true }""");
        await using var w = Worker(root);
        var model = w.ListModels().Single();
        var work = _root.Sub("work", Guid.NewGuid().ToString("N"));
        var src = Path.Combine(work, "source.wav");
        MusicAudio.WriteFloatWav(src, new float[16000], 8000, 2);
        var ex = await Assert.ThrowsAsync<MusicWorkerException>(() => w.RunAsync(new MusicWorkRequest
        {
            Op = MusicJobKinds.Remake,
            JobId = "mus_" + Guid.NewGuid().ToString("N"),
            WorkDir = work,
            Model = model,
            Prompt = "calm",
            DurationS = 1,
            Strength = 0.5,
            SourcePath = src,
            Roles = ["mix"],
        }, new Collect(), CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineMissing, ex.Code);
        Assert.True(ex.ClientMessage);
        Assert.Contains("update", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ---- the real worker process ------------------------------------------------------------------------------

    [Fact]
    public async Task Generate_returns_one_file_per_role_and_progress_stays_in_range()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "selftest-music", "music");
        await using var w = Worker(root);
        Assert.True(w.Check().Present);
        var req = Request(w, "selftest-music", roles: ["mix", "variation_2"]);
        var p = new Collect();
        var outputs = await w.RunAsync(req, p, CancellationToken.None);
        Assert.Equal(["mix", "variation_2"], outputs.Select(o => o.Role));
        foreach (var o in outputs)
        {
            var info = MusicAudio.ReadWavInfo(Path.Combine(req.WorkDir, o.FileName));
            Assert.NotNull(info);
            Assert.InRange(info!.Value.DurationS, 1.9, 2.1);
        }

        Assert.NotEmpty(p.Items);
        Assert.All(p.Items, x => Assert.InRange(x.Fraction, 0, 1));
        Assert.Contains(p.Items, x => x.Stage == "generating");
    }

    [Fact]
    public async Task A_second_job_reuses_the_worker_and_extend_and_loop_and_stems_work()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "selftest-music", "music");
        MakeModel(Path.Combine(root, "models"), "selftest-stems", "stems");
        await using var w = Worker(root);
        var first = Request(w, "selftest-music");
        await w.RunAsync(first, new Collect(), CancellationToken.None);
        var again = Request(w, "selftest-music");
        var src = Path.Combine(again.WorkDir, (await w.RunAsync(again, new Collect(), CancellationToken.None))[0].FileName);

        var ext = Request(w, "selftest-music", "extend", source: src);
        var extOut = await w.RunAsync(ext, new Collect(), CancellationToken.None);
        Assert.Equal(["mix"], extOut.Select(o => o.Role));
        Assert.InRange(MusicAudio.ReadWavInfo(Path.Combine(ext.WorkDir, extOut[0].FileName))!.Value.DurationS, 3.9, 4.1); // 2 s source + 2 s added

        var loop = Request(w, "selftest-music", "loop");
        var loopOut = await w.RunAsync(loop, new Collect(), CancellationToken.None);
        Assert.InRange(MusicAudio.ReadWavInfo(Path.Combine(loop.WorkDir, loopOut[0].FileName))!.Value.DurationS, 3.8, 4.0); // 2 bars at 120 bpm

        var sep = Request(w, "selftest-stems", "separate", roles: ["vocals", "drums"], stems: ["vocals", "drums"], source: src);
        var sepOut = await w.RunAsync(sep, new Collect(), CancellationToken.None);
        Assert.Equal(["vocals", "drums"], sepOut.Select(o => o.Role));
    }

    private static string CopyInto(string file, string workDir)
    {
        var dst = Path.Combine(workDir, "source.wav");
        File.Copy(file, dst);
        return dst;
    }

    [Fact]
    public async Task Worker_failures_map_to_stable_codes_and_never_echo_the_prompt()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "selftest-music", "music");
        await using var w = Worker(root);
        var oom = await Assert.ThrowsAsync<MusicWorkerException>(() =>
            w.RunAsync(Request(w, "selftest-music", prompt: "__oom__ my private words"), new Collect(), CancellationToken.None));
        Assert.Equal(ErrorCodes.InsufficientMemory, oom.Code);
        Assert.DoesNotContain("private", oom.Message, StringComparison.Ordinal);
        var fail = await Assert.ThrowsAsync<MusicWorkerException>(() =>
            w.RunAsync(Request(w, "selftest-music", prompt: "__fail__"), new Collect(), CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineError, fail.Code);
        // The worker survives a failed job.
        Assert.Single(await w.RunAsync(Request(w, "selftest-music"), new Collect(), CancellationToken.None));
    }

    [Fact]
    public async Task Tampered_weights_are_refused_and_nothing_is_written()
    {
        NeedPython();
        var root = AddonRoot();
        var folder = MakeModel(Path.Combine(root, "models"), "selftest-music", "music");
        File.WriteAllBytes(Path.Combine(folder, "weights.bin"), Encoding.ASCII.GetBytes(new string('y', 100)));
        await using var w = Worker(root);
        var req = Request(w, "selftest-music");
        var ex = await Assert.ThrowsAsync<MusicWorkerException>(() => w.RunAsync(req, new Collect(), CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineError, ex.Code);
        Assert.Empty(Directory.GetFiles(req.WorkDir));
    }

    [Fact]
    public async Task Cancel_ends_the_job_with_no_output_file_and_the_next_job_runs()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "selftest-music", "music");
        await using var w = Worker(root);
        var req = Request(w, "selftest-music", prompt: "__slow__");
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource();
        var progress = new Progress<MusicWorkerProgress>(p => { if (p.Stage == "generating") { started.TrySetResult(); } });
        var run = w.RunAsync(req, progress, cts.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Empty(Directory.GetFiles(req.WorkDir));
        Assert.Single(await w.RunAsync(Request(w, "selftest-music"), new Collect(), CancellationToken.None));
    }

    [Fact]
    public async Task A_stuck_worker_is_killed_and_the_job_fails_as_retryable_then_the_next_job_starts_a_new_one()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "selftest-music", "music");
        await using var w = Worker(root, Options(progressTimeout: TimeSpan.FromSeconds(2)));
        var ex = await Assert.ThrowsAsync<MusicWorkerException>(() =>
            w.RunAsync(Request(w, "selftest-music", prompt: "__hang__"), new Collect(), CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineRestarting, ex.Code);
        Assert.Single(await w.RunAsync(Request(w, "selftest-music"), new Collect(), CancellationToken.None));
    }

    [Fact]
    public async Task A_missing_model_is_model_not_installed()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "selftest-music", "music");
        await using var w = Worker(root);
        var req = Request(w, "selftest-music");
        Directory.Delete(Path.Combine(root, "models", "selftest-music"), true); // the test's own temp model
        var ex = await Assert.ThrowsAsync<MusicWorkerException>(() => w.RunAsync(req, new Collect(), CancellationToken.None));
        Assert.Equal(ErrorCodes.ModelNotInstalled, ex.Code);
    }

    [Fact]
    public async Task No_worker_process_is_left_after_dispose()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "selftest-music", "music");
        var pid = 0;
        var options = new AddonMusicWorkerOptions
        {
            Environment = new Dictionary<string, string> { ["PORTAL_MUSIC_SELFTEST"] = "1" },
            Contain = p => { pid = p.Id; return null; }, // the test sees only the child this adapter started
        };
        await using (var w = Worker(root, options))
        {
            await w.RunAsync(Request(w, "selftest-music"), new Collect(), CancellationToken.None);
            Assert.True(pid > 0);
        }

        await Task.Delay(500);
        Assert.False(IsRunning(pid));
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

internal static class MusicModelExtensions
{
    public static string Licence(this MusicModel m) => m.LicenceClass;
}
