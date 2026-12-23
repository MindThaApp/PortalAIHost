using System.Buffers;
using System.Globalization;
using System.Text;
using CrashPrivacy;
using Sentry;
using Sentry.Protocol;

namespace Portal.AiHost.CrashReports;

/// <summary>
/// Configures privacy-hardened Sentry options and scrubs crash events and breadcrumbs using <see cref="CrashReportRedactor"/>.
/// </summary>
internal static class CrashSentryScrubber
{
    public const string LogTailName = "log-tail.txt";

    // Stands for the name of a tag, an extra or a breadcrumb value when the name itself held something personal.
    private const string RemovedKey = "removed";

    /// <summary>Tag with the number of times the same fault was held back since the last report of it.</summary>
    internal const string RepeatsTag = "repeats_skipped";

    // Where the SDK puts the error code of an exception.
    private const string ErrorCodeKey = "HResult";

    private static readonly string[] KeptContexts = ["os", "runtime"];

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    internal static void ConfigureOptions(
        SentryOptions options,
        string dsn,
        string release,
        string environment,
        string? cacheDirectoryPath,
        Func<SentryEvent, SentryHint, SentryEvent?> beforeSend,
        Func<Breadcrumb, SentryHint, Breadcrumb?> beforeBreadcrumb)
    {
        options.Dsn = dsn;
        options.Debug = false;
        options.SendDefaultPii = false;
        options.IsEnvironmentUser = false;
        options.ServerName = string.Empty;
        // Nothing goes out at a start or an exit: only a crash or an error sends something.
        options.AutoSessionTracking = false;
        options.IsGlobalModeEnabled = true;
        options.Release = release;
        options.Environment = environment;
        options.CacheDirectoryPath = cacheDirectoryPath;
        options.InitCacheFlushTimeout = TimeSpan.Zero;
        options.ShutdownTimeout = TimeSpan.FromSeconds(2);
        options.AttachStacktrace = true;
        options.StackTraceMode = StackTraceMode.Original;
        options.AddInAppInclude("Portal.AiHost");
        options.AddInAppInclude("PortalAIHost");
        options.SendClientReports = false;
        options.ReportAssembliesMode = ReportAssembliesMode.None;
        options.EnableLogs = false;
        options.TracesSampleRate = 0;
        options.MaxBreadcrumbs = 25;
        options.DisableAppDomainUnhandledExceptionCapture();
        options.DisableUnobservedTaskExceptionCapture();
        options.SetBeforeSend(beforeSend);
        options.SetBeforeBreadcrumb(beforeBreadcrumb);
        options.SetBeforeSendTransaction(static _ => null);
        options.SetBeforeSendFeedback(static _ => null);
    }

    internal static SentryEvent? FilterBeforeSend(
        SentryEvent evt,
        SentryHint hint,
        bool enabled,
        CrashReportRedactor redactor,
        CrashRepeatLimiter? limiter = null)
    {
        if (!enabled)
        {
            return null;
        }

        try
        {
            // No screenshots, no arbitrary files: only our own redacted log tail, re-scrubbed in case any unredacted line entered.
            var keep = hint.Attachments
                .Where(static a => a.FileName == LogTailName)
                .Select(a => ScrubAttachment(a, redactor))
                .ToList();
            hint.Attachments.Clear();
            foreach (var attachment in keep)
            {
                hint.Attachments.Add(attachment);
            }

            Scrub(evt, redactor);
            if (limiter is not null)
            {
                if (!limiter.TryAcquire(FaultKey(evt), out var skipped))
                {
                    return null;
                }

                if (skipped > 0)
                {
                    evt.SetTag(RepeatsTag, skipped.ToString(CultureInfo.InvariantCulture));
                }
            }

            return evt;
        }
        catch (Exception)
        {
            // Unsure what is in it: it does not go. That includes running out of memory half way.
            return null;
        }
    }

