using System.Text.Json;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Music;

/// <summary>How to start the add-on's worker, read from its install marker.</summary>
public sealed record MusicAddonLaunch(string Exe, IReadOnlyList<string> Args, string WorkDir, string Device);

/// <summary>A model folder that passed the cheap checks, with the folder the worker is told to load.</summary>
public sealed record MusicAddonModel(MusicModel Model, string Folder);

/// <summary>
/// Reads the personal build's music add-on folder: <c>install.json</c> and each model's <c>model.json</c>. Read only: nothing
/// here writes, moves or deletes. Hashing the weights is the worker's job (once, on first use).
/// </summary>
public sealed partial class MusicAddonInstall(string addonRoot, string? customModelsRoot, Action<string>? log = null)
{
    public const string MarkerFileName = "install.json";
    public const string ModelFileName = "model.json";

    public string AddonRoot { get; } = addonRoot;

    public string ModelsDir => Path.Combine(AddonRoot, "models");

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShaPattern();

    public MusicWorkerCheck Check(out MusicAddonLaunch? launch)
    {
        launch = null;
        var marker = Path.Combine(AddonRoot, MarkerFileName);
        if (!File.Exists(marker))
        {
            return new MusicWorkerCheck(false, "The music add-on is not installed.");
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(marker));
            var root = doc.RootElement;
            var python = root.TryGetProperty("python", out var p) ? p.GetString() : null;
            if (string.IsNullOrWhiteSpace(python))
            {
                return new MusicWorkerCheck(false, "The install marker names no Python program.");
            }

            var exe = Path.GetFullPath(python, AddonRoot);
            if (!File.Exists(exe))
            {
                return new MusicWorkerCheck(false, "The add-on's Python program is missing.");
            }

            var args = new List<string>();
            if (root.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array)
            {
                args.AddRange(a.EnumerateArray().Select(e => e.GetString() ?? string.Empty));
            }
            else
            {
                args.AddRange(["-m", "portal_music"]);
            }

            var work = root.TryGetProperty("worker_dir", out var w) && w.GetString() is { Length: > 0 } wd
                ? Path.GetFullPath(wd, AddonRoot)
                : Path.Combine(AddonRoot, "worker");
            if (!Directory.Exists(work))
            {
                return new MusicWorkerCheck(false, "The add-on's worker folder is missing.");
            }

            var device = root.TryGetProperty("device", out var d) && d.GetString() is { Length: > 0 } dv ? dv.ToLowerInvariant() : "cuda";
            if (device is not ("cuda" or "cpu"))
            {
                return new MusicWorkerCheck(false, "The install marker names an unknown device.");
            }

            launch = new MusicAddonLaunch(exe, args, work, device);
            return new MusicWorkerCheck(true);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return new MusicWorkerCheck(false, "The install marker could not be read.");
        }
    }

    /// <summary>The models whose folder passes the cheap checks. A folder that fails one is skipped with a log line.</summary>
    public IReadOnlyList<MusicAddonModel> ListModels()
    {
        var found = new List<MusicAddonModel>();
        foreach (var root in new[] { ModelsDir, customModelsRoot })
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
                if (ReadModel(folder) is { } m && found.All(x => x.Model.Id != m.Model.Id))
                {
                    found.Add(m);
                }
            }
        }

        return found;
    }

    private MusicAddonModel? ReadModel(string folder)
    {
        var file = Path.Combine(folder, ModelFileName);
        if (!File.Exists(file))
        {
            return null; // Other custom models (vision and so on) share the custom folder.
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var r = doc.RootElement;
            var id = Str(r, "id");
            var kind = Str(r, "kind") ?? (Str(r, "task") == "stems" ? MusicModelKinds.Stems : null);
            if (kind is not (MusicModelKinds.Music or MusicModelKinds.Stems))
            {
                return null; // Not a music model (a vision model's task is not ours).
            }

            if (id is null || !IdPattern().IsMatch(id) || !string.Equals(Path.GetFileName(folder), id, StringComparison.OrdinalIgnoreCase))
            {
                return Skip(folder, "its id is missing or does not match the folder name");
            }

            if (Str(r, "sha256") is not { } sha || !ShaPattern().IsMatch(sha))
            {
                return Skip(folder, "sha256 is missing or not 64 hex characters");
            }

            if (!r.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array || files.GetArrayLength() == 0)
            {
                return Skip(folder, "no files listed");
            }

            long size = 0;
            foreach (var f in files.EnumerateArray())
            {
                var name = f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                if (!IsPlainRelative(name))
                {
                    return Skip(folder, "a listed file name is not a plain relative path");
                }

                var path = Path.Combine(folder, name!.Replace('/', Path.DirectorySeparatorChar));
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    return Skip(folder, "a listed file is missing");
                }

                size += info.Length;
            }

            var supports = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (r.TryGetProperty("supports", out var s) && s.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in s.EnumerateObject())
                {
                    if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        supports[prop.Name] = prop.Value.GetBoolean();
                    }
                }
            }

            var music = kind == MusicModelKinds.Music;
            if (supports.Count == 0)
            {
                foreach (var name in music ? new[] { "generate" } : StemNames.Four.ToArray())
                {
                    supports[name] = true;
                }
            }

            var licence = Str(r, "licence_class") == MusicLicenceClasses.CommercialOk ? MusicLicenceClasses.CommercialOk : MusicLicenceClasses.NonCommercial;
            var model = new MusicModel(id, Str(r, "name") ?? id, kind, licence, "custom", music ? MusicLimits.MaxDurationS : MusicLimits.MaxStemsSourceS,
                supports, size, music ? 0.4 : 0.1);
            return new MusicAddonModel(model, folder);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Skip(folder, "model.json could not be read");
        }
    }

    private MusicAddonModel? Skip(string folder, string why)
    {
        var name = CrashPrivacy.CrashReportRedactor.ForThisPc().Redact(Path.GetFileName(folder));
        log?.Invoke($"Music model folder '{name}' skipped: {why}.");
        return null;
    }

    private static string? Str(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static bool IsPlainRelative(string? name)
    {
        if (string.IsNullOrEmpty(name) || Path.IsPathRooted(name) || name.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        return name.Replace('\\', '/').Split('/').All(p => p.Length > 0 && p is not ("." or ".."));
    }
}
