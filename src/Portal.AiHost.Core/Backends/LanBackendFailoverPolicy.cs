using System.Globalization;

namespace Portal.AiHost.Core.Backends;

/// <summary>Honest 4-state model for LAN OpenAI main + safe-mode backup connections (Controls rule).</summary>
public enum LanFailoverState
{
    Main,
    Switching,
    Backup,
    BothDown,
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

/// <summary>Parses HTTP <c>Retry-After</c> header values (delta-seconds) for 503 failover backoff.</summary>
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
/// Polls every 15 s; 2 consecutive main failures trip to Backup; 3 consecutive main successes restore Main;
/// exponential backoff on repeated failures so the host never hammers a down server.
/// </summary>
public sealed class LanFailoverCircuitBreaker
{
    public static readonly TimeSpan BasePollInterval = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MaxBackoffInterval = TimeSpan.FromMinutes(2);
    public const int FailuresToTrip = 2;
    public const int SuccessesToRestore = 3;

    private readonly object _gate = new();
    private int _consecutiveMainFailures;
    private int _consecutiveMainSuccesses;
    private bool _mainUp = true;
    private bool _backupUp = true;
    private bool _switching;

    public LanFailoverState State
    {
        get
        {
            lock (_gate)
            {
                if (_switching) return LanFailoverState.Switching;
                if (_mainUp) return LanFailoverState.Main;
                return _backupUp ? LanFailoverState.Backup : LanFailoverState.BothDown;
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

    public LanFailoverState RecordMainFailure(bool backupHealthy = true)
    {
        lock (_gate)
        {
            _backupUp = backupHealthy;
            _consecutiveMainSuccesses = 0;
            _consecutiveMainFailures++;
            if (_consecutiveMainFailures >= FailuresToTrip)
            {
                _mainUp = false;
                _switching = false;
            }

            return State;
        }
    }

    public LanFailoverState RecordMainSuccess()
    {
        lock (_gate)
        {
            _consecutiveMainFailures = 0;
            if (_mainUp)
            {
                _consecutiveMainSuccesses = 0;
                return LanFailoverState.Main;
            }

            _consecutiveMainSuccesses++;
            if (_consecutiveMainSuccesses >= SuccessesToRestore)
            {
                _mainUp = true;
                _switching = false;
                _consecutiveMainSuccesses = 0;
            }

            return State;
        }
    }

    public void SetBackupHealth(bool healthy)
    {
        lock (_gate)
        {
            _backupUp = healthy;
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
        var state = State;
        return state switch
        {
            LanFailoverState.Main => new LanFailoverStatus(
                state,
                mainLabel,
                $"Connected to {mainLabel}.",
                BannerText: null,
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
                "Main and backup connections are unreachable.",
                BannerText: "Both connections are down. Check the servers and select Retry.",
                CanSendRequests: false,
                CanRetry: true,
                AllowModelLoadOrSwap: false),
        };
    }
}

/// <summary>
/// Safe-mode guard for the backup connection (direct LM Studio):
/// never loads/unloads/swaps models, refuses requests for models not already loaded,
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
