using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Engine.Vision;

/// <summary>A vision model this host knows: built in (pinned in engine/vision.lock.json) or the owner's custom one.</summary>
public sealed record VisionModel(
    string Id,
    string Version,
    string Task,
    int? Dim,
    string LicenceClass,
    string Source,
    string Path,
    string? Sha256 = null,
    long Size = 0)
{
    public IReadOnlyList<string>? Languages { get; init; }

    public VisionModelInfo ToInfo() => new()
    {
        Languages = Languages is null ? null : [.. Languages],
        Id = Id,
        Version = Version,
        Task = Task,
        Dim = Dim,
        LicenceClass = LicenceClass,
        Source = Source,
    };
}

/// <summary>A built-in model file as pinned in engine/vision.lock.json (the lock file and this list are checked against each other by a test).</summary>
public sealed record BuiltInVisionModel(string Id, string Version, string Task, int? Dim, string File, string Sha256, long Size, string LicenceClass);

/// <summary>
/// The vision models of this PC. Built-in models are files in the host's own vision-models folder (fetched by
/// scripts\fetch-vision.ps1 and staged by the build scripts); a file counts only when its size matches the pin, and its
/// SHA-256 is checked before its first use. Custom models come from the folder named by the PORTAL_CUSTOM_MODELS
/// environment variable (the owner's own, never copied, never shipped): each subfolder holds a strict model.json and one
/// .onnx file inside that subfolder. Anything that does not pass the checks is skipped. Nothing here writes a file.
/// </summary>
public sealed partial class VisionModelRegistry
{
    public const string CustomModelsVariable = "PORTAL_CUSTOM_MODELS";
    public const string SourceCatalogue = "catalogue";
    public const string SourceCustom = "custom";
    public const string DetectorId = "yunet-2023mar";
    public const string DefaultFaceId = "sface-2021dec";

    /// <summary>
    /// SFace is listed as non_commercial until the owner clears its training-data chain (MS-Celeb-1M); see
    /// engine/vision.lock.json (licence_review) and scripts\check-vision-licences.ps1.
    /// </summary>
    public static readonly IReadOnlyList<BuiltInVisionModel> BuiltIn =
    [
        new(DetectorId, "2023mar", VisionTasks.FaceDetect, null, "face_detection_yunet_2023mar.onnx",
            "8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4", 232589, VisionLicenceClasses.CommercialOk),
        new(DefaultFaceId, "2021dec", VisionTasks.Face, 128, "face_recognition_sface_2021dec.onnx",
            "0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79", 38696353, VisionLicenceClasses.NonCommercial),
    ];

    private static readonly HashSet<string> CustomKeys = new(StringComparer.Ordinal)
    {
        "id", "version", "task", "dim", "licence_class", "file", "languages",
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9 ._()-]{0,99}\\.onnx$", RegexOptions.CultureInvariant)]
    private static partial Regex FilePattern();