    /// <summary>
    /// What makes two reports the same fault: types, error codes and stack. An exception that was never thrown has no stack of its
    /// own; the SDK then adds the stack of the place that reported it as a thread.
    /// </summary>
    internal static string FaultKey(SentryEvent evt)
    {
        var key = new StringBuilder();
        foreach (var exception in evt.SentryExceptions ?? [])
        {
            key.Append(exception.Type).Append('|').Append(exception.Value).Append('\n');
            AppendFrames(exception.Stacktrace);
        }

        key.Append(evt.Message?.Message ?? evt.Message?.Formatted).Append('\n');
        foreach (var thread in evt.SentryThreads ?? [])
        {
            AppendFrames(thread.Stacktrace);
        }

        return key.ToString();

        void AppendFrames(SentryStackTrace? stack)
        {
            foreach (var frame in stack?.Frames ?? [])
            {
                key.Append(frame.Module).Append('.').Append(frame.Function).Append(':').Append(frame.LineNumber)
                    .Append('@').Append(frame.InstructionAddress).Append('\n');
            }
        }
    }

    // The error code as 0x and eight hex digits, or null. Nothing else in the mechanism's data goes: its keys and values are free text.
    private static string? ErrorCode(Mechanism? mechanism) =>
        mechanism is not null && mechanism.Data.TryGetValue(ErrorCodeKey, out var value) && value is string { Length: 10 } code
        && code.StartsWith("0x", StringComparison.Ordinal) && code.AsSpan(2).IndexOfAnyExcept(HexDigits) < 0
            ? code
            : null;

