using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Portal.AiHost.Core.Settings;

namespace PortalAIHost.App.Services;

/// <summary>Category of user feedback submitted from the Feedback dialog.</summary>
public enum FeedbackKind
{
    Idea = 0,
    Problem = 1,
    Praise = 2,
}

/// <summary>Result of attempting to send user feedback.</summary>
public enum FeedbackSendStatus
{
    Sent,
    OptedOut,
    Unavailable,
    EmptyMessage,
    Failed,
}

/// <summary>Captured window-only screenshot PNG bytes and pixel dimensions.</summary>
public sealed record FeedbackScreenshot(byte[] PngBytes, int Width, int Height);

/// <summary>
/// Optional single AI result example that may be attached ONLY when the user explicitly ticks "Include this example".
/// Never included by default.
/// </summary>
public sealed record FeedbackExampleContext(
    string ResultKind,
    string? ModelName,
    string? Prompt,
    string? Output,
    string? Rating = null,
    string? Reason = null);

/// <summary>Redacted feedback payload prepared for preview and sending.</summary>
public sealed record FeedbackPayload(
    FeedbackKind Kind,
    string RedactedMessage,
    string AppVersion,
    string OsDescription,
    bool ScreenshotIncluded,
    int ScreenshotWidth,
    int ScreenshotHeight,
    int ScreenshotBytes,
    bool ExampleIncluded,
    string? RedactedExample,
    string PreviewText,
    string WireMessage);

/// <summary>Sends redacted feedback through the configured channel (Sentry user feedback in production).</summary>
public interface IFeedbackSender
{
    bool IsAvailable { get; }
    bool IsEnabled { get; }
    Task<FeedbackSendStatus> SendAsync(FeedbackPayload payload, byte[]? screenshotPng, CancellationToken ct = default);
}

/// <summary>Captures a PNG screenshot of Portal AI Host's own window only (never full screen).</summary>
public interface IWindowScreenshotCapturer
{
    Task<FeedbackScreenshot?> CaptureOwnWindowAsync(CancellationToken ct = default);
}

/// <summary>
/// Redacts paths, model file paths, user/machine names, IPs, emails, and URLs from feedback text before preview or send.
/// </summary>
public static partial class FeedbackRedactor
{
    public const string PathMark = "[path]";
    public const int MaxMessageLength = 2000;
    public const int MaxExampleSnippetLength = 400;

    [GeneratedRegex(@"[A-Za-z]:[\\/][^\r\n""'<>|*?]*", RegexOptions.CultureInvariant)]
    private static partial Regex DrivePath();

    [GeneratedRegex(@"\\\\[^\s\\/]+[\\/][^\r\n""'<>|*?]*", RegexOptions.CultureInvariant)]
    private static partial Regex UncPath();

    [GeneratedRegex(@"(?<![\w.:])/(?:[\w.\-]+/)+[\w.\-]*", RegexOptions.CultureInvariant)]
    private static partial Regex RootedPath();

