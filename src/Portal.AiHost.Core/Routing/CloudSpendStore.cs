using System.Globalization;
using System.Text.Json;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Routing;

/// <summary>
/// The user's routing policy, monthly cap and per-provider spend. One small file the app itself creates
/// (<c>cloud-routing.json</c>) in its data directory, written atomically through <see cref="AtomicFile"/>. It holds
/// provider ids and amounts only: never keys, prompts or answers. A missing or damaged file means defaults
/// (local first, cap 10) and is replaced on the next change; it is never read as an error that blocks the app.
/// </summary>
public sealed class CloudSpendStore : Portal.AiHost.Core.Cloud.IMonthlyCloudBudget
{
    public const string FileName = "cloud-routing.json";
    private const int MonthsKept = 13;

    private readonly string _path;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _gate = new();
    private RoutingStateFile _state;

    public CloudSpendStore(string dataDirectory, Func<DateTimeOffset>? now = null)
    {
        _path = Path.Combine(Path.GetFullPath(dataDirectory), FileName);
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _state = Load(_path, ReadAttempts);
    }

    private const int ReadAttempts = 3;
    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>Why the file could not be used (locked, newer version, damaged), or null when it is in use. While set, nothing is ever written to the file.</summary>
    public string? UnusableReason { get; private set; }

    /// <summary>False while the policy, cap and spend record cannot be trusted: cloud sends must be refused then.</summary>
    public bool LedgerUsable => UnusableReason is null;

    /// <summary>
    /// Reads the file again (the owner closed what locked it, or restored it). One attempt, never a wait: callers may hold the
    /// cloud spend gate. A caller that wants to try a locked file again waits outside that gate (see <see cref="ReloadIfIdle"/>).
    /// </summary>
    public void Reload()
    {
        lock (_gate)
        {
            _state = Load(_path, 1);
        }

        Changed?.Invoke();
    }

    public event Action? Changed;

    /// <summary>
    /// Set by the host to the cloud render service's "run only while no cloud job runs" gate: the spend record is then read
    /// again only while no job can start or run. Without a gate (no cloud video), a read is always allowed.
    /// </summary>
    public Func<Action, bool>? IdleGate { get; set; }

    /// <summary>
    /// Reads the file again if no cloud job is running; false (and nothing read) while one runs. A locked file is tried again a few
    /// times, waiting between tries outside the gate, so no cloud job start is held up by the wait.
    /// </summary>
    public bool ReloadIfIdle()
    {
        for (var attempt = 1; ; attempt++)
        {
            var gate = IdleGate;
            if (gate is null) Reload();
            else if (!gate(Reload)) return false;
            if (!IsLockedNow || attempt >= ReadAttempts) return true;
            Thread.Sleep(ReadRetryDelay);
        }
    }

    /// <summary>True when the last read found the file locked (another program holds it): worth trying again shortly.</summary>
    private bool IsLockedNow => UnusableReason == "locked";

    public RoutingPolicy Policy
    {
        get { lock (_gate) return ParsePolicy(_state.Policy); }
    }

    public decimal MonthlyCap
    {
        get { lock (_gate) return _state.MonthlyCap; }
    }

