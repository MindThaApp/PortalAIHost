using System.Globalization;
using System.Text.Json.Serialization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Cloud;

/// <summary>The content of <c>cloud-render.json</c>. The provider key is only ever stored in its DPAPI-protected form.</summary>
public sealed class CloudRenderSettings
{
    public const double DefaultMaxJobUsd = 2.0;
    public const double DefaultMaxDayUsd = 10.0;
    public const double DefaultPricePerGpuSecondUsd = 0.0008;
    public const int DefaultIdleCancelSeconds = 600;

    /// <summary>The user switched cloud rendering on.</summary>
    public bool Enabled { get; set; }

    /// <summary>The test provider (<c>cloud:fake</c>) is switched on in settings (the environment variable does the same).</summary>
    public bool FakeEnabled { get; set; }

    /// <summary>The RunPod Serverless endpoint id.</summary>
    public string EndpointId { get; set; } = "";

    /// <summary>The provider key protected with DPAPI for the current user (base64); null when none is saved.</summary>
    public string? KeyProtected { get; set; }

    public double PricePerGpuSecondUsd { get; set; } = DefaultPricePerGpuSecondUsd;
    public double MaxJobUsd { get; set; } = DefaultMaxJobUsd;
    public double MaxDayUsd { get; set; } = DefaultMaxDayUsd;

    /// <summary>A job still waiting for a GPU after this many seconds is cancelled.</summary>
    public int IdleCancelSeconds { get; set; } = DefaultIdleCancelSeconds;

    public CloudRenderSettings Copy() => (CloudRenderSettings)MemberwiseClone();

    /// <summary>Puts every value into its allowed range (a hand-edited file cannot switch the caps off).</summary>
    public static CloudRenderSettings Sanitize(CloudRenderSettings s)
    {
        var c = s.Copy();
        c.EndpointId = RunPodServerlessProvider.IsValidEndpointId(c.EndpointId) ? c.EndpointId : "";
        c.PricePerGpuSecondUsd = Finite(c.PricePerGpuSecondUsd > 0 ? c.PricePerGpuSecondUsd : double.NaN, DefaultPricePerGpuSecondUsd, 0, 0.1); // a price of zero would switch the caps off
        c.MaxJobUsd = Finite(c.MaxJobUsd, DefaultMaxJobUsd, 0.01, 1000);
        c.MaxDayUsd = Finite(c.MaxDayUsd, DefaultMaxDayUsd, 0.01, 10000);
        c.IdleCancelSeconds = Math.Clamp(c.IdleCancelSeconds, 30, 3600);
        return c;
    }

    private static double Finite(double v, double fallback, double min, double max) =>
        double.IsNaN(v) || double.IsInfinity(v) ? fallback : Math.Clamp(v, min, max);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CloudRenderSettings))]
[JsonSerializable(typeof(CloudSpendData))]
internal sealed partial class CloudJsonContext : JsonSerializerContext
{
}

/// <summary>Saves <see cref="CloudRenderSettings"/> atomically (the same temp-and-replace writes as settings.json).</summary>
public sealed class CloudRenderStore
{
    public const string FileName = "cloud-render.json";
    private readonly SettingsStore<CloudRenderSettings> _file;
    private readonly Lock _gate = new();
    private CloudRenderSettings _data;

    public CloudRenderStore(string dataDirectory)
    {
        _file = new SettingsStore<CloudRenderSettings>(Path.Combine(dataDirectory, FileName),
            CloudJsonContext.Default.CloudRenderSettings, 1, static () => new CloudRenderSettings());
        _data = CloudRenderSettings.Sanitize(_file.Load());
    }

    public CloudRenderSettings Snapshot()
    {
        lock (_gate)
        {
            return _data.Copy();
        }
    }

    public CloudRenderSettings Update(Action<CloudRenderSettings> change)
    {
        lock (_gate)
        {
            var next = _data.Copy();
            change(next);
            next = CloudRenderSettings.Sanitize(next);
            try
            {
                _file.Save(next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                throw new ApiException(ErrorCodes.InternalError, "The cloud rendering settings could not be saved.");
            }

            _data = next;
            return _data.Copy();
        }
    }
}

/// <summary>What was spent per day (UTC date, <c>yyyy-MM-dd</c>) in US dollars.</summary>
public sealed class CloudSpendData
{
    public Dictionary<string, double> Days { get; set; } = new();

