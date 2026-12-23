using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Core.Backends;

/// <summary>
/// Reads the user's own "Works with" profiles: small JSON files in <c>works-with</c> inside the Host's data folder.
/// A profile is data only. It goes through the same <see cref="BackendProfileValidator"/> as a built-in one, probes
/// 127.0.0.1 only, and nothing in it is ever executed. A file that is too big, not valid JSON, has an unknown field or
/// fails validation is skipped, and the log line names the file and the field, never the content. Files are only read.
/// </summary>
public static class CustomBackendProfiles
{
    public const string FolderName = "works-with";
    public const int MaxFiles = 32;
    public const long MaxFileBytes = 16 * 1024;

    private static readonly HashSet<string> TopFields = new(StringComparer.Ordinal)
    {
        "id", "name", "probe_host", "probe_ports", "fingerprint", "version", "models_path", "chat_path",
        "embeddings_path", "detail_kind", "detail_path", "auth", "embeddings", "notes", "gateway",
    };

    /// <summary>Loads and validates the profiles under <paramref name="dataRoot"/>. Never throws.</summary>
    public static IReadOnlyList<BackendProfile> Load(string dataRoot, Action<string>? log = null)
    {
        var result = new List<BackendProfile>();
        string[] files;
        try
        {
            var folder = Path.Combine(dataRoot, FolderName);
            if (!Directory.Exists(folder))
            {
                return result;
            }

            files = Directory.GetFiles(folder, "*.json");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return result;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(BuiltInProfiles.BuiltIn.Select(p => p.Id), StringComparer.Ordinal);
        foreach (var file in files.Take(MaxFiles))
        {
            var name = Path.GetFileName(file);
            try
            {
                if (new FileInfo(file).Length > MaxFileBytes)
                {
                    log?.Invoke($"custom profile {name}: too big, skipped");
                    continue;
                }

                var profile = Parse(File.ReadAllBytes(file), out var problem);
                if (profile is null)
                {
                    log?.Invoke($"custom profile {name}: {problem}, skipped");
                    continue;
                }

                var errors = BackendProfileValidator.Validate(profile);
                if (errors.Count > 0)
                {
                    log?.Invoke($"custom profile {name}: invalid {errors[0]}, skipped");
                    continue;
                }

                if (!seen.Add(profile.Id))
                {
                    log?.Invoke($"custom profile {name}: id already used, skipped");
                    continue;
                }

                result.Add(profile);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log?.Invoke($"custom profile {name}: unreadable, skipped");
            }
        }

        return result;
    }

    /// <summary>Parses one profile file. Null when the JSON is not an object of the known shape; the profile still has to be validated.</summary>
    public static BackendProfile? Parse(ReadOnlySpan<byte> json, out string problem)
    {
        problem = "not a profile";
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var prop in root.EnumerateObject())
            {
                if (!TopFields.Contains(prop.Name))
                {
                    problem = "unknown field " + (prop.Name.Length <= 24 && BackendText.IsDisplaySafe(prop.Name) ? prop.Name : "?");
                    return null;
                }
            }

            var id = Str(root, "id");
            var name = Str(root, "name");
            if (id is null || name is null)
            {
                problem = "id and name are required";
                return null;
            }

            var ports = new List<int>();
            if (root.TryGetProperty("probe_ports", out var portsEl))
            {
                if (portsEl.ValueKind != JsonValueKind.Array || portsEl.GetArrayLength() > 8)
                {
                    problem = "probe_ports";
                    return null;
                }

                foreach (var p in portsEl.EnumerateArray())
                {
                    if (p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var port))
                    {
                        problem = "probe_ports";
                        return null;
                    }

                    ports.Add(port);
                }
            }

            BackendFingerprint? fingerprint = null;
            if (root.TryGetProperty("fingerprint", out var fp))
            {
                if (fp.ValueKind != JsonValueKind.Object || !OnlyFields(fp, "path", "match_text", "json_key") || Str(fp, "path") is not { } fpPath)
                {
                    problem = "fingerprint";
                    return null;
                }

                fingerprint = new BackendFingerprint(fpPath, Str(fp, "match_text"), Str(fp, "json_key"));
            }

            BackendVersionProbe? version = null;
            if (root.TryGetProperty("version", out var vp))
            {
                if (vp.ValueKind != JsonValueKind.Object || !OnlyFields(vp, "path", "json_key") || Str(vp, "path") is not { } vPath || Str(vp, "json_key") is not { } vKey)
                {
                    problem = "version";
                    return null;
                }

                version = new BackendVersionProbe(vPath, vKey);
            }

            var detail = BackendDetailKind.None;
            switch (Str(root, "detail_kind"))
            {
                case null or "none":
                    break;
                case "ollama_show":
                    detail = BackendDetailKind.OllamaShow;
                    break;
                case "lmstudio_v0":
                    detail = BackendDetailKind.LmStudioV0;
                    break;
                default:
                    problem = "detail_kind";
                    return null;
            }

            return new BackendProfile
            {
                Id = id,
                Name = name,
                ProbeHost = Str(root, "probe_host") ?? "127.0.0.1",
                ProbePorts = ports,
                Fingerprint = fingerprint,
                Version = version,
                ModelsPath = Str(root, "models_path") ?? "/v1/models",
                ChatPath = Str(root, "chat_path") ?? "/v1/chat/completions",
                EmbeddingsPath = Str(root, "embeddings_path") ?? "/v1/embeddings",
                DetailKind = detail,
                DetailPath = Str(root, "detail_path"),
                Auth = Str(root, "auth") ?? BackendAuthKinds.None,
                EmbeddingSupport = Bool(root, "embeddings"),
                Notes = Str(root, "notes"),
                Gateway = Bool(root, "gateway"),
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: a text with broken characters. It parses, and only reading it fails.
            problem = "not valid JSON";
            return null;
        }
    }

    private static bool OnlyFields(JsonElement obj, params string[] allowed)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (Array.IndexOf(allowed, prop.Name) < 0)
            {
                return false;
            }
        }

        return true;
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
