using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Music;

public sealed class MusicServiceOptions
{
    public required IScheduler Scheduler { get; init; }
    public required MusicOutputFolder Output { get; init; }

    /// <summary>The music and stems engine. Null: personal builds report no_engine, packaged builds no_model.</summary>
    public IMusicWorker? Worker { get; init; }

    /// <summary>
    /// True in the Store (MSIX) Host: an add-on worker is never used and only cleared catalogue models are offered, so
    /// nothing personal can reach a Store install by accident.
    /// </summary>
    public bool IsPackaged { get; init; }

    /// <summary>Where source upload ids are resolved. Null: every source is not_found.</summary>
    public UploadService? Uploads { get; init; }

    /// <summary>True once the Host started quitting (new jobs answer host_stopping).</summary>
    public Func<bool>? Stopping { get; init; }

    /// <summary>ffmpeg for flac and mp3 files. Null: only wav is made.</summary>
    public IMediaTools? Media { get; init; }

    /// <summary>Output types offered (music; stems never offer mp3). wav needs nothing; flac and mp3 come with ffmpeg (phase 4).</summary>
    public IReadOnlyList<string> Formats { get; init; } = [MusicFormats.Wav];

    /// <summary>The formats offered now (read at each capabilities call, so mp3 can appear once ffmpeg has been probed). Null: <see cref="Formats"/>.</summary>
    public Func<IReadOnlyList<string>>? FormatSource { get; init; }

    /// <summary>Called when what capabilities say about music or stems changed (the Host bumps the capabilities revision).</summary>
    public Action? AvailabilityChanged { get; init; }

    /// <summary>Learned seconds-per-output-second of each model (estimates become "measured" after five jobs). Null: the model's own rate.</summary>
    public MusicRateStore? Rates { get; init; }

    /// <summary>Free bytes on the drive of a folder. Null: the drive's own answer.</summary>
    public Func<string, long?>? FreeSpace { get; init; }

    /// <summary>Kept free on the data drive on top of the space every open job has claimed (see MusicService.DiskNeedBytes).</summary>
    public long DiskReserveBytes { get; init; } = 1L << 30;

    /// <summary>
    /// The most memory a model could use right now: the larger of the free RAM and the free VRAM of the first GPU, in
    /// bytes. Null (or a null answer): unknown, and every model counts as fitting.
    /// </summary>
    public Func<long?>? FreeMemoryBytes { get; init; }

    /// <summary>True while the user has paused the app with this id (its new jobs get app_paused). Null: never paused.</summary>
    public Func<string, bool>? IsAppPaused { get; init; }

    public int MaxOpenJobsPerApp { get; init; } = MusicLimits.MaxOpenJobsPerApp;
    public TimeSpan QueueDeadline { get; init; } = TimeSpan.FromHours(12);