    /// <summary>Provider job ids whose cancel call failed: they may still run and bill. Kept until the owner has checked the provider.</summary>
    public List<string> UnresolvedCancels { get; set; } = new();

    /// <summary>Provider job ids that were submitted and not yet seen in a final state or cancelled. A crash leaves them here; the next start treats them as unresolved.</summary>
    public List<string> PendingJobs { get; set; } = new();

    /// <summary>What each pending job may cost at most (its ceiling). A crash adds these to today's spend, so the caps stay honest.</summary>
    public Dictionary<string, double> PendingEstimates { get; set; } = new();

    /// <summary>
    /// Spend counted in the day ledger that the shared monthly budget has not been told about yet (a crash estimate or a failed
    /// cancel). The service passes it on and clears it, so the monthly cap holds as well as the day cap.
    /// </summary>
    public double OwedToMonthUsd { get; set; }
}

/// <summary>The per-day spend ledger (<c>cloud-spend.json</c>): atomic writes, the last 40 days kept.</summary>
public sealed class CloudSpendStore
{
    public const string FileName = "cloud-spend.json";
    private const string LostJobId = "unknown job (its record was damaged)";
    private readonly SettingsStore<CloudSpendData> _file;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private CloudSpendData _data;

    public CloudSpendStore(string dataDirectory, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _file = new SettingsStore<CloudSpendData>(Path.Combine(dataDirectory, FileName),
            CloudJsonContext.Default.CloudSpendData, 1, static () => new CloudSpendData(), postLoad: RefuseLostSpend);
        _data = _file.Load();
        _data.Days ??= new();
        FillNulls(_data);
        Sanitize(_data);
        MigratePending();
    }

    /// <summary>
    /// False when the spend record could not be read (locked) or was written by a newer version: saving is refused then, so
    /// the day cap and the pending ids cannot be kept and no cloud job may be sent.
    /// </summary>
    public bool LedgerUsable => LedgerProblem is null;

    /// <summary>Why the record cannot be used: "locked", "newer version" or "damaged"; null when it is in use.</summary>
    public string? LedgerProblem
    {
        get
        {
            lock (_gate)
            {
                return _file.LoadState switch
                {
                    SettingsLoadState.Unavailable => "locked",
                    SettingsLoadState.NewerSchema => "newer version",
                    SettingsLoadState.Corrupt => "damaged",
                    _ => null,
                };
            }
        }
    }

    /// <summary>Saved BEFORE a request that may start a job: throws when it cannot be written, and then nothing may be sent.</summary>
    public void MarkPendingStrict(string id, double estimateUsd = 0)
    {
        lock (_gate)
        {
            if (LedgerProblem is not null) throw new InvalidOperationException("The spend record cannot be used.");
            var next = new CloudSpendData
            {
                Days = new Dictionary<string, double>(_data.Days),
                UnresolvedCancels = (_data.UnresolvedCancels ?? new()).ToList(),
                PendingJobs = (_data.PendingJobs ?? new()).Append(id).Distinct().ToList(),
            };
            Carry(next);
            if (estimateUsd > 0) next.PendingEstimates[id] = estimateUsd;
            _file.Save(next);
            SaveFailed = false;
            _settledNotOnDisk = 0;
            _data = next;
        }
    }

    /// <summary>Reads the file again (the owner closed what locked it). Ids held in memory are kept.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            if (_inFlight.Count > 0) return; // never swap the record under a running job
            var memory = (_data.UnresolvedCancels ?? new()).Concat(_data.PendingJobs ?? new()).ToList();
            var loaded = _file.Load();
            loaded.Days ??= new();
            FillNulls(loaded);
            Sanitize(loaded);
            loaded.UnresolvedCancels = (loaded.UnresolvedCancels ?? new()).Concat(memory).Distinct().ToList();
            var held = _data;
            var merged = false;

            // A job memory already holds as unresolved was counted when it was flagged (a failed cancel, or the start's own
            // migration whose write failed). The file may still list it as pending: it is not migrated, and so not counted, again,
            // on this day or on the next one after UTC midnight.
            var counted = (held.UnresolvedCancels ?? new()).ToHashSet(StringComparer.Ordinal);
            if (loaded.PendingJobs.RemoveAll(counted.Contains) > 0) merged = true;

