using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Core.Backends;

/// <summary>How a profile recognises its app: a GET on <see cref="Path"/> whose answer contains a text or a JSON key.</summary>
public sealed record BackendFingerprint(string Path, string? MatchText = null, string? JsonKey = null);

/// <summary>Where a profile reads the app's version: a GET on <see cref="Path"/> answering JSON with <see cref="JsonKey"/>.</summary>
public sealed record BackendVersionProbe(string Path, string JsonKey);

/// <summary>How a profile reads per-model detail (capabilities, context length, loaded state) beyond <c>/v1/models</c>.</summary>
public enum BackendDetailKind
{
    /// <summary>Only <c>/v1/models</c>: every capability stays unknown unless the user ticks it.</summary>
    None,

    /// <summary>Ollama: <c>POST /api/show</c> per model (capabilities list, <c>*.context_length</c>).</summary>
    OllamaShow,

    /// <summary>LM Studio: <c>GET /api/v0/models</c> (type, state, max_context_length, capabilities).</summary>
    LmStudioV0,
}

/// <summary>
/// Describes how to recognise and read one local app that speaks the OpenAI API (docs/design/external-backends.md
/// section 8.1). A profile is data only: it cannot change the loopback rule, the dropped-unknown-fields rule or the
/// per-app grant, and nothing in it is ever executed. Version 1 ships the built-in list only.
/// </summary>
public sealed record BackendProfile
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Always 127.0.0.1: probes never go anywhere else.</summary>
    public string ProbeHost { get; init; } = "127.0.0.1";
    public IReadOnlyList<int> ProbePorts { get; init; } = [];
    public BackendFingerprint? Fingerprint { get; init; }
    public BackendVersionProbe? Version { get; init; }
    public string ModelsPath { get; init; } = "/v1/models";
    public string ChatPath { get; init; } = "/v1/chat/completions";
    public string EmbeddingsPath { get; init; } = "/v1/embeddings";
    public BackendDetailKind DetailKind { get; init; } = BackendDetailKind.None;
    public string? DetailPath { get; init; }

    /// <summary>A <see cref="BackendAuthKinds"/> value.</summary>
    public string Auth { get; init; } = BackendAuthKinds.None;
    public bool EmbeddingSupport { get; init; }
    public string? Notes { get; init; }

    /// <summary>
    /// A gateway app (for example Open WebUI) may forward a request to an online service. Its models are marked
    /// <c>serves_from: gateway</c>, and requests that must stay on this PC are refused.
    /// </summary>
    public bool Gateway { get; init; }
}

/// <summary>The profiles that ship with the host (docs/design/external-backends.md section 8).</summary>
public static class BuiltInProfiles
{
    /// <summary>The "OpenAI-compatible server" profile: no fingerprint, no ports, the user types the address.</summary>
    public const string GenericId = "openai";

    public static BackendProfile Ollama { get; } = new()
    {
        Id = "ollama",
        Name = "Ollama",
        ProbePorts = [11434],
        Fingerprint = new BackendFingerprint("/", MatchText: "Ollama is running"),
        Version = new BackendVersionProbe("/api/version", "version"),
        DetailKind = BackendDetailKind.OllamaShow,
        DetailPath = "/api/show",
        Auth = BackendAuthKinds.None,
        EmbeddingSupport = true,
        Notes = "Uses the models already pulled in Ollama.",
    };

    public static BackendProfile LmStudio { get; } = new()
    {
        Id = "lmstudio",
        Name = "LM Studio",
        ProbePorts = [1234],
        Fingerprint = new BackendFingerprint("/api/v0/models", JsonKey: "data"),
        DetailKind = BackendDetailKind.LmStudioV0,
        DetailPath = "/api/v0/models",
        Auth = BackendAuthKinds.None,
        EmbeddingSupport = true,
        Notes = "Start the local server in LM Studio. A model must be loaded, or just-in-time loading turned on.",
    };

    public static BackendProfile Jan { get; } = new()
    {
        Id = "jan",
        Name = "Jan",
        ProbePorts = [1337],
        Fingerprint = new BackendFingerprint("/v1/models", JsonKey: "data"),
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = false,
        Notes = "Start the local API server in Jan. Add its API key when one is set there.",
    };

    // Waves 2 and 3: facts and sources in docs/design/works-with-wave2-verified.md. Only the OpenAI layer is used.

    /// <summary>llama.cpp's own server. 9931 is the current default, 8080 the older one (shared with LocalAI).</summary>
    public static BackendProfile LlamaCpp { get; } = new()
    {
        Id = "llamacpp",
        Name = "llama.cpp",
        ProbePorts = [9931, 8080],
        // KoboldCpp serves a look-alike /props without build_info, so the key tells them apart.
        Fingerprint = new BackendFingerprint("/props", JsonKey: "build_info"),
        Version = new BackendVersionProbe("/props", "build_info"),
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = true,
        Notes = "Start llama-server with a model. Add its API key when it was started with one.",
    };