    [GeneratedRegex(@"\b[^\s\\/]+\.(?:gguf|safetensors|onnx|ckpt|pt|pth|bin)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ModelFileName();

    [GeneratedRegex(@"\b\d{1,3}(?:\.\d{1,3}){3}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"[\w.+\-]+@[\w\-]+(?:\.[\w\-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"https?://\S+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    public static string Scrub(string? text, int maxLength = MaxMessageLength, string? userName = null, string? machineName = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var s = text.Trim();
        s = Url().Replace(s, "[url]");
        s = UncPath().Replace(s, PathMark);
        s = DrivePath().Replace(s, PathMark);
        s = RootedPath().Replace(s, PathMark);
        s = ModelFileName().Replace(s, PathMark);
        s = Email().Replace(s, "[email]");
        s = Ipv4().Replace(s, "[ip]");
        s = RemoveName(s, userName ?? Environment.UserName);
        s = RemoveName(s, machineName ?? Environment.MachineName);
        return s.Length > maxLength ? s[..maxLength] + "..." : s;
    }

    private static string RemoveName(string s, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length < 3)
        {
            return s;
        }

        return s.Replace(name, "[name]", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Builds the exact redacted payload shown in the preview and sent to Sentry.</summary>
public static class FeedbackPayloadBuilder
{
    public static FeedbackPayload Build(
        FeedbackKind kind,
        string? rawMessage,
        string appVersion,
        string? osDescription,
        FeedbackScreenshot? screenshot,
        FeedbackExampleContext? example,
        bool includeExample,
        string? userName = null,
        string? machineName = null)
    {
        var kindLabel = kind switch
        {
            FeedbackKind.Problem => "Problem",
            FeedbackKind.Praise => "Praise",
            _ => "Idea",
        };
        var message = FeedbackRedactor.Scrub(rawMessage, FeedbackRedactor.MaxMessageLength, userName, machineName);
        var safeVersion = string.IsNullOrWhiteSpace(appVersion) ? "0.0.0" : appVersion.Trim();
        var safeOs = FeedbackRedactor.Scrub(string.IsNullOrWhiteSpace(osDescription) ? "Windows" : osDescription, 120, userName, machineName);

        var hasShot = screenshot is { PngBytes.Length: > 0, Width: > 0, Height: > 0 };
        var shotW = hasShot ? screenshot!.Width : 0;
        var shotH = hasShot ? screenshot!.Height : 0;
        var shotBytes = hasShot ? screenshot!.PngBytes.Length : 0;

        string? redactedExample = null;
        var exampleIncluded = false;
        if (includeExample && example is not null)
        {
            var sbEx = new StringBuilder();
            var safeKind = string.IsNullOrWhiteSpace(example.ResultKind) ? "chat" : example.ResultKind.Trim();
            sbEx.Append("Kind: ").AppendLine(safeKind);
            if (!string.IsNullOrWhiteSpace(example.ModelName))
            {
                sbEx.Append("Model: ").AppendLine(FeedbackRedactor.Scrub(example.ModelName, 120, userName, machineName));
            }

            if (!string.IsNullOrWhiteSpace(example.Rating))
            {
                sbEx.Append("Rating: ").AppendLine(FeedbackRedactor.Scrub(example.Rating, 40, userName, machineName));
            }

            if (!string.IsNullOrWhiteSpace(example.Reason))
            {
                sbEx.Append("Reason: ").AppendLine(FeedbackRedactor.Scrub(example.Reason, 240, userName, machineName));
            }

            if (!string.IsNullOrWhiteSpace(example.Prompt))
            {
                sbEx.Append("Prompt: ").AppendLine(FeedbackRedactor.Scrub(example.Prompt, FeedbackRedactor.MaxExampleSnippetLength, userName, machineName));
            }

            if (!string.IsNullOrWhiteSpace(example.Output))
            {
                sbEx.Append("Output: ").AppendLine(FeedbackRedactor.Scrub(example.Output, FeedbackRedactor.MaxExampleSnippetLength, userName, machineName));
            }

            redactedExample = sbEx.ToString().TrimEnd();
            exampleIncluded = redactedExample.Length > 0;
        }

        var sb = new StringBuilder();
        sb.Append("Type: ").AppendLine(kindLabel);
        sb.Append("App: Portal AI Host ").AppendLine(safeVersion);
        sb.Append("OS: ").AppendLine(safeOs);
        sb.Append("Screenshot: ").AppendLine(hasShot ? $"Window only ({shotW}x{shotH} PNG, {Math.Max(1, shotBytes / 1024)} KB)" : "None");
        sb.Append("Example: ").AppendLine(exampleIncluded ? "Included (redacted)" : "Not included");
        sb.AppendLine();
        sb.AppendLine("Message:");
        sb.Append(message.Length > 0 ? message : "(empty)");
        if (exampleIncluded && redactedExample is not null)
        {
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("Example (explicitly included):");
            sb.Append(redactedExample);
        }

        var preview = sb.ToString();
        return new FeedbackPayload(
            Kind: kind,
            RedactedMessage: message,
            AppVersion: safeVersion,
            OsDescription: safeOs,
            ScreenshotIncluded: hasShot,
            ScreenshotWidth: shotW,
            ScreenshotHeight: shotH,
            ScreenshotBytes: shotBytes,
            ExampleIncluded: exampleIncluded,
            RedactedExample: redactedExample,
            PreviewText: preview,
            WireMessage: preview);
    }
}

/// <summary>Per-result rating recorded locally in Try it.</summary>
public enum LocalFeedbackRating
{
    Positive = 1,
    Negative = -1,
}

/// <summary>One locally stored AI result rating. Stays on this PC unless the user explicitly chooses to include it.</summary>
public sealed record LocalFeedbackEntry(
    string Id,
    DateTimeOffset CreatedUtc,
    string ResultKind,
    LocalFeedbackRating Rating,
    string? Reason,
    string? ModelName,
    string? Snippet);

/// <summary>Local persistence for per-result AI feedback stored in the Host's data root.</summary>
public interface ILocalFeedbackStore
{
    IReadOnlyList<LocalFeedbackEntry> Load();
    LocalFeedbackEntry SaveOrUpdate(LocalFeedbackEntry entry);
    bool Remove(string id);
    void Clear();
    event Action? Changed;
}

/// <summary>
/// Persists per-result thumbs up/down ratings and optional reasons to <c>local-feedback.json</c> inside the Host's data root.
/// Uses atomic file writes; never sends anything over the network.
/// </summary>
public sealed class LocalFeedbackStore : ILocalFeedbackStore
{
    public const string FileName = "local-feedback.json";
    public const int MaxEntries = 200;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock _gate = new();
    private readonly string _path;

    public LocalFeedbackStore(string dataRoot)
    {
        _path = Path.Combine(dataRoot, FileName);
    }

    public string FilePath => _path;

    public event Action? Changed;

    public IReadOnlyList<LocalFeedbackEntry> Load()
    {
        lock (_gate)
        {
            return ReadUnsafe();
        }
    }

    public LocalFeedbackEntry SaveOrUpdate(LocalFeedbackEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var normalized = entry with
        {
            Id = string.IsNullOrWhiteSpace(entry.Id) ? Guid.NewGuid().ToString("N") : entry.Id.Trim(),
            ResultKind = string.IsNullOrWhiteSpace(entry.ResultKind) ? "chat" : entry.ResultKind.Trim().ToLowerInvariant(),
            Reason = NormalizeOptional(entry.Reason, 300),
            ModelName = NormalizeOptional(entry.ModelName, 120),
            Snippet = NormalizeOptional(entry.Snippet, 240),
        };

        lock (_gate)
        {
            var list = ReadUnsafe();
            var idx = list.FindIndex(e => string.Equals(e.Id, normalized.Id, StringComparison.Ordinal));
            if (idx >= 0)
            {
                list[idx] = normalized;
            }
            else
            {
                list.Insert(0, normalized);
                if (list.Count > MaxEntries)
                {
                    list.RemoveRange(MaxEntries, list.Count - MaxEntries);
                }
            }

            WriteUnsafe(list);
        }

        Changed?.Invoke();
        return normalized;
    }

    public bool Remove(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        bool removed;
        lock (_gate)
        {
            var list = ReadUnsafe();
            removed = list.RemoveAll(e => string.Equals(e.Id, id, StringComparison.Ordinal)) > 0;
            if (removed) WriteUnsafe(list);
        }

        if (removed) Changed?.Invoke();
        return removed;
    }

    public void Clear()
    {
        lock (_gate)
        {
            WriteUnsafe([]);
        }

        Changed?.Invoke();
    }

    private List<LocalFeedbackEntry> ReadUnsafe()
    {
        try
        {
            if (!File.Exists(_path)) return [];
            var text = File.ReadAllText(_path);
            var items = JsonSerializer.Deserialize<List<LocalFeedbackEntry>>(text, Json);
            return items is null ? [] : items.Where(e => e is not null && !string.IsNullOrWhiteSpace(e.Id)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return [];
        }
    }

    private void WriteUnsafe(List<LocalFeedbackEntry> entries)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entries, Json));
            AtomicFile.WriteAllBytes(_path, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string? NormalizeOptional(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length > maxLen ? trimmed[..maxLen] + "..." : trimmed;
    }
}
