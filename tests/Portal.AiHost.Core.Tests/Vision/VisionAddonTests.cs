using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Tests.Models;
using Portal.AiHost.Core.Vision;

namespace Portal.AiHost.Core.Tests.Vision;

/// <summary>The caption and OCR add-on adapter against the real Python worker with its self-test backend. Needs Python on PATH.</summary>
public sealed class VisionAddonTests : IDisposable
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
            var c = Path.Combine(d.FullName, "addons", "vision");
            if (File.Exists(Path.Combine(c, "portal_vision", "server.py")))
            {
                return c;
            }
        }

        return null;
    }

    private static void NeedPython() => Assert.SkipUnless(Python is not null && WorkerDir is not null, "No Python on PATH or no add-on sources.");

    private static string Json(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    private string AddonRoot()
    {
        var root = _root.Sub("addon");
        File.WriteAllText(Path.Combine(root, "install.json"),
            $$"""{ "python": {{Json(Python ?? "python")}}, "worker_dir": {{Json(WorkerDir ?? root)}}, "device": "cpu" }""");
        return root;
    }

    private static string MakeModel(string root, string id, string task, string? sha = null, string[]? files = null, string engine = "selftest")
    {
        var folder = Path.Combine(root, id);
        Directory.CreateDirectory(folder);
        var bytes = Encoding.ASCII.GetBytes(new string('x', 50));
        File.WriteAllBytes(Path.Combine(folder, "w.bin"), bytes);
        sha ??= Convert.ToHexStringLower(SHA256.HashData(bytes));
        var list = string.Join(",", (files ?? ["w.bin"]).Select(Json));
        File.WriteAllText(Path.Combine(folder, "model.json"),
            $$"""{ "id": "{{id}}", "version": "2", "task": "{{task}}", "engine": "{{engine}}", "licence_class": "non_commercial", "sha256": "{{sha}}", "files": [{{list}}], "languages": ["en", "de"] }""");
        return folder;
    }

    private string Picture(string name = "pic.png")
    {
        var path = Path.Combine(_root.Sub("pics"), name);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    private static VisionAddonOptions Options(TimeSpan? captionTimeout = null, Func<Process, IDisposable?>? contain = null) => new()
    {
        ReadyTimeout = TimeSpan.FromSeconds(30),
        CaptionTimeout = captionTimeout ?? TimeSpan.FromSeconds(30),
        CancelGrace = TimeSpan.FromSeconds(2),
        Environment = new Dictionary<string, string> { ["PORTAL_VISION_SELFTEST"] = "1" },
        Contain = contain,
    };

    private VisionAddon Addon(string root, VisionAddonOptions? o = null) => new(new VisionAddonInstall(root, null), o ?? Options());

    [Fact]
    public void Only_models_that_pass_the_checks_are_listed_by_task()
    {
        var root = AddonRoot();
        var models = Path.Combine(root, "models");
        MakeModel(models, "cap-a", "caption");
        MakeModel(models, "ocr-a", "ocr");
        MakeModel(models, "bad-sha", "caption", sha: "12");
        MakeModel(models, "escape", "ocr", files: ["..\\x.bin"]);
        MakeModel(models, "other-engine", "ocr", engine: "magic");
        var skipped = new List<string>();
        var install = new VisionAddonInstall(root, null, skipped.Add);
        var cap = Assert.Single(install.ListModels(VisionTasks.Caption));
        Assert.Equal("cap-a", cap.Info.Id);
        Assert.Equal("2", cap.Info.Version);
        Assert.Equal(VisionLicenceClasses.NonCommercial, cap.Info.LicenceClass);
        Assert.Equal(["en", "de"], cap.Info.Languages);
        Assert.Equal("ocr-a", Assert.Single(install.ListModels(VisionTasks.Ocr)).Info.Id);
        Assert.Equal(2, skipped.Count);
        Assert.All(skipped, s => Assert.DoesNotContain(root, s, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_packaged_Host_has_no_add_on_and_a_personal_one_needs_a_full_path()
    {
        var env = new Dictionary<string, string?> { [VisionAddonLocator.AddonVariable] = AddonRoot(), ["PORTAL_CUSTOM_MODELS"] = _root.Path };
        Assert.Null(VisionAddonLocator.Folder(true, k => env.GetValueOrDefault(k)));
        Assert.Null(VisionAddonLocator.CustomModels(true, k => env.GetValueOrDefault(k)));
        Assert.NotNull(VisionAddonLocator.Folder(false, k => env.GetValueOrDefault(k)));
        Assert.Null(VisionAddonLocator.Folder(false, _ => "relative\\folder"));
    }

    [Fact]
    public void No_install_means_no_model_and_the_route_answers_model_not_installed()
    {
        using var addon = Addon(_root.Sub("nothing"));
        Assert.Equal(VisionDetailStates.NoModel, addon.Captioner.Detail);
        Assert.Equal(VisionDetailStates.NoModel, addon.Ocr.Detail);
        Assert.Empty(addon.Captioner.ListModels());
    }

    [Fact]
    public async Task Caption_and_ocr_answer_with_their_model_and_the_worker_is_reused()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "cap-a", "caption");
        MakeModel(Path.Combine(root, "models"), "ocr-a", "ocr");
        await using var addon = Addon(root);
        Assert.Equal(VisionDetailStates.Ready, addon.Captioner.Detail);
        var cap = await addon.Captioner.CaptionAsync(new CaptionWork(Picture(), "detailed", "de", null), CancellationToken.None);
        Assert.Equal("cap-a", cap.Model.Id);
        Assert.Contains("detailed", cap.Text, StringComparison.Ordinal);
        Assert.Contains("de", cap.Text, StringComparison.Ordinal);
        var ocr = await addon.Ocr.RecogniseAsync(new OcrWork(Picture(), ["en"], "ocr-a"), CancellationToken.None);
        Assert.Equal("HELLO\nWORLD", ocr.Text);
        Assert.Equal(2, ocr.Lines!.Count);
        Assert.Equal(4, ocr.Lines[0].Box.Length);
    }

    [Fact]
    public async Task An_unknown_model_id_is_model_not_installed()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "cap-a", "caption");
        await using var addon = Addon(root);
        var ex = await Assert.ThrowsAsync<ApiException>(() => addon.Captioner.CaptionAsync(new CaptionWork(Picture(), "short", null, "nope"), CancellationToken.None));
        Assert.Equal(ErrorCodes.ModelNotInstalled, ex.Code);
    }

    [Fact]
    public async Task Worker_failures_map_to_codes_with_fixed_text_and_the_worker_survives()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "cap-a", "caption");
        await using var addon = Addon(root);
        var fail = await Assert.ThrowsAsync<ApiException>(() => addon.Captioner.CaptionAsync(new CaptionWork(Picture("fail.png"), "short", null, null), CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineError, fail.Code);
        Assert.DoesNotContain("fail.png", fail.Message, StringComparison.Ordinal);
        var gone = await Assert.ThrowsAsync<ApiException>(() => addon.Captioner.CaptionAsync(new CaptionWork(Path.Combine(_root.Path, "none.png"), "short", null, null), CancellationToken.None));
        Assert.Equal(ErrorCodes.DecodeFailed, gone.Code);
        Assert.NotEmpty((await addon.Captioner.CaptionAsync(new CaptionWork(Picture(), "short", null, null), CancellationToken.None)).Text);
    }

    [Fact]
    public async Task Tampered_weights_are_refused()
    {
        NeedPython();
        var root = AddonRoot();
        var folder = MakeModel(Path.Combine(root, "models"), "cap-a", "caption");
        File.WriteAllBytes(Path.Combine(folder, "w.bin"), Encoding.ASCII.GetBytes(new string('y', 50)));
        await using var addon = Addon(root);
        var ex = await Assert.ThrowsAsync<ApiException>(() => addon.Captioner.CaptionAsync(new CaptionWork(Picture(), "short", null, null), CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineError, ex.Code);
    }

    [Fact]
    public async Task Cancel_ends_the_request_and_the_next_one_runs()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "cap-a", "caption");
        await using var addon = Addon(root);
        using var cts = new CancellationTokenSource();
        var run = addon.Captioner.CaptionAsync(new CaptionWork(Picture("slow.png"), "short", null, null), cts.Token);
        await Task.Delay(500);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.NotEmpty((await addon.Captioner.CaptionAsync(new CaptionWork(Picture(), "short", null, null), CancellationToken.None)).Text);
    }

    [Fact]
    public async Task A_stuck_worker_is_killed_and_reported_as_restarting()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "cap-a", "caption");
        await using var addon = Addon(root, Options(captionTimeout: TimeSpan.FromSeconds(2)));
        var ex = await Assert.ThrowsAsync<ApiException>(() => addon.Captioner.CaptionAsync(new CaptionWork(Picture("hang.png"), "short", null, null), CancellationToken.None));
        Assert.Equal(ErrorCodes.EngineRestarting, ex.Code);
        Assert.NotEmpty((await addon.Captioner.CaptionAsync(new CaptionWork(Picture(), "short", null, null), CancellationToken.None)).Text);
    }

    [Fact]
    public async Task No_process_is_left_after_dispose()
    {
        NeedPython();
        var root = AddonRoot();
        MakeModel(Path.Combine(root, "models"), "cap-a", "caption");
        var pid = 0;
        await using (var addon = Addon(root, Options(contain: p => { pid = p.Id; return null; })))
        {
            await addon.Captioner.CaptionAsync(new CaptionWork(Picture(), "short", null, null), CancellationToken.None);
            Assert.True(pid > 0);
        }

        await Task.Delay(500);
        try
        {
            using var p = Process.GetProcessById(pid);
            Assert.True(p.HasExited);
        }
        catch (ArgumentException)
        {
        }
    }
}