    public static BackendProfile KoboldCpp { get; } = new()
    {
        Id = "koboldcpp",
        Name = "KoboldCpp",
        ProbePorts = [5001],
        Fingerprint = new BackendFingerprint("/api/extra/version", MatchText: "KoboldCpp"),
        Version = new BackendVersionProbe("/api/extra/version", "version"),
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = true,
        Notes = "Uses KoboldCpp's OpenAI-compatible API. Add its password as the key when one is set.",
    };

    public static BackendProfile Gpt4All { get; } = new()
    {
        Id = "gpt4all",
        Name = "GPT4All",
        ProbePorts = [4891],
        // Every model item GPT4All lists is "owned_by": "humanity".
        Fingerprint = new BackendFingerprint("/v1/models", MatchText: "humanity"),
        Auth = BackendAuthKinds.None,
        EmbeddingSupport = false,
        Notes = "Turn on the local API server in GPT4All's settings. At least one model must be installed.",
    };

    public static BackendProfile TextGenWebUi { get; } = new()
    {
        Id = "textgen",
        Name = "text-generation-webui",
        ProbePorts = [5000],
        Fingerprint = new BackendFingerprint("/v1/internal/model/info", JsonKey: "lora_names"),
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = true,
        Notes = "Start it with --api. Add its API key when it was started with one.",
    };

    public static BackendProfile LocalAi { get; } = new()
    {
        Id = "localai",
        Name = "LocalAI",
        ProbePorts = [8080],
        Fingerprint = new BackendFingerprint("/.well-known/localai.json", JsonKey: "endpoints"),
        Version = new BackendVersionProbe("/version", "version"),
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = true,
        Notes = "Uses the models set up in LocalAI. Add its API key when one is set.",
    };

    /// <summary>vLLM's OpenAI server (WSL or Linux; it does not run natively on Windows). Port 8000 is its documented default.</summary>
    public static BackendProfile Vllm { get; } = new()
    {
        Id = "vllm",
        Name = "vLLM",
        ProbePorts = [8000],
        // vLLM's model cards carry "owned_by": "vllm" (compact JSON from its web framework).
        Fingerprint = new BackendFingerprint("/v1/models", MatchText: "\"owned_by\":\"vllm\""),
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = true,
        Notes = "Runs in WSL or on Linux. Add its API key when it was started with --api-key.",
    };

    /// <summary>
    /// Open WebUI: a front end that can forward to online services. No offline-verifiable fingerprint (its port 8080 is
    /// shared with LocalAI and llama.cpp), so it is added by hand with its address. Only the OpenAI layer is used.
    /// </summary>
    public static BackendProfile OpenWebUi { get; } = new()
    {
        Id = "openwebui",
        Name = "Open WebUI",
        ModelsPath = "/api/models",
        ChatPath = "/api/chat/completions",
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = false,
        Gateway = true,
        Notes = "Add it by hand (usually port 8080 or 3000) with an API key from its settings. It can pass requests on to online services.",
    };

    public static BackendProfile TabbyApi { get; } = new()
    {
        Id = "tabbyapi",
        Name = "TabbyAPI",
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = true,
        Notes = "ExLlamaV2/ExLlamaV3 OpenAI-compatible server (usually port 5000). Add its API key when one is set.",
    };

    public static BackendProfile Generic { get; } = new()
    {
        Id = GenericId,
        Name = "OpenAI-compatible server",
        Auth = BackendAuthKinds.Bearer,
        EmbeddingSupport = true,
        Notes = "An app on this PC or on your home network that serves the OpenAI API. Enter its address and, if it needs one, its key.",
    };

    /// <summary>Every built-in profile that passed validation (all of them do; a failing one is left out, never trusted).</summary>
    public static IReadOnlyList<BackendProfile> BuiltIn { get; } =
        new[] { Ollama, LmStudio, Jan, LlamaCpp, KoboldCpp, Gpt4All, TextGenWebUi, LocalAi, Vllm, TabbyApi, OpenWebUi, Generic }.Where(p => BackendProfileValidator.Validate(p).Count == 0).ToArray();

    private static volatile IReadOnlyList<BackendProfile> _custom = [];

    /// <summary>The built-in profiles followed by the user's custom ones (see <see cref="CustomBackendProfiles"/>).</summary>
    public static IReadOnlyList<BackendProfile> All { get; private set; } = BuiltIn;

    /// <summary>
    /// Sets the custom profiles used from now on. Each one is validated again here, and one that repeats a built-in or
    /// another custom id is left out: a custom profile can never replace a built-in one.
    /// </summary>
    public static void UseCustom(IEnumerable<BackendProfile> custom)
    {
        ArgumentNullException.ThrowIfNull(custom);
        var seen = new HashSet<string>(BuiltIn.Select(p => p.Id), StringComparer.Ordinal);
        var accepted = new List<BackendProfile>();
        foreach (var p in custom)
        {
            if (BackendProfileValidator.Validate(p).Count == 0 && seen.Add(p.Id))
            {
                accepted.Add(p);
            }
        }

        _custom = accepted;
        All = BuiltIn.Concat(accepted).ToArray();
    }

    /// <summary>The custom profiles currently in use.</summary>
    public static IReadOnlyList<BackendProfile> Custom => _custom;