    /// <summary>Sets the policy. False (and the old policy kept) when the record cannot be used or the write failed.</summary>
    public bool SetPolicy(RoutingPolicy policy)
    {
        lock (_gate)
        {
            if (UnusableReason is not null) return false; // not saved, so not reported as changed
            var old = _state.Policy;
            _state.Policy = policy switch { RoutingPolicy.CloudFirst => "cloud_first", RoutingPolicy.LocalOnly => "local_only", _ => "local_first" };
            if (!Save())
            {
                _state.Policy = old; // never report a policy as saved that a restart would not keep
                return false;
            }
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Sets the cap. False when the amount is out of range, the record cannot be used, or the write failed; the old cap then
    /// stays in force. Raising it resumes paused calls.
    /// </summary>
    public bool SetMonthlyCap(decimal cap)
    {
        if (cap <= 0m || cap > 1_000_000m) return false;
        lock (_gate)
        {
            if (UnusableReason is not null) return false; // never report a cap as saved that cannot be kept
            var old = _state.MonthlyCap;
            _state.MonthlyCap = cap;
            if (!Save())
            {
                _state.MonthlyCap = old;
                return false;
            }
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Amounts a caller still owes this record because their write failed (<see cref="TryRecord"/>), per provider. Held in memory
    /// only and counted in every figure, so other cloud features see that money before it reaches the disk.
    /// </summary>
    private readonly Dictionary<string, decimal> _unsaved = new(StringComparer.Ordinal);

    /// <summary>Everything spent in the cloud this month, including amounts whose write is still owed.</summary>
    public decimal SpentThisMonth()
    {
        lock (_gate) return SpentThisMonthRecordedLocked() + _unsaved.Values.Sum();
    }

    /// <summary>
    /// What this record itself holds this month, without the amounts a caller still owes it (that caller counts those itself).
    /// </summary>
    public decimal SpentThisMonthRecorded()
    {
        lock (_gate) return SpentThisMonthRecordedLocked();
    }

    private decimal SpentThisMonthRecordedLocked() => _state.Spend.TryGetValue(MonthKey(), out var m) ? m.Values.Sum() : 0m;

    public decimal SpentThisMonth(string providerId)
    {
        lock (_gate)
        {
            var saved = _state.Spend.TryGetValue(MonthKey(), out var m) && m.TryGetValue(providerId, out var v) ? v : 0m;
            return saved + _unsaved.GetValueOrDefault(providerId);
        }
    }

    /// <summary>Spend per provider this month, for the status screen (amounts whose write is still owed included).</summary>
    public IReadOnlyDictionary<string, decimal> PerProviderThisMonth()
    {
        lock (_gate)
        {
            var all = _state.Spend.TryGetValue(MonthKey(), out var m)
                ? new Dictionary<string, decimal>(m, StringComparer.Ordinal)
                : new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var (provider, usd) in _unsaved)
            {
                all[provider] = all.GetValueOrDefault(provider) + usd;
            }

            return all;
        }
    }

    public SpendLevel Level
    {
        get { lock (_gate) return SpendCapMath.Level(SpentThisMonth(), _state.MonthlyCap); }
    }

    /// <summary>
    /// Records the cost of a finished cloud call. Negative or non-finite amounts are ignored. The amount stays counted in memory
    /// for this run even when the write fails; false then says it did not reach the disk.
    /// </summary>
    public bool Record(string providerId, decimal amount) => Record(providerId, amount, undoWhenNotSaved: false);

    /// <summary>
    /// Records an amount the caller still holds as owed (the cloud video day ledger): true only when it reached the disk. On
    /// false nothing was added to the record; the amount is held as still owed for <paramref name="providerId"/> (replacing
    /// what was held: the caller always passes its whole owed total), so every figure still counts it once.
    /// </summary>
    public bool TryRecord(string providerId, decimal usd) => Record(providerId, usd, undoWhenNotSaved: true);

    private bool Record(string providerId, decimal amount, bool undoWhenNotSaved)
    {
        if (string.IsNullOrWhiteSpace(providerId)) return false;
        if (amount <= 0m)
        {
            if (undoWhenNotSaved)
            {
                lock (_gate) _unsaved.Remove(providerId); // nothing owed any more
            }

            return true; // nothing to add
        }

        bool saved;
        lock (_gate)
        {
            if (undoWhenNotSaved && UnusableReason is not null)
            {
                _unsaved[providerId] = amount; // still owed: counted in memory, never written over an unusable file
                return false;
            }

            var key = MonthKey();
            var newMonth = !_state.Spend.TryGetValue(key, out var month);
            if (newMonth)
            {
                month = new Dictionary<string, decimal>(StringComparer.Ordinal);
                _state.Spend[key] = month;
            }
            var had = month!.TryGetValue(providerId, out var v);
            month[providerId] = (had ? v : 0m) + amount;
            var trimmed = _state.Spend.Keys.OrderBy(k => k, StringComparer.Ordinal).SkipLast(MonthsKept)
                .Select(k => (Key: k, Month: _state.Spend[k])).ToList();
            foreach (var old in trimmed)
            {
                _state.Spend.Remove(old.Key);
            }
            saved = Save();
            if (!saved && undoWhenNotSaved)
            {
                // Back to exactly what was there: the caller keeps owing the amount and passes it on later.
                foreach (var old in trimmed) _state.Spend[old.Key] = old.Month;
                if (had) month[providerId] = v;
                else month.Remove(providerId);
                if (newMonth) _state.Spend.Remove(key);
                _unsaved[providerId] = amount; // the whole owed total, held until a write lands
                saved = false;
            }
            else if (undoWhenNotSaved)
            {
                _unsaved.Remove(providerId); // the owed total is on disk now
            }
        }
        Changed?.Invoke();
        return saved;
    }

    private string MonthKey() => _now().UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static RoutingPolicy ParsePolicy(string? s) => s switch
    {
        "cloud_first" => RoutingPolicy.CloudFirst,
        "local_only" => RoutingPolicy.LocalOnly,
        _ => RoutingPolicy.LocalFirst,
    };

    /// <summary>Writes the record; false when it did not reach the disk (unusable file, or the write failed).</summary>
    private bool Save()
    {
        if (UnusableReason is not null) return false; // the file on disk is never overwritten while it cannot be understood
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(_state, RoutingJsonContext.Default.RoutingStateFile);
            AtomicFile.WriteAllBytes(_path, bytes);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The in-memory state stays correct for this run; the next change tries the write again.
            return false;
        }
    }

    private RoutingStateFile Load(string path, int attempts)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                UnusableReason = null;
                return new RoutingStateFile();
            }

            if (info.Length > 256 * 1024) return Unusable(path, "too large");
            var json = ReadWithRetry(path, attempts);
            using (JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false }))
            {
                // A key that stands there twice: only the last amount would be read, so the record is damaged.
            }

            var s = JsonSerializer.Deserialize(json, RoutingJsonContext.Default.RoutingStateFile);
            if (s is null || s.MonthlyCap <= 0m || s.SchemaVersion < 1) return Unusable(path, "damaged");
            if (s.SchemaVersion > 1) return Unusable(path, "newer version");
            if (s.Spend is null || s.Spend.Values.Any(m => m is null || m.Keys.Any(k => string.IsNullOrEmpty(k)))) return Unusable(path, "damaged");
            UnusableReason = null;
            return s;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return Unusable(path, "damaged");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UnusableReason = "locked";
            return new RoutingStateFile();
        }
    }

    private static byte[] ReadWithRetry(string path, int attempts)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < attempts)
            {
                Thread.Sleep(ReadRetryDelay);
            }
        }
    }

    /// <summary>The file exists but cannot be understood: keep a timestamped copy, run on defaults in memory, never write over it.</summary>
    private RoutingStateFile Unusable(string path, string reason)
    {
        try
        {
            // One copy per distinct content: starting the Host again or checking again must not fill the disk. A very large file is left alone.
            if (new FileInfo(path).Length > 1024 * 1024) throw new IOException("too large to copy");
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            var pattern = Path.GetFileNameWithoutExtension(path) + ".unreadable.bak*";
            var dir = Path.GetDirectoryName(path)!;
            var known = Directory.EnumerateFiles(dir, pattern).Any(f =>
                new FileInfo(f).Length == new FileInfo(path).Length &&
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))) == hash);
            if (!known) AtomicFile.CopyToUniqueBackup(path, Path.GetFileNameWithoutExtension(path) + ".unreadable.bak");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The original stays untouched either way.
        }

        UnusableReason = reason;
        return new RoutingStateFile();
    }
}