            // What memory passed to the monthly budget while its "settled" write failed is still owed in the file: not again.
            if (_settledNotOnDisk > 0)
            {
                loaded.OwedToMonthUsd = Math.Max(0, loaded.OwedToMonthUsd - _settledNotOnDisk);
                merged = true;
            }

            // A job only memory lists as pending (its write never reached the file) keeps its crash estimate: it may have run to its ceiling.
            // They join the file's pending list before the migration, so ONE job estimate (the largest) is counted for all of them.
            loaded.PendingEstimates ??= new();
            foreach (var id in (held.PendingJobs ?? new()).Where(id => !loaded.PendingJobs.Contains(id)).ToList())
            {
                loaded.PendingJobs.Add(id);
                loaded.PendingEstimates[id] = Math.Max(loaded.PendingEstimates.GetValueOrDefault(id), (held.PendingEstimates ?? new()).GetValueOrDefault(id));
            }

            _data = loaded;
            MigratePending(); // the crash estimate of what the file still lists as pending is added once, here

            // Money held only in memory (a write failed, or the file was replaced by an older copy) is never dropped: the larger value wins.
            // Done after the migration, so an estimate that memory already counted is not added a second time. This assumes one store
            // object per file (the host creates exactly one); a second writer would be merged by "larger", never summed.
            // Known, and on the safe side (counts too much, never too little): a job whose "cleared" write failed is still pending in
            // the file and is counted at its ceiling once more.
            foreach (var (day, usd) in held.Days)
            {
                if (!double.IsNaN(usd) && (!_data.Days.TryGetValue(day, out var onDisk) || double.IsNaN(onDisk) || usd > onDisk)) { _data.Days[day] = usd; merged = true; }
            }

            if (held.OwedToMonthUsd > _data.OwedToMonthUsd) { _data.OwedToMonthUsd = held.OwedToMonthUsd; merged = true; }

