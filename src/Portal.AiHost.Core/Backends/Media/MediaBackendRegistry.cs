using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Portal.AiHost.Core.Backends.ComfyUi;
using Portal.AiHost.Core.HomeLab;

namespace Portal.AiHost.Core.Backends.Media;

/// <summary>Registration settings for one media backend in <see cref="MediaBackendRegistry"/>.</summary>
public sealed record MediaBackendRegistration(
    MediaBackendKind Kind,
    string? EndpointUrl,
    string? ApiKey = null,
    string? ProfileId = null,
    Version? MinimumVersion = null,
    bool Enabled = true);

/// <summary>Options controlling HTTP probing and timing for <see cref="MediaBackendRegistry"/>.</summary>
public sealed class MediaBackendRegistryOptions
{
    public IHostResolver Resolver { get; init; } = SystemHostResolver.Instance;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeProvider Time { get; init; } = TimeProvider.System;
    public HttpMessageHandler? HttpHandler { get; init; }
    public Action<IPAddress, int>? OnConnect { get; init; }
    public Action<string>? Log { get; init; }
}

/// <summary>
/// Central registry and health-check coordinator for remote or local AI Max media backends:
/// ComfyUI, Speech Server (Speaches / WhisperX), and LM Studio / llama-server.
/// Reuses <see cref="ComfyUiBackend"/>, <see cref="ExternalBackendHub"/>, <see cref="BuiltInProfiles"/>,
/// <see cref="LoopbackGuard"/>, <see cref="ComfyUiGuard"/>, and <see cref="HomeLabService"/>.
/// </summary>
public sealed class MediaBackendRegistry : IDisposable
{
    private static readonly MediaBackendKind[] AllKinds =
    [
        MediaBackendKind.ComfyUi,
        MediaBackendKind.SpeechServer,
        MediaBackendKind.LmStudioOrLlamaServer,
    ];

    private readonly MediaBackendRegistryOptions _o;
    private readonly ComfyUiBackend? _comfyUi;
    private readonly ExternalBackendHub? _externalHub;
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<MediaBackendKind, MediaBackendRegistration> _registrations = new();
    private readonly ConcurrentDictionary<MediaBackendKind, MediaBackendHealthSnapshot> _snapshots = new();
    private int _disposed;

    public MediaBackendRegistry(
        ComfyUiBackend? comfyUi = null,
        ExternalBackendHub? externalHub = null,
        MediaBackendRegistryOptions? options = null)
    {
        _comfyUi = comfyUi;
        _externalHub = externalHub;
        _o = options ?? new MediaBackendRegistryOptions();

        var handler = _o.HttpHandler ?? LoopbackGuard.CreateHandler(_o.Resolver, _o.ConnectTimeout, _o.OnConnect);
        _http = new HttpClient(handler, disposeHandler: _o.HttpHandler is null)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        var now = _o.Time.GetUtcNow();
        foreach (var kind in AllKinds)
        {
            _snapshots[kind] = MediaBackendStateModel.BuildSnapshot(kind, MediaBackendState.Unconfigured, checkedAt: now);
        }

        SyncFromExistingBackends();
    }

