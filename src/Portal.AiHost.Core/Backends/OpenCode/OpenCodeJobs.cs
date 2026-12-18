namespace Portal.AiHost.Core.Backends.OpenCode;

/// <summary>The user's yes for one job: it names the exact folder that will be copied.</summary>
public sealed record OpenCodeApproval(string SourceFolder, DateTimeOffset ApprovedAt);

public sealed record OpenCodeJobRequest(string SourceFolder, string Task, OpenCodeApproval? Approval);

/// <summary>The copy a job works on. <see cref="WorkFolder"/> is inside the app's own jobs folder, never the user's folder.</summary>
public sealed record OpenCodeJobPlan(string WorkFolder, int FilesCopied, long BytesCopied);

/// <summary>Why a job was refused. Each reason has its own fixed text.</summary>
public enum OpenCodeRefusal
{
    None,
    NotReady,
    NoApproval,
    BadTask,
    BadSource,
    TooLarge,
    CopyFailed,
}

public sealed record OpenCodeJobResult(bool Started, OpenCodeRefusal Refusal, string Message, OpenCodeJobPlan? Plan)
{
    public static OpenCodeJobResult Refused(OpenCodeRefusal why, string message) => new(false, why, message, null);
}

/// <summary>The one narrow call to OpenCode's server. A real implementation sends the task with the copy as its working folder.</summary>
public interface IOpenCodeServer
{
    Task<OpenCodeProbeOutcome> ProbeAsync(CancellationToken ct);

    /// <summary>Starts a coding job whose working folder is <paramref name="workFolder"/>; returns once it is accepted.</summary>
    Task StartJobAsync(string workFolder, string task, CancellationToken ct);
}

/// <summary>Finds out whether OpenCode is installed.</summary>
public interface IOpenCodeInstallLocator
{
    bool IsInstalled();
}

/// <summary>Looks for the opencode program on PATH. Reads only; nothing is run.</summary>
public sealed class PathOpenCodeLocator(string? pathVariable = null) : IOpenCodeInstallLocator
{
    private static readonly string[] Names = ["opencode.exe", "opencode.cmd", "opencode"];

    public bool IsInstalled()
    {
        var path = pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var name in Names)
            {
                try
                {
                    if (File.Exists(Path.Combine(dir, name)))
                    {
                        return true;
                    }
                }
                catch (ArgumentException)
                {
                }
            }
        }

        return false;
    }
}

public sealed class OpenCodeOptions
{
    /// <summary>The app-owned folder that holds job copies. Copies are only ever created inside it.</summary>
    public string JobsFolder { get; init; } = "";
    public bool Enabled { get; init; }
    public int MaxFiles { get; init; } = 20_000;
    public long MaxBytes { get; init; } = 512L * 1024 * 1024;
    public int MaxTaskLength { get; init; } = 8000;
    public TimeSpan ApprovalValidFor { get; init; } = TimeSpan.FromMinutes(10);
    public TimeProvider Time { get; init; } = TimeProvider.System;
}

