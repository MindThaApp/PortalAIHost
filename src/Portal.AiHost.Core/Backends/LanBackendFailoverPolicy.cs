using System.Globalization;
using System.Text.Json;

namespace Portal.AiHost.Core.Backends;

/// <summary>Honest 4-state model for LAN OpenAI main + safe-mode backup connections (Controls rule).</summary>
public enum LanFailoverState
{
    Main,
    Switching,
    Backup,
    BothDown,
}

/// <summary>Failure / health probe outcomes from the main LAN OpenAI-compatible server.</summary>
public enum MainProbeOutcomeKind
{
    Up,
    Degraded,
    Swapping,
    ConnectionRefused,
    ServerError5xx,
    Timeout,
    RequestTooLarge413,
}

/// <summary>Decision returned by <see cref="LanFailoverCircuitBreaker.EvaluateMainProbe"/>.</summary>
public sealed record MainProbeDecision(
    LanFailoverState NextState,
    bool RetryMainOnce,
    TimeSpan? WaitBeforeRetry,
    string? WarningLine);

/// <summary>Parsed <c>GET /aimax/health</c> payload (HTTP 200 always).</summary>
public sealed record RouterHealthPayload(
    string Status,
    bool DefaultLoaded,
    bool NpuOk,
    string? Lease,
    double? MemAvailableGb,
    string? RulesVersion,
    double? UptimeSeconds)
{
    public MainProbeOutcomeKind ToOutcomeKind() => Status.Trim().ToLowerInvariant() switch
    {
        "up" => MainProbeOutcomeKind.Up,
        "degraded" => MainProbeOutcomeKind.Degraded,
        "swapping" => MainProbeOutcomeKind.Swapping,
        _ => MainProbeOutcomeKind.Degraded,
    };

    public static RouterHealthPayload? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("status", out var statusEl) || statusEl.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return new RouterHealthPayload(
                Status: statusEl.GetString() ?? "degraded",
                DefaultLoaded: root.TryGetProperty("default_loaded", out var dl) && dl.ValueKind == JsonValueKind.True,
                NpuOk: root.TryGetProperty("npu_ok", out var npu) && npu.ValueKind == JsonValueKind.True,
                Lease: root.TryGetProperty("lease", out var lease) && lease.ValueKind == JsonValueKind.String ? lease.GetString() : null,
                MemAvailableGb: root.TryGetProperty("mem_available_gb", out var mem) && mem.ValueKind == JsonValueKind.Number ? mem.GetDouble() : null,
                RulesVersion: root.TryGetProperty("rules_version", out var rv) && rv.ValueKind == JsonValueKind.String ? rv.GetString() : null,
                UptimeSeconds: root.TryGetProperty("uptime_s", out var up) && up.ValueKind == JsonValueKind.Number ? up.GetDouble() : null);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Snapshot of the failover status for UI binding and status lines.</summary>
public sealed record LanFailoverStatus(
    LanFailoverState State,
    string ActiveBackendLabel,
    string StatusLine,
    string? BannerText,
    bool CanSendRequests,
    bool CanRetry,
    bool AllowModelLoadOrSwap);

/// <summary>
/// Resolves the user-facing label for an OpenAI-compatible server connection.
/// Keeps "OpenAI-compatible server" in the connection list, and promotes it to
/// "Local LLM router (OpenAI-compatible)" when the server answers <c>/aimax/health</c>
/// or sends an <c>X-Rules-Version</c> header. Never uses internal project names.
/// </summary>
public static class BackendDisplayNaming
{
    public const string GenericServerLabel = "OpenAI-compatible server";
    public const string LocalRouterLabel = "Local LLM router (OpenAI-compatible)";

    public static string ResolveLabel(string profileId, bool answeredRouterHealth, bool sentRulesVersionHeader)
    {
        if (!string.Equals(profileId, BuiltInProfiles.GenericId, StringComparison.OrdinalIgnoreCase))
        {
            return BuiltInProfiles.Find(profileId)?.Name ?? GenericServerLabel;
        }

        return answeredRouterHealth || sentRulesVersionHeader
            ? LocalRouterLabel
            : GenericServerLabel;
    }
}

/// <summary>Parses HTTP <c>Retry-After</c> header values (delta-seconds) for 503 / swapping wait.</summary>
public static class RetryAfterPolicy
{
    public static readonly TimeSpan DefaultMaxWait = TimeSpan.FromSeconds(15);

    public static TimeSpan? ParseDelay(string? retryAfterHeader, TimeSpan? maxWait = null)
    {
        if (string.IsNullOrWhiteSpace(retryAfterHeader))
        {
            return null;
        }

        var cap = maxWait ?? DefaultMaxWait;
        if (int.TryParse(retryAfterHeader.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
        {
            var delay = TimeSpan.FromSeconds(seconds);
            return delay > cap ? cap : delay;
        }

        return null;
    }
}

/// <summary>
/// Circuit breaker for a main LAN OpenAI-compatible backend with a safe-mode backup (e.g. direct LM Studio).
/// Measured router timings:
/// - <c>GET /aimax/health</c>: <c>up</c> stays Main; <c>degraded</c> stays Main with a warning line; <c>swapping</c> waits (honours <c>Retry-After</c>) without failing over.
/// - Connection refused / 5xx / timeout: retry once after 2 s (router crash recovery ~1.3 s), then switch to Backup.
/// - On Backup: if backup has 0 loaded models, state is <c>BothDown</c> with the real cause.
/// - Recovery: 15 s poll; 3 consecutive healthy polls restore Main; exponential backoff on repeated failures.
/// </summary>
public sealed class LanFailoverCircuitBreaker
{
    public static readonly TimeSpan BasePollInterval = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MaxBackoffInterval = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan RetryOnceDelay = TimeSpan.FromSeconds(2);
    public const int FailuresToTrip = 2;
    public const int SuccessesToRestore = 3;

    private readonly object _gate = new();
    private int _consecutiveMainFailures;
    private int _consecutiveMainSuccesses;
    private bool _mainUp = true;
    private bool _mainDegraded;
    private bool _backupUp = true;
    private int _backupLoadedModelCount = 1;
    private bool _switching;

    public LanFailoverState State
    {
        get
        {
            lock (_gate)
            {
                if (_switching) return LanFailoverState.Switching;
                if (_mainUp) return LanFailoverState.Main;
                return _backupUp && _backupLoadedModelCount > 0
                    ? LanFailoverState.Backup
                    : LanFailoverState.BothDown;
            }
        }
    }

    /// <summary>Next poll interval: 15 s when healthy, exponential backoff (30 s, 60 s, 120 s max) on repeated main failures.</summary>
    public TimeSpan NextPollInterval
    {
        get
        {
            lock (_gate)
            {
                if (_consecutiveMainFailures < FailuresToTrip)
                {
                    return BasePollInterval;
                }

                var shift = Math.Min(_consecutiveMainFailures - FailuresToTrip + 1, 4);
                var ms = BasePollInterval.TotalMilliseconds * (1 << shift);
                return TimeSpan.FromMilliseconds(Math.Min(ms, MaxBackoffInterval.TotalMilliseconds));
            }
        }
    }

    /// <summary>
    /// Evaluates one probe/request outcome from the main backend using measured router timings:
    /// - <c>Up</c>: healthy (3 consecutive healthy polls restore Main from Backup).
    /// - <c>Degraded</c>: stays on Main with a warning line (does not trip to Backup).
    /// - <c>Swapping</c>: waits for <c>Retry-After</c> (default 2 s), does not fail over.
    /// - <c>ConnectionRefused</c> / <c>ServerError5xx</c> / <c>Timeout</c>: 1st hit retries once after 2 s; 2nd hit switches to Backup (or BothDown if backup is down or has 0 loaded models).
    /// </summary>
    public MainProbeDecision EvaluateMainProbe(
        MainProbeOutcomeKind outcome,
        string? retryAfterHeader = null,
        bool backupHealthy = true,
        int backupLoadedModelCount = 1)
    {
        lock (_gate)
        {
            _backupUp = backupHealthy;
            _backupLoadedModelCount = Math.Max(0, backupLoadedModelCount);

            switch (outcome)
            {
                case MainProbeOutcomeKind.Up:
                    _mainDegraded = false;
                    _consecutiveMainFailures = 0;
                    if (!_mainUp)
                    {
                        _consecutiveMainSuccesses++;
                        if (_consecutiveMainSuccesses >= SuccessesToRestore)
                        {
                            _mainUp = true;
                            _switching = false;
                            _consecutiveMainSuccesses = 0;
                        }
                    }

                    return new MainProbeDecision(State, RetryMainOnce: false, WaitBeforeRetry: null, WarningLine: null);

                case MainProbeOutcomeKind.Degraded:
                    _mainDegraded = true;
                    _consecutiveMainFailures = 0;
                    return new MainProbeDecision(
                        State,
                        RetryMainOnce: false,
                        WaitBeforeRetry: null,
                        WarningLine: "Local LLM router is degraded; staying on main connection.");

                case MainProbeOutcomeKind.Swapping:
                    _consecutiveMainFailures = 0;
                    var wait = RetryAfterPolicy.ParseDelay(retryAfterHeader) ?? RetryOnceDelay;
                    return new MainProbeDecision(
                        State,
                        RetryMainOnce: true,
                        WaitBeforeRetry: wait,
                        WarningLine: $"Local LLM router is swapping models; retrying in {Math.Ceiling(wait.TotalSeconds):0} s.");

                case MainProbeOutcomeKind.RequestTooLarge413:
                    // 413 is a client-side size error: never retry and never fail over to backup.
                    return new MainProbeDecision(
                        State,
                        RetryMainOnce: false,
                        WaitBeforeRetry: null,
                        WarningLine: "Request too long for the selected model; trim or split the prompt.");

                default:
                    _mainDegraded = false;
                    _consecutiveMainSuccesses = 0;
                    _consecutiveMainFailures++;
                    if (_consecutiveMainFailures < FailuresToTrip)
                    {
                        return new MainProbeDecision(
                            State,
                            RetryMainOnce: true,
                            WaitBeforeRetry: RetryOnceDelay,
                            WarningLine: null);
                    }

                    _mainUp = false;
                    _switching = false;
                    return new MainProbeDecision(State, RetryMainOnce: false, WaitBeforeRetry: null, WarningLine: null);
            }
        }
    }

    public LanFailoverState RecordMainFailure(bool backupHealthy = true, int backupLoadedModelCount = 1) =>
        EvaluateMainProbe(MainProbeOutcomeKind.ConnectionRefused, null, backupHealthy, backupLoadedModelCount).NextState;

    public LanFailoverState RecordMainSuccess() =>
        EvaluateMainProbe(MainProbeOutcomeKind.Up).NextState;

    public void SetBackupHealth(bool healthy, int loadedModelCount = 1)
    {
        lock (_gate)
        {
            _backupUp = healthy;
            _backupLoadedModelCount = Math.Max(0, loadedModelCount);
        }
    }

    public void BeginSwitch()
    {
        lock (_gate)
        {
            _switching = true;
        }
    }

    public void EndSwitch()
    {
        lock (_gate)
        {
            _switching = false;
        }
    }

    public LanFailoverStatus GetStatus(string mainLabel, string backupLabel)
    {
        LanFailoverState state;
        bool degraded;
        bool backupUp;
        int backupLoaded;
        lock (_gate)
        {
            state = State;
            degraded = _mainDegraded;
            backupUp = _backupUp;
            backupLoaded = _backupLoadedModelCount;
        }

        return state switch
        {
            LanFailoverState.Main => new LanFailoverStatus(
                state,
                mainLabel,
                degraded ? $"Connected to {mainLabel} (degraded)." : $"Connected to {mainLabel}.",
                BannerText: degraded ? "Local LLM router is degraded; staying on main connection." : null,
                CanSendRequests: true,
                CanRetry: false,
                AllowModelLoadOrSwap: true),

            LanFailoverState.Switching => new LanFailoverStatus(
                state,
                backupLabel,
                $"Switching to {backupLabel}…",
                BannerText: null,
                CanSendRequests: false,
                CanRetry: false,
                AllowModelLoadOrSwap: false),

            LanFailoverState.Backup => new LanFailoverStatus(
                state,
                backupLabel,
                $"Answered by {backupLabel} (safe mode).",
                BannerText: "Running on the backup connection; some models are unavailable.",
                CanSendRequests: true,
                CanRetry: true,
                AllowModelLoadOrSwap: false),

            _ => new LanFailoverStatus(
                LanFailoverState.BothDown,
                string.Empty,
                backupUp && backupLoaded == 0
                    ? $"Main connection is unavailable and {backupLabel} has no models loaded."
                    : "Main and backup connections are unreachable.",
                BannerText: backupUp && backupLoaded == 0
                    ? $"Load a model in {backupLabel} or check the main server, then select Retry."
                    : "Both connections are down. Check the servers and select Retry.",
                CanSendRequests: false,
                CanRetry: true,
                AllowModelLoadOrSwap: false),
        };
    }
}

/// <summary>
/// Safe-mode guard for the backup connection (direct LM Studio):
/// never loads/unloads/swaps models, lists <c>/v1/models</c> first and offers only already-loaded models,
/// caps prompt size, and runs at most one request at a time.
/// </summary>
public sealed class SafeModeBackupGuard : IDisposable
{
    public const int DefaultMaxPromptChars = 16_000;

    private readonly SemaphoreSlim _singleFlight = new(1, 1);
    private readonly int _maxPromptChars;

    public SafeModeBackupGuard(int maxPromptChars = DefaultMaxPromptChars)
    {
        _maxPromptChars = maxPromptChars > 0 ? maxPromptChars : DefaultMaxPromptChars;
    }

    public bool TryValidateRequest(
        string requestedModelId,
        IReadOnlyCollection<string> alreadyLoadedModelIds,
        int promptChars,
        out string? refusalReason)
    {
        if (alreadyLoadedModelIds.Count == 0)
        {
            refusalReason = "The backup connection has no models loaded; safe mode does not load models on demand.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(requestedModelId) ||
            !alreadyLoadedModelIds.Contains(requestedModelId, StringComparer.OrdinalIgnoreCase))
        {
            refusalReason = $"Model '{requestedModelId}' is not loaded on the backup connection; safe mode does not load or swap models.";
            return false;
        }

        if (promptChars > _maxPromptChars)
        {
            refusalReason = $"Prompt length ({promptChars:N0} chars) exceeds the safe-mode backup limit ({_maxPromptChars:N0} chars).";
            return false;
        }

        refusalReason = null;
        return true;
    }

    public bool TryEnterSingleFlight() => _singleFlight.Wait(0);

    public void ExitSingleFlight() => _singleFlight.Release();

    public void Dispose() => _singleFlight.Dispose();
}
