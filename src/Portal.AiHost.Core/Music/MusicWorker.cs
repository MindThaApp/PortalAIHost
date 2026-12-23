using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Music;

/// <summary>
/// One installed music or stems model as the worker reports it. <see cref="Source"/> is <c>catalogue</c> (a pinned,
/// signed entry) or <c>custom</c> (the owner's own folder; never used by a packaged Host).
/// </summary>
public sealed record MusicModel(
    string Id,
    string Name,
    string Kind,
    string LicenceClass,
    string Source,
    double MaxDurationS,
    IReadOnlyDictionary<string, bool> Supports,
    long SizeBytes = 0,
    double SecondsPerOutputSecond = 1.0)
{
    public bool Can(string feature) => Supports.TryGetValue(feature, out var yes) && yes;
}

/// <summary>Whether the worker can run at all, and why not.</summary>
public sealed record MusicWorkerCheck(bool Present, string? Reason = null, string? Code = null);

/// <summary>
/// One run of the worker. Every path is inside the job's own work folder: the source is the Host's copy of the upload, and
/// the worker writes 32-bit float WAV files only into <see cref="WorkDir"/>. Prompts and lyrics are never logged.
/// </summary>
public sealed class MusicWorkRequest
{
    /// <summary>generate, extend, loop, remake or separate.</summary>
    public required string Op { get; init; }

    public required string JobId { get; init; }
    public required string WorkDir { get; init; }
    public required MusicModel Model { get; init; }
    public string Prompt { get; init; } = "";
    public string? Lyrics { get; init; }
    public bool Instrumental { get; init; } = true;

    /// <summary>Seconds of new audio per output (generate and loop: the whole length; extend: the added part).</summary>
    public double DurationS { get; init; }

    public double? Bpm { get; init; }
    public string? Key { get; init; }
    public long Seed { get; init; }
    public int Count { get; init; } = 1;

    /// <summary>The Host's copy of the source in the work folder, or null.</summary>
    public string? SourcePath { get; init; }

    public int? Bars { get; init; }

    /// <summary>Remake only (0 to 1): how closely the remake follows the source song.</summary>
    public double? Strength { get; init; }

    /// <summary>Stems jobs: the stems asked for, in order. Also the roles the outputs must carry.</summary>
    public IReadOnlyList<string> Stems { get; init; } = [];

    /// <summary>The roles the outputs must carry, in order (mix, variation_2... or the stems).</summary>
    public required IReadOnlyList<string> Roles { get; init; }
}

/// <summary>
/// A progress report: the stage and how far it is (0 to 1). With several outputs, <see cref="Output"/> (0-based) says which
/// one the fraction belongs to. The Host maps these into its own monotonic job progress; a report that goes back is ignored.
/// </summary>
public readonly record struct MusicWorkerProgress(string Stage, double Fraction, int Output = 0);

/// <summary>One file the worker made: its role and a plain file name inside the work folder.</summary>
public sealed record MusicWorkerOutput(string Role, string FileName);

/// <summary>A worker failure with a stable error code (engine_error, engine_restarting, engine_blocked_by_windows...).</summary>
public sealed class MusicWorkerException(string code, string message, bool clientMessage = false) : Exception(message)
{
    public string Code { get; } = code;

    /// <summary>True when <see cref="Exception.Message"/> is fixed Host text safe to show a client (never worker stderr/stdout).</summary>
    public bool ClientMessage { get; } = clientMessage;
}

/// <summary>
/// The music and stems engine. The personal build's Python add-on (phase 3) and any later native engine implement this;
/// tests use a fake that writes test tones. Read-only towards everything outside the work folder it is given.
/// </summary>
public interface IMusicWorker
{
    /// <summary>
    /// True for the owner-only add-on loaded from a folder outside the package. A packaged (Store) Host never uses an
    /// add-on worker, whatever is installed on the PC.
    /// </summary>
    bool IsAddon { get; }

    MusicWorkerCheck Check();

    /// <summary>The installed models of both kinds (music and stems). Cheap: no model is loaded.</summary>
    IReadOnlyList<MusicModel> ListModels();

    /// <summary>Runs one job and returns its outputs (32-bit float WAV files in the work folder).</summary>
    Task<IReadOnlyList<MusicWorkerOutput>> RunAsync(MusicWorkRequest request, IProgress<MusicWorkerProgress> progress, CancellationToken ct);
}

/// <summary>Builds of the Host decide here which music worker may run (docs/design/music-stems.md section 4).</summary>
public static class MusicAddon
{
    /// <summary>Names the owner-only add-on folder (personal builds only).</summary>
    public const string AddonVariable = "PORTAL_MUSIC_ADDON";

    /// <summary>The owner's custom models folder (shared with vision; personal builds only for music).</summary>
    public const string CustomModelsVariable = "PORTAL_CUSTOM_MODELS";

    /// <summary>
    /// The add-on folder to load, or null. A packaged Host always answers null: it never reads PORTAL_MUSIC_ADDON, so a
    /// Store install on the owner's PC cannot pick up the personal weights by accident.
    /// </summary>
    public static string? AddonFolder(bool isPackaged, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (isPackaged)
        {
            return null;
        }

        var folder = environment(AddonVariable);
        return string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder.Trim()) ? null : folder.Trim();
    }

    /// <summary>The custom models folder for music and stems, or null (always null in a packaged Host).</summary>
    public static string? CustomModelsFolder(bool isPackaged, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (isPackaged)
        {
            return null;
        }

        var folder = environment(CustomModelsVariable);
        return string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder.Trim()) ? null : folder.Trim();
    }

    /// <summary>
    /// The worker a Host may use: none in a packaged Host unless it is a native (non add-on) engine; in a personal build
    /// the add-on made from <paramref name="createAddon"/> when the add-on folder is named. Never throws.
    /// </summary>
    public static IMusicWorker? Resolve(bool isPackaged, Func<string, string?> environment, Func<string, string?, IMusicWorker?>? createAddon,
        IMusicWorker? native = null)
    {
        if (native is not null && !native.IsAddon)
        {
            return native;
        }

        if (AddonFolder(isPackaged, environment) is not { } folder || createAddon is null)
        {
            return null;
        }

        try
        {
            return createAddon(folder, CustomModelsFolder(isPackaged, environment));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The models a Host may offer: a packaged Host keeps only cleared catalogue models (commercial_ok).</summary>
    public static IReadOnlyList<MusicModel> Usable(IReadOnlyList<MusicModel> models, bool isPackaged) =>
        isPackaged
            ? [.. models.Where(m => m.Source == "catalogue" && m.LicenceClass == MusicLicenceClasses.CommercialOk)]
            : models;
}
