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

    /// <summary>Output types offered (music; stems never offer mp3). wav needs nothing; flac and mp3 come with ffmpeg (phase 4).</summary>
    public IReadOnlyList<string> Formats { get; init; } = [MusicFormats.Wav];

    /// <summary>Free bytes on the drive of a folder. Null: the drive's own answer.</summary>
    public Func<string, long?>? FreeSpace { get; init; }

    /// <summary>Kept free on the data drive on top of the expected outputs (twice, for the work copy).</summary>
    public long DiskReserveBytes { get; init; } = 1L << 30;

    public int MaxOpenJobsPerApp { get; init; } = MusicLimits.MaxOpenJobsPerApp;
    public TimeSpan QueueDeadline { get; init; } = TimeSpan.FromHours(12);

    /// <summary>How long DELETE waits for a running job to end before it answers.</summary>
    public TimeSpan CancelWait { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Host log (ids, sizes and timings only: never prompts, lyrics or paths).</summary>
    public Action<string>? Log { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Tests only: awaited after each result file is moved into place (index, job token).</summary>
    internal Func<int, CancellationToken, Task>? AfterSaveStep { get; init; }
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

    private readonly MusicServiceOptions _o;
    private readonly ConcurrentDictionary<string, Job> _jobs = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _lifetime = new();
    private int _disposed;

    public MusicService(MusicServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _o = options;
    }

    // ---- availability ------------------------------------------------------------------------------

    /// <summary>The worker this Host may use now, or null. A packaged Host never uses an add-on.</summary>
    private IMusicWorker? UsableWorker(out MusicWorkerCheck? check)
    {
        check = null;
        if (_o.Worker is not { } w || (_o.IsPackaged && w.IsAddon))
        {
            return null;
        }

        check = w.Check();
        return check.Present ? w : null;
    }

    /// <summary>The models of a kind this Host may offer (packaged: cleared catalogue models only).</summary>
    private IReadOnlyList<MusicModel> ModelsOf(IMusicWorker? worker, string kind)
    {
        if (worker is null)
        {
            return [];
        }

        try
        {
            return [.. MusicAddon.Usable(worker.ListModels(), _o.IsPackaged).Where(m => m.Kind == kind)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            _o.Log?.Invoke("Music model list failed: " + e.GetType().Name);
            return [];
        }
    }

    /// <summary>generation.music and generation.stems of capabilities.</summary>
    public MusicAvailability Availability()
    {
        var worker = UsableWorker(out _);
        var running = _jobs.Values.Any(j => j.SnapshotState() == GenerationJobStates.Running);
        MusicCapability Cap(string kind, double max)
        {
            var models = ModelsOf(worker, kind);
            var detail = models.Count > 0 ? (running ? GenerationDetailStates.Busy : GenerationDetailStates.Ready)
                : worker is null && !_o.IsPackaged ? GenerationDetailStates.NoEngine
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

    private List<string> FormatsOf(bool stems) => [.. _o.Formats.Where(f => MusicFormats.IsKnown(f) && !(stems && f == MusicFormats.Mp3)).Distinct()];

    private static MusicModelInfo Info(MusicModel m, bool extras, bool isDefault = false) => new()
    {
        Id = m.Id,
        Name = m.Name,
        Kind = m.Kind,
        LicenceClass = m.LicenceClass,
        Source = extras ? m.Source : null,
        MaxDurationS = m.MaxDurationS,
        Supports = new Dictionary<string, bool>(m.Supports, StringComparer.Ordinal),
        SizeBytes = extras ? m.SizeBytes : null,
        FitsThisPc = extras ? true : null, // Memory planning comes with the real worker's probe (design phase 3).
        Default = extras ? isDefault : null,
    };

    /// <summary>GET /host/music/models: the music and stems models this Host offers, the default of each kind first.</summary>
    public List<MusicModelInfo> ListModels()
    {
        var worker = UsableWorker(out _);
        var list = new List<MusicModelInfo>();
        foreach (var kind in new[] { MusicModelKinds.Music, MusicModelKinds.Stems })
        {
            var models = ModelsOf(worker, kind);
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

    private static (string AppId, string DeviceId) LocalOnly(ApiContext c) =>
        c.Principal is { } p ? (p.AppId, p.DeviceId) : throw new ApiException(ErrorCodes.AuthRequired, "Authorization: Bearer <token> is required.");

    /// <summary>Same-PC only in v1: a paired device (LAN or relay) gets feature_disabled on every music route.</summary>
    private static void CheckLocal((string AppId, string DeviceId) owner)
    {
        if (owner.DeviceId != ClientPrincipal.LocalDevice)
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "Music and stems work only for apps on this PC in this version.");
        }
    }

    // ---- create ------------------------------------------------------------------------------------

    /// <summary>Everything a checked request needs to run.</summary>
    private sealed record Prepared(
        bool Stems, string Op, MusicModel Model, IReadOnlyList<string> Roles, string Format, double OutputSeconds, double NewSeconds,
        (string Path, double DurationS)? Source, MusicWorkRequest Template);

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

        if (kind == MusicJobKinds.Generate && string.IsNullOrWhiteSpace(r.Prompt))
        {
            throw Bad("prompt", "prompt is required for kind generate.");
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

        switch (kind)
        {
            case MusicJobKinds.Generate when r.Source is not null:
                throw Unsupported("source", "kind generate takes no source; use extend or loop.");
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
        }

        if (r.Lyrics is { Length: > 0 } && r.Instrumental != false)
        {
            throw Unsupported("lyrics", "lyrics need instrumental: false.");
        }
    }

    /// <summary>The usable worker, or the error a create gets without one.</summary>
    private IMusicWorker RequireWorker(string kind)
    {
        var worker = UsableWorker(out var check);
        if (worker is not null)
        {
            return worker;
        }

        if (_o.IsPackaged)
        {
            throw new ApiException(ErrorCodes.ModelNotInstalled, $"No {kind} model is installed on this PC.") { Details = MusicErrorDetails.Kind(kind) };
        }

        var code = check?.Code is ErrorCodes.EngineBlockedByWindows ? ErrorCodes.EngineBlockedByWindows : ErrorCodes.EngineMissing;
        throw new ApiException(code, check?.Reason ?? "Music creation and stems are not installed on this PC.") { Details = MusicErrorDetails.Kind(kind) };
    }

    /// <summary>The model a job runs: the named one, or the first of the kind that can do the operation.</summary>
    private MusicModel PickModel(IMusicWorker worker, string kind, string? wanted, Func<MusicModel, bool> can, string cannot, string cannotParam = "model")
    {
        var models = ModelsOf(worker, kind);
        if (wanted is { Length: > 0 })
        {
            var named = models.FirstOrDefault(m => m.Id == wanted);
            if (named is null)
            {
                var other = kind == MusicModelKinds.Music ? MusicModelKinds.Stems : MusicModelKinds.Music;
                if (ModelsOf(worker, other).Any(m => m.Id == wanted))
                {
                    throw Unsupported("model", $"That model is a {other} model.");
                }

                throw new ApiException(ErrorCodes.ModelNotInstalled, "That model is not installed on this PC.", "model") { Details = MusicErrorDetails.Kind(kind) };
            }

            return can(named) ? named : throw Unsupported(cannotParam, cannot);
        }

        return models.FirstOrDefault(can)
            ?? throw new ApiException(ErrorCodes.ModelNotInstalled, $"No {kind} model that can do this is installed on this PC.") { Details = MusicErrorDetails.Kind(kind) };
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

    /// <summary>The caller's audio upload, checked against the length limit.</summary>
    private (string Path, double DurationS) ResolveSource((string AppId, string DeviceId) owner, MusicSource source, double maxS)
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

        if (audio.Value.DurationS > maxS)
        {
            throw new ApiException(ErrorCodes.AudioTooLong, $"The source is longer than {maxS:0} seconds.", "source")
            {
                Details = new()
                {
                    ["max_s"] = JsonSerializer.SerializeToElement(maxS, AiHostJsonContext.Default.Double),
                    ["source_s"] = JsonSerializer.SerializeToElement(Math.Round(audio.Value.DurationS, 3), AiHostJsonContext.Default.Double),
                },
            };
        }

        return audio.Value;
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
            throw Bad("kind", "kind is generate, extend or loop.");
        }

        ValidateMusicShape(r, kind);
        var worker = RequireWorker(MusicModelKinds.Music);
        var lyrics = r.Lyrics is { Length: > 0 };
        var model = PickModel(worker, MusicModelKinds.Music, r.Model, m => m.Can(kind),
            $"That model cannot do kind {kind}.");
        if (lyrics && !model.Can("lyrics"))
        {
            throw Unsupported("lyrics", "That model cannot sing lyrics.");
        }

        if (r.DurationS is { } d && d > model.MaxDurationS)
        {
            throw Bad("duration_s", $"This model makes at most {model.MaxDurationS:0} seconds.");
        }

        var format = PickFormat(r.Format, stems: false);
        (string Path, double DurationS)? source = r.Source is { } s ? ResolveSource(owner, s, MusicLimits.MaxExtendSourceS) : null;
        var count = kind == MusicJobKinds.Extend ? 1 : r.Count ?? 1;
        var bars = kind == MusicJobKinds.Loop ? r.Bars ?? 4 : (int?)null;
        (double newSeconds, double outputSeconds) = kind switch
        {
            MusicJobKinds.Extend => (r.ExtendS ?? MusicLimits.DefaultExtendS, source!.Value.DurationS + (r.ExtendS ?? MusicLimits.DefaultExtendS)),
            MusicJobKinds.Loop => (bars!.Value * 4 * 60 / (r.Bpm ?? 120), bars.Value * 4 * 60 / (r.Bpm ?? 120)),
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
        var worker = RequireWorker(MusicModelKinds.Stems);
        var picked = PickModel(worker, MusicModelKinds.Stems, r.Model, m => stems.All(m.Can), "That model cannot make every stem asked for (piano and guitar need a 6-stem model).", "stems");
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

    /// <summary>The checks that need the queue and the disk, shared by create and estimate.</summary>
    private void CheckCapacity((string AppId, string DeviceId) owner, Prepared p)
    {
        var open = _jobs.Values.Count(j => j.AppId == owner.AppId && j.DeviceId == owner.DeviceId && !j.IsFinal);
        if (open >= _o.MaxOpenJobsPerApp)
        {
            throw new ApiException(ErrorCodes.QueueFull, $"This app has {_o.MaxOpenJobsPerApp} music and stems jobs open. Try again later.",
                retryAfterMs: 10_000);
        }

        var needed = (OutputBytes(p) * 2) + _o.DiskReserveBytes;
        var free = FreeBytes();
        if (free is { } f && f < needed)
        {
            throw new ApiException(ErrorCodes.InsufficientStorage, "There is not enough free disk space on this PC for the result.")
            {
                Details = new() { ["needed_bytes"] = JsonSerializer.SerializeToElement(needed, AiHostJsonContext.Default.Int64) },
            };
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

    private static int EstimateSeconds(Prepared p) =>
        (int)Math.Ceiling(5 + (p.NewSeconds * Math.Max(0.01, p.Model.SecondsPerOutputSecond)));

    /// <summary>POST /host/music/jobs/estimate: every check of create, nothing queued, no model loaded.</summary>
    public Task<MusicEstimate> EstimateAsync((string AppId, string DeviceId) owner, MusicJobRequest request, CancellationToken ct)
    {
        var p = PrepareMusic(owner, request);
        CheckCapacity(owner, p);
        return Task.FromResult(new MusicEstimate
        {
            Model = p.Model.Id,
            EstimatedSeconds = EstimateSeconds(p),
            FitsThisPc = true,
            OutputBytes = OutputBytes(p),
        });
    }

    public Task<MusicJob> CreateMusicAsync((string AppId, string DeviceId) owner, MusicJobRequest request, CancellationToken ct) =>
        Task.FromResult(Start(owner, PrepareMusic(owner, request)));

    public Task<MusicJob> CreateStemsAsync((string AppId, string DeviceId) owner, StemsJobRequest request, CancellationToken ct) =>
        Task.FromResult(Start(owner, PrepareStems(owner, request)));

    private MusicJob Start((string AppId, string DeviceId) owner, Prepared p)
    {
        Job job;
        lock (_jobs)
        {
            CheckCapacity(owner, p);
            var id = (p.Stems ? "stm_" : "mus_") + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            job = new Job(id, p, owner.AppId, owner.DeviceId, _o.Time.GetUtcNow(), EstimateSeconds(p));
            _jobs[id] = job;
        }

        try
        {
            job.WorkDir = _o.Output.CreateWorkFolder(job.Id);
            if (p.Source is { } src)
            {
                // The worker only ever sees the Host's own copy in the job's work folder; the upload is only read.
                var copy = Path.Combine(job.WorkDir, "source" + Path.GetExtension(src.Path).ToLowerInvariant());
                File.Copy(src.Path, copy, overwrite: false);
                job.SourceCopy = copy;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _jobs.TryRemove(job.Id, out _);
            if (job.WorkDir is { } w)
            {
                Guard(() => _o.Output.CleanWorkFolder(w));
            }

            throw new ApiException(ErrorCodes.InternalError, "The job could not be prepared on this PC.");
        }

        Prune();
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
        var running = _jobs.Values.Select(j => j.Task).Where(t => t is not null).Select(t => t!).ToArray();
        await Task.WhenAny(Task.WhenAll(running), Task.Delay(_o.CancelWait)).ConfigureAwait(false);
        _lifetime.Dispose();
    }
}
