using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Vision;

/// <summary>How to start the vision add-on's worker, read from its install marker.</summary>
public sealed record VisionAddonLaunch(string Exe, IReadOnlyList<string> Args, string WorkDir, string Device);

/// <summary>A caption or OCR model folder that passed the cheap checks.</summary>
public sealed record VisionAddonModel(VisionModelInfo Info, string Folder);

/// <summary>Settings of the vision add-on process. Times are options so tests can shorten them.</summary>
public sealed class VisionAddonOptions
{
    public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(180);
    public TimeSpan CaptionTimeout { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan OcrTimeout { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan CancelGrace { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan UnloadAfterIdle { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan QuitAfterIdle { get; init; } = TimeSpan.FromMinutes(30);
    public int Threads { get; init; }
    public string? CudaVisibleDevices { get; init; }
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    /// <summary>Puts the child in a job object (the Host passes one) so it cannot outlive the Host. May return null.</summary>
    public Func<Process, IDisposable?>? Contain { get; init; }

    public Action<string>? Log { get; init; }
}

/// <summary>Where the personal build's vision add-on lives, and which builds may use it.</summary>
public static class VisionAddonLocator
{
    public const string AddonVariable = "PORTAL_VISION_ADDON";

    /// <summary>The add-on folder, or null. A packaged Host always answers null, so a Store install never picks up personal models.</summary>
    public static string? Folder(bool isPackaged, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (isPackaged)
        {
            return null;
        }

        var v = environment(AddonVariable);
        return string.IsNullOrWhiteSpace(v) || !Path.IsPathFullyQualified(v.Trim()) ? null : v.Trim();
    }

    /// <summary>The custom models folder (shared with face and embedding models), or null in a packaged Host.</summary>
    public static string? CustomModels(bool isPackaged, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (isPackaged)
        {
            return null;
        }

        var v = environment("PORTAL_CUSTOM_MODELS");
        return string.IsNullOrWhiteSpace(v) || !Path.IsPathFullyQualified(v.Trim()) ? null : v.Trim();
    }
}

/// <summary>Reads <c>install.json</c> and the caption and OCR <c>model.json</c> files of the add-on. Read only.</summary>
public sealed partial class VisionAddonInstall(string addonRoot, string? customModelsRoot, Action<string>? log = null)
{
    public string AddonRoot { get; } = addonRoot;

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShaPattern();

    public bool Check(out VisionAddonLaunch? launch)
    {
        launch = null;
        var marker = Path.Combine(AddonRoot, "install.json");
        if (!File.Exists(marker))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(marker));
            var root = doc.RootElement;
            var python = root.TryGetProperty("python", out var p) ? p.GetString() : null;
            if (string.IsNullOrWhiteSpace(python) || Path.GetFullPath(python, AddonRoot) is not { } exe || !File.Exists(exe))
            {
                return false;
            }

            var args = root.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Select(e => e.GetString() ?? "").ToList()
                : ["-m", "portal_vision"];
            var work = root.TryGetProperty("worker_dir", out var w) && w.GetString() is { Length: > 0 } wd
                ? Path.GetFullPath(wd, AddonRoot)
                : Path.Combine(AddonRoot, "worker");
            var device = root.TryGetProperty("device", out var d) && d.GetString() is "cpu" ? "cpu" : "cuda";
            if (!Directory.Exists(work))
            {
                return false;
            }

            launch = new VisionAddonLaunch(exe, args, work, device);
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The models of one task (<c>caption</c> or <c>ocr</c>) whose folder passes the checks.</summary>
    public IReadOnlyList<VisionAddonModel> ListModels(string task)
    {
        var found = new List<VisionAddonModel>();
        foreach (var root in new[] { Path.Combine(AddonRoot, "models"), customModelsRoot })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            string[] folders;
            try
            {
                folders = Directory.GetDirectories(root);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            Array.Sort(folders, StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders)
            {
                if (Read(folder, task) is { } m && found.All(x => x.Info.Id != m.Info.Id))
                {
                    found.Add(m);
                }
            }
        }

        return found;
    }

    private VisionAddonModel? Read(string folder, string task)
    {
        var file = Path.Combine(folder, "model.json");
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var r = doc.RootElement;
            if (Str(r, "task") != task || Str(r, "engine") is not ("transformers" or "rapidocr" or "selftest"))
            {
                return null; // Another task, or a model of the face and embedding registry.
            }

            var id = Str(r, "id");
            if (id is null || !IdPattern().IsMatch(id) || !string.Equals(Path.GetFileName(folder), id, StringComparison.OrdinalIgnoreCase))
            {
                return Skip(folder, "its id is missing or does not match the folder name");
            }

            var names = new List<string>();
            if (r.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in files.EnumerateArray())
                {
                    var n = f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                    if (!IsPlainRelative(n) || !File.Exists(Path.Combine(folder, n!.Replace('/', Path.DirectorySeparatorChar))))
                    {
                        return Skip(folder, "a listed file is missing or not a plain relative path");
                    }

                    names.Add(n);
                }
            }

            if (names.Count > 0 && (Str(r, "sha256") is not { } sha || !ShaPattern().IsMatch(sha)))
            {
                return Skip(folder, "sha256 is missing or not 64 hex characters");
            }

            if (names.Count == 0 && Str(r, "engine") == "transformers")
            {
                return Skip(folder, "no files listed");
            }

            List<string>? languages = null;
            if (r.TryGetProperty("languages", out var l) && l.ValueKind == JsonValueKind.Array)
            {
                languages = [.. l.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length is > 0 and <= 16)];
            }

            var info = new VisionModelInfo
            {
                Id = id,
                Version = Str(r, "version") is { Length: > 0 and <= 32 } v ? v : "1",
                Task = task,
                LicenceClass = Str(r, "licence_class") == VisionLicenceClasses.CommercialOk ? VisionLicenceClasses.CommercialOk : VisionLicenceClasses.NonCommercial,
                Source = "custom",
                Languages = languages,
            };
            return new VisionAddonModel(info, folder);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Skip(folder, "model.json could not be read");
        }
    }

    private VisionAddonModel? Skip(string folder, string why)
    {
        var name = CrashPrivacy.CrashReportRedactor.ForThisPc().Redact(Path.GetFileName(folder));
        log?.Invoke($"Vision model folder '{name}' skipped: {why}.");
        return null;
    }

    private static string? Str(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool IsPlainRelative(string? name) =>
        !string.IsNullOrEmpty(name) && !Path.IsPathRooted(name) && !name.Contains(':', StringComparison.Ordinal)
        && name.Replace('\\', '/').Split('/').All(p => p.Length > 0 && p is not ("." or ".."));
}

/// <summary>
/// The caption and OCR workers of the personal build: one long-lived Python child (JSON lines) shared by both. Prompts, picture
/// paths, captions and recognised text are never logged. A packaged Host never creates it (<see cref="VisionAddonLocator"/>).
/// </summary>
public sealed class VisionAddon : IAsyncDisposable, IDisposable
{
    private readonly VisionAddonInstall _install;
    private readonly VisionAddonOptions _o;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Timer _idleTimer;
    private Process? _proc;
    private IDisposable? _containment;
    private DateTime _lastUse = DateTime.UtcNow;
    private bool _loaded;
    private int _disposed;
    private int _seq;

    public VisionAddon(VisionAddonInstall install, VisionAddonOptions? options = null)
    {
        _install = install;
        _o = options ?? new VisionAddonOptions();
        Captioner = new CaptionFacade(this);
        Ocr = new OcrFacade(this);
        _idleTimer = new Timer(_ => _ = IdleTickAsync(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public ICaptionWorker Captioner { get; }

    public IOcrWorker Ocr { get; }

    private string DetailFor(string task) =>
        _install.Check(out _) && _install.ListModels(task).Count > 0 ? VisionDetailStates.Ready : VisionDetailStates.NoModel;

    private sealed class CaptionFacade(VisionAddon owner) : ICaptionWorker, IDisposable
    {
        public void Dispose() => owner.Dispose();

        public string Detail => owner.DetailFor(VisionTasks.Caption);

        public IReadOnlyList<VisionModelInfo> ListModels() => owner.Detail(VisionTasks.Caption);

        public async Task<CaptionResponse> CaptionAsync(CaptionWork work, CancellationToken ct)
        {
            var (model, answer) = await owner.RunAsync(VisionTasks.Caption, work.ModelId, work.ImagePath, work.Style, work.Language, null, ct).ConfigureAwait(false);
            var text = answer.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            return new CaptionResponse { Model = new VisionModelRef { Id = model.Info.Id, Version = model.Info.Version }, Text = text };
        }
    }

    private sealed class OcrFacade(VisionAddon owner) : IOcrWorker, IDisposable
    {
        public void Dispose() => owner.Dispose();

        public string Detail => owner.DetailFor(VisionTasks.Ocr);

        public IReadOnlyList<VisionModelInfo> ListModels() => owner.Detail(VisionTasks.Ocr);

        public async Task<OcrResponse> RecogniseAsync(OcrWork work, CancellationToken ct)
        {
            var (model, answer) = await owner.RunAsync(VisionTasks.Ocr, work.ModelId, work.ImagePath, null, null, work.Languages, ct).ConfigureAwait(false);
            var lines = new List<OcrLine>();
            if (answer.TryGetProperty("lines", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var l in arr.EnumerateArray())
                {
                    var text = l.TryGetProperty("text", out var tx) ? tx.GetString() : null;
                    if (string.IsNullOrWhiteSpace(text) || !l.TryGetProperty("box", out var b) || b.ValueKind != JsonValueKind.Array || b.GetArrayLength() != 4)
                    {
                        continue;
                    }

                    lines.Add(new OcrLine { Text = text, Box = [.. b.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? (float)x.GetDouble() : 0f)] });
                }
            }

            return new OcrResponse
            {
                Model = new VisionModelRef { Id = model.Info.Id, Version = model.Info.Version },
                Text = string.Join('\n', lines.Select(l => l.Text)),
                Lines = lines,
            };
        }
    }

    private IReadOnlyList<VisionModelInfo> Detail(string task) => [.. _install.ListModels(task).Select(m => m.Info)];

    private async Task<(VisionAddonModel Model, JsonElement Answer)> RunAsync(string task, string? wanted, string imagePath, string? style, string? language,
        IReadOnlyList<string>? languages, CancellationToken ct)
    {
        var models = _install.ListModels(task);
        var model = wanted is { Length: > 0 } ? models.FirstOrDefault(m => m.Info.Id == wanted) : models.FirstOrDefault();
        if (model is null)
        {
            throw new ApiException(ErrorCodes.ModelNotInstalled, task == VisionTasks.Caption ? "No caption model is installed on this PC." : "No OCR model is installed on this PC.", "model");
        }

        if (!_install.Check(out var launch) || launch is null)
        {
            throw new ApiException(ErrorCodes.EngineMissing, "The vision add-on is not installed on this PC.");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _lastUse = DateTime.UtcNow;
            var seq = Interlocked.Increment(ref _seq);
            var proc = await EnsureStartedAsync(launch, ct).ConfigureAwait(false);
            await SendAsync(proc, BuildCommand(task, model, imagePath, style, language, languages), ct).ConfigureAwait(false);
            _loaded = true;
            using var reg = ct.Register(() => RequestCancel(proc, seq));
            var cap = task == VisionTasks.Caption ? _o.CaptionTimeout : _o.OcrTimeout;
            while (true)
            {
                JsonElement? ev;
                try
                {
                    ev = await ReadEventAsync(proc, CancellationToken.None, cap).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    StopWorker();
                    ct.ThrowIfCancellationRequested();
                    throw new ApiException(ErrorCodes.EngineRestarting, "The vision engine took too long and was restarted.");
                }

                if (ev is null)
                {
                    StopWorker();
                    ct.ThrowIfCancellationRequested();
                    throw new ApiException(ErrorCodes.EngineRestarting, "The vision engine stopped unexpectedly.");
                }

                var e = ev.Value;
                switch (e.GetProperty("event").GetString())
                {
                    case "result":
                        return (model, e.Clone());
                    case "cancelled":
                        throw new OperationCanceledException(ct);
                    case "error":
                        throw MapError(e.TryGetProperty("code", out var c) ? c.GetString() : null);
                }
            }
        }
        finally
        {
            _lastUse = DateTime.UtcNow;
            _gate.Release();
        }
    }

    private static ApiException MapError(string? code) => code switch
    {
        ErrorCodes.DecodeFailed => new ApiException(ErrorCodes.DecodeFailed, "The picture could not be read."),
        ErrorCodes.UnsupportedMedia => new ApiException(ErrorCodes.UnsupportedMedia, "That picture type is not supported."),
        ErrorCodes.RequestTooLarge => new ApiException(ErrorCodes.RequestTooLarge, "The picture is too large for this PC."),
        ErrorCodes.ModelNotInstalled => new ApiException(ErrorCodes.ModelNotInstalled, "That model is not installed on this PC.", "model"),
        ErrorCodes.EngineMissing => new ApiException(ErrorCodes.EngineMissing, "The vision add-on is not installed on this PC."),
        ErrorCodes.InsufficientMemory => new ApiException(ErrorCodes.InsufficientMemory, "This PC does not have enough free memory for that now."),
        _ => new ApiException(ErrorCodes.EngineError, "The vision engine failed on this PC."),
    };

    internal static string BuildCommand(string task, VisionAddonModel model, string imagePath, string? style, string? language, IReadOnlyList<string>? languages)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("op", task);
            w.WriteString("model", model.Info.Id);
            w.WriteString("model_dir", model.Folder);
            w.WriteString("image", imagePath);
            if (style is not null)
            {
                w.WriteString("style", style);
            }

            if (language is not null)
            {
                w.WriteString("language", language);
            }

            if (languages is { Count: > 0 })
            {
                w.WriteStartArray("languages");
                foreach (var l in languages)
                {
                    w.WriteStringValue(l);
                }

                w.WriteEndArray();
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private async Task<Process> EnsureStartedAsync(VisionAddonLaunch launch, CancellationToken ct)
    {
        if (_proc is { HasExited: false } alive)
        {
            return alive;
        }

        StopWorker();
        var psi = new ProcessStartInfo(launch.Exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = launch.WorkDir,
        };
        foreach (var a in launch.Args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PORTAL_VISION_DEVICE"] = launch.Device;
        if (_o.Threads > 0)
        {
            psi.Environment["OMP_NUM_THREADS"] = _o.Threads.ToString(CultureInfo.InvariantCulture);
        }

        if (_o.CudaVisibleDevices is { Length: > 0 } cuda)
        {
            psi.Environment["CUDA_VISIBLE_DEVICES"] = cuda;
        }

        foreach (var (k, v) in _o.Environment)
        {
            psi.Environment[k] = v;
        }

        var proc = new Process { StartInfo = psi };
        try
        {
            proc.Start();
        }
        catch (Win32Exception e)
        {
            proc.Dispose();
            var blocked = e.NativeErrorCode is 1260 or 4551 or 225;
            throw new ApiException(blocked ? ErrorCodes.EngineBlockedByWindows : ErrorCodes.EngineMissing, blocked
                ? "Windows blocked the vision engine from starting on this PC."
                : "The vision add-on did not start.");
        }
        catch (InvalidOperationException)
        {
            proc.Dispose();
            throw new ApiException(ErrorCodes.EngineMissing, "The vision add-on did not start.");
        }

        _proc = proc;
        try
        {
            proc.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
        }

        try
        {
            _containment = _o.Contain?.Invoke(proc);
        }
        catch (Exception e) when (e is Win32Exception or PlatformNotSupportedException)
        {
            StopWorker();
            throw new ApiException(ErrorCodes.EngineMissing, "The vision add-on could not be contained.");
        }

        _ = Task.Run(async () =>
        {
            try
            {
                while (await proc.StandardError.ReadLineAsync().ConfigureAwait(false) is not null)
                {
                    // Drained so the child never blocks; the lines can hold request details, so they are not kept or logged.
                }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
            {
            }
        }, CancellationToken.None);

        try
        {
            var first = await ReadEventAsync(proc, ct, _o.ReadyTimeout).ConfigureAwait(false);
            if (first is null || first.Value.GetProperty("event").GetString() != "ready")
            {
                StopWorker();
                throw new ApiException(ErrorCodes.EngineMissing, "The vision add-on did not start correctly.");
            }
        }
        catch (TimeoutException)
        {
            StopWorker();
            throw new ApiException(ErrorCodes.EngineMissing, "The vision add-on took too long to start.");
        }

        _loaded = false;
        return proc;
    }

    private static async Task SendAsync(Process proc, string line, CancellationToken ct)
    {
        try
        {
            await proc.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
            throw new ApiException(ErrorCodes.EngineRestarting, "The vision engine stopped unexpectedly.");
        }
    }

    private static async Task<JsonElement?> ReadEventAsync(Process proc, CancellationToken ct, TimeSpan? timeout = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout is { } t)
        {
            cts.CancelAfter(t);
        }

        while (true)
        {
            string? line;
            try
            {
                line = await proc.StandardOutput.ReadLineAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException();
            }

            if (line is null)
            {
                return null;
            }

            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("event", out _))
                {
                    return doc.RootElement.Clone();
                }
            }
            catch (JsonException)
            {
            }
        }
    }

    private void RequestCancel(Process proc, int seq)
    {
        try
        {
            proc.StandardInput.WriteLine("{\"op\":\"cancel\"}");
            proc.StandardInput.Flush();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(_o.CancelGrace).ConfigureAwait(false);
            if (!_gate.Wait(0))
            {
                if (ReferenceEquals(_proc, proc) && Volatile.Read(ref _seq) == seq)
                {
                    KillQuietly(proc);
                }
            }
            else
            {
                _gate.Release();
            }
        });
    }

    private static void KillQuietly(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
        }
    }

    private async Task IdleTickAsync()
    {
        if (Volatile.Read(ref _disposed) != 0 || !await _gate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var idle = DateTime.UtcNow - _lastUse;
            if (_proc is not { HasExited: false } p)
            {
                return;
            }

            if (idle >= _o.QuitAfterIdle)
            {
                StopWorker();
            }
            else if (idle >= _o.UnloadAfterIdle && _loaded)
            {
                await SendAsync(p, "{\"op\":\"unload\"}", CancellationToken.None).ConfigureAwait(false);
                await ReadEventAsync(p, CancellationToken.None, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                _loaded = false;
            }
        }
        catch (Exception e) when (e is ApiException or TimeoutException or IOException or InvalidOperationException)
        {
            StopWorker();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Stops only the worker this object started, by its process handle.</summary>
    private void StopWorker()
    {
        var p = _proc;
        _proc = null;
        _loaded = false;
        if (p is not null)
        {
            KillQuietly(p);
            p.Dispose();
        }

        _containment?.Dispose();
        _containment = null;
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _idleTimer.DisposeAsync().ConfigureAwait(false);
        StopWorker();
    }
}