    internal static Breadcrumb? ScrubBreadcrumb(Breadcrumb? crumb, CrashReportRedactor redactor)
    {
        if (crumb is null)
        {
            return null;
        }

        if (crumb.Message is { } msg && msg.StartsWith("CRASH", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var message = redactor.Redact(crumb.Message);
            var type = redactor.Redact(crumb.Type);
            var category = redactor.Redact(crumb.Category);
            var data = crumb.Data is null ? null : ScrubValues(crumb.Data, redactor);
            // A clean one stays as it is, with the time it was made.
            if (message == crumb.Message && type == crumb.Type && category == crumb.Category
                && (data is null || data.SequenceEqual(crumb.Data!)))
            {
                return crumb;
            }

            return new Breadcrumb(message ?? string.Empty, type ?? "default", data, category, crumb.Level);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The names can hold as much as the values.
    private static Dictionary<string, string> ScrubValues(IEnumerable<KeyValuePair<string, string>> values, CrashReportRedactor redactor)
    {
        var result = new Dictionary<string, string>();
        foreach (var (key, value) in values)
        {
            result[CleanKey(key, redactor, result.ContainsKey)] = redactor.Redact(value) ?? string.Empty;
        }

        return result;
    }

    private static string CleanKey(string key, CrashReportRedactor redactor, Func<string, bool> taken)
    {
        if (redactor.Redact(key) == key && !taken(key))
        {
            return key;
        }

        var name = RemovedKey;
        for (var i = 2; taken(name); i++)
        {
            name = $"{RemovedKey}-{i}";
        }

        return name;
    }

    internal static void Scrub(SentryEvent evt, CrashReportRedactor redactor)
    {
        evt.ServerName = null;
        evt.User = new SentryUser();
        evt.Request = new SentryRequest();
        evt.Modules.Clear();
        evt.DebugImages?.Clear();

        if (evt.Contexts.ContainsKey("device"))
        {
            evt.Contexts.Device.Name = null;
            evt.Contexts.Device.DeviceUniqueIdentifier = null;
            evt.Contexts.Device.Timezone = null;
            evt.Contexts.Device.BootTime = null;
        }

        foreach (var key in evt.Contexts.Keys.ToList())
        {
            if (!KeptContexts.Contains(key, StringComparer.Ordinal))
            {
                evt.Contexts.Remove(key);
            }
        }

        if (evt.Contexts.ContainsKey("os"))
        {
            evt.Contexts.OperatingSystem.Name = redactor.Redact(evt.Contexts.OperatingSystem.Name);
            evt.Contexts.OperatingSystem.RawDescription = redactor.Redact(evt.Contexts.OperatingSystem.RawDescription);
        }

        if (evt.Contexts.ContainsKey("runtime"))
        {
            evt.Contexts.Runtime.Name = redactor.Redact(evt.Contexts.Runtime.Name);
            evt.Contexts.Runtime.RawDescription = redactor.Redact(evt.Contexts.Runtime.RawDescription);
            evt.Contexts.Runtime.Identifier = redactor.Redact(evt.Contexts.Runtime.Identifier);
        }

        // "{{ default }}" and type names stay, so grouping only changes where a fingerprint held something personal.
        if (evt.Fingerprint is { Count: > 0 } fingerprint)
        {
            evt.SetFingerprint(fingerprint.Select(f => redactor.Redact(f)).ToArray());
        }

        if (evt.Breadcrumbs is ICollection<Breadcrumb> crumbs)
        {
            var kept = crumbs.Select(b => ScrubBreadcrumb(b, redactor)).Where(static b => b is not null).Cast<Breadcrumb>().ToList();
            crumbs.Clear();
            foreach (var b in kept)
            {
                crumbs.Add(b);
            }
        }

        evt.TransactionName = redactor.Redact(evt.TransactionName);
        evt.Logger = redactor.Redact(evt.Logger);
        if (evt.SentryExceptions?.Any() == true)
        {
            // Exception events carry type + stacktrace; drop free-text message payloads on exception events.
            evt.Message = null;
        }
        else if (evt.Message is { } message)
        {
            message.Message = redactor.Redact(message.Message);
            message.Formatted = redactor.Redact(message.Formatted);
            message.Params = null;
        }

        foreach (var exception in evt.SentryExceptions ?? [])
        {
            // Error text can echo a request (prompt, JSON, engine output), so it is never sent. The type, module,
            // error code and our own stack frames stay. Inner exceptions are separate entries in this list.
            var code = ErrorCode(exception.Mechanism);
            exception.Value = code is null ? CrashReportRedactor.RemovedToken : $"{code} {CrashReportRedactor.RemovedToken}";
            exception.Type = redactor.RedactIdentifier(exception.Type);
            if (!string.IsNullOrEmpty(exception.Module))
            {
                exception.Module = redactor.RedactIdentifier(exception.Module);
            }

            if (exception.Mechanism is { } mechanism)
            {
                mechanism.Type = redactor.Redact(mechanism.Type);
                mechanism.Description = redactor.Redact(mechanism.Description);
                mechanism.Source = redactor.Redact(mechanism.Source);
                mechanism.HelpLink = redactor.Redact(mechanism.HelpLink);
                mechanism.Meta.Clear();
                mechanism.Data.Clear();
                if (code is not null)
                {
                    mechanism.Data[ErrorCodeKey] = code;
                }
            }

            RedactFrames(exception.Stacktrace);
        }

        foreach (var thread in evt.SentryThreads ?? [])
        {
            thread.Name = redactor.Redact(thread.Name);
            RedactFrames(thread.Stacktrace);
        }

        // An extra has no public way out but its own dictionary. When that is not there, the event is dropped (see FilterBeforeSend).
        var extras = (IDictionary<string, object?>)evt.Extra;
        var extraValues = extras.ToList();
        extras.Clear();
        foreach (var (key, value) in extraValues)
        {
            extras[CleanKey(key, redactor, extras.ContainsKey)] = redactor.Redact(value?.ToString());
        }

        var tags = evt.Tags.ToList();
        foreach (var (key, _) in tags)
        {
            evt.UnsetTag(key);
        }

        foreach (var (key, value) in ScrubValues(tags, redactor))
        {
            evt.SetTag(key, value);
        }

        void RedactFrames(SentryStackTrace? stack)
        {
            foreach (var frame in stack?.Frames ?? [])
            {
                frame.FileName = redactor.Redact(frame.FileName);
                frame.AbsolutePath = null;
                frame.ContextLine = null;
                frame.Package = redactor.RedactIdentifier(frame.Package);
                frame.Module = redactor.RedactIdentifier(frame.Module);
                frame.Function = redactor.RedactIdentifier(frame.Function);
                frame.PreContext.Clear();
                frame.PostContext.Clear();
                frame.Vars.Clear();
            }
        }
    }

    private static SentryAttachment ScrubAttachment(SentryAttachment attachment, CrashReportRedactor redactor)
    {
        using var stream = attachment.Content.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var scrubbed = redactor.RedactLog(reader.ReadToEnd());
        return new SentryAttachment(
            attachment.Type,
            new ByteAttachmentContent(Encoding.UTF8.GetBytes(scrubbed)),
            attachment.FileName,
            attachment.ContentType);
    }
}