    [GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$", RegexOptions.CultureInvariant)]
    private static partial Regex LanguagePattern();

    private readonly string? _builtInFolder;
    private readonly string? _customFolder;
    private readonly Action<string>? _log;
    private readonly Dictionary<string, (long Size, DateTime Write)> _verified = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    public VisionModelRegistry(string? builtInFolder, string? customFolder, Action<string>? log = null)
    {
        _builtInFolder = string.IsNullOrWhiteSpace(builtInFolder) ? null : builtInFolder;
        _customFolder = string.IsNullOrWhiteSpace(customFolder) ? null : customFolder;
        _log = log;
    }

    /// <summary>The custom folder from the environment variable, or null.</summary>
    public static string? CustomFolderFromEnvironment(Func<string, string?> env)
    {
        ArgumentNullException.ThrowIfNull(env);
        var v = env(CustomModelsVariable);
        return string.IsNullOrWhiteSpace(v) || !System.IO.Path.IsPathFullyQualified(v.Trim()) ? null : v.Trim();
    }

    /// <summary>Every usable model now, built-in first.</summary>
    public IReadOnlyList<VisionModel> List()
    {
        var list = new List<VisionModel>();
        if (_builtInFolder is { } dir)
        {
            foreach (var b in BuiltIn)
            {
                var path = System.IO.Path.Combine(dir, b.File);
                try
                {
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length == b.Size && !fi.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        list.Add(new VisionModel(b.Id, b.Version, b.Task, b.Dim, b.LicenceClass, SourceCatalogue, path, b.Sha256, b.Size));
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        foreach (var c in ListCustom())
        {
            if (list.All(m => m.Id != c.Id))
            {
                list.Add(c);
            }
        }

        return list;
    }

    public VisionModel? Find(string id) => List().FirstOrDefault(m => m.Id == id);

    /// <summary>
    /// Throws when a built-in model file does not have its pinned SHA-256. A file that passed is not hashed again until
    /// its size or write time changes.
    /// </summary>
    public void Verify(VisionModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Sha256 is not { } want)
        {
            return;
        }

        var fi = new FileInfo(model.Path);
        lock (_sync)
        {
            if (_verified.TryGetValue(model.Path, out var seen) && seen == (fi.Length, fi.LastWriteTimeUtc))
            {
                return;
            }
        }

        string got;
        using (var fs = new FileStream(model.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            got = Convert.ToHexStringLower(SHA256.HashData(fs));
        }

        if (!string.Equals(got, want, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("A vision model file does not match its pinned checksum.");
        }

        lock (_sync)
        {
            _verified[model.Path] = (fi.Length, fi.LastWriteTimeUtc);
        }
    }

    private List<VisionModel> ListCustom()
    {
        var list = new List<VisionModel>();
        if (_customFolder is not { } root)
        {
            return list;
        }

        string[] dirs;
        try
        {
            if (!Directory.Exists(root))
            {
                return list; // Missing: ignored.
            }

            dirs = Directory.GetDirectories(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return list;
        }

        foreach (var d in dirs.Order(StringComparer.OrdinalIgnoreCase))
        {
            var (model, reason) = ValidateCustom(d);
            if (model is not null)
            {
                list.Add(model);
            }
            else
            {
                _log?.Invoke("A custom vision model folder was skipped: " + reason);
            }
        }

        return list;
    }

    /// <summary>Checks one custom model folder. Returns the model, or null and why (the reason never names a path).</summary>
    public static (VisionModel? Model, string Reason) ValidateCustom(string folder)
    {
        try
        {
            var dir = new DirectoryInfo(System.IO.Path.GetFullPath(folder));
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return (null, "the folder is missing or a link");
            }

            var jsonFile = new FileInfo(System.IO.Path.Combine(dir.FullName, "model.json"));
            if (!jsonFile.Exists || jsonFile.Attributes.HasFlag(FileAttributes.ReparsePoint) || jsonFile.Length > 64 * 1024)
            {
                return (null, "model.json is missing, a link or too large");
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(jsonFile.FullName));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, "model.json is not an object");
            }

            foreach (var p in root.EnumerateObject())
            {
                if (!CustomKeys.Contains(p.Name))
                {
                    return (null, "model.json has an unknown key");
                }
            }

            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            var id = Str("id");
            if (id is null || !IdPattern().IsMatch(id) || BuiltIn.Any(b => b.Id == id))
            {
                return (null, "id is missing, not of [a-z0-9._-] (1-64), or taken by a built-in model");
            }

            var version = Str("version");
            if (version is null || !VersionPattern().IsMatch(version))
            {
                return (null, "version is missing or not of [A-Za-z0-9._-] (1-32)");
            }

            var task = Str("task");
            if (task is not (VisionTasks.Embed or VisionTasks.Face))
            {
                return (null, "task must be embed or face");
            }

            if (!root.TryGetProperty("dim", out var dimEl) || dimEl.ValueKind != JsonValueKind.Number || !dimEl.TryGetInt32(out var dim) || dim is < 1 or > 4096)
            {
                return (null, "dim must be a whole number from 1 to 4096");
            }

            var licence = Str("licence_class");
            if (licence is not (VisionLicenceClasses.CommercialOk or VisionLicenceClasses.NonCommercial))
            {
                return (null, "licence_class must be commercial_ok or non_commercial");
            }

            if (root.TryGetProperty("languages", out var langs) &&
                (langs.ValueKind != JsonValueKind.Array || langs.GetArrayLength() > 64 ||
                 langs.EnumerateArray().Any(l => l.ValueKind != JsonValueKind.String || !LanguagePattern().IsMatch(l.GetString()!))))
            {
                return (null, "languages must be a list of language tags");
            }

            string fileName;
            if (root.TryGetProperty("file", out var fileEl))
            {
                fileName = fileEl.ValueKind == JsonValueKind.String ? fileEl.GetString()! : "";
            }
            else
            {
                var onnx = dir.GetFiles("*.onnx");
                if (onnx.Length != 1)
                {
                    return (null, "the folder must hold exactly one .onnx file (or name it in file)");
                }

                fileName = onnx[0].Name;
            }

            if (!FilePattern().IsMatch(fileName) || fileName.Contains("..", StringComparison.Ordinal))
            {
                return (null, "file must be a plain .onnx file name inside the folder");
            }

            var model = new FileInfo(System.IO.Path.Combine(dir.FullName, fileName));
            var full = System.IO.Path.GetFullPath(model.FullName);
            if (!string.Equals(System.IO.Path.GetDirectoryName(full), dir.FullName.TrimEnd(System.IO.Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                return (null, "the model file is outside its folder");
            }

            if (!model.Exists || model.Attributes.HasFlag(FileAttributes.ReparsePoint) || model.Length == 0 || model.Length > 4L * 1024 * 1024 * 1024)
            {
                return (null, "the model file is missing, a link, empty or over 4 GB");
            }

            List<string>? languages = root.TryGetProperty("languages", out var l2) ? [.. l2.EnumerateArray().Select(x => x.GetString()!)] : null;
            return (new VisionModel(id, version, task, dim, licence, SourceCustom, full) { Languages = languages }, "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return (null, "the folder could not be read (" + e.GetType().Name + ")");
        }
    }
}