            if (merged || _saveFailed) SaveQuietly(_data); // try once more to put what memory holds on disk
        }
    }

    /// <summary>Days or estimates that are null are not "nothing spent": the record is damaged, and no cloud job may be sent.</summary>
    private static bool RefuseLostSpend(CloudSpendData d, SettingsLoadState state, System.Text.Json.Nodes.JsonObject? raw) =>
        d.Days is null || d.PendingEstimates is null ? throw new System.Text.Json.JsonException("No amounts.") : state is SettingsLoadState.Unavailable or SettingsLoadState.NewerSchema or SettingsLoadState.Corrupt;

    /// <summary>
    /// A null entry names no job. When a pending job lost its id, or the list is null, every estimate the file still holds counts as pending, so the
    /// caps are never under-counted. A job that is only known to be missing still holds new cloud jobs until the owner has checked
    /// the provider.
    /// </summary>
    private static void FillNulls(CloudSpendData d)
    {
        var lostList = d.PendingJobs is null;
        d.PendingJobs ??= new();
        d.PendingEstimates ??= new();
        var lostHold = d.UnresolvedCancels is null;
        d.UnresolvedCancels ??= new();
        lostHold |= d.UnresolvedCancels.RemoveAll(id => id is null) > 0;
        if (lostList | d.PendingJobs.RemoveAll(id => id is null) > 0)
        {
            d.PendingJobs = d.PendingJobs.Union(d.PendingEstimates.Keys).ToList();
            lostHold |= d.PendingJobs.Count == 0;
        }

        if (lostHold && !d.UnresolvedCancels.Contains(LostJobId))
        {
            d.UnresolvedCancels.Add(LostJobId);
        }
    }

    /// <summary>
    /// A damaged file cannot make a day's spend, the owed amount or an estimate negative, not-a-number or too large to count
    /// (a huge amount stays far above any cap). A day that is not a real <c>yyyy-MM-dd</c> date is dropped: it belongs to no day.
    /// </summary>
    private static void Sanitize(CloudSpendData d)
    {
        static double Clean(double v) => double.IsNaN(v) || v < 0 ? 0 : Math.Min(v, 1_000_000);
        d.OwedToMonthUsd = Clean(d.OwedToMonthUsd);
        d.PendingEstimates = (d.PendingEstimates ?? new()).ToDictionary(e => e.Key, e => Clean(e.Value));
        d.Days = (d.Days ?? new())
            .Where(e => DateTime.TryParseExact(e.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .ToDictionary(e => e.Key, e => Clean(e.Value));
    }

    /// <summary>Every rebuild of the record keeps the estimates of jobs still pending and what is owed to the monthly budget.</summary>
    private void Carry(CloudSpendData next)
    {
        next.PendingEstimates = (_data.PendingEstimates ?? new()).Where(e => (next.PendingJobs ?? new()).Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value);
        next.OwedToMonthUsd = _data.OwedToMonthUsd;
    }

    /// <summary>What the day ledger has counted that the shared monthly budget has not been told about yet.</summary>
    public double OwedToMonth()
    {
        lock (_gate) return _data.OwedToMonthUsd;
    }

    /// <summary>The monthly budget has been told about <paramref name="usd"/>: stop owing it.</summary>
    public void SettledToMonth(double usd)
    {
        lock (_gate)
        {
            var next = new CloudSpendData
            {
                Days = new Dictionary<string, double>(_data.Days),
                UnresolvedCancels = (_data.UnresolvedCancels ?? new()).ToList(),
                PendingJobs = (_data.PendingJobs ?? new()).ToList(),
            };
            Carry(next);
            next.OwedToMonthUsd = Math.Max(0, _data.OwedToMonthUsd - usd);
            var settled = _data.OwedToMonthUsd - next.OwedToMonthUsd;
            if (!SaveQuietly(next)) _settledNotOnDisk += settled; // the file still owes it: a reload must not bring it back
            _data = next;
        }
    }

    private void MigratePending()
    {
        if (_data.PendingJobs!.Count > 0)
        {
            // The last run ended without seeing these jobs finish (crash, kill, power loss): they may still run and bill.
            var next = new CloudSpendData
            {
                Days = new Dictionary<string, double>(_data.Days),
                UnresolvedCancels = (_data.UnresolvedCancels ?? new()).Concat(_data.PendingJobs).Distinct().ToList(),
            };
            // A job that never reported back may have run to its ceiling: count that, so the caps are not under-counted after a crash.
            var estimate = _data.PendingJobs.Select(id => (_data.PendingEstimates ?? new()).GetValueOrDefault(id)).DefaultIfEmpty(0).Max(); // one job runs at a time; the placeholder and the real id are the same job
            if (estimate > 0) next.Days[Today] = (next.Days.TryGetValue(Today, out var spentToday) ? spentToday : 0) + estimate;
            next.OwedToMonthUsd = _data.OwedToMonthUsd + (estimate > 0 ? estimate : 0);
            SaveQuietly(next);
            _data = next;
        }
    }

    /// <summary>Written right after a job is submitted, before anything else can fail.</summary>
    public void MarkPending(string remoteId, double estimateUsd = 0)
    {
        lock (_gate)
        {
            var next = new CloudSpendData
            {
                Days = new Dictionary<string, double>(_data.Days),
                UnresolvedCancels = (_data.UnresolvedCancels ?? new()).ToList(),
                PendingJobs = (_data.PendingJobs ?? new()).Append(remoteId).Distinct().ToList(),
            };
            Carry(next);
            if (estimateUsd > 0) next.PendingEstimates[remoteId] = estimateUsd;
            SaveQuietly(next);
            _data = next;
        }
    }

    /// <summary>The job reached a final state at the provider, or its cancel was confirmed.</summary>
    public void ClearPending(string remoteId)
    {
        lock (_gate)
        {
            if (!(_data.PendingJobs ?? new()).Contains(remoteId)) return;
            var next = new CloudSpendData
            {
                Days = new Dictionary<string, double>(_data.Days),
                UnresolvedCancels = (_data.UnresolvedCancels ?? new()).ToList(),
                PendingJobs = _data.PendingJobs!.Where(i => i != remoteId).ToList(),
            };
            Carry(next);
            SaveQuietly(next);
            _data = next;
        }
    }

    private readonly Dictionary<Guid, double> _inFlight = new();

    /// <summary>Registers a cloud run that is starting: its cost so far counts against the caps of every other run.</summary>
    /// <summary>True while a cloud run is in progress.</summary>
    public bool HasRunInFlight
    {
        get { lock (_gate) return _inFlight.Count > 0; }
    }

    /// <summary>
    /// Runs <paramref name="action"/> only when no cloud run is in progress, and no run can start while it executes (same lock as
    /// <see cref="TryBeginExclusiveRun"/>). False when a run is in flight.
    /// </summary>
    public bool TryWhileIdle(Action action)
    {
        lock (_gate)
        {
            if (_inFlight.Count > 0) return false;
            action();
            return true;
        }
    }

    /// <summary>Starts a run only when no other cloud run is in progress (one check and one insert under the lock); null otherwise.</summary>
    public Guid? TryBeginExclusiveRun(double reserveUsd)
    {
        lock (_gate)
        {
            if (_inFlight.Count > 0) return null;
            var id = Guid.NewGuid();
            _inFlight[id] = reserveUsd;
            _reserved[id] = reserveUsd;
            return id;
        }
    }

    public Guid BeginRun(double reserveUsd = 0)
    {
        var id = Guid.NewGuid();
        lock (_gate)
        {
            _inFlight[id] = reserveUsd;
            _reserved[id] = reserveUsd;
        }

        return id;
    }

    private readonly Dictionary<Guid, double> _reserved = new();
    private readonly Dictionary<Guid, double> _cost = new();

    public void Progress(Guid run, double costUsd)
    {
        lock (_gate)
        {
            if (_inFlight.ContainsKey(run))
            {
                _inFlight[run] = Math.Max(costUsd, _reserved.GetValueOrDefault(run));
                _cost[run] = costUsd;
            }
        }
    }

    public void EndRun(Guid run)
    {
        lock (_gate)
        {
            _inFlight.Remove(run);
            _reserved.Remove(run);
            _cost.Remove(run);
        }
    }

    /// <summary>What the cloud runs in progress have cost so far (without the ceilings reserved for them).</summary>
    public double InFlightCostTotal()
    {
        lock (_gate)
        {
            return _cost.Values.Sum();
        }
    }

    /// <summary>The cost so far of the cloud runs in progress, except <paramref name="except"/>; a run counts at least its reserved ceiling.</summary>
    public double InFlightTotal(Guid? except = null)
    {
        lock (_gate)
        {
            return _inFlight.Where(r => r.Key != except).Sum(r => r.Value);
        }
    }

    /// <summary>The provider job ids whose cancel failed and that the owner has not checked yet.</summary>
    public IReadOnlyList<string> UnresolvedCancels()
    {
        lock (_gate)
        {
            return (_data.UnresolvedCancels ?? new()).ToList();
        }
    }

    /// <summary>
    /// A cancel failed (or a submit went unanswered): the job may run on to its ceiling. What it may still cost beyond
    /// <paramref name="costSoFarUsd"/> is counted now, in the day ledger and (through <see cref="OwedToMonth"/>) the month.
    /// <paramref name="ceilingUsd"/> defaults to the ceiling saved when the job was submitted.
    /// </summary>
    public void AddUnresolvedCancel(string remoteId, double costSoFarUsd = 0, double? ceilingUsd = null)
    {
        lock (_gate)
        {
            var ceiling = ceilingUsd ?? (_data.PendingEstimates ?? new()).GetValueOrDefault(remoteId);
            var extra = Math.Max(0, ceiling - costSoFarUsd);
            var next = new CloudSpendData
            {
                Days = new Dictionary<string, double>(_data.Days),
                UnresolvedCancels = (_data.UnresolvedCancels ?? new()).Append(remoteId).Distinct().ToList(),
                PendingJobs = (_data.PendingJobs ?? new()).Where(i => i != remoteId).ToList(),
            };
            Carry(next);
            if (extra > 0 && !double.IsNaN(extra))
            {
                next.Days[Today] = (next.Days.TryGetValue(Today, out var spentToday) ? spentToday : 0) + extra;
                next.OwedToMonthUsd += extra;
            }

            SaveQuietly(next);
            _data = next;
        }
    }

    /// <summary>The owner checked these job ids at the provider: only they stop being held. A job flagged after the list was shown stays held.</summary>
    public void ClearUnresolvedCancels(IReadOnlyCollection<string> checkedIds)
    {
        lock (_gate)
        {
            var next = new CloudSpendData
            {
                Days = new Dictionary<string, double>(_data.Days),
                UnresolvedCancels = (_data.UnresolvedCancels ?? new()).Where(id => !checkedIds.Contains(id)).ToList(),
                PendingJobs = (_data.PendingJobs ?? new()).ToList(),
            };
            Carry(next);
            SaveQuietly(next);
            _data = next;
        }
    }

    /// <summary>Writes the whole record; false when it did not reach the disk.</summary>
    private bool SaveQuietly(CloudSpendData next)
    {
        // A record that cannot be read, or that is damaged, is never written over (a save would turn "damaged" into "loaded").
        if (_file.LoadState is SettingsLoadState.Unavailable or SettingsLoadState.NewerSchema or SettingsLoadState.Corrupt) return false;
        try
        {
            _file.Save(next);
            SaveFailed = false;
            _settledNotOnDisk = 0; // the file now holds memory's owed amount
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Keep it in memory: a failed save must never hide a pending problem or make the next job look free.
            SaveFailed = true;
            return false;
        }
    }

    /// <summary>
    /// What memory passed to the monthly budget since the last write that reached the disk. The file still lists it as owed, so a
    /// reload subtracts it instead of charging the month twice.
    /// </summary>
    private double _settledNotOnDisk;

    /// <summary>True while the last write of the record failed: what is held in memory is not on disk, and a restart would forget it.</summary>
    public bool SaveFailed { get { lock (_gate) return _saveFailed; } private set { lock (_gate) _saveFailed = value; } }

    private bool _saveFailed;

    /// <summary>Writes what memory holds once more (the owner freed disk space). True when it reached the disk.</summary>
    public bool RetrySave()
    {
        lock (_gate)
        {
            if (_file.LoadState is SettingsLoadState.Unavailable or SettingsLoadState.NewerSchema or SettingsLoadState.Corrupt) return false;
            SaveQuietly(_data);
            return !SaveFailed;
        }
    }

    private string Today => _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public double SpentToday()
    {
        lock (_gate)
        {
            return _data.Days.TryGetValue(Today, out var v) && !double.IsNaN(v) ? v : 0;
        }
    }

    /// <summary>First day of the current UTC month (<c>yyyy-MM-01</c>): where <see cref="SpentThisMonth"/> starts counting.</summary>
    public string MonthStart => _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-01", CultureInfo.InvariantCulture);

    /// <summary>What the per-day ledger holds for the current UTC month so far (the same numbers the day cap uses).</summary>
    public double SpentThisMonth()
    {
        var prefix = _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            return _data.Days.Where(d => d.Key.StartsWith(prefix, StringComparison.Ordinal) && !double.IsNaN(d.Value)).Sum(d => d.Value);
        }
    }

    /// <summary>
    /// Counts <paramref name="usd"/> today and owes it to the monthly budget. With <paramref name="run"/>, that run's live cost
    /// stops being shown on top of the ledger in the same step (its reserved ceiling still holds the run's place).
    /// </summary>
    public void Add(double usd, Guid? run = null)
    {
        if (double.IsNaN(usd) || double.IsInfinity(usd) || usd <= 0)
        {
            if (run is { } none)
            {
                lock (_gate) _cost.Remove(none);
            }

            return;
        }

        lock (_gate)
        {
            if (run is { } counted) _cost.Remove(counted);
            var next = new CloudSpendData
            {
                Days = new Dictionary<string, double>(_data.Days),
                UnresolvedCancels = (_data.UnresolvedCancels ?? new()).ToList(),
                PendingJobs = (_data.PendingJobs ?? new()).ToList(),
            };
            Carry(next);
            next.Days[Today] = (next.Days.TryGetValue(Today, out var v) ? v : 0) + usd;
            next.OwedToMonthUsd += usd; // the service passes it on to the monthly budget and clears it
            foreach (var old in next.Days.Keys.OrderDescending(StringComparer.Ordinal).Skip(40).ToList())
            {
                next.Days.Remove(old);
            }

            SaveQuietly(next); // keeps counting in memory when the write fails, and says so (SaveFailed)
            _data = next;
        }
    }
}
