using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Sentry;

namespace Portal.AiHost.CrashReports;

/// <summary>
/// Removes everything personal from a crash report before it leaves the PC: file names and paths, the Windows user
/// and machine names, addresses, request data, breadcrumbs, extra data, arbitrary tags, modules, device identifiers,
/// and anything that looks like typed or generated text.
/// Reuses the allow-list and redaction design from FilesPortal (<c>CrashEventScrubber</c> and <c>CrashReportRedactor</c>).
/// </summary>
public static partial class CrashScrubber
{
    public const string PathMark = "[path]";
    public const string RemovedText = "[removed]";
    public const string TextMark = "[text]";
    public const string FileMark = "[file]";
    public const int MaxMessageLength = 200;

    private static readonly HashSet<string> RuntimeContexts = new(StringComparer.Ordinal)
    {
        "app", "device", "os", "runtime", "trace", "Memory Info", "ThreadPool Info", ".NET Framework", "Dynamic Code",
    };

    private static readonly HashSet<string> TypeRoots = new(StringComparer.Ordinal)
    {
        "System", "Microsoft", "Windows", "WinRT", "Portal", "PortalAIHost", "Sentry", "MS",
    };

    private static readonly HashSet<string> ModuleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "dll", "exe", "cs", "vb", "fs", "pdb", "winmd", "xaml", "xbf", "pri", "sys", "drv", "ocx", "cpl", "msi", "mui", "cpp", "c", "h", "hpp", "js", "ts",
    };

    private static readonly HashSet<string> KnownModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "ntdll", "kernel32", "KERNELBASE", "ucrtbase", "msvcrt", "msvcp140", "msvcp140_1", "vcruntime140", "vcruntime140_1", "combase",
        "user32", "gdi32", "gdi32full", "win32u", "ole32", "oleaut32", "shell32", "shlwapi", "shcore", "SHCore", "windows.storage",
        "twinapi.appcore", "dwmapi", "uxtheme", "d3d11", "d3d12", "d2d1", "dxgi", "dwrite", "DWrite", "dcomp", "CoreMessaging",
        "CoreUIComponents", "InputHost", "TextInputFramework", "rpcrt4", "sechost", "advapi32", "bcrypt", "bcryptprimitives", "crypt32",
        "ws2_32", "winhttp", "wininet", "propsys", "comctl32", "comdlg32", "msctf", "imm32", "cfgmgr32", "SetupApi", "powrprof",
        "ntmarta", "profapi", "WindowsCodecs", "mfplat", "mf", "mfreadwrite", "MrmCoreR", "resources.pri", "coreclr", "clrjit",
        "hostfxr", "hostpolicy", "System.Private.CoreLib", "Accessibility", "UIAutomationCore", "dbghelp", "dbgcore", "WerFault",
        "llama-server", "sd-cli", "portal-upscale", "WinRT.Runtime", "Sentry", "PortalAIHost", "PortalAIHost.App", "PortalAIHost.Service",
    };

    private static readonly HashSet<string> SentenceWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "of", "to", "from", "in", "on", "at", "by", "for", "with", "and", "or", "is", "are", "was", "were", "be", "been",
        "not", "no", "cannot", "can", "could", "would", "should", "will", "may", "might", "must", "do", "does", "did", "failed", "fail",
        "error", "exception", "unable", "open", "opening", "read", "reading", "write", "writing", "find", "found", "load", "loading", "save",
        "saving", "copy", "copying", "move", "moving", "delete", "deleting", "access", "accessing", "create", "creating", "file", "files",
        "folder", "path", "named", "name", "document", "item", "as", "it", "its", "this", "that", "when", "while", "after", "before",
        "because", "into", "onto", "over", "under", "using", "use", "used", "via", "has", "have", "had", "than", "then", "so", "if", "else",
        "please", "see", "check", "also", "exists", "exist", "missing", "denied", "invalid", "unexpected", "line", "at:", "got", "get",
        "set", "send", "sending", "sent", "upload", "uploading", "download", "downloading", "rename", "renaming", "import", "export", "preview",
        "print", "printing", "attach", "attaching", "share", "sharing", "sync", "syncing", "scan", "scanning", "process", "processing",
    };

    [GeneratedRegex(@"[A-Za-z]:[\\/][^\r\n""'<>|*?]*", RegexOptions.CultureInvariant)]
    private static partial Regex DrivePath();

    [GeneratedRegex(@"%(?:USERPROFILE|LOCALAPPDATA|APPDATA|TEMP|TMP|HOME)%[\\/][^\r\n""'<>|*?\s]+(?:[ ][^\r\n""'<>|*?\s.]+)*\.[A-Za-z0-9]{1,8}(?=$|[\s,;)'""\]])|%(?:USERPROFILE|LOCALAPPDATA|APPDATA|TEMP|TMP|HOME)%[\\/][^\r\n""'<>|*?\s]+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EnvProfilePath();

    [GeneratedRegex(@"\\\\[^\s\\/]+[\\/][^\r\n""'<>|*?]*", RegexOptions.CultureInvariant)]
    private static partial Regex UncPath();

    [GeneratedRegex(@"\\\\\\\\[^\s\\""]+[\\\\][^\r\n""'<>|*?]*", RegexOptions.CultureInvariant)]
    private static partial Regex EscapedUncPath();

    [GeneratedRegex(@"(?<![\w.:])/(?:[\w.\-]+/)+[\w.\-]*", RegexOptions.CultureInvariant)]
    private static partial Regex RootedPath();

    [GeneratedRegex(@"(?<![\w:.])(?:(?:[0-9A-Fa-f]{1,4}:){7}[0-9A-Fa-f]{1,4}|(?:[0-9A-Fa-f]{1,4}:){1,7}:(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4}){0,5})?|::(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4}){0,6}))(?:(?:\.\d{1,3}){3})?(?:%[0-9A-Za-z]+)?(?![\w:])", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv6();

    [GeneratedRegex(@"\b\d{1,3}(?:\.\d{1,3}){3}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"[\w.+\-]+@[\w\-]+(?:\.[\w\-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"(?:https?|smb|ftps?|sftp|webdavs?)://\S+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    [GeneratedRegex("\"([^\"\r\n]{25,})\"|'([^'\r\n]{25,})'", RegexOptions.CultureInvariant)]
    private static partial Regex LongQuoted();

    [GeneratedRegex(@"(?<open>['""`\u2018\u201C])(?<name>[^'""`\u2018\u2019\u201C\u201D\r\n\\/<>|]{1,255}?)\.(?<ext>[A-Za-z0-9]{1,8})(?<close>['""`\u2019\u201D])", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedFile();

    [GeneratedRegex(@"(?<![\w<>@%\\/.\-])(?<lead>(?:(?:[^\s<>'""\u2018\u2019\u201C\u201D\\/|*?:;,()\[\]{}=])+ ){0,8}?)(?<name>[\w\-~&+]+(?:\.[\w\-~&+]+)*)\.(?<ext>[A-Za-z0-9]{1,8})(?![\w])", RegexOptions.CultureInvariant)]
    private static partial Regex BareFile();

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+(?:\.[A-Za-z0-9_\-]+)*\.(?:dll|exe|sys|winmd|DLL|EXE|SYS)\z", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleShape();

    [GeneratedRegex(@"^InnerExceptions\[[0-9]{1,3}\]\z", RegexOptions.CultureInvariant)]
    private static partial Regex InnerExceptionIndexed();

    /// <summary>Cleans one piece of text. Never returns more than <see cref="MaxMessageLength"/> characters.</summary>
    public static string? ScrubText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var s = text;
        s = Url().Replace(s, "[url]");
        s = EscapedUncPath().Replace(s, PathMark);
        s = UncPath().Replace(s, PathMark);
        s = EnvProfilePath().Replace(s, PathMark);
        s = DrivePath().Replace(s, PathMark);
        s = RootedPath().Replace(s, PathMark);
        s = Email().Replace(s, "[email]");
        s = QuotedFile().Replace(s, static m =>
            IsUserFileName(m.Groups["name"].Value, m.Groups["ext"].Value, quoted: true)
                ? m.Groups["open"].Value + FileMark + "." + m.Groups["ext"].Value + m.Groups["close"].Value
                : m.Value);
        s = BareFile().Replace(s, ReplaceBareFile);
        s = Ipv6().Replace(s, "[ip]");
        s = Ipv4().Replace(s, m => IsVersionLike(s, m.Index) ? m.Value : "[ip]");
        s = LongQuoted().Replace(s, TextMark);
        s = RemoveName(s, Environment.UserName);
        s = RemoveName(s, Environment.MachineName);
        return s.Length > MaxMessageLength ? s[..MaxMessageLength] + "..." : s;
    }

    /// <summary>Redacts only paths and user/machine names from code identifiers (exception Type, Module, frame Package).</summary>
    public static string? ScrubPathsAndNames(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var s = text;
        s = EscapedUncPath().Replace(s, PathMark);
        s = UncPath().Replace(s, PathMark);
        s = EnvProfilePath().Replace(s, PathMark);
        s = DrivePath().Replace(s, PathMark);
        s = RootedPath().Replace(s, PathMark);
        s = RemoveName(s, Environment.UserName);
        s = RemoveName(s, Environment.MachineName);
        return s;
    }

    private static string ReplaceBareFile(Match m)
    {
        var name = m.Groups["name"].Value;
        var ext = m.Groups["ext"].Value;
        if (!IsUserFileName(name, ext, quoted: false))
        {
            return m.Value;
        }

        var lead = m.Groups["lead"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var keep = lead.Length;
        while (keep > 0 && !SentenceWords.Contains(lead[keep - 1].ToLowerInvariant()))
        {
            keep--;
        }

        var kept = keep == 0 ? string.Empty : string.Join(' ', lead.Take(keep)) + " ";
        return kept + FileMark + "." + ext;
    }

    private static bool IsUserFileName(string name, string ext, bool quoted)
    {
        if (name.Length == 0 || ModuleExtensions.Contains(ext) || !ext.Any(char.IsLetter) || (!quoted && ext.Length < 2))
        {
            return false;
        }

        if (!quoted && ext.Any(char.IsUpper) && ext.Any(char.IsLower))
        {
            return false;
        }

        var parts = (name + "." + ext).Split('.');
        if (TypeRoots.Contains(parts[0]))
        {
            return false;
        }

        return !(parts.Length >= 2 && parts.All(static p => p.Length > 0 && char.IsAsciiLetterUpper(p[0]) && !p.Contains(' ')));
    }

    private static bool IsVersionLike(string text, int index)
    {
        var from = Math.Max(0, index - 10);
        return text.AsSpan(from, index - from).Contains("ersion", StringComparison.OrdinalIgnoreCase)
            || (index > 0 && text[index - 1] is 'v' or 'V');
    }

    private static string RemoveName(string s, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length < 3)
        {
            return s;
        }

        return s.Replace(name, "[name]", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasForbiddenName(string? text) =>
        !string.IsNullOrEmpty(text)
        && ((Environment.UserName.Length >= 3 && text.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase))
            || (Environment.MachineName.Length >= 3 && text.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Allows only explicit operation-name breadcrumbs with no paths, file names, URLs, or PII.</summary>
    public static string? ScrubOperationName(string? operation)
    {
        if (string.IsNullOrWhiteSpace(operation))
        {
            return null;
        }

        var scrubbed = ScrubText(operation.Trim());
        if (string.IsNullOrWhiteSpace(scrubbed)
            || scrubbed.Contains(PathMark, StringComparison.Ordinal)
            || scrubbed.Contains(TextMark, StringComparison.Ordinal)
            || scrubbed.Contains(FileMark, StringComparison.Ordinal)
            || scrubbed.Contains("[url]", StringComparison.Ordinal)
            || scrubbed.Contains("[email]", StringComparison.Ordinal)
            || scrubbed.Contains("[ip]", StringComparison.Ordinal)
            || scrubbed.Contains("[name]", StringComparison.Ordinal))
        {
            return null;
        }

        return scrubbed.Length > 64 ? scrubbed[..64] : scrubbed;
    }

    /// <summary>Drops all automatic breadcrumbs; permits only safe host/app operation breadcrumbs with no data dictionary.</summary>
    public static Breadcrumb? ScrubBreadcrumb(Breadcrumb? b)
    {
        if (b is null || b.Category is not ("host.op" or "app.op"))
        {
            return null;
        }

        var msg = ScrubOperationName(b.Message);
        return msg is null ? null : new Breadcrumb(msg, b.Type ?? "default", null, b.Category, b.Level);
    }

    /// <summary>The Sentry callback: cleans the event in place and returns it (or rebuilt without extra/unsafe breadcrumbs).</summary>
    public static SentryEvent? Scrub(SentryEvent? e)
    {
        if (e is null)
        {
            return null;
        }

        e.User = new SentryUser();
        e.ServerName = null;
        e.Request = new SentryRequest();
        e.TransactionName = null;
        e.Logger = null;
        if (e.SentryExceptions?.Any() == true)
        {
            // Exception events carry type + stacktrace; drop free-text message payloads on exception events.
            e.Message = null;
        }
        else if (e.Message is { } msg)
        {
            msg.Message = ScrubText(msg.Message);
            msg.Formatted = ScrubText(msg.Formatted);
            msg.Params = null;
            if (string.IsNullOrEmpty(msg.Message) && string.IsNullOrEmpty(msg.Formatted))
            {
                e.Message = null;
            }
        }

        e.Contexts.Device.Name = null;
        e.Contexts.Device.DeviceUniqueIdentifier = null;
        e.Contexts.Device.Timezone = null;
        e.Contexts.Device.BootTime = null;
        if (e.Contexts.App is { } app)
        {
            app.Identifier = null;
            app.StartTime = null;
        }

        foreach (var key in e.Contexts.Keys.ToList())
        {
            if (!RuntimeContexts.Contains(key))
            {
                e.Contexts.Remove(key);
            }
        }

        e.Modules.Clear();

        foreach (var (key, value) in e.Tags.ToList())
        {
            if (!string.Equals(key, "role", StringComparison.Ordinal) || value is not ("app" or "host"))
            {
                e.UnsetTag(key);
            }
        }

        foreach (var image in e.DebugImages ?? [])
        {
            image.CodeFile = ScrubKnownModuleFile(image.CodeFile);
            image.DebugFile = ScrubKnownModuleFile(image.DebugFile);
        }

        foreach (var ex in e.SentryExceptions ?? [])
        {
            // Error text can echo a request (prompt, JSON, engine output), so it is never sent. The type, module,
            // HResult and our own stack frames stay. Inner exceptions are separate entries in this list.
            ex.Type = string.IsNullOrEmpty(ex.Type) ? ex.Type : ScrubPathsAndNames(ex.Type);
            ex.Module = string.IsNullOrEmpty(ex.Module) ? ex.Module : ScrubPathsAndNames(ex.Module);
            ex.Value = RemovedText;
            if (ex.Mechanism is { } mechanism)
            {
                mechanism.Description = null;
                mechanism.HelpLink = null;
                mechanism.Source = mechanism.Source is { } src && (src == "InnerException" || InnerExceptionIndexed().IsMatch(src))
                    ? src
                    : null;
                var entries = mechanism.Data.ToList();
                mechanism.Data.Clear();
                foreach (var (key, value) in entries)
                {
                    var text = value as string ?? value?.ToString();
                    if (string.Equals(key, "HResult", StringComparison.Ordinal) && IsHex(text))
                    {
                        mechanism.Data[key] = text!;
                    }
                }
            }

            if (ex.Stacktrace is { } st)
            {
                ScrubFrames(st.Frames);
            }
        }

        foreach (var thread in e.SentryThreads ?? [])
        {
            thread.Name = string.IsNullOrWhiteSpace(thread.Name) ? null : ScrubText(thread.Name);
            if (thread.Stacktrace is { } st)
            {
                ScrubFrames(st.Frames);
            }
        }

        return e.Extra.Count > 0 || e.Breadcrumbs.Count > 0 ? RebuildWithoutUnsafeExtraOrBreadcrumbs(e) : e;
    }

    private static SentryEvent RebuildWithoutUnsafeExtraOrBreadcrumbs(SentryEvent evt)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            evt.WriteTo(writer, null);
        }

        if (JsonNode.Parse(buffer.ToArray()) is not JsonObject root)
        {
            return evt;
        }

        root.Remove("extra");

        var list = root["breadcrumbs"] is JsonObject wrapped ? wrapped["values"] as JsonArray : root["breadcrumbs"] as JsonArray;
        if (list is not null)
        {
            var kept = new JsonArray();
            foreach (var node in list)
            {
                if (node is not JsonObject crumb)
                {
                    continue;
                }

                var category = crumb["category"] is JsonValue catVal && catVal.TryGetValue<string>(out var c) ? c : null;
                if (category is not ("host.op" or "app.op"))
                {
                    continue;
                }

                var message = crumb["message"] is JsonValue msgVal && msgVal.TryGetValue<string>(out var m) ? m : null;
                var safe = ScrubOperationName(message);
                if (safe is null)
                {
                    continue;
                }

                crumb["message"] = safe;
                crumb.Remove("data");
                kept.Add(crumb.DeepClone());
            }

            if (root["breadcrumbs"] is JsonObject wrappedObj)
            {
                wrappedObj["values"] = kept;
            }
            else
            {
                root["breadcrumbs"] = kept;
            }
        }

        using var document = JsonDocument.Parse(root.ToJsonString());
        return SentryEvent.FromJson(document.RootElement);
    }

    private static void ScrubFrames(IList<SentryStackFrame> frames)
    {
        foreach (var f in frames)
        {
            f.AbsolutePath = null;
            f.FileName = ScrubFrameFileName(f.FileName);
            f.Package = string.IsNullOrWhiteSpace(f.Package) ? null : ScrubPathsAndNames(f.Package);
            f.ContextLine = null;
            f.PreContext.Clear();
            f.PostContext.Clear();
            f.Vars.Clear();
        }
    }

    /// <summary>
    /// Preserves deterministic <c>/_/</c> PathMap paths and falls back to the scrubbed leaf filename for any
    /// local, user-profile, or unmapped path so stack frames remain diagnosable without leaking local paths.
    /// </summary>
    internal static string? ScrubFrameFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var normalized = fileName.Replace('\\', '/').Trim();
        if (normalized.StartsWith("/_/", StringComparison.Ordinal))
        {
            var rel = normalized[3..].TrimStart('/');
            if (rel.Length == 0)
            {
                return null;
            }

            var scrubbedRel = ScrubText(rel);
            if (!string.IsNullOrWhiteSpace(scrubbedRel)
                && !scrubbedRel.Contains(PathMark, StringComparison.Ordinal)
                && !scrubbedRel.Contains("[url]", StringComparison.Ordinal)
                && !scrubbedRel.Contains("[email]", StringComparison.Ordinal)
                && !scrubbedRel.Contains("[ip]", StringComparison.Ordinal)
                && !scrubbedRel.Contains(FileMark, StringComparison.Ordinal)
                && !scrubbedRel.Contains(TextMark, StringComparison.Ordinal))
            {
                return "/_/" + scrubbedRel;
            }
        }

        return ScrubLeafFileName(normalized);
    }

    private static string? ScrubKnownModuleFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Replace('\\', '/').Trim();
        var slash = normalized.LastIndexOf('/');
        var leaf = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        if (string.IsNullOrWhiteSpace(leaf) || HasForbiddenName(leaf))
        {
            return null;
        }

        if (IsKnownModuleName(leaf))
        {
            return leaf;
        }

        return leaf.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) && IsKnownModuleName(leaf[..^4] + ".dll")
            ? leaf
            : null;
    }

    private static bool IsKnownModuleName(string name)
    {
        if (!ModuleShape().IsMatch(name))
        {
            return false;
        }

        var dot = name.LastIndexOf('.');
        var stem = name[..dot];
        if (KnownModules.Contains(stem))
        {
            return true;
        }

        var firstDot = stem.IndexOf('.');
        if (firstDot <= 0)
        {
            return false;
        }

        var root = stem[..firstDot];
        return TypeRoots.Contains(root);
    }

    private static string? ScrubLeafFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Replace('\\', '/').Trim();
        var slash = normalized.LastIndexOf('/');
        var leaf = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        return string.IsNullOrWhiteSpace(leaf) ? null : ScrubText(leaf);
    }

    private static bool IsHex(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length is <= 2 or > 10 || !value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var c in value.AsSpan(2))
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }
}