    /// <summary>Raised whenever a backend's health snapshot changes (including transition to <see cref="MediaBackendState.Checking"/>).</summary>
    public event EventHandler<MediaBackendHealthSnapshot>? StateChanged;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _http.Dispose();
    }

    /// <summary>
    /// Registers or updates a media backend. Validates non-empty endpoints against loopback/private-LAN rules.
    /// </summary>
    public MediaBackendHealthSnapshot Register(MediaBackendRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        string? normalizedOrigin = null;
        if (!string.IsNullOrWhiteSpace(registration.EndpointUrl))
        {
            var parsed = registration.Kind == MediaBackendKind.ComfyUi
                ? ComfyUiGuard.Parse(registration.EndpointUrl, out var error)
                : LoopbackGuard.Parse(registration.EndpointUrl, out error);

            if (parsed is null)
            {
                throw new ArgumentException(error ?? "The backend endpoint URL is not valid.", nameof(registration));
            }

            normalizedOrigin = parsed.Origin;
        }

        var normalized = registration with { EndpointUrl = normalizedOrigin };
        _registrations[registration.Kind] = normalized;

        var initialState = !normalized.Enabled || string.IsNullOrWhiteSpace(normalized.EndpointUrl)
            ? MediaBackendState.Unconfigured
            : MediaBackendState.Offline;

        var details = new MediaBackendProbeDetails(
            EndpointUrl: normalized.EndpointUrl,
            CauseDetail: initialState == MediaBackendState.Offline ? "Not yet verified." : null,
            RequiredMinimumVersion: normalized.MinimumVersion?.ToString());

        var snapshot = MediaBackendStateModel.BuildSnapshot(registration.Kind, initialState, details, _o.Time.GetUtcNow());
        SetSnapshot(snapshot);
        return snapshot;
    }

    /// <summary>Removes a backend registration and resets its state to <see cref="MediaBackendState.Unconfigured"/>.</summary>
    public MediaBackendHealthSnapshot Unregister(MediaBackendKind kind)
    {
        _registrations.TryRemove(kind, out _);
        var snapshot = MediaBackendStateModel.BuildSnapshot(kind, MediaBackendState.Unconfigured, checkedAt: _o.Time.GetUtcNow());
        SetSnapshot(snapshot);
        return snapshot;
    }

    /// <summary>Returns the current registration for <paramref name="kind"/>, if any.</summary>
    public MediaBackendRegistration? GetRegistration(MediaBackendKind kind) =>
        _registrations.TryGetValue(kind, out var reg) ? reg : null;

    /// <summary>Returns the latest health snapshot for <paramref name="kind"/>.</summary>
    public MediaBackendHealthSnapshot GetSnapshot(MediaBackendKind kind) =>
        _snapshots.TryGetValue(kind, out var snapshot)
            ? snapshot
            : MediaBackendStateModel.BuildSnapshot(kind, MediaBackendState.Unconfigured, checkedAt: _o.Time.GetUtcNow());

    /// <summary>Returns snapshots for all three media backends in deterministic order.</summary>
    public IReadOnlyList<MediaBackendHealthSnapshot> GetAllSnapshots() =>
        AllKinds.Select(GetSnapshot).ToArray();

    /// <summary>
    /// Builds a <see cref="HomeLabService"/> descriptor for a registered backend so HomeLab monitoring
    /// can observe the same endpoint without duplicating configuration.
    /// </summary>
    public HomeLabService? ToHomeLabService(MediaBackendKind kind)
    {
        if (!_registrations.TryGetValue(kind, out var reg) || string.IsNullOrWhiteSpace(reg.EndpointUrl))
        {
            return null;
        }

        var probePath = kind switch
        {
            MediaBackendKind.ComfyUi => "/system_stats",
            MediaBackendKind.SpeechServer => "/health",
            MediaBackendKind.LmStudioOrLlamaServer => ResolveLlmProfile(reg.ProfileId).ModelsPath,
            _ => "/",
        };

        return new HomeLabService
        {
            Id = "media-" + kind.ToString().ToLowerInvariant(),
            Name = MediaBackendStateModel.DisplayNameOf(kind),
            Group = "Media Backends",
            Probe = HomeLabProbeKinds.Http,
            Address = reg.EndpointUrl + probePath,
            OutsideHome = false,
        };
    }

    /// <summary>Runs a live health check for all registered backends in parallel.</summary>
    public async Task<IReadOnlyList<MediaBackendHealthSnapshot>> CheckAllAsync(CancellationToken ct = default)
    {
        var tasks = AllKinds.Select(kind => CheckHealthAsync(kind, ct));
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs a live health check for <paramref name="kind"/>, transitioning through
    /// <see cref="MediaBackendState.Checking"/> and updating the snapshot to the resulting state.
    /// </summary>
    public async Task<MediaBackendHealthSnapshot> CheckHealthAsync(MediaBackendKind kind, CancellationToken ct = default)
    {
        if (!_registrations.TryGetValue(kind, out var reg) || !reg.Enabled || string.IsNullOrWhiteSpace(reg.EndpointUrl))
        {
            var unconfigured = MediaBackendStateModel.BuildSnapshot(kind, MediaBackendState.Unconfigured, checkedAt: _o.Time.GetUtcNow());
            SetSnapshot(unconfigured);
            return unconfigured;
        }

        var checking = MediaBackendStateModel.BuildSnapshot(
            kind,
            MediaBackendState.Checking,
            new MediaBackendProbeDetails(
                EndpointUrl: reg.EndpointUrl,
                RequiredMinimumVersion: reg.MinimumVersion?.ToString()),
            _o.Time.GetUtcNow());
        SetSnapshot(checking);

        var result = kind switch
        {
            MediaBackendKind.ComfyUi => await ProbeComfyUiAsync(reg, ct).ConfigureAwait(false),
            MediaBackendKind.SpeechServer => await ProbeSpeechServerAsync(reg, ct).ConfigureAwait(false),
            MediaBackendKind.LmStudioOrLlamaServer => await ProbeLlmServerAsync(reg, ct).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown media backend kind."),
        };

        SetSnapshot(result);
        _o.Log?.Invoke($"media backend {kind}: {result.State}");
        return result;
    }

    private void SyncFromExistingBackends()
    {
        if (_comfyUi is not null)
        {
            var cfg = _comfyUi.GetConfig();
            if (cfg.Enabled && !string.IsNullOrWhiteSpace(cfg.Url))
            {
                try
                {
                    Register(new MediaBackendRegistration(MediaBackendKind.ComfyUi, cfg.Url, ProfileId: "comfyui", Enabled: true));
                }
                catch (ArgumentException)
                {
                    // Keep Unconfigured if stored URL is invalid.
                }
            }
        }

        if (_externalHub is not null)
        {
            var listing = _externalHub.GetListing();
            var match = listing.Backends.FirstOrDefault(b =>
                b.Enabled &&
                (string.Equals(b.ProfileId, BuiltInProfiles.LmStudio.Id, StringComparison.Ordinal) ||
                 string.Equals(b.ProfileId, BuiltInProfiles.LlamaCpp.Id, StringComparison.Ordinal)));

            if (match is not null && !string.IsNullOrWhiteSpace(match.Address))
            {
                try
                {
                    Register(new MediaBackendRegistration(
                        MediaBackendKind.LmStudioOrLlamaServer,
                        match.Address,
                        ProfileId: match.ProfileId,
                        Enabled: true));
                }
                catch (ArgumentException)
                {
                    // Keep Unconfigured if stored address is invalid.
                }
            }
        }
    }

    private async Task<MediaBackendHealthSnapshot> ProbeComfyUiAsync(MediaBackendRegistration reg, CancellationToken ct)
    {
        var stats = await SendJsonProbeAsync(reg.EndpointUrl!, "/system_stats", reg.ApiKey, ct).ConfigureAwait(false);
        if (stats.FailureState is { } failState)
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.ComfyUi,
                failState,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    CauseDetail: stats.Cause,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString(),
                    HttpStatusCode: stats.StatusCode),
                _o.Time.GetUtcNow());
        }

        var detectedVersion = ExtractComfyUiVersion(stats.Body);
        if (IsVersionBelowMinimum(detectedVersion, reg.MinimumVersion))
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.ComfyUi,
                MediaBackendState.VersionMismatch,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    DetectedVersion: detectedVersion,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString()),
                _o.Time.GetUtcNow());
        }

        var queue = await SendJsonProbeAsync(reg.EndpointUrl!, "/queue", reg.ApiKey, ct).ConfigureAwait(false);
        if (queue.FailureState is null && TryParseComfyUiQueue(queue.Body, out var running, out var pending) && (running > 0 || pending > 0))
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.ComfyUi,
                MediaBackendState.Busy,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    DetectedVersion: detectedVersion,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString(),
                    ActiveJobs: running,
                    QueuedJobs: pending),
                _o.Time.GetUtcNow());
        }

        return MediaBackendStateModel.BuildSnapshot(
            MediaBackendKind.ComfyUi,
            MediaBackendState.Ready,
            new MediaBackendProbeDetails(
                EndpointUrl: reg.EndpointUrl,
                DetectedVersion: detectedVersion,
                RequiredMinimumVersion: reg.MinimumVersion?.ToString()),
            _o.Time.GetUtcNow());
    }

    private async Task<MediaBackendHealthSnapshot> ProbeSpeechServerAsync(MediaBackendRegistration reg, CancellationToken ct)
    {
        var probe = await SendJsonProbeAsync(reg.EndpointUrl!, "/health", reg.ApiKey, ct).ConfigureAwait(false);
        if (probe.FailureState is { } failState)
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.SpeechServer,
                failState,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    CauseDetail: probe.Cause,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString(),
                    HttpStatusCode: probe.StatusCode),
                _o.Time.GetUtcNow());
        }

        var (detectedVersion, isBusy, activeJobs, queuedJobs) = ParseGenericHealthJson(probe.Body);
        if (IsVersionBelowMinimum(detectedVersion, reg.MinimumVersion))
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.SpeechServer,
                MediaBackendState.VersionMismatch,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    DetectedVersion: detectedVersion,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString()),
                _o.Time.GetUtcNow());
        }

        if (isBusy || activeJobs > 0 || queuedJobs > 0)
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.SpeechServer,
                MediaBackendState.Busy,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    DetectedVersion: detectedVersion,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString(),
                    ActiveJobs: activeJobs,
                    QueuedJobs: queuedJobs),
                _o.Time.GetUtcNow());
        }

        return MediaBackendStateModel.BuildSnapshot(
            MediaBackendKind.SpeechServer,
            MediaBackendState.Ready,
            new MediaBackendProbeDetails(
                EndpointUrl: reg.EndpointUrl,
                DetectedVersion: detectedVersion,
                RequiredMinimumVersion: reg.MinimumVersion?.ToString()),
            _o.Time.GetUtcNow());
    }

    private async Task<MediaBackendHealthSnapshot> ProbeLlmServerAsync(MediaBackendRegistration reg, CancellationToken ct)
    {
        var profile = ResolveLlmProfile(reg.ProfileId);
        var probePath = profile.Version?.Path ?? profile.DetailPath ?? profile.ModelsPath;

        var probe = await SendJsonProbeAsync(reg.EndpointUrl!, probePath, reg.ApiKey, ct).ConfigureAwait(false);
        if (probe.FailureState is { } failState)
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.LmStudioOrLlamaServer,
                failState,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    CauseDetail: probe.Cause,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString(),
                    HttpStatusCode: probe.StatusCode),
                _o.Time.GetUtcNow());
        }

        var (detectedVersion, isBusy, activeJobs, queuedJobs) = ParseGenericHealthJson(probe.Body);
        if (IsVersionBelowMinimum(detectedVersion, reg.MinimumVersion))
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.LmStudioOrLlamaServer,
                MediaBackendState.VersionMismatch,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    DetectedVersion: detectedVersion,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString()),
                _o.Time.GetUtcNow());
        }

        if (isBusy || activeJobs > 0 || queuedJobs > 0)
        {
            return MediaBackendStateModel.BuildSnapshot(
                MediaBackendKind.LmStudioOrLlamaServer,
                MediaBackendState.Busy,
                new MediaBackendProbeDetails(
                    EndpointUrl: reg.EndpointUrl,
                    DetectedVersion: detectedVersion,
                    RequiredMinimumVersion: reg.MinimumVersion?.ToString(),
                    ActiveJobs: activeJobs,
                    QueuedJobs: queuedJobs),
                _o.Time.GetUtcNow());
        }

        return MediaBackendStateModel.BuildSnapshot(
            MediaBackendKind.LmStudioOrLlamaServer,
            MediaBackendState.Ready,
            new MediaBackendProbeDetails(
                EndpointUrl: reg.EndpointUrl,
                DetectedVersion: detectedVersion,
                RequiredMinimumVersion: reg.MinimumVersion?.ToString()),
            _o.Time.GetUtcNow());
    }

    private static BackendProfile ResolveLlmProfile(string? profileId)
    {
        if (string.Equals(profileId, BuiltInProfiles.LlamaCpp.Id, StringComparison.OrdinalIgnoreCase))
        {
            return BuiltInProfiles.LlamaCpp;
        }

        return BuiltInProfiles.LmStudio;
    }

    private sealed record ProbeOutcome(
        MediaBackendState? FailureState,
        string? Body,
        int? StatusCode,
        string? Cause);

    private async Task<ProbeOutcome> SendJsonProbeAsync(string origin, string path, string? apiKey, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(origin + path, UriKind.Absolute));
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_o.ProbeTimeout);

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
            var code = (int)resp.StatusCode;

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return new ProbeOutcome(MediaBackendState.AuthFailed, null, code, $"HTTP {code}");
            }

            if (resp.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                return new ProbeOutcome(MediaBackendState.Busy, null, code, $"Server returned HTTP {code} (busy).");
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new ProbeOutcome(MediaBackendState.Offline, null, code, $"Unexpected HTTP {code}.");
            }

            var body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return new ProbeOutcome(null, body, code, null);
        }
        catch (LoopbackRefusedException ex)
        {
            return new ProbeOutcome(MediaBackendState.Offline, null, null, ex.Message);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return new ProbeOutcome(MediaBackendState.Offline, null, null, "Connection timed out or refused.");
        }
    }

    private static string? ExtractComfyUiVersion(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (doc.RootElement.TryGetProperty("system", out var sys) &&
                sys.ValueKind == JsonValueKind.Object &&
                sys.TryGetProperty("comfyui_version", out var ver) &&
                ver.ValueKind == JsonValueKind.String)
            {
                return ver.GetString();
            }

            if (doc.RootElement.TryGetProperty("version", out var topVer) &&
                topVer.ValueKind == JsonValueKind.String)
            {
                return topVer.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static bool TryParseComfyUiQueue(string? json, out int running, out int pending)
    {
        running = 0;
        pending = 0;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (doc.RootElement.TryGetProperty("queue_running", out var runEl) && runEl.ValueKind == JsonValueKind.Array)
            {
                running = runEl.GetArrayLength();
            }

            if (doc.RootElement.TryGetProperty("queue_pending", out var pendEl) && pendEl.ValueKind == JsonValueKind.Array)
            {
                pending = pendEl.GetArrayLength();
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static (string? Version, bool Busy, int ActiveJobs, int QueuedJobs) ParseGenericHealthJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, false, 0, 0);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (null, false, 0, 0);
            }

            var root = doc.RootElement;
            string? version = null;
            if (root.TryGetProperty("version", out var vEl) && vEl.ValueKind == JsonValueKind.String)
            {
                version = vEl.GetString();
            }
            else if (root.TryGetProperty("build_info", out var bEl) && bEl.ValueKind == JsonValueKind.String)
            {
                version = bEl.GetString();
            }

            var busy = false;
            if (root.TryGetProperty("busy", out var busyEl) && busyEl.ValueKind == JsonValueKind.True)
            {
                busy = true;
            }
            else if (root.TryGetProperty("status", out var statusEl) &&
                     statusEl.ValueKind == JsonValueKind.String &&
                     string.Equals(statusEl.GetString(), "busy", StringComparison.OrdinalIgnoreCase))
            {
                busy = true;
            }

            var active = ReadInt(root, "active_jobs") ?? ReadInt(root, "slots_processing") ?? 0;
            var queued = ReadInt(root, "queued_jobs") ?? 0;

            return (version, busy, active, queued);
        }
        catch (JsonException)
        {
            return (null, false, 0, 0);
        }
    }

    private static int? ReadInt(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var value)
            ? value
            : null;

    internal static bool IsVersionBelowMinimum(string? detected, Version? minimum)
    {
        if (minimum is null || string.IsNullOrWhiteSpace(detected))
        {
            return false;
        }

        var cleaned = detected.Trim().TrimStart('v', 'V');
        var dash = cleaned.IndexOfAny(['-', '+', ' ']);
        if (dash > 0)
        {
            cleaned = cleaned[..dash];
        }

        if (!Version.TryParse(cleaned, out var parsed))
        {
            return false;
        }

        return NormalizeVersion(parsed) < NormalizeVersion(minimum);
    }

    private static Version NormalizeVersion(Version v) =>
        new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));

    private void SetSnapshot(MediaBackendHealthSnapshot snapshot)
    {
        _snapshots[snapshot.Kind] = snapshot;
        StateChanged?.Invoke(this, snapshot);
    }
}
