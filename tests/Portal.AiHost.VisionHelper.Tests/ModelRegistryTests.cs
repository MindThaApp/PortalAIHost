using System.Diagnostics;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Engine.Vision;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>Custom-model validation, built-in model listing, the lock file and the Store licence gate.</summary>
public sealed class ModelRegistryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "portal-vision-tests-" + Guid.NewGuid().ToString("N"));

    public ModelRegistryTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        // Only this test's own temp folder.
        if (_root.Contains("portal-vision-tests-", StringComparison.Ordinal) && Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "engine", "vision.lock.json")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("engine/vision.lock.json not found above the test folder.");
    }

    private string Custom(string name, string? json, params string[] files)
    {
        var d = Path.Combine(_root, "custom", name);
        Directory.CreateDirectory(d);
        if (json is not null)
        {
            File.WriteAllText(Path.Combine(d, "model.json"), json);
        }

        foreach (var f in files)
        {
            File.WriteAllBytes(Path.Combine(d, f), [1, 2, 3]);
        }

        return d;
    }

    private const string Good = """{"id":"my-face","version":"1","task":"face","dim":512,"licence_class":"non_commercial"}""";

    [Fact]
    public void A_valid_custom_model_is_listed_with_source_custom()
    {
        Custom("a", Good, "net.onnx");
        Custom("b", """{"id":"clip-x","version":"2.0","task":"embed","dim":768,"licence_class":"commercial_ok","file":"m.onnx","languages":["en","de-DE"]}""", "m.onnx", "other.onnx");
        var reg = new VisionModelRegistry(null, Path.Combine(_root, "custom"));
        var list = reg.List();
        Assert.Equal(["my-face", "clip-x"], list.Select(m => m.Id).Order().Reverse());
        var face = list.Single(m => m.Id == "my-face").ToInfo();
        Assert.Equal(("face", 512, "non_commercial", "custom"), (face.Task, face.Dim, face.LicenceClass, face.Source));
        Assert.Equal(["en", "de-DE"], list.Single(m => m.Id == "clip-x").ToInfo().Languages!);
    }

    [Theory]
    [InlineData("""{"id":"x","version":"1","task":"face","dim":128,"licence_class":"commercial_ok","file":"../escape.onnx"}""", "file must be")]
    [InlineData("""{"id":"x","version":"1","task":"face","dim":128,"licence_class":"commercial_ok","file":"..\\escape.onnx"}""", "file must be")]
    [InlineData("""{"id":"x","version":"1","task":"face","dim":128,"licence_class":"commercial_ok","file":"C:\\Windows\\x.onnx"}""", "file must be")]
    [InlineData("""{"id":"x","version":"1","task":"face","dim":128,"licence_class":"commercial_ok","file":"missing.onnx"}""", "missing")]
    [InlineData("{\"id\":\"x\",\"version\":\"1\"", "could not be read")]
    [InlineData("""[1,2]""", "not an object")]
    [InlineData("""{"id":"X Y","version":"1","task":"face","dim":128,"licence_class":"commercial_ok"}""", "id is")]
    [InlineData("""{"id":"sface-2021dec","version":"1","task":"face","dim":128,"licence_class":"commercial_ok"}""", "id is")]
    [InlineData("""{"id":"x","version":"1","task":"segment","dim":128,"licence_class":"commercial_ok"}""", "task")]
    [InlineData("""{"id":"x","version":"1","task":"face","dim":0,"licence_class":"commercial_ok"}""", "dim")]
    [InlineData("""{"id":"x","version":"1","task":"face","dim":128,"licence_class":"free"}""", "licence_class")]
    [InlineData("""{"id":"x","version":"1","task":"face","dim":128,"licence_class":"commercial_ok","path":"C:\\x"}""", "unknown key")]
    [InlineData("""{"id":"\uD800"}""", "could not be read")]
    public void Bad_custom_models_are_refused(string json, string reason)
    {
        var d = Custom("bad", json, "net.onnx");
        File.WriteAllBytes(Path.Combine(_root, "escape.onnx"), [1]);
        var (model, why) = VisionModelRegistry.ValidateCustom(d);
        Assert.Null(model);
        Assert.Contains(reason, why, StringComparison.Ordinal);
        Assert.DoesNotContain(_root, why, StringComparison.OrdinalIgnoreCase); // A reason never names a path.
        Assert.Empty(new VisionModelRegistry(null, Path.Combine(_root, "custom")).List());
    }

    [Fact]
    public void Missing_json_two_onnx_files_or_a_missing_folder_are_skipped()
    {
        Custom("nojson", null, "net.onnx");
        Custom("two", Good, "a.onnx", "b.onnx");
        Custom("none", Good);
        Assert.Empty(new VisionModelRegistry(null, Path.Combine(_root, "custom")).List());
        Assert.Empty(new VisionModelRegistry(null, Path.Combine(_root, "does-not-exist")).List());
        Assert.Null(VisionModelRegistry.CustomFolderFromEnvironment(_ => null));
        Assert.Null(VisionModelRegistry.CustomFolderFromEnvironment(_ => "relative\\path"));
        Assert.Equal(_root, VisionModelRegistry.CustomFolderFromEnvironment(n => n == "PORTAL_CUSTOM_MODELS" ? _root : null));
    }

    [Fact]
    public void A_built_in_model_counts_only_at_its_pinned_size_and_is_hash_checked()
    {
        var dir = Path.Combine(_root, "builtin");
        Directory.CreateDirectory(dir);
        var yunet = VisionModelRegistry.BuiltIn[0];
        File.WriteAllBytes(Path.Combine(dir, yunet.File), new byte[yunet.Size]); // Right size, wrong content.
        File.WriteAllBytes(Path.Combine(dir, VisionModelRegistry.BuiltIn[1].File), [1, 2]); // Wrong size.
        var reg = new VisionModelRegistry(dir, null);
        var m = Assert.Single(reg.List());
        Assert.Equal((VisionModelRegistry.DetectorId, "catalogue", "commercial_ok"), (m.Id, m.Source, m.LicenceClass));
        Assert.Throws<InvalidDataException>(() => reg.Verify(m));
    }

    [Fact]
    public void The_lock_file_matches_the_built_in_list_and_keeps_sface_out_of_the_store()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "engine", "vision.lock.json")));
        var models = doc.RootElement.GetProperty("models").EnumerateArray().ToList();
        Assert.Equal(VisionModelRegistry.BuiltIn.Count, models.Count);
        foreach (var b in VisionModelRegistry.BuiltIn)
        {
            var m = models.Single(x => x.GetProperty("id").GetString() == b.Id);
            Assert.Equal(b.File, m.GetProperty("file").GetString());
            Assert.Equal(b.Sha256, m.GetProperty("sha256").GetString());
            Assert.Equal(b.Size, m.GetProperty("size").GetInt64());
            Assert.Equal(b.LicenceClass, m.GetProperty("licence_class").GetString());
            Assert.Equal(b.Task, m.GetProperty("task").GetString());
            var parts = m.TryGetProperty("parts", out var p) ? p.EnumerateArray().ToList() : [];
            Assert.Equal(b.Parts.Count, parts.Count);
            foreach (var bp in b.Parts)
            {
                var lp = parts.Single(x => x.GetProperty("role").GetString() == bp.Role);
                Assert.Equal((bp.File, bp.Sha256, bp.Size), (lp.GetProperty("file").GetString(), lp.GetProperty("sha256").GetString(), lp.GetProperty("size").GetInt64()));
                Assert.StartsWith("https://huggingface.co/onnx-community/siglip2-base-patch16-224-ONNX/resolve/", lp.GetProperty("url").GetString(), StringComparison.Ordinal);
            }
        }

        // The embedding model is cleared for the Store: Apache-2.0, commercial_ok, no pending review, three files.
        var embed = models.Single(x => x.GetProperty("id").GetString() == VisionModelRegistry.DefaultEmbedId);
        Assert.Equal(("commercial_ok", "Apache-2.0", 768), (embed.GetProperty("licence_class").GetString(), embed.GetProperty("license").GetString(), embed.GetProperty("dim").GetInt32()));
        Assert.False(embed.TryGetProperty("licence_review", out _));
        Assert.Equal(2, embed.GetProperty("parts").GetArrayLength());

        var sface = models.Single(x => x.GetProperty("id").GetString() == VisionModelRegistry.DefaultFaceId);
        Assert.Equal(VisionLicenceClasses.NonCommercial, sface.GetProperty("licence_class").GetString());
        Assert.Equal("pending", sface.GetProperty("licence_review").GetString());
    }

    private static (BuiltInVisionModel Pin, byte[] Main, byte[] Text) TinyEmbedModel()
    {
        byte[] main = [1, 2, 3], text = [4, 5, 6, 7], tok = [8, 9];
        string Hash(byte[] b) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(b));
        var pin = new BuiltInVisionModel("tiny-embed", "1", VisionTasks.Embed, 8, "tiny.vision.onnx", Hash(main), main.Length, VisionLicenceClasses.CommercialOk)
        {
            Parts = [new("text", "tiny.text.onnx", Hash(text), text.Length), new("tokenizer", "tiny.tokenizer.json", Hash(tok), tok.Length)],
        };
        return (pin, main, text);
    }

    [Fact]
    public void A_model_of_several_files_is_listed_only_when_every_file_has_its_pinned_size_and_each_is_hash_checked()
    {
        var (pin, main, text) = TinyEmbedModel();
        var dir = Path.Combine(_root, "multi");
        Directory.CreateDirectory(dir);
        var reg = new VisionModelRegistry(dir, null, null, [pin]);
        File.WriteAllBytes(Path.Combine(dir, pin.File), main);
        File.WriteAllBytes(Path.Combine(dir, pin.Parts[0].File), text);
        Assert.Empty(reg.List()); // The tokenizer is missing.

        File.WriteAllBytes(Path.Combine(dir, pin.Parts[1].File), [8, 9]);
        var m = Assert.Single(reg.List());
        Assert.Equal(("tiny-embed", "embed", 8), (m.Id, m.Task, m.Dim));
        Assert.Equal(Path.Combine(dir, pin.Parts[0].File), m.PartPath("text"));
        Assert.Equal(Path.Combine(dir, pin.Parts[1].File), m.PartPath("tokenizer"));
        Assert.Null(m.PartPath("other"));
        reg.Verify(m);

        File.WriteAllBytes(Path.Combine(dir, pin.Parts[0].File), [4, 5, 6, 9]); // Same size, other content.
        Assert.Throws<InvalidDataException>(() => new VisionModelRegistry(dir, null, null, [pin]).Verify(m));

        File.WriteAllBytes(Path.Combine(dir, pin.Parts[1].File), [8]); // Wrong size: the model is no longer listed.
        Assert.Empty(reg.List());
    }

    [Fact]
    public void The_embedding_model_uses_the_default_id_and_is_listed_as_a_catalogue_model()
    {
        var (pin, main, text) = TinyEmbedModel();
        var dir = Path.Combine(_root, "multi2");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, pin.File), main);
        File.WriteAllBytes(Path.Combine(dir, pin.Parts[0].File), text);
        File.WriteAllBytes(Path.Combine(dir, pin.Parts[1].File), [8, 9]);
        var info = new VisionModelRegistry(dir, null, null, [pin]).List().Single().ToInfo();
        Assert.Equal(("catalogue", "commercial_ok"), (info.Source, info.LicenceClass));
        Assert.Equal("siglip2-base-p16-224", VisionModelRegistry.DefaultEmbedId);
        Assert.Contains(VisionModelRegistry.BuiltIn, b => b.Id == VisionModelRegistry.DefaultEmbedId && b.Task == VisionTasks.Embed && b.Dim == 768);
    }

    private static string? Pwsh()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            foreach (var name in new[] { "pwsh.exe", "powershell.exe" })
            {
                var p = Path.Combine(dir.Trim(), name);
                if (dir.Length > 0 && File.Exists(p))
                {
                    return p;
                }
            }
        }

        return null;
    }

    private (int Code, string Output) Gate(string layout, string lockFile, string? voiceLock = null)
    {
        var shell = Pwsh();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");
        var psi = new ProcessStartInfo(shell!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            Path.Combine(RepoRoot(), "scripts", "check-vision-licences.ps1"), "-Layout", layout, "-LockFile", lockFile })
        {
            psi.ArgumentList.Add(a);
        }

        if (voiceLock is not null)
        {
            psi.ArgumentList.Add("-VoiceLockFile");
            psi.ArgumentList.Add(voiceLock);
        }

        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(60_000));
        return (p.ExitCode, output + err.Result);
    }

    private string Layout(params (string Name, byte[] Bytes)[] files)
    {
        var layout = Path.Combine(_root, "layout-" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(layout, "engine", "vision-models");
        Directory.CreateDirectory(dir);
        foreach (var (name, bytes) in files)
        {
            File.WriteAllBytes(Path.Combine(dir, name), bytes);
        }

        return layout;
    }

    private string Lock(string extra)
    {
        var path = Path.Combine(_root, "lock-" + Guid.NewGuid().ToString("N") + ".json");
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData([1, 2, 3]));
        File.WriteAllText(path, "{\"models\":[{\"id\":\"m\",\"file\":\"m.onnx\",\"sha256\":\"" + sha + "\",\"size\":3" + extra + "}]}");
        return path;
    }

    private string VoiceLock()
    {
        var path = Path.Combine(_root, "voice-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{\"models\":[{\"folder\":\"fixed\",\"license\":\"Apache-2.0\"},{\"folder\":\"stt\",\"license\":\"MIT\"},{\"folder\":\"odd\",\"license\":\"Proprietary\"}]}");
        return path;
    }

    private static void Put(string layout, string relative, byte[] bytes)
    {
        var full = Path.Combine(layout, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
    }

    [Fact]
    public void The_store_gate_lets_licensed_speech_models_through_but_refuses_strays_elsewhere()
    {
        var vlock = VoiceLock();
        var cleared = Lock(",\"licence_class\":\"commercial_ok\"");

        // The real Store layout: vision model by lock, speech models under engine\voice\models\<licensed folder>.
        var ok = Layout(("m.onnx", [1, 2, 3]));
        Put(ok, Path.Combine("engine", "voice", "models", "fixed", "model.onnx"), [7]);
        Put(ok, Path.Combine("engine", "voice", "models", "stt", "base.en-encoder.onnx"), [8]);
        var (c1, o1) = Gate(ok, cleared, vlock);
        Assert.True(c1 == 0, o1);

        // A stray model beside the helper exe, in the app root, or in an unlisted voice folder still fails.
        foreach (var rel in new[] { Path.Combine("engine", "voice", "model.onnx"), "stray.onnx", Path.Combine("engine", "voice", "models", "odd", "x.onnx"),
            Path.Combine("engine", "voice", "models", "other", "x.onnx"), Path.Combine("engine", "vision", "x.onnx") })
        {
            var bad = Layout(("m.onnx", [1, 2, 3]));
            Put(bad, rel, [7]);
            var (c2, o2) = Gate(bad, cleared, vlock);
            Assert.NotEqual(0, c2);
            Assert.Contains(".onnx", o2, StringComparison.Ordinal);
        }

        // A speech model name given to the vision folder is not exempt there.
        var inVision = Layout(("model.onnx", [7]));
        Assert.NotEqual(0, Gate(inVision, cleared, vlock).Code);

        // Non-commercial, pending and unknown-hash vision models fail even with a voice layout present.
        foreach (var extra in new[] { ",\"licence_class\":\"non_commercial\"", ",\"licence_class\":\"commercial_ok\",\"licence_review\":\"pending\"" })
        {
            var l = Layout(("m.onnx", [1, 2, 3]));
            Put(l, Path.Combine("engine", "voice", "models", "fixed", "model.onnx"), [7]);
            Assert.NotEqual(0, Gate(l, Lock(extra), vlock).Code);
        }

        var wrongHash = Layout(("m.onnx", [4, 4, 4]));
        Put(wrongHash, Path.Combine("engine", "voice", "models", "fixed", "model.onnx"), [7]);
        Assert.NotEqual(0, Gate(wrongHash, cleared, vlock).Code);
    }
    [Fact]
    public void The_store_gate_fails_on_non_commercial_pending_or_unknown_models_and_passes_cleared_ones()
    {
        var model = ("m.onnx", new byte[] { 1, 2, 3 });
        var (c1, o1) = Gate(Layout(model), Lock(",\"licence_class\":\"non_commercial\""));
        Assert.NotEqual(0, c1);
        Assert.Contains("non_commercial", o1, StringComparison.Ordinal);

        var (c2, o2) = Gate(Layout(model), Lock(",\"licence_class\":\"commercial_ok\",\"licence_review\":\"pending\""));
        Assert.NotEqual(0, c2);
        Assert.Contains("pending", o2, StringComparison.Ordinal);

        var (c3, _) = Gate(Layout(("other.onnx", [9])), Lock(",\"licence_class\":\"commercial_ok\""));
        Assert.NotEqual(0, c3);

        var (c4, _) = Gate(Layout(("m.onnx", [9, 9, 9])), Lock(",\"licence_class\":\"commercial_ok\""));
        Assert.NotEqual(0, c4); // Same name, other content.

        var (c5, o5) = Gate(Layout(model), Lock(",\"licence_class\":\"commercial_ok\",\"licence_review\":\"cleared\""));
        Assert.True(c5 == 0, o5);
        var (c6, _) = Gate(Layout(), Lock(",\"licence_class\":\"non_commercial\""));
        Assert.Equal(0, c6); // Nothing staged: nothing to refuse.

        // A model anywhere else in the layout (not only engine\\vision-models) is checked too.
        var elsewhere = Layout();
        Directory.CreateDirectory(Path.Combine(elsewhere, "engine", "other"));
        File.WriteAllBytes(Path.Combine(elsewhere, "engine", "other", "stray.onnx"), [9]);
        var (c7, o7) = Gate(elsewhere, Lock(",\"licence_class\":\"commercial_ok\""));
        Assert.NotEqual(0, c7);
        Assert.Contains("stray.onnx", o7, StringComparison.Ordinal);
        var (c8, o8) = Gate(elsewhere, Lock(",\"licence_class\":\"commercial_ok\",\"licence_review\":\"cleared\""));
        Assert.NotEqual(0, c8); // Still not in the lock file, whatever the cleared ones are.
        Assert.True(o8.Length > 0);
    }

    private string LockWithParts(string licence)
    {
        var path = Path.Combine(_root, "lock-" + Guid.NewGuid().ToString("N") + ".json");
        static string Sha(byte[] b) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(b));
        File.WriteAllText(path, "{\"models\":[{\"id\":\"m\",\"file\":\"m.onnx\",\"sha256\":\"" + Sha([1, 2, 3]) + "\",\"size\":3,\"licence_class\":\"" + licence
            + "\",\"parts\":[{\"role\":\"tokenizer\",\"file\":\"m.tokenizer.json\",\"sha256\":\"" + Sha([7]) + "\",\"size\":1}]}]}");
        return path;
    }

    [Fact]
    public void The_store_gate_checks_the_parts_of_a_model_and_the_json_files_too()
    {
        var model = ("m.onnx", new byte[] { 1, 2, 3 });
        var (ok, o1) = Gate(Layout(model, ("m.tokenizer.json", [7])), LockWithParts("commercial_ok"));
        Assert.True(ok == 0, o1);

        var (c2, _) = Gate(Layout(model, ("m.tokenizer.json", [8])), LockWithParts("commercial_ok"));
        Assert.NotEqual(0, c2); // A part with other content.

        var (c3, o3) = Gate(Layout(model, ("stray.json", [7])), LockWithParts("commercial_ok"));
        Assert.NotEqual(0, c3);
        Assert.Contains("stray.json", o3, StringComparison.Ordinal);

        var (c4, o4) = Gate(Layout(model, ("m.tokenizer.json", [7])), LockWithParts("non_commercial"));
        Assert.NotEqual(0, c4); // The licence of the model covers its parts.
        Assert.Contains("m.tokenizer.json", o4, StringComparison.Ordinal);
    }

    [Fact]
    public void The_real_lock_file_would_fail_the_store_gate_if_sface_were_staged()
    {
        var sface = VisionModelRegistry.BuiltIn.Single(b => b.Id == VisionModelRegistry.DefaultFaceId);
        var vis = Path.Combine(Path.GetTempPath(), "vis", sface.File);
        Assert.SkipUnless(File.Exists(vis), "The SFace model is not in %TEMP%\\vis.");
        var layout = Layout();
        File.Copy(vis, Path.Combine(layout, "engine", "vision-models", sface.File)); // A copy into this test's own folder.
        var (code, output) = Gate(layout, Path.Combine(RepoRoot(), "engine", "vision.lock.json"));
        Assert.NotEqual(0, code);
        Assert.Contains(sface.File, output, StringComparison.Ordinal);
    }
}
