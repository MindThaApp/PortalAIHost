using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.HomeLab;

/// <summary>What <see cref="HomeLabStore.Load"/> found.</summary>
public enum HomeLabLoadState
{
    /// <summary>No file yet: an empty list.</summary>
    Missing,

    Loaded,

    /// <summary>The file could not be used (not JSON, a secret-looking field, an invalid service). It is left untouched.</summary>
    Rejected,
}

public sealed record HomeLabLoadResult(HomeLabLoadState State, IReadOnlyList<HomeLabService> Services, string? Error)
{
    public static HomeLabLoadResult Empty { get; } = new(HomeLabLoadState.Missing, [], null);
}

/// <summary>
/// Reads and writes <c>homelab.json</c> in the host data folder, and nothing else. A write goes to a temp file in the
/// same folder and then replaces the target in one step, so a failed write leaves the old file as it was. Fields this
/// version does not know are kept. A secret-looking field name is refused on load and on save.
/// </summary>
public sealed class HomeLabStore
{
    public const string FileName = "homelab.json";
    public const int CurrentVersion = 1;
    public const int MaxServices = 200;
    private const long MaxFileBytes = 1024 * 1024;

    private static readonly HashSet<string> KnownServiceFields = new(StringComparer.Ordinal)
    {
        "id", "name", "group", "probe", "address", "port", "expect_text", "outside_home",
    };

    private readonly Action<string, byte[]> _write;
    private readonly Lock _gate = new();
    private JsonObject? _topExtra;

    public HomeLabStore(string dataRoot, Action<string, byte[]>? write = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataRoot);
        Path = System.IO.Path.Combine(dataRoot, FileName);
        _write = write ?? ((path, bytes) => AtomicFile.WriteAllBytes(path, bytes));
    }

    public string Path { get; }

    public HomeLabLoadResult Load()
    {
        lock (_gate)
        {
            if (!File.Exists(Path))
            {
                _topExtra = null;
                return HomeLabLoadResult.Empty;
            }

            try
            {
                var info = new FileInfo(Path);
                if (info.Length > MaxFileBytes)
                {
                    return Rejected("The HomeLab file is too large.");
                }

                var node = JsonNode.Parse(File.ReadAllBytes(Path), new JsonNodeOptions { PropertyNameCaseInsensitive = false },
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (node is not JsonObject root)
                {
                    return Rejected("The HomeLab file is not in the expected format.");
                }

                if (HomeLabSecrets.FindSecretName(root) is { } bad)
                {
                    return Rejected($"The HomeLab file has a field called \"{bad}\". HomeLab does not store secrets, so the file was not read.");
                }

                var services = new List<HomeLabService>();
                if (root["services"] is JsonArray array)
                {
                    foreach (var item in array)
                    {
                        if (item is not JsonObject obj)
                        {
                            return Rejected("The HomeLab file is not in the expected format.");
                        }

                        var s = FromJson(obj);
                        s.Validate();
                        services.Add(s);
                    }
                }
                else if (root.ContainsKey("services"))
                {
                    return Rejected("The HomeLab file is not in the expected format.");
                }

                if (services.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != services.Count)
                {
                    return Rejected("Two services in the HomeLab file share an id.");
                }

                var extra = new JsonObject();
                foreach (var (name, value) in root)
                {
                    if (name is not ("version" or "services"))
                    {
                        extra[name] = value?.DeepClone();
                    }
                }

                _topExtra = extra.Count > 0 ? extra : null;
                return new HomeLabLoadResult(HomeLabLoadState.Loaded, services, null);
            }
            catch (HomeLabException ex)
            {
                return Rejected(ex.Message);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                return Rejected("The HomeLab file could not be read.");
            }
        }
    }

    /// <summary>
    /// Validates every service and writes the list. Throws <see cref="HomeLabException"/> (nothing written) when a
    /// service or a field is not allowed; an I/O failure leaves the old file as it was and is rethrown.
    /// </summary>
    public void Save(IReadOnlyList<HomeLabService> services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Count > MaxServices)
        {
            throw new HomeLabException($"HomeLab keeps up to {MaxServices} services.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in services)
        {
            s.Validate();
            if (!ids.Add(s.Id))
            {
                throw new HomeLabException("Two services share an id.");
            }
        }

        lock (_gate)
        {
            var root = new JsonObject();
            if (_topExtra is not null)
            {
                foreach (var (name, value) in _topExtra)
                {
                    root[name] = value?.DeepClone();
                }
            }

            if (HomeLabSecrets.FindSecretName(root) is { } bad)
            {
                throw new HomeLabException($"The field \"{bad}\" looks like a secret. HomeLab does not store secrets.");
            }

            root["version"] = CurrentVersion;
            var array = new JsonArray();
            foreach (var s in services)
            {
                array.Add((JsonNode?)ToJson(s));
            }

            root["services"] = array;
            var bytes = Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            _write(Path, bytes);
        }
    }

    private static HomeLabLoadResult Rejected(string error) => new(HomeLabLoadState.Rejected, [], error);

    private static HomeLabService FromJson(JsonObject obj)
    {
        var s = new HomeLabService
        {
            Id = Text(obj, "id"),
            Name = Text(obj, "name"),
            Group = Text(obj, "group"),
            Probe = Text(obj, "probe") is { Length: > 0 } p ? p : HomeLabProbeKinds.Http,
            Address = Text(obj, "address"),
            ExpectText = Text(obj, "expect_text") is { Length: > 0 } t ? t : null,
            OutsideHome = obj["outside_home"] is JsonValue ov && ov.TryGetValue<bool>(out var b) && b,
        };
        if (obj["port"] is JsonValue pv && pv.TryGetValue<int>(out var port))
        {
            s.Port = port;
        }

        var extra = new JsonObject();
        foreach (var (name, value) in obj)
        {
            if (!KnownServiceFields.Contains(name))
            {
                extra[name] = value?.DeepClone();
            }
        }

        s.Extra = extra.Count > 0 ? extra : null;
        return s;
    }

    private static string Text(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";

    private static JsonObject ToJson(HomeLabService s)
    {
        var o = new JsonObject
        {
            ["id"] = s.Id,
            ["name"] = s.Name,
            ["group"] = s.Group,
            ["probe"] = s.Probe,
            ["address"] = s.Address,
        };
        if (s.Port is { } port)
        {
            o["port"] = port;
        }

        if (!string.IsNullOrEmpty(s.ExpectText))
        {
            o["expect_text"] = s.ExpectText;
        }

        if (s.OutsideHome)
        {
            o["outside_home"] = true;
        }

        if (s.Extra is not null)
        {
            foreach (var (name, value) in s.Extra)
            {
                o[name] = value?.DeepClone();
            }
        }

        return o;
    }
}