    public static BackendProfile? Find(string? id) => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.Ordinal));
}

/// <summary>Checks a profile before it is used. Version 1 only has the built-in list, but the rules are the same for any later list.</summary>
public static partial class BackendProfileValidator
{
    public const int MaxNameLength = 40;
    public const int MaxNotesLength = 200;
    public const int MaxPathLength = 64;
    public const int MaxMatchLength = 64;

    /// <summary>Every problem found; an empty list means the profile may be used.</summary>
    public static IReadOnlyList<string> Validate(BackendProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var errors = new List<string>();
        if (!BackendIds.IsValid(profile.Id))
        {
            errors.Add("id");
        }

        if (string.IsNullOrWhiteSpace(profile.Name) || profile.Name.Length > MaxNameLength ||
            !BackendText.IsDisplaySafe(profile.Name) || LooksExecutable(profile.Name))
        {
            errors.Add("name");
        }

        // Probes go to 127.0.0.1 only; a profile cannot name another address.
        if (!string.Equals(profile.ProbeHost, "127.0.0.1", StringComparison.Ordinal))
        {
            errors.Add("probe_host");
        }

        foreach (var port in profile.ProbePorts)
        {
            if (!LoopbackGuard.IsUsablePort(port))
            {
                errors.Add("probe_ports");
                break;
            }
        }

        CheckPath(profile.ModelsPath, "models_path", errors, required: true);
        CheckPath(profile.ChatPath, "chat_path", errors, required: true);
        CheckPath(profile.EmbeddingsPath, "embeddings_path", errors, required: true);
        CheckPath(profile.DetailPath, "detail_path", errors, required: profile.DetailKind != BackendDetailKind.None);
        if (profile.Fingerprint is { } fp)
        {
            CheckPath(fp.Path, "fingerprint.path", errors, required: true);
            if (fp.MatchText is null == (fp.JsonKey is null))
            {
                errors.Add("fingerprint");
            }

            CheckText(fp.MatchText, "fingerprint.match_text", errors);
            CheckText(fp.JsonKey, "fingerprint.json_key", errors);
        }

        if (profile.Version is { } v)
        {
            CheckPath(v.Path, "version.path", errors, required: true);
            CheckText(v.JsonKey, "version.json_key", errors);
        }

        if (profile.Auth is not (BackendAuthKinds.None or BackendAuthKinds.Bearer))
        {
            errors.Add("auth");
        }

        if (profile.Notes is { } notes && (notes.Length > MaxNotesLength || !BackendText.IsDisplaySafe(notes) || LooksExecutable(notes)))
        {
            errors.Add("notes");
        }

        return errors;
    }

    private static void CheckPath(string? path, string field, List<string> errors, bool required)
    {
        if (path is null)
        {
            if (required)
            {
                errors.Add(field);
            }

            return;
        }

        // A path on the app's own address: no scheme, host, query, "..", backslash or executable name.
        if (path.Length is 0 or > MaxPathLength || path[0] != '/' || !PathPattern().IsMatch(path) ||
            path.Contains("..", StringComparison.Ordinal) || path.Contains("//", StringComparison.Ordinal) || LooksExecutable(path))
        {
            errors.Add(field);
        }
    }

    private static void CheckText(string? text, string field, List<string> errors)
    {
        if (text is not null && (text.Length is 0 or > MaxMatchLength || !BackendText.IsDisplaySafe(text) || LooksExecutable(text)))
        {
            errors.Add(field);
        }
    }

    /// <summary>Anything that reads like a program, a script, a command line or a file path is refused in a profile.</summary>
    public static bool LooksExecutable(string text) => ExecutablePattern().IsMatch(text);

    [GeneratedRegex(@"^/[A-Za-z0-9/_.\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PathPattern();

    [GeneratedRegex(@"(\.(exe|com|bat|cmd|ps1|psm1|vbs|js|jse|wsf|msi|dll|scr|lnk|sh)\b)|(\b(cmd|powershell|pwsh|rundll32|regsvr32|mshta|wscript|cscript)\b)|[\\%$`|;&<>]|^[A-Za-z]:|://",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ExecutablePattern();
}

/// <summary>Backend ids: the prefix of external model ids, so they must be short, lowercase and free of "/".</summary>
public static partial class BackendIds
{
    public const int MaxLength = 24;

    public static bool IsValid(string? id) => id is { Length: > 0 and <= MaxLength } && IdPattern().IsMatch(id);

    /// <summary>A valid id made from a display name ("My server" -> "my-server"); "server" when nothing usable is left.</summary>
    public static string FromName(string? name)
    {
        var chars = new List<char>();
        foreach (var c in (name ?? "").ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                chars.Add(c);
            }
            else if (chars.Count > 0 && chars[^1] != '-')
            {
                chars.Add('-');
            }
        }

        var text = new string(chars.ToArray()).Trim('-');
        if (text.Length > MaxLength - 3)
        {
            text = text[..(MaxLength - 3)].TrimEnd('-');
        }

        return IsValid(text) ? text : "server";
    }

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