/// <summary>
/// Hands a coding job to OpenCode. The job runs on a copy made inside the jobs folder; the user's folder is only read.
/// A job needs the ready state and a fresh approval naming the same folder. The host never deletes or moves anything.
/// </summary>
public sealed class OpenCodeBackend(OpenCodeOptions options, IOpenCodeServer server, IOpenCodeInstallLocator locator)
{
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "bin", "obj", ".vs" };
    private OpenCodeProbeOutcome _last = OpenCodeProbeOutcome.NotChecked;

    public BackendStateCard CurrentCard() => OpenCodeStateModel.Evaluate(Facts(_last));

    public async Task<BackendStateCard> RefreshAsync(CancellationToken ct)
    {
        _last = options.Enabled ? await server.ProbeAsync(ct).ConfigureAwait(false) : OpenCodeProbeOutcome.NotChecked;
        return CurrentCard();
    }

    private OpenCodeFacts Facts(OpenCodeProbeOutcome outcome) =>
        new(options.Enabled, locator.IsInstalled(), !string.IsNullOrWhiteSpace(options.JobsFolder), outcome);

    public async Task<OpenCodeJobResult> StartJobAsync(OpenCodeJobRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CurrentCard().CanUse)
        {
            return OpenCodeJobResult.Refused(OpenCodeRefusal.NotReady, CurrentCard().StatusLine);
        }

        if (string.IsNullOrWhiteSpace(request.Task) || request.Task.Length > options.MaxTaskLength)
        {
            return OpenCodeJobResult.Refused(OpenCodeRefusal.BadTask, "The task is empty or too long.");
        }

        var source = NormalizeFolder(request.SourceFolder);
        if (source is null || !Directory.Exists(source) || IsRootOrSystem(source) || Overlaps(source, NormalizeFolder(options.JobsFolder)))
        {
            return OpenCodeJobResult.Refused(OpenCodeRefusal.BadSource, "That folder cannot be used for a job.");
        }

        var approval = request.Approval;
        var now = options.Time.GetUtcNow();
        if (approval is null || NormalizeFolder(approval.SourceFolder) is not { } approved ||
            !string.Equals(approved, source, StringComparison.OrdinalIgnoreCase) ||
            now - approval.ApprovedAt > options.ApprovalValidFor || approval.ApprovedAt > now)
        {
            return OpenCodeJobResult.Refused(OpenCodeRefusal.NoApproval, "This job needs your approval for that exact folder first.");
        }

        OpenCodeJobPlan plan;
        try
        {
            plan = await Task.Run(() => CopyToJobFolder(source), ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return OpenCodeJobResult.Refused(OpenCodeRefusal.TooLarge, "That folder is too large to copy for a job.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OpenCodeJobResult.Refused(OpenCodeRefusal.CopyFailed, "The folder could not be copied for the job.");
        }

        await server.StartJobAsync(plan.WorkFolder, request.Task, ct).ConfigureAwait(false);
        return new OpenCodeJobResult(true, OpenCodeRefusal.None, "The job started on a copy of your folder.", plan);
    }

    /// <summary>A name that does not exist yet in <paramref name="parent"/>: "name", then "name (2)", "name (3)" ...</summary>
    public static string UniqueFolder(string parent, string name)
    {
        var candidate = Path.Combine(parent, name);
        for (var i = 2; Directory.Exists(candidate) || File.Exists(candidate); i++)
        {
            candidate = Path.Combine(parent, $"{name} ({i})");
        }

        return candidate;
    }

    private OpenCodeJobPlan CopyToJobFolder(string source)
    {
        Directory.CreateDirectory(options.JobsFolder);
        var work = UniqueFolder(options.JobsFolder, new DirectoryInfo(source).Name);
        var files = 0;
        long bytes = 0;
        Copy(new DirectoryInfo(source), work, ref files, ref bytes);
        return new OpenCodeJobPlan(work, files, bytes);
    }

    private void Copy(DirectoryInfo from, string to, ref int files, ref long bytes)
    {
        Directory.CreateDirectory(to);
        foreach (var file in from.EnumerateFiles())
        {
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            files++;
            bytes += file.Length;
            if (files > options.MaxFiles || bytes > options.MaxBytes)
            {
                throw new InvalidOperationException("too large");
            }

            file.CopyTo(Path.Combine(to, file.Name), overwrite: false);
        }

        foreach (var dir in from.EnumerateDirectories())
        {
            if (SkippedFolders.Contains(dir.Name) || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            Copy(dir, Path.Combine(to, dir.Name), ref files, ref bytes);
        }
    }

    private static string? NormalizeFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool IsRootOrSystem(string folder)
    {
        var root = Path.GetPathRoot(folder)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (root is null || string.Equals(root, folder, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return windows.Length > 0 && folder.StartsWith(windows, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Overlaps(string source, string? jobs)
    {
        if (jobs is null)
        {
            return true;
        }

        static bool Inside(string child, string parent) =>
            child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(child, parent, StringComparison.OrdinalIgnoreCase);
        return Inside(source, jobs) || Inside(jobs, source);
    }
}