    /// <summary>How long DELETE waits for a running job to end before it answers.</summary>
    public TimeSpan CancelWait { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Host log (ids, sizes and timings only: never prompts, lyrics or paths).</summary>
    public Action<string>? Log { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Tests only: awaited after each result file is moved into place (index, job token).</summary>
    internal Func<int, CancellationToken, Task>? AfterSaveStep { get; init; }

    /// <summary>Tests only: awaited once, after the first block of the source copy is written (job token).</summary>
    internal Func<CancellationToken, Task>? AfterSourceChunk { get; init; }

    /// <summary>Tests only: runs after a job is recorded and before its task starts.</summary>
    internal Action? BeforeJobStarts { get; init; }
}

/// <summary>
/// Music creation and stem separation (docs/design/music-stems.md, docs/api-v1.md "Music and stems"). Apps on this PC only:
/// a paired device gets feature_disabled. Jobs share the image and video lane (one heavy job at a time, batch class),
/// belong to the app that made them, report monotonic progress and leave no file behind when cancelled or failed.
/// Sources are the caller's own audio uploads, copied into the job's work folder; results are new unique files in the
/// Host's generated\music and generated\stems folders.
/// </summary>
public sealed partial class MusicService : IAsyncDisposable
{
    /// <summary>Scheduler kind: the image and video lane.</summary>
    public const string SchedulerKind = AiHostRuntime.GenerationSlot;

    /// <summary>Bytes per second of the 24-bit stereo 44.1 kHz WAV outputs (for the disk check and the estimate).</summary>
    public const long OutputBytesPerSecond = 44100L * 2 * 3;

    /// <summary>Bytes per second of a 32-bit float stereo 44.1 kHz WAV decoded from a non-WAV source.</summary>
    public const long DecodedSourceBytesPerSecond = 44100L * 2 * 4;

    /// <summary>The worker writes 32-bit float WAV files: 4/3 of the size of the 24-bit outputs made from them.</summary>
    public const double WorkingFloatFactor = 4.0 / 3.0;

    /// <summary>
    /// Headroom on a job's peak disk use (source copy + float work files + 24-bit outputs): the worker's own scratch
    /// files, WAV headers and file-system rounding. 25 % keeps a job from filling the drive when the worker writes a little
    /// more than the estimate.
    /// </summary>
    public const double DiskSafetyFactor = 1.25;

    private readonly MusicServiceOptions _o;
    private readonly ConcurrentDictionary<string, Job> _jobs = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _decodeGate = new(2, 2);
    private readonly Dictionary<(string AppId, string DeviceId), int> _decodingSlots = new();
    private readonly ConcurrentDictionary<long, Task> _decodingTasks = new();
    private readonly CancellationTokenSource _lifetime = new();
    private long _nextDecodeId;
    private int _disposed;

    /// <summary>
    /// Disk space claimed by every open (queued or running) job: added under the <c>_jobs</c> lock when a job is recorded,
    /// released once when it ends in any state. Kept in memory only, so a restarted Host starts at zero (its work folders
    /// are swept at start).
    /// </summary>
    private long _claimedBytes;

    public MusicService(MusicServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _o = options;
    }

    // ---- availability ------------------------------------------------------------------------------

    /// <summary>One read of the worker: its check and its models, each asked once. Failed: the worker threw.</summary>
    private sealed record WorkerState(IMusicWorker? Worker, MusicWorkerCheck? Check, IReadOnlyList<MusicModel> Models, bool Failed)
    {
        public IReadOnlyList<MusicModel> Of(string kind) => [.. Models.Where(m => m.Kind == kind)];
    }

    /// <summary>
    /// The worker this Host may use now and the models it may offer (packaged: no add-on, cleared catalogue models only).
    /// Never throws: a worker that throws is reported as failed and logged without its message.
    /// </summary>
    private WorkerState ReadWorker()
    {
        if (_o.Worker is not { } w || (_o.IsPackaged && w.IsAddon))
        {
            return new(null, null, [], false);
        }

        try
        {
            var check = w.Check();
            return check.Present
                ? new(w, check, MusicAddon.Usable(w.ListModels(), _o.IsPackaged), false)
                : new(null, check, [], false);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("Music worker check failed: " + e.GetType().Name);
            return new(null, null, [], true);
        }
    }

    private string? _lastShape;

    /// <summary>
    /// Tells the Host when the models, the engine state or the formats changed (not when a job merely makes the state busy), so
    /// apps that cache capabilities read them again.
    /// </summary>
    private void NotifyIfChanged(WorkerState state)
    {
        var shape = string.Join('|', state.Models.Select(m => m.Kind + ":" + m.Id)) + "/" + state.Failed + "/" + (state.Worker is null) + "/"
            + string.Join(',', FormatsOf(false)) + "/" + string.Join(',', FormatsOf(true));
        var previous = Interlocked.Exchange(ref _lastShape, shape);
        if (previous is not null && previous != shape)
        {
            _o.AvailabilityChanged?.Invoke();
        }
    }

    /// <summary>"Clear music results" (Settings): deletes the Host's own finished result files, or those older than a time. Never anything else.</summary>
    public (int Files, long Bytes) CountResults() => _o.Output.CountResults();

    public (int Files, long Bytes) ClearResults(TimeSpan? olderThan = null) => _o.Output.ClearResults(olderThan, _o.Time.GetUtcNow());

    /// <summary>generation.music and generation.stems of capabilities. The worker is asked once per call; never throws.</summary>
    public MusicAvailability Availability()
    {
        WorkerState state;
        bool running;
        try
        {
            state = ReadWorker();
            running = _jobs.Values.Any(j => j.SnapshotState() == GenerationJobStates.Running);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _o.Log?.Invoke("Music availability failed: " + e.GetType().Name);
            state = new(null, null, [], true);
            running = false;
        }

        NotifyIfChanged(state);

        MusicCapability Cap(string kind, double max)
        {
            var models = state.Of(kind);
            var detail = models.Count > 0 ? (running ? GenerationDetailStates.Busy : GenerationDetailStates.Ready)
                : state.Failed ? GenerationDetailStates.WorkerError
                : state.Worker is null && !_o.IsPackaged ? GenerationDetailStates.NoEngine
                : GenerationDetailStates.NoModel;
            var available = models.Count > 0;
            return new MusicCapability
            {
                Available = available,
                Detail = detail,
                Models = [.. models.Select(m => Info(m, extras: false))],
                MaxDurationS = max,
                Formats = available ? FormatsOf(kind == MusicModelKinds.Stems) : [],
            };
        }

        return new MusicAvailability(Cap(MusicModelKinds.Music, MusicLimits.MaxDurationS), Cap(MusicModelKinds.Stems, MusicLimits.MaxStemsSourceS));
    }

    private List<string> FormatsOf(bool stems) => [.. (_o.FormatSource?.Invoke() ?? _o.Formats).Where(f => MusicFormats.IsKnown(f) && !(stems && f == MusicFormats.Mp3)).Distinct()];

    /// <summary>
    /// What a model needs in memory while it runs: its files times 1.25 plus 1 GiB for activations (a rough rule, not
    /// measured on real weights). Zero when the model's size is not known.
    /// </summary>
    internal static long MemoryNeedBytes(MusicModel m) => m.SizeBytes <= 0 ? 0 : (long)(m.SizeBytes * 1.25) + (1L << 30);

    /// <summary>False only when the free memory is known and smaller than what the model needs.</summary>
    private bool FitsMemory(MusicModel m)
    {
        var need = MemoryNeedBytes(m);
        return need == 0 || _o.FreeMemoryBytes?.Invoke() is not { } free || free >= need;
    }

    private ApiException InsufficientMemory(MusicModel m) =>
        new(ErrorCodes.InsufficientMemory, "This PC does not have enough free memory for this model now.")
        {
            Details = new() { ["needed_bytes"] = JsonSerializer.SerializeToElement(MemoryNeedBytes(m), AiHostJsonContext.Default.Int64) },
        };

    private MusicModelInfo Info(MusicModel m, bool extras, bool isDefault = false) => new()
    {
        Id = m.Id,
        Name = m.Name,
        Kind = m.Kind,
        LicenceClass = m.LicenceClass,
        Source = extras ? m.Source : null,
        MaxDurationS = m.MaxDurationS,
        Supports = new Dictionary<string, bool>(m.Supports, StringComparer.Ordinal),
        SizeBytes = extras ? m.SizeBytes : null,
        FitsThisPc = extras ? FitsMemory(m) : null,
        Default = extras ? isDefault : null,
    };

    /// <summary>GET /host/music/models: the music and stems models this Host offers, the default of each kind first.</summary>
    public List<MusicModelInfo> ListModels()
    {
        var state = ReadWorker();
        var list = new List<MusicModelInfo>();
        foreach (var kind in new[] { MusicModelKinds.Music, MusicModelKinds.Stems })
        {
            var models = state.Of(kind);
            list.AddRange(models.Select((m, i) => Info(m, extras: true, isDefault: i == 0)));
        }

        return list;
    }

    // ---- routes ------------------------------------------------------------------------------------

    public void MapRoutes(ApiPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        var json = AiHostJsonContext.Default;
        pipeline.Map("GET", Routes.MusicModels, c => c.WriteJsonAsync(200, ListModelsFor(LocalOnly(c)), json.ListMusicModelInfo));
        pipeline.Map("POST", Routes.MusicEstimate, async c =>
        {
            var owner = LocalOnly(c);
            var est = await EstimateAsync(owner, c.ReadJson(json.MusicJobRequest), c.Aborted).ConfigureAwait(false);
            await c.WriteJsonAsync(200, est, json.MusicEstimate).ConfigureAwait(false);
        });
        pipeline.Map("POST", Routes.MusicJobs, async c =>
        {
            var owner = LocalOnly(c);
            var job = await CreateMusicAsync(owner, c.ReadJson(json.MusicJobRequest), c.Aborted).ConfigureAwait(false);
            c.ResponseHeaders["Location"] = Routes.MusicJobs + "/" + job.Id;
            await c.WriteJsonAsync(202, job, json.MusicJob).ConfigureAwait(false);
        });
        pipeline.Map("POST", Routes.StemsJobs, async c =>
        {
            var owner = LocalOnly(c);
            var job = await CreateStemsAsync(owner, c.ReadJson(json.StemsJobRequest), c.Aborted).ConfigureAwait(false);
            c.ResponseHeaders["Location"] = Routes.StemsJobs + "/" + job.Id;
            await c.WriteJsonAsync(202, job, json.MusicJob).ConfigureAwait(false);
        });
        foreach (var stems in new[] { false, true })
        {
            var root = RootOf(stems);
            pipeline.Map("GET", root, c => c.WriteJsonAsync(200, List(stems, LocalOnly(c)), json.MusicJobList));
            pipeline.Map("GET", root + "/{id}", c => c.WriteJsonAsync(200, Get(stems, LocalOnly(c), c.RouteValues["id"]), json.MusicJob));
            pipeline.Map("DELETE", root + "/{id}", async c =>
            {
                var job = await CancelAsync(stems, LocalOnly(c), c.RouteValues["id"]).ConfigureAwait(false);
                await c.WriteJsonAsync(200, job, json.MusicJob).ConfigureAwait(false);
            });
            pipeline.Map("GET", root + "/{id}/result", c => WriteResultAsync(c, stems, null));
            pipeline.Map("GET", root + "/{id}/result/{output}", c => WriteResultAsync(c, stems, c.RouteValues["output"]));
        }
    }

    private List<MusicModelInfo> ListModelsFor((string AppId, string DeviceId) owner)
    {
        CheckLocal(owner);
        return ListModels();
    }

    private static string RootOf(bool stems) => stems ? Routes.StemsJobs : Routes.MusicJobs;

    /// <summary>
    /// The caller, refused with feature_disabled unless it is an app on this PC. Every route calls this first, before the
    /// body is read, so a paired device (LAN or relay: a remote caller, a device id or a non-loopback transport) learns
    /// nothing from body validation.
    /// </summary>
    private static (string AppId, string DeviceId) LocalOnly(ApiContext c)
    {
        var p = c.Principal ?? throw new ApiException(ErrorCodes.AuthRequired, "Authorization: Bearer <token> is required.");
        if (p.IsRemote || c.Request.Caller?.Remote is not null)
        {
            throw NotLocal();
        }

        return (p.AppId, p.DeviceId);
    }

    private static ApiException NotLocal() =>
        new(ErrorCodes.FeatureDisabled, "Music and stems work only for apps on this PC in this version.");

    /// <summary>Same-PC only in v1: a paired device (LAN or relay) gets feature_disabled on every music route.</summary>
    private static void CheckLocal((string AppId, string DeviceId) owner)
    {
        if (owner.DeviceId != ClientPrincipal.LocalDevice)
        {
            throw NotLocal();
        }
    }

    // ---- worker errors -----------------------------------------------------------------------------

    private static readonly CrashPrivacy.CrashReportRedactor WorkerRedactor = CrashPrivacy.CrashReportRedactor.ForThisPc();

    /// <summary>A worker's own text for the Host log: anything personal or path-like is replaced, and it is cut short.</summary>
    internal static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var s = WorkerRedactor.Redact(text).ReplaceLineEndings(" ");
        return s.Length > 200 ? s[..200] : s;
    }

    /// <summary>The codes a worker failure may carry to a client; anything else becomes engine_error.</summary>
    internal static string WorkerCode(string? code) => code is ErrorCodes.EngineRestarting or ErrorCodes.EngineBlockedByWindows
        or ErrorCodes.InsufficientMemory or ErrorCodes.EngineMissing
        ? code
        : ErrorCodes.EngineError;

    /// <summary>The fixed client text of a worker error code. A worker's own message never reaches a client.</summary>
    internal static string WorkerText(string code) => code switch
    {
        ErrorCodes.EngineMissing => "Music creation and stems are not installed on this PC.",
        ErrorCodes.EngineBlockedByWindows => "Windows blocked the music engine from starting on this PC.",
        ErrorCodes.EngineRestarting => "The music engine is restarting. Try again shortly.",
        ErrorCodes.InsufficientMemory => "This PC does not have enough free memory for the job now.",
        _ => "The music engine failed on this PC.",
    };

    // ---- create ------------------------------------------------------------------------------------

    /// <summary>Everything a checked request needs to run.</summary>
    private sealed record Prepared(
        bool Stems, string Op, MusicModel Model, IReadOnlyList<string> Roles, string Format, double OutputSeconds, double NewSeconds,
        (string Path, double DurationS, long Bytes, bool IsWav, double MinS, double MaxS)? Source, MusicWorkRequest Template)
    {
        public Prepared WithDecodedSource(double durationS, long decodedBytes)
        {
            var outputSeconds = Op switch
            {
                MusicJobKinds.Extend => durationS + Template.DurationS,
                MusicJobKinds.Remake or MusicJobKinds.Separate => durationS,
                _ => OutputSeconds,
            };
            var newSeconds = Op switch
            {
                MusicJobKinds.Remake => durationS * Template.Count,
                MusicJobKinds.Separate => durationS,
                _ => NewSeconds,
            };
            var template = Op is MusicJobKinds.Remake or MusicJobKinds.Separate
                ? new MusicWorkRequest
                {
                    Op = Template.Op,
                    JobId = Template.JobId,
                    WorkDir = Template.WorkDir,
                    Model = Template.Model,
                    Prompt = Template.Prompt,
                    Lyrics = Template.Lyrics,
                    Instrumental = Template.Instrumental,
                    DurationS = durationS,
                    Bpm = Template.Bpm,
                    Key = Template.Key,
                    Seed = Template.Seed,
                    Count = Template.Count,
                    SourcePath = Template.SourcePath,
                    Bars = Template.Bars,
                    Strength = Template.Strength,
                    Stems = Template.Stems,
                    Roles = Template.Roles,
                }
                : Template;
            return this with
            {
                OutputSeconds = outputSeconds,
                NewSeconds = newSeconds,
                Source = Source is { } s ? (s.Path, durationS, decodedBytes, true, s.MinS, s.MaxS) : null,
                Template = template,
            };
        }
    }

    [GeneratedRegex("^(C|C#|Db|D|D#|Eb|E|F|F#|Gb|G|G#|Ab|A|A#|Bb|B) (major|minor)$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    private static ApiException Bad(string param, string message) => new(ErrorCodes.InvalidRequest, message, param);

    private static ApiException Unsupported(string param, string message) => new(ErrorCodes.UnsupportedParameter, message, param);

    private void CheckStopping()
    {
        if (_o.Stopping?.Invoke() == true || Volatile.Read(ref _disposed) != 0)
        {
            throw new ApiException(ErrorCodes.HostStopping, "Portal AI Host is quitting.");
        }
    }

    private static void ValidateMusicShape(MusicJobRequest r, string kind)
    {
        static bool Out(double? v, double min, double max) => v is { } x && (double.IsNaN(x) || x < min || x > max);
        if (r.Prompt is { Length: > MusicLimits.MaxPromptChars })
        {
            throw Bad("prompt", $"prompt may have at most {MusicLimits.MaxPromptChars} characters.");
        }

        if (kind is MusicJobKinds.Generate or MusicJobKinds.Remake && string.IsNullOrWhiteSpace(r.Prompt))
        {
            throw Bad("prompt", $"prompt is required for kind {kind}.");
        }

        if (r.Lyrics is { Length: > MusicLimits.MaxLyricsChars })
        {
            throw Bad("lyrics", $"lyrics may have at most {MusicLimits.MaxLyricsChars} characters.");
        }

        if (Out(r.DurationS, MusicLimits.MinDurationS, MusicLimits.MaxDurationS))
        {
            throw Bad("duration_s", "duration_s must be 5-240.");
        }

        if (Out(r.Bpm, MusicLimits.MinBpm, MusicLimits.MaxBpm))
        {
            throw Bad("bpm", "bpm must be 40-220.");
        }

        if (r.Count is { } count && (count < 1 || count > MusicLimits.MaxCount))
        {
            throw Bad("count", "count must be 1-4.");
        }

        if (r.Seed is < 0)
        {
            throw Bad("seed", "seed must be 0 or more.");
        }

        if (r.Key is { } key && !KeyPattern().IsMatch(key))
        {
            throw Bad("key", "key is a note and major or minor, for example \"F# minor\".");
        }

        if (r.Format is { } format && !MusicFormats.IsKnown(format))
        {
            throw Bad("format", "format is wav, flac or mp3.");
        }

        if (r.Model is { } model && (model.Length is 0 or > MusicLimits.MaxModelIdChars))
        {
            throw Bad("model", "model is a model id from GET /host/music/models.");
        }

        if (r.Source is { } source && (source.Upload is not { } up || !UploadService.IsUploadId(up.Trim())))
        {
            throw Bad("source", "source is {\"upload\": \"upl_...\"}, one of this app's audio uploads.");
        }

        if (kind != MusicJobKinds.Extend && r.ExtendS is not null)
        {
            throw Unsupported("extend_s", "extend_s is for kind extend.");
        }

        if (kind != MusicJobKinds.Loop && r.Bars is not null)
        {
            throw Unsupported("bars", "bars is for kind loop.");
        }

        if (kind != MusicJobKinds.Remake && r.Strength is not null)
        {
            throw Unsupported("strength", "strength is for kind remake.");
        }

        if (Out(r.Strength, MusicLimits.MinRemakeStrength, MusicLimits.MaxRemakeStrength))
        {
            throw Bad("strength", "strength must be 0-1.");
        }

        switch (kind)
        {
            case MusicJobKinds.Generate when r.Source is not null:
                throw Unsupported("source", "kind generate takes no source; use extend, loop or remake.");
            case MusicJobKinds.Extend:
                if (r.Source is null)
                {
                    throw Bad("source", "kind extend needs a source.");
                }

                if (r.DurationS is not null)
                {
                    throw Unsupported("duration_s", "kind extend takes extend_s, the length to add.");
                }

                if (r.Count is > 1)
                {
                    throw Unsupported("count", "kind extend makes one output.");
                }

                if (Out(r.ExtendS, MusicLimits.MinExtendS, MusicLimits.MaxExtendS))
                {
                    throw Bad("extend_s", "extend_s must be 5-240.");
                }

                break;
            case MusicJobKinds.Loop:
                if (r.DurationS is not null)
                {
                    throw Unsupported("duration_s", "A loop's length comes from bars and bpm.");
                }

                if (r.Bars is { } bars && (bars < MusicLimits.MinBars || bars > MusicLimits.MaxBars))
                {
                    throw Bad("bars", "bars must be 1-32.");
                }

                if (r.Bpm is null && r.Source is null)
                {
                    throw Bad("bpm", "A loop needs bpm, or a source to take it from.");
                }

                break;
            case MusicJobKinds.Remake:
                if (r.Source is null)
                {
                    throw Bad("source", "kind remake needs a source.");
                }

                if (r.DurationS is not null)
                {
                    throw Unsupported("duration_s", "A remake's length comes from its source.");
                }

                break;
        }

        if (r.Lyrics is { Length: > 0 } && r.Instrumental != false)
        {
            throw Unsupported("lyrics", "lyrics need instrumental: false.");
        }
    }

    /// <summary>The usable worker and its models, or the error a create gets without one (fixed texts only).</summary>
    private WorkerState RequireWorker(string kind)
    {
        var state = ReadWorker();
        if (state.Worker is not null)
        {
            return state;
        }

        if (state.Failed)
        {
            throw new ApiException(ErrorCodes.EngineError, WorkerText(ErrorCodes.EngineError)) { Details = MusicErrorDetails.Kind(kind) };
        }

        if (_o.IsPackaged)
        {
            throw new ApiException(ErrorCodes.ModelNotInstalled, $"No {kind} model is installed on this PC.") { Details = MusicErrorDetails.Kind(kind) };
        }

        if (state.Check?.Reason is { Length: > 0 } reason)
        {
            _o.Log?.Invoke("Music worker unavailable: " + Redact(reason));
        }

        var code = state.Check?.Code is ErrorCodes.EngineBlockedByWindows ? ErrorCodes.EngineBlockedByWindows : ErrorCodes.EngineMissing;
        throw new ApiException(code, WorkerText(code)) { Details = MusicErrorDetails.Kind(kind) };
    }

    /// <summary>The model a job runs: the named one, or the first of the kind that can do the operation.</summary>
    private static MusicModel PickModel(WorkerState state, string kind, string? wanted, Func<MusicModel, bool> can, string cannot,
        string cannotParam = "model", string? noneInstalled = null)
    {
        var models = state.Of(kind);
        if (wanted is { Length: > 0 })
        {
            var named = models.FirstOrDefault(m => m.Id == wanted);
            if (named is null)
            {
                var other = kind == MusicModelKinds.Music ? MusicModelKinds.Stems : MusicModelKinds.Music;
                if (state.Of(other).Any(m => m.Id == wanted))
                {
                    throw Unsupported("model", $"That model is a {other} model.");
                }

                throw new ApiException(ErrorCodes.ModelNotInstalled, "That model is not installed on this PC.", "model") { Details = MusicErrorDetails.Kind(kind) };
            }

            return can(named) ? named : throw Unsupported(cannotParam, cannot);
        }

        return models.FirstOrDefault(can)
            ?? throw new ApiException(ErrorCodes.ModelNotInstalled, noneInstalled ?? $"No {kind} model that can do this is installed on this PC.") { Details = MusicErrorDetails.Kind(kind) };
    }

    private string PickFormat(string? format, bool stems)
    {
        var f = format ?? MusicFormats.Wav;
        if (stems && f == MusicFormats.Mp3)
        {
            throw Unsupported("format", "Stems are wav or flac.");
        }

        return FormatsOf(stems).Contains(f) ? f : throw Unsupported("format", $"This Host does not make {f} files now (capabilities: formats).");
    }

    private static ApiException TooShort(double minS) =>
        Bad("source", string.Create(CultureInfo.InvariantCulture,
            $"The source must be at least {minS:0.#} second{(minS == 1 ? "" : "s")} long."));

    private static ApiException TooLong(double maxS, double sourceS) =>
        new(ErrorCodes.AudioTooLong, $"The source is longer than {maxS:0} seconds.", "source")
        {
            Details = new()
            {
                ["max_s"] = JsonSerializer.SerializeToElement(maxS, AiHostJsonContext.Default.Double),
                ["source_s"] = JsonSerializer.SerializeToElement(Math.Round(sourceS, 3), AiHostJsonContext.Default.Double),
            },
        };

    /// <summary>The caller's audio upload, checked against the length limits, with its decoded or raw size (for the disk claim).</summary>
    private (string Path, double DurationS, long Bytes, bool IsWav, double MinS, double MaxS) ResolveSource(
        (string AppId, string DeviceId) owner, MusicSource source, double maxS, double minS = 0)
    {
        var id = source.Upload!.Trim();
        var audio = _o.Uploads?.ResolveAudio(owner, id);
        if (audio is null)
        {
            if (_o.Uploads?.ResolveImage(owner, id) is not null || _o.Uploads?.ResolveVideo(owner, id) is not null)
            {
                throw new ApiException(ErrorCodes.UnsupportedMedia, "A source is an audio upload (wav, mp3, flac, ogg, m4a or aac).", "source");
            }

            throw new ApiException(ErrorCodes.NotFound, "No audio upload with that id.", "source");
        }

        if (minS > 0 && audio.Value.DurationS < minS)
        {
            throw TooShort(minS);
        }

        if (audio.Value.DurationS > maxS)
        {
            throw TooLong(maxS, audio.Value.DurationS);
        }

        var isWav = string.Equals(Path.GetExtension(audio.Value.Path), ".wav", StringComparison.OrdinalIgnoreCase);
        if (!isWav && _o.Media is not { Available: true })
        {
            throw new ApiException(ErrorCodes.UnsupportedMedia,
                "Non-WAV audio sources require ffmpeg on this PC; send a WAV file or install ffmpeg.", "source");
        }

        long bytes;
        if (isWav)
        {
            try
            {
                bytes = new FileInfo(audio.Value.Path).Length;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ApiException(ErrorCodes.NotFound, "No audio upload with that id.", "source");
            }
        }
        else
        {
            if (!File.Exists(audio.Value.Path))
            {
                throw new ApiException(ErrorCodes.NotFound, "No audio upload with that id.", "source");
            }

            bytes = (long)Math.Ceiling(audio.Value.DurationS * DecodedSourceBytesPerSecond) + 44;
        }

        return (audio.Value.Path, audio.Value.DurationS, bytes, isWav, minS, maxS);
    }

    private static IReadOnlyList<string> VariationRoles(int count) =>
        [.. Enumerable.Range(1, count).Select(i => i == 1 ? "mix" : "variation_" + i.ToString(CultureInfo.InvariantCulture))];

    private Prepared PrepareMusic((string AppId, string DeviceId) owner, MusicJobRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        CheckLocal(owner);
        CheckStopping();
        var kind = r.Kind ?? MusicJobKinds.Generate;
        if (!MusicJobKinds.IsKnown(kind))
        {
            throw Bad("kind", "kind is generate, extend, loop or remake.");
        }

        ValidateMusicShape(r, kind);
        var state = RequireWorker(MusicModelKinds.Music);
        var lyrics = r.Lyrics is { Length: > 0 };
        var model = PickModel(state, MusicModelKinds.Music, r.Model, m => m.Can(kind),
            $"That model cannot do kind {kind}.",
            noneInstalled: kind == MusicJobKinds.Remake ? "No music model that can remake is installed on this PC." : null);
        if (lyrics && !model.Can("lyrics"))
        {
            throw Unsupported("lyrics", "That model cannot sing lyrics.");
        }

        if (r.DurationS is { } d && d > model.MaxDurationS)
        {
            throw Bad("duration_s", $"This model makes at most {model.MaxDurationS:0} seconds.");
        }

        var bars = kind == MusicJobKinds.Loop ? r.Bars ?? 4 : (int?)null;
        var loopSeconds = bars is { } b ? b * 4 * 60 / (r.Bpm ?? 120) : 0;
        if (loopSeconds > model.MaxDurationS)
        {
            throw Bad("bars", $"This loop would be {loopSeconds:0} seconds; this model makes at most {model.MaxDurationS:0}. Use fewer bars or a faster bpm.");
        }

        var extendSeconds = r.ExtendS ?? MusicLimits.DefaultExtendS;
        if (kind == MusicJobKinds.Extend && extendSeconds > model.MaxDurationS)
        {
            throw Bad("extend_s", $"This model adds at most {model.MaxDurationS:0} seconds.");
        }

        var format = PickFormat(r.Format, stems: false);
        var minSourceS = kind == MusicJobKinds.Remake ? MusicLimits.MinRemakeSourceS : 0;
        var maxSourceS = kind == MusicJobKinds.Remake
            ? Math.Min(MusicLimits.MaxExtendSourceS, model.MaxDurationS)
            : MusicLimits.MaxExtendSourceS;
        (string Path, double DurationS, long Bytes, bool IsWav, double MinS, double MaxS)? source =
            r.Source is { } s ? ResolveSource(owner, s, maxSourceS, minSourceS) : null;
        var count = kind == MusicJobKinds.Extend ? 1 : r.Count ?? 1;
        (double newSeconds, double outputSeconds) = kind switch
        {
            MusicJobKinds.Extend => (extendSeconds, source!.Value.DurationS + extendSeconds),
            MusicJobKinds.Loop => (loopSeconds, loopSeconds),
            MusicJobKinds.Remake => (source!.Value.DurationS, source!.Value.DurationS),
            _ => (r.DurationS ?? MusicLimits.DefaultDurationS, r.DurationS ?? MusicLimits.DefaultDurationS),
        };
        var roles = VariationRoles(count);
        var template = new MusicWorkRequest
        {
            Op = kind,
            JobId = "",
            WorkDir = "",
            Model = model,
            Prompt = r.Prompt ?? "",
            Lyrics = lyrics ? r.Lyrics : null,
            Instrumental = r.Instrumental ?? true,
            DurationS = newSeconds,
            Bpm = r.Bpm,
            Key = r.Key,
            Seed = r.Seed ?? RandomNumberGenerator.GetInt32(int.MaxValue),
            Count = count,
            Bars = bars,
            Strength = kind == MusicJobKinds.Remake ? r.Strength ?? MusicLimits.DefaultRemakeStrength : null,
            Roles = roles,
        };
        return new Prepared(false, kind, model, roles, format, outputSeconds, newSeconds * count, source, template);
    }

    private Prepared PrepareStems((string AppId, string DeviceId) owner, StemsJobRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        CheckLocal(owner);
        CheckStopping();
        if (r.Source is not { } source)
        {
            throw Bad("source", "source is required: {\"upload\": \"upl_...\"}.");
        }

        if (source.Upload is not { } up || !UploadService.IsUploadId(up.Trim()))
        {
            throw Bad("source", "source is {\"upload\": \"upl_...\"}, one of this app's audio uploads.");
        }

        if (r.Stems is { } asked && (asked.Count == 0 || asked.Any(x => x is null || !StemNames.All.Contains(x)) || asked.Distinct().Count() != asked.Count))
        {
            throw Bad("stems", "stems is a list of distinct names: vocals, drums, bass, other, piano, guitar.");
        }

        if (r.Format is { } format && !MusicFormats.IsKnown(format))
        {
            throw Bad("format", "format is wav or flac.");
        }

        if (r.Model is { } model && (model.Length is 0 or > MusicLimits.MaxModelIdChars))
        {
            throw Bad("model", "model is a model id from GET /host/music/models.");
        }

        var stems = r.Stems ?? [.. StemNames.Four];
        var state = RequireWorker(MusicModelKinds.Stems);
        var picked = PickModel(state, MusicModelKinds.Stems, r.Model, m => stems.All(m.Can), "That model cannot make every stem asked for (piano and guitar need a 6-stem model).", "stems");
        var fmt = PickFormat(r.Format, stems: true);
        var src = ResolveSource(owner, source, MusicLimits.MaxStemsSourceS);
        var template = new MusicWorkRequest
        {
            Op = MusicJobKinds.Separate,
            JobId = "",
            WorkDir = "",
            Model = picked,
            DurationS = src.DurationS,
            Stems = stems,
            Count = stems.Count,
            Roles = stems,
        };
        return new Prepared(true, MusicJobKinds.Separate, picked, stems, fmt, src.DurationS, src.DurationS, src, template);
    }

    /// <summary>
    /// The checks that need the queue and the disk, shared by create and estimate. Returns the disk space the job claims.
    /// The disk check counts the space every other open job has claimed, so jobs queued together cannot overcommit the drive.
    /// </summary>
    private long CheckCapacity((string AppId, string DeviceId) owner, Prepared p, int alreadyReservedSlots = 0, long alreadyClaimedBytes = 0)
    {
        if (_o.IsAppPaused?.Invoke(owner.AppId) == true)
        {
            throw new ApiException(ErrorCodes.AppPaused, "The user has paused this app in Portal AI Host. Ask them to resume it.");
        }

        if (!FitsMemory(p.Model))
        {
            throw InsufficientMemory(p.Model);
        }

        var reserved = _decodingSlots.GetValueOrDefault(owner);
        var open = _jobs.Values.Count(j => j.AppId == owner.AppId && j.DeviceId == owner.DeviceId && !j.IsFinal) + reserved - alreadyReservedSlots;
        if (open >= _o.MaxOpenJobsPerApp)
        {
            throw new ApiException(ErrorCodes.QueueFull, $"This app has {_o.MaxOpenJobsPerApp} music and stems jobs open. Try again later.",
                retryAfterMs: 10_000);
        }

        var need = DiskNeedBytes(p.Source?.Bytes ?? 0, p.OutputSeconds, p.Roles.Count);
        EnsureFree(Interlocked.Read(ref _claimedBytes) - alreadyClaimedBytes + need);
        return need;
    }

    /// <summary>Throws insufficient_storage unless the data drive has <paramref name="claimed"/> plus the reserve free.</summary>
    private void EnsureFree(long claimed)
    {
        var needed = claimed + _o.DiskReserveBytes;
        if (FreeBytes() is { } f && f < needed)
        {
            throw InsufficientStorage(needed);
        }
    }

    private static ApiException InsufficientStorage(long needed) =>
        new(ErrorCodes.InsufficientStorage, "There is not enough free disk space on this PC for the result.")
        {
            Details = new() { ["needed_bytes"] = JsonSerializer.SerializeToElement(needed, AiHostJsonContext.Default.Int64) },
        };

    /// <summary>
    /// A job's peak use of the data drive: the source copy, the worker's 32-bit float WAV files (4/3 of the outputs) and
    /// the 24-bit outputs, times <see cref="DiskSafetyFactor"/>.
    /// </summary>
    public static long DiskNeedBytes(long sourceBytes, double outputSeconds, int outputs)
    {
        var output = (double)(long)Math.Ceiling(outputSeconds * OutputBytesPerSecond) * outputs;
        return (long)Math.Ceiling((Math.Max(0, sourceBytes) + output + (output * WorkingFloatFactor)) * DiskSafetyFactor);
    }

    /// <summary>The disk space open jobs have claimed now (tests and diagnostics).</summary>
    internal long ClaimedBytes => Interlocked.Read(ref _claimedBytes);

    /// <summary>Releases a job's disk claim; safe to call more than once (only the first call releases).</summary>
    private void ReleaseClaim(Job job)
    {
        var claim = Interlocked.Exchange(ref job.ClaimBytes, 0);
        if (claim != 0)
        {
            Interlocked.Add(ref _claimedBytes, -claim);
        }
    }

    private static long OutputBytes(Prepared p) => (long)Math.Ceiling(p.OutputSeconds * OutputBytesPerSecond) * p.Roles.Count;

    private long? FreeBytes()
    {
        var folder = _o.Output.WorkRoot;
        try
        {
            return _o.FreeSpace is { } probe ? probe(folder) : new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private double RateOf(Prepared p, out string source)
    {
        var measured = _o.Rates?.Median(p.Model.Id);
        source = measured is null ? "hardware" : "measured";
        return measured ?? p.Model.SecondsPerOutputSecond;
    }

    private string SourceOf(Prepared p)
    {
        _ = RateOf(p, out var source);
        return source;
    }

    private int EstimateSeconds(Prepared p) =>
        (int)Math.Ceiling(5 + (p.NewSeconds * Math.Max(0.01, RateOf(p, out _))));

    /// <summary>POST /host/music/jobs/estimate: every check of create, nothing queued, no model loaded.</summary>
    public Task<MusicEstimate> EstimateAsync((string AppId, string DeviceId) owner, MusicJobRequest request, CancellationToken ct)
    {
        var p = PrepareMusic(owner, request);
        lock (_jobs)
        {
            _ = CheckCapacity(owner, p);
        }

        return Task.FromResult(new MusicEstimate
        {
            Model = p.Model.Id,
            EstimatedSeconds = EstimateSeconds(p),
            EstimateSource = SourceOf(p),
            FitsThisPc = FitsMemory(p.Model),
            OutputBytes = OutputBytes(p),
        });
    }

    public Task<MusicJob> CreateMusicAsync((string AppId, string DeviceId) owner, MusicJobRequest request, CancellationToken ct) =>
        CreateAsync(owner, PrepareMusic(owner, request), ct);

    public Task<MusicJob> CreateStemsAsync((string AppId, string DeviceId) owner, StemsJobRequest request, CancellationToken ct) =>
        CreateAsync(owner, PrepareStems(owner, request), ct);

    private static string NewJobId(bool stems) =>
        (stems ? "stm_" : "mus_") + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    private void ReleaseDecodeReservation((string AppId, string DeviceId) owner, ref long reservedClaim, ref bool slotReleased, bool adjustClaimed = true)
    {
        if (slotReleased)
        {
            return;
        }

        slotReleased = true;
        var claim = Interlocked.Exchange(ref reservedClaim, 0);
        if (adjustClaimed && claim != 0)
        {
            Interlocked.Add(ref _claimedBytes, -claim);
        }

        if (_decodingSlots.TryGetValue(owner, out var n))
        {
            if (n <= 1)
            {
                _decodingSlots.Remove(owner);
            }
            else
            {
                _decodingSlots[owner] = n - 1;
            }
        }
    }

    private ApiException MapDecodeFailure(EngineException e)
    {
        _o.Log?.Invoke($"Audio decode failed: {e.ErrorCode} ({Redact(e.Message)})");
        if (e.ErrorCode == ErrorCodes.EngineMissing)
        {
            return new ApiException(ErrorCodes.UnsupportedMedia,
                "Non-WAV audio sources require ffmpeg on this PC; send a WAV file or install ffmpeg.", "source");
        }

        if (e.ErrorCode == ErrorCodes.EngineBlockedByWindows)
        {
            return new ApiException(ErrorCodes.EngineBlockedByWindows,
                "Windows blocked ffmpeg from starting on this PC.");
        }

        if (e.ErrorCode == ErrorCodes.DeadlineExceeded)
        {
            return new ApiException(ErrorCodes.EngineError, "Audio decoding timed out.");
        }

        EnsureFree(Interlocked.Read(ref _claimedBytes));

        if (e.Details == "timeout"
            || e.Message.Contains("ran too long", StringComparison.OrdinalIgnoreCase)
            || e.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase))
        {
            return new ApiException(ErrorCodes.EngineError, "Audio decoding timed out.");
        }

        if (e.Details is "start_failed" or "job_object_failed"
            || e.Message.Contains("did not start", StringComparison.OrdinalIgnoreCase)
            || e.Message.Contains("job object", StringComparison.OrdinalIgnoreCase))
        {
            return new ApiException(ErrorCodes.EngineError, "The audio decoder could not start on this PC.");
        }

        return new ApiException(ErrorCodes.UnsupportedMedia, "The source audio could not be decoded.", "source");
    }

    private async Task<MusicJob> CreateAsync((string AppId, string DeviceId) owner, Prepared p, CancellationToken ct)
    {
        if (p.Source is not { IsWav: false } src)
        {
            return Start(owner, p);
        }

        var media = _o.Media ?? throw new ApiException(ErrorCodes.UnsupportedMedia,
            "Non-WAV audio sources require ffmpeg on this PC; send a WAV file or install ffmpeg.", "source");

        var decodeId = Interlocked.Increment(ref _nextDecodeId);
        var decodeDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long reservedClaim;
        lock (_jobs)
        {
            CheckStopping();
            reservedClaim = CheckCapacity(owner, p);
            Interlocked.Add(ref _claimedBytes, reservedClaim);
            _decodingSlots[owner] = _decodingSlots.GetValueOrDefault(owner) + 1;
            _decodingTasks[decodeId] = decodeDone.Task;
        }

        var id = NewJobId(p.Stems);
        string? workDir = null;
        var handedOff = false;
        var decodeHeld = false;
        var slotReleased = false;
        try
        {
            CancellationTokenSource decodeCts;
            try
            {
                decodeCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            }
            catch (ObjectDisposedException)
            {
                CheckStopping();
                throw;
            }

            using (decodeCts)
            {
                string decodedPath;
                try
                {
                    await _decodeGate.WaitAsync(decodeCts.Token).ConfigureAwait(false);
                    decodeHeld = true;
                    decodeCts.Token.ThrowIfCancellationRequested();
                    workDir = _o.Output.CreateWorkFolder(id);
                    decodedPath = Path.Combine(workDir, "source.wav");
                    await media.DecodeAudioToWavAsync(src.Path, decodedPath, src.MaxS + 1.0, decodeCts.Token).ConfigureAwait(false);
                    decodeCts.Token.ThrowIfCancellationRequested();
                }
                catch (OperationCanceledException) when (decodeCts.IsCancellationRequested)
                {
                    CheckStopping();
                    throw;
                }
                catch (EngineException e)
                {
                    throw MapDecodeFailure(e);
                }
                finally
                {
                    if (decodeHeld)
                    {
                        _decodeGate.Release();
                        decodeHeld = false;
                    }
                }

                var wav = MusicAudio.ReadWavInfo(decodedPath);
                if (wav is not { Frames: > 0 } info)
                {
                    throw new ApiException(ErrorCodes.UnsupportedMedia, "The source audio holds no readable sound.", "source");
                }

                if (src.MinS > 0 && info.DurationS < src.MinS)
                {
                    throw TooShort(src.MinS);
                }

                if (info.DurationS > src.MaxS)
                {
                    throw TooLong(src.MaxS, info.DurationS);
                }

                var decodedBytes = new FileInfo(decodedPath).Length;
                var updated = p.WithDecodedSource(info.DurationS, decodedBytes);
                var job = Start(owner, updated, (id, workDir, decodedPath),
                    consumeReservation: () => ReleaseDecodeReservation(owner, ref reservedClaim, ref slotReleased, adjustClaimed: false),
                    reservedClaim: reservedClaim);
                handedOff = true;
                return job;
            }
        }
        finally
        {
            if (!slotReleased)
            {
                lock (_jobs)
                {
                    ReleaseDecodeReservation(owner, ref reservedClaim, ref slotReleased);
                }
            }

            if (!handedOff && workDir is not null)
            {
                Guard(() => _o.Output.CleanWorkFolder(workDir));
            }

            _decodingTasks.TryRemove(decodeId, out _);
            decodeDone.TrySetResult();
        }
    }

    /// <summary>
    /// Records the job with its disk claim and starts its task. WAV jobs touch nothing on disk here; non-WAV jobs already
    /// hold their decoded WAV in the job's work folder, which RunAsync removes on every exit path.
    /// </summary>
    private MusicJob Start((string AppId, string DeviceId) owner, Prepared p,
        (string Id, string WorkDir, string SourceCopy)? preallocated = null,
        Action? consumeReservation = null, long reservedClaim = 0)
    {
        Job job;
        lock (_jobs)
        {
            CheckStopping();
            var claim = CheckCapacity(owner, p,
                alreadyReservedSlots: consumeReservation is null ? 0 : 1,
                alreadyClaimedBytes: reservedClaim);
            consumeReservation?.Invoke();
            var id = preallocated?.Id ?? NewJobId(p.Stems);
            job = new Job(id, p, owner.AppId, owner.DeviceId, _o.Time.GetUtcNow(), EstimateSeconds(p))
            {
                ClaimBytes = claim,
                WorkDir = preallocated?.WorkDir,
                SourceCopy = preallocated?.SourceCopy,
            };
            Interlocked.Add(ref _claimedBytes, claim - reservedClaim);
            _jobs[id] = job;
        }

        Prune();
        _o.BeforeJobStarts?.Invoke();
        job.Task = Task.Run(() => RunAsync(job));
        return job.Snapshot();
    }

    private Job Find(bool stems, (string AppId, string DeviceId) owner, string id) =>
        _jobs.TryGetValue(id, out var job) && job.Prepared.Stems == stems && job.AppId == owner.AppId && job.DeviceId == owner.DeviceId
            ? job
            : throw new ApiException(ErrorCodes.NotFound, "No such job.");

    public MusicJob Get(bool stems, (string AppId, string DeviceId) owner, string id)
    {
        CheckLocal(owner);
        return Find(stems, owner, id).Snapshot();
    }

    public MusicJobList List(bool stems, (string AppId, string DeviceId) owner)
    {
        CheckLocal(owner);
        return new MusicJobList
        {
            Data = [.. _jobs.Values.Where(j => j.Prepared.Stems == stems && j.AppId == owner.AppId && j.DeviceId == owner.DeviceId)
                .OrderByDescending(j => j.CreatedAt).ThenByDescending(j => j.Sequence).Select(j => j.Snapshot())],
        };
    }

    /// <summary>Cancels a queued or running job and answers once it ended (bounded wait). A finished job is returned as it is.</summary>
    public async Task<MusicJob> CancelAsync(bool stems, (string AppId, string DeviceId) owner, string id)
    {
        CheckLocal(owner);
        var job = Find(stems, owner, id);
        if (!job.IsFinal)
        {
            await job.Cancel.CancelAsync().ConfigureAwait(false);
            if (job.Task is { } t)
            {
                await Task.WhenAny(t, Task.Delay(_o.CancelWait)).ConfigureAwait(false);
            }
        }

        return job.Snapshot();
    }

    private async Task WriteResultAsync(ApiContext c, bool stems, string? outputId)
    {
        var owner = LocalOnly(c);
        CheckLocal(owner);
        var job = Find(stems, owner, c.RouteValues["id"]);
        var output = job.Output(outputId ?? "out_1") ?? throw new ApiException(ErrorCodes.NotFound, "The job has no such output (yet).");
        FileStream stream;
        try
        {
            stream = new FileStream(output.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ApiException(ErrorCodes.NotFound, "The result file is no longer on this PC.");
        }

        await using (stream.ConfigureAwait(false))
        {
            c.ResponseHeaders["Content-Length"] = stream.Length.ToString(CultureInfo.InvariantCulture);
            c.ResponseHeaders["Content-Disposition"] = "attachment; filename=\"" + Path.GetFileName(output.Path) + "\"";
            await c.StartRawAsync(200, output.ContentType, c.ResponseHeaders).ConfigureAwait(false);
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, c.Aborted).ConfigureAwait(false)) > 0)
            {
                await c.WriteRawAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
            }

            await c.CompleteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Forgets the oldest finished jobs beyond the limit (their files stay).</summary>
    private void Prune()
    {
        var finished = _jobs.Values.Where(j => j.IsFinal).OrderBy(j => j.CreatedAt).ThenBy(j => j.Sequence).ToList();
        for (var i = 0; i < finished.Count - MusicLimits.MaxRememberedJobs; i++)
        {
            _jobs.TryRemove(finished[i].Id, out _);
        }
    }

    private void Guard(Action a)
    {
        try
        {
            a();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _o.Log?.Invoke("Music clean-up skipped: " + e.GetType().Name);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        Task[] running =
        [
            .. _jobs.Values.Select(j => j.Task).Where(t => t is not null).Select(t => t!),
            .. _decodingTasks.Values,
        ];
        await Task.WhenAny(Task.WhenAll(running), Task.Delay(_o.CancelWait)).ConfigureAwait(false);
        _lifetime.Dispose();
    }
}
