using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Backends;

public sealed class ExternalBackendHubOptions
{
    /// <summary>Name resolution for backend addresses (tests make names resolve anywhere).</summary>
    public IHostResolver Resolver { get; init; } = SystemHostResolver.Instance;

    /// <summary>TCP connect limit for every backend call.</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Whole-answer limit of a detection probe.</summary>
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Whole-answer limit of a model list.</summary>
    public TimeSpan ListTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Whole-answer limit of one per-model detail call (Ollama /api/show).</summary>
    public TimeSpan DetailTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>A model list is reused this long before a request or a listing asks the app again.</summary>
    public TimeSpan CacheFor { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>A request naming a model the list does not have asks again only when the list is older than this.</summary>
    public TimeSpan MissRefreshAfter { get; init; } = TimeSpan.FromSeconds(2);

    public int MaxListBytes { get; init; } = 4 * 1024 * 1024;
    public int MaxProbeBytes { get; init; } = 256 * 1024;
    public int MaxModels { get; init; } = 200;
    public int MaxDetailCalls { get; init; } = 32;

    /// <summary>How long a request waits after an app said it is down before it is told to retry.</summary>
    public int RetryAfterMs { get; init; } = 5000;

    /// <summary>Background health check interval for remote LAN backends (default 30s; TimeSpan.Zero disables the timer).</summary>
    public TimeSpan HealthCheckInterval { get; init; } = TimeSpan.FromSeconds(30);

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>
    /// The ports a probe tries for a profile; null uses the profile's own ports. Tests point the probe at fake servers
    /// so they never reach a real app on this PC.
    /// </summary>
    public Func<BackendProfile, IReadOnlyList<int>>? ProbePortsFor { get; init; }

    /// <summary>Told the address and port of every connection the guard opens (after its checks). For tests and diagnostics.</summary>
    public Action<System.Net.IPAddress, int>? OnConnect { get; init; }

    /// <summary>Log sink: fixed words and backend ids only, never an address, model text, prompt or key.</summary>
    public Action<string>? Log { get; init; }
}

/// <summary>
/// "Works with": the backends the user added, what each one answered last, and the on-demand checks (no timer, no
/// scan). Used by the control pipe (add, remove, probe, refresh) and by the API (model lists, request routing). Never
/// launches, stops, installs or configures the other app.
/// </summary>
public sealed class ExternalBackendHub : IDisposable
{
    private readonly BackendStore _store;
    private readonly ExternalBackendHubOptions _o;
    private readonly ConcurrentDictionary<string, BackendLive> _live = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _healthCts = new();
    private readonly PeriodicTimer? _healthTimer;
    private readonly Task? _healthLoop;
    private int _disposed;
    private string _signature = "";

    public ExternalBackendHub(BackendStore store, ExternalBackendHubOptions? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _o = options ?? new ExternalBackendHubOptions();
        Http = new HttpClient(LoopbackGuard.CreateHandler(_o.Resolver, _o.ConnectTimeout, _o.OnConnect), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 64 * 1024 * 1024,
        };
        if (_o.HealthCheckInterval > TimeSpan.Zero)
        {
            _healthTimer = new PeriodicTimer(_o.HealthCheckInterval, _o.Time);
            _healthLoop = Task.Run(() => HealthCheckLoopAsync(_healthTimer, _healthCts.Token));
        }
    }

    /// <summary>The guarded client every backend call goes through.</summary>
    internal HttpClient Http { get; }

    internal ExternalBackendHubOptions Options => _o;

    /// <summary>Raised when what apps may see changed (models, states, switches, flags). The runtime bumps the capabilities revision.</summary>
    public event EventHandler? Changed;

    /// <summary>The "Use apps I already have" switch.</summary>
    public bool Enabled => _store.Snapshot().Enabled;

    /// <summary>When true, jobs targeting an offline remote backend fall back to this PC's local engine.</summary>
    public bool FallbackToLocal => _store.Snapshot().FallbackToLocal;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _healthCts.Cancel();
        _healthTimer?.Dispose();
        _healthCts.Dispose();
        Http.Dispose();
    }

    /// <summary>True when <paramref name="model"/> belongs to a saved remote (LAN) backend.</summary>
    public bool IsRemoteModel(string? model)
    {
        if (!ExternalModelIds.TrySplit(model, out var backendId, out _))
        {
            return false;
        }

        var stored = _store.Snapshot().Backends.FirstOrDefault(b => b.Id == backendId);
        return stored is not null && IsRemoteBackend(stored);
    }

    internal static bool IsRemoteBackend(StoredBackend b) =>
        LoopbackGuard.Parse(b.Address, out _) is { IsRemote: true };

    /// <summary>Toggles whether jobs targeting an offline remote backend fall back to this PC's local engine.</summary>
    public BackendListing SetFallbackToLocal(bool enabled)
    {
        _store.Update(data => data.FallbackToLocal = enabled);
        _o.Log?.Invoke($"external backends fallback_to_local: {(enabled ? "on" : "off")}");
        RaiseIfChanged();
        return GetListing();
    }

    /// <summary>Runs one health-check pass across all enabled remote LAN backends.</summary>
    public async Task RunHealthCheckAsync(CancellationToken ct)
    {
        var data = _store.Snapshot();
        if (!data.Enabled)
        {
            return;
        }

        var remotes = data.Backends.Where(b => b.Enabled && IsRemoteBackend(b)).ToList();
        if (remotes.Count == 0)
        {
            return;
        }

        await Task.WhenAll(remotes.Select(b => RefreshOneAsync(b.Id, onlyIfStale: false, ct))).ConfigureAwait(false);
    }

    private async Task HealthCheckLoopAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await RunHealthCheckAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    // Individual backend failures are handled inside RefreshOneAsync; never kill the timer loop.
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // ---- API side ------------------------------------------------------------------------------------------------

    /// <summary>True when <paramref name="model"/> starts with the id of a saved backend followed by "/".</summary>
    public bool Owns(string? model)
    {
        if (!ExternalModelIds.TrySplit(model, out var backendId, out _))
        {
            return false;
        }

        return _store.Snapshot().Backends.Any(b => b.Id == backendId);
    }

    /// <summary>Asks every enabled backend whose list is older than the cache time for its models again (in parallel).</summary>
    public async Task EnsureFreshAsync(CancellationToken ct)
    {
        var data = _store.Snapshot();
        if (!data.Enabled)
        {
            return;
        }

        var now = _o.Time.GetUtcNow();
        var stale = data.Backends.Where(b => b.Enabled && (Live(b.Id).CheckedAt is not { } at || now - at >= _o.CacheFor)).ToList();
        if (stale.Count > 0)
        {
            await Task.WhenAll(stale.Select(b => RefreshOneAsync(b.Id, onlyIfStale: true, ct))).ConfigureAwait(false);
        }
    }

    /// <summary>The external models apps may see now: switch on, backend on and answering, model not hidden.</summary>
    public IReadOnlyList<ExternalModelInfo> ListForApps()
    {
        var data = _store.Snapshot();
        var list = new List<ExternalModelInfo>();
        if (!data.Enabled)
        {
            return list;
        }

        foreach (var b in data.Backends.Where(b => b.Enabled))
        {
            var live = Live(b.Id);
            if (live.Status != BackendStatuses.Running)
            {
                continue;
            }

            foreach (var m in live.Models)
            {
                var manual = b.Models.FirstOrDefault(s => s.Id == m.RawId);
                if (manual?.Hidden == true)
                {
                    continue;
                }

                var features = m.Reported.With(manual);
                list.Add(new ExternalModelInfo
                {
                    Id = m.Id, Backend = b.Id, BackendName = b.Name, Kind = KindOf(m, features),
                    ContextTokens = m.ContextTokens, Features = features.ToWire(),
                    ServesFrom = IsGateway(b.ProfileId) ? ModelServesFrom.Gateway : ModelServesFrom.ThisPc,
                });
            }
        }

        return list;
    }

    /// <summary>The /v1/models entries of <see cref="ListForApps"/>.</summary>
    public IEnumerable<ModelEntry> ModelEntries()
    {
        foreach (var m in ListForApps())
        {
            var live = Live(m.Backend).Models.FirstOrDefault(x => x.Id == m.Id);
            yield return new ModelEntry
            {
                Id = m.Id, OwnedBy = m.Backend, Kind = m.Kind, Active = true, Loaded = live?.Loaded ?? false,
                ContextTokens = m.ContextTokens, Source = ModelSources.External, Backend = m.Backend, ServesFrom = m.ServesFrom,
            };
        }
    }

    private static bool IsGateway(string? profileId) => BuiltInProfiles.Find(profileId)?.Gateway == true;

    /// <summary>GET /host/backends: what the user connected, without addresses (only the loopback port) and never keys.</summary>
    public BackendsView GetPublicView()
    {
        var data = _store.Snapshot();
        var view = new BackendsView { Enabled = data.Enabled };
        foreach (var b in data.Backends)
        {
            var live = Live(b.Id);
            view.Backends.Add(new BackendInfo
            {
                Id = b.Id, Name = BackendText.Clean(b.Name, BackendProfileValidator.MaxNameLength), Profile = b.ProfileId,
                Port = Uri.TryCreate(b.Address, UriKind.Absolute, out var uri) ? uri.Port : 0,
                Enabled = b.Enabled, Status = !b.Enabled ? BackendStatuses.Disabled : live.Status,
                ModelCount = live.Models.Count, Gateway = IsGateway(b.ProfileId),
            });
        }

        return view;
    }

    /// <summary>The counts shown in /host/status.</summary>
    public StatusWorksWith GetWorksWith()
    {
        var data = _store.Snapshot();
        var on = data.Backends.Where(b => b.Enabled).ToList();
        return new StatusWorksWith
        {
            Enabled = data.Enabled, Configured = data.Backends.Count, EnabledBackends = on.Count,
            Running = on.Count(b => Live(b.Id).Status == BackendStatuses.Running),
            GatewayPresent = on.Any(b => IsGateway(b.ProfileId)),
        };
    }

    /// <summary>
    /// Finds the model a request names. Throws model_not_found (switch off, backend off, hidden or unknown model) or
    /// backend_unavailable (the app does not answer, with retry_after). Never picks another model.
    /// </summary>
    public async Task<ResolvedExternalModel> ResolveAsync(string model, CancellationToken ct)
    {
        if (!ExternalModelIds.TrySplit(model, out var backendId, out var rawId))
        {
            throw NotFound();
        }

        var data = _store.Snapshot();
        var stored = data.Backends.FirstOrDefault(b => b.Id == backendId);
        if (!data.Enabled || stored is null || !stored.Enabled)
        {
            throw NotFound();
        }

        var live = Live(backendId);
        var now = _o.Time.GetUtcNow();
        var age = live.CheckedAt is { } at ? now - at : TimeSpan.MaxValue;
        if (age >= _o.CacheFor || (live.Status == BackendStatuses.Running && live.Models.All(m => m.RawId != rawId) && age >= _o.MissRefreshAfter))
        {
            await RefreshOneAsync(backendId, onlyIfStale: false, ct).ConfigureAwait(false);
            live = Live(backendId);
        }

        if (live.Status != BackendStatuses.Running)
        {
            throw new ApiException(ErrorCodes.BackendUnavailable,
                $"{stored.Name} is not answering. Start it, or pick another model.", retryAfterMs: _o.RetryAfterMs)
            {
                Details = new()
                {
                    ["reason"] = JsonSerializer.SerializeToElement(live.Status, AiHostJsonContext.Default.String),
                    ["backend"] = JsonSerializer.SerializeToElement(backendId, AiHostJsonContext.Default.String),
                },
            };
        }

        var found = live.Models.FirstOrDefault(m => m.RawId == rawId);
        var manual = stored.Models.FirstOrDefault(s => s.Id == rawId);
        if (found is null || manual?.Hidden == true)
        {
            throw NotFound();
        }

        var features = found.Reported.With(manual);
        return new ResolvedExternalModel(backendId, stored.Name, BuiltInProfiles.Find(stored.ProfileId)!,
            LoopbackGuard.Parse(stored.Address, out _)!, found, features, KindOf(found, features));
    }

    /// <summary>
    /// Called when a request found the app gone (or its model missing): records the state and marks the list stale, so
    /// the next request or listing asks the app again instead of trusting the old list.
    /// </summary>
    internal void MarkStale(string backendId, string status)
    {
        var live = Live(backendId);
        _live[backendId] = live with { Status = status, CheckedAt = _o.Time.GetUtcNow() - _o.CacheFor };
        RaiseIfChanged();
    }

    internal string? KeyFor(string backendId) => _store.KeyFor(backendId);

    private static ApiException NotFound() =>
        new(ErrorCodes.ModelNotFound, "That model is not available from the apps added in Portal AI Host.", "model");

    /// <summary>The app's own kind when it reports one; a model of unknown kind the user ticked as embeddings is an embedding model.</summary>
    private static string KindOf(ExternalModel m, ReportedFeatures effective) =>
        m.ReportedKind ?? (effective.Embeddings == FeatureSupport.Yes ? ModelKinds.Embedding : ModelKinds.Chat);

    // ---- control pipe side ---------------------------------------------------------------------------------------

    /// <summary>The Settings page's view. No network call.</summary>
    public BackendListing GetListing()
    {
        var data = _store.Snapshot();
        var listing = new BackendListing
        {
            Enabled = data.Enabled,
            FallbackToLocal = data.FallbackToLocal,
            Profiles = BuiltInProfiles.All.Select(p => new BackendProfileSummary
            {
                Id = p.Id, Name = p.Name, Ports = [.. p.ProbePorts], Auth = p.Auth, Embeddings = p.EmbeddingSupport, Notes = p.Notes, Gateway = p.Gateway,
            }).ToList(),
        };

        foreach (var b in data.Backends)
        {
            var live = Live(b.Id);
            listing.Backends.Add(new BackendSummary
            {
                Id = b.Id, Name = b.Name, ProfileId = b.ProfileId, Address = b.Address, Enabled = b.Enabled,
                HasKey = b.KeyProtected is not null,
                Status = !b.Enabled ? BackendStatuses.Disabled : live.Status,
                CheckedAt = live.CheckedAt, Version = live.Version, Gateway = IsGateway(b.ProfileId),
                IsRemote = IsRemoteBackend(b),
                Models = live.Models.Select(m =>
                {
                    var manual = b.Models.FirstOrDefault(s => s.Id == m.RawId);
                    var features = m.Reported.With(manual);
                    return new BackendModelSummary
                    {
                        Id = m.Id, RawId = m.RawId, DisplayId = BackendText.Clean(m.RawId, ExternalModelIds.MaxDisplayLength),
                        Kind = KindOf(m, features), Hidden = manual?.Hidden == true, Loaded = m.Loaded, ContextTokens = m.ContextTokens,
                        Features = features.ToWire(), Reported = m.Reported.ToWire(),
                        Manual = new BackendModelFlags
                        {
                            Tools = manual?.Tools == true, JsonSchema = manual?.JsonSchema == true, Vision = manual?.Vision == true,
                            Reasoning = manual?.Reasoning == true, Embeddings = manual?.Embeddings == true,
                        },
                    };
                }).ToList(),
            });
        }

        return listing;
    }

    /// <summary>
    /// Detection: tries only each built-in profile's own ports on 127.0.0.1, once, with the probe timeout. Nothing is
    /// saved; the user confirms with backends.add.
    /// </summary>
    public async Task<BackendProbeListing> ProbeAsync(CancellationToken ct)
    {
        var saved = _store.Snapshot().Backends.Select(b => b.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targets = BuiltInProfiles.All.SelectMany(p => (_o.ProbePortsFor?.Invoke(p) ?? p.ProbePorts).Select(port => (Profile: p, Address: new BackendAddress(p.ProbeHost, port))))
            .ToList();
        var results = await Task.WhenAll(targets.Select(t => ProbeOneAsync(t.Profile, t.Address, saved, ct))).ConfigureAwait(false);
        var listing = new List<BackendProbeResult>(results);

        // Several profiles can share a port (llama.cpp and LocalAI on 8080), and any port can hold some other server.
        // Only a matched fingerprint names an app; otherwise one generic result says what answers there.
        foreach (var group in results.GroupBy(r => r.Address, StringComparer.OrdinalIgnoreCase).ToList())
        {
            var shared = group.Count() > 1;
            if (group.FirstOrDefault(r => r.Found && r.Status == BackendStatuses.Running) is { } named)
            {
                // The fingerprint named the app; another profile's answer on the same port is not a second app.
                foreach (var other in group.Where(r => r.Found && !ReferenceEquals(r, named)))
                {
                    listing[listing.IndexOf(other)] = Copy(other, found: false, BackendStatuses.Error);
                }

                continue;
            }

            if (shared && group.Any(r => r.Found && r.Status == BackendStatuses.NeedsKey))
            {
                // Which app wants the key cannot be told without the key: name none of them.
                foreach (var other in group.Where(r => r.Found))
                {
                    listing[listing.IndexOf(other)] = Copy(other, found: false, BackendStatuses.Error);
                }

                listing.Add(GenericResult(group.First(), BackendStatuses.NeedsKey, null));
                continue;
            }

            if (group.Any(r => r.Found) || group.All(r => r.Status == BackendStatuses.NotRunning))
            {
                continue;
            }

            var at = targets.First(t => string.Equals(t.Address.Origin, group.Key, StringComparison.OrdinalIgnoreCase)).Address;
            if (await ProbeGenericAsync(group.First(), at, ct).ConfigureAwait(false) is { } generic)
            {
                listing.Add(generic);
            }
        }

        return new BackendProbeListing { Results = listing };
    }

    /// <summary>Something answered on a profile port without matching any fingerprint: is it an OpenAI-style server?</summary>
    private async Task<BackendProbeResult?> ProbeGenericAsync(BackendProbeResult at, BackendAddress address, CancellationToken ct)
    {
        try
        {
            using var request = BackendHttp.Request(HttpMethod.Get, address.Resolve(BuiltInProfiles.Generic.ModelsPath), key: null);
            var reply = await BackendHttp.SendAsync(Http, request, _o.MaxListBytes, _o.ProbeTimeout, ct).ConfigureAwait(false);
            if (reply.Status is 401 or 403)
            {
                return GenericResult(at, BackendStatuses.NeedsKey, null);
            }

            return reply.Status == 200 ? GenericResult(at, BackendStatuses.Running, ParseModelIds(reply.Body).Count) : null;
        }
        catch (Exception ex) when (ex is BackendCallException or JsonException)
        {
            return null;
        }
    }

    private static BackendProbeResult GenericResult(BackendProbeResult at, string status, int? count) => new()
    {
        ProfileId = BuiltInProfiles.Generic.Id, Name = BuiltInProfiles.Generic.Name, Address = at.Address,
        AlreadyAdded = at.AlreadyAdded, Found = true, Status = status, ModelCount = count,
    };

    private async Task<BackendProbeResult> ProbeOneAsync(BackendProfile profile, BackendAddress address, HashSet<string> saved,
        CancellationToken ct)
    {
        var result = new BackendProbeResult
        {
            ProfileId = profile.Id, Name = profile.Name, Address = address.Origin, Status = BackendStatuses.NotRunning,
            AlreadyAdded = saved.Contains(address.Origin),
        };
        var fp = profile.Fingerprint!;
        BackendReply reply;
        try
        {
            using var request = BackendHttp.Request(HttpMethod.Get, address.Resolve(fp.Path), key: null);
            reply = await BackendHttp.SendAsync(Http, request, _o.MaxProbeBytes, _o.ProbeTimeout, ct).ConfigureAwait(false);
        }
        catch (BackendCallException ex)
        {
            return Copy(result, found: false, ex.Status == BackendStatuses.NotRunning ? BackendStatuses.NotRunning : BackendStatuses.Error);
        }

        if (reply.Status is 401 or 403)
        {
            // Its own port answers that it needs a key: that is the app, waiting for its key.
            return Copy(result, found: true, BackendStatuses.NeedsKey);
        }

        if (reply.Status != 200 || !Matches(fp, reply.Body))
        {
            return Copy(result, found: false, BackendStatuses.Error);
        }

        var version = await ReadVersionAsync(profile, address, null, _o.ProbeTimeout, ct).ConfigureAwait(false);
        int? count = null;
        try
        {
            using var request = BackendHttp.Request(HttpMethod.Get, address.Resolve(profile.ModelsPath), key: null);
            var models = await BackendHttp.SendAsync(Http, request, _o.MaxListBytes, _o.ProbeTimeout, ct).ConfigureAwait(false);
            if (models.Status == 200)
            {
                count = ParseModelIds(models.Body).Count;
            }
        }
        catch (Exception ex) when (ex is BackendCallException or JsonException)
        {
            // The fingerprint matched; the count is only a hint.
        }

        return new BackendProbeResult
        {
            ProfileId = result.ProfileId, Name = result.Name, Address = result.Address, AlreadyAdded = result.AlreadyAdded,
            Found = true, Status = BackendStatuses.Running, Version = version, ModelCount = count,
        };
    }

    private static BackendProbeResult Copy(BackendProbeResult r, bool found, string status) => new()
    {
        ProfileId = r.ProfileId, Name = r.Name, Address = r.Address, AlreadyAdded = r.AlreadyAdded, Found = found, Status = status,
    };

    private static bool Matches(BackendFingerprint fp, byte[] body)
    {
        if (fp.MatchText is { } text)
        {
            return Encoding.UTF8.GetString(body).Contains(text, StringComparison.Ordinal);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(fp.JsonKey!, out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Saves a backend the user confirmed, then asks it for its models once.</summary>
    public async Task<BackendListing> AddAsync(BackendAddCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var profile = BuiltInProfiles.Find(command.ProfileId)
            ?? throw new ApiException(ErrorCodes.InvalidRequest, "Unknown app type.", "profile_id");
        var typed = command.Address;
        if (string.IsNullOrWhiteSpace(typed))
        {
            if (profile.ProbePorts.Count == 0)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "Enter the app's address, for example http://127.0.0.1:8080.", "address");
            }

            typed = new BackendAddress(profile.ProbeHost, profile.ProbePorts[0]).Origin;
        }

        var address = LoopbackGuard.Parse(typed, out var error)
            ?? throw new ApiException(ErrorCodes.InvalidRequest, error ?? "The address is not valid.", "address");
        try
        {
            await LoopbackGuard.ResolveLoopbackAsync(_o.Resolver, address.Host, ct).ConfigureAwait(false);
        }
        catch (LoopbackRefusedException)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Only apps on this PC (127.0.0.1 or ::1) can be added.", "address");
        }

        var name = BackendText.Clean(string.IsNullOrWhiteSpace(command.Name) ? profile.Name : command.Name, BackendProfileValidator.MaxNameLength);
        if (name.Length == 0)
        {
            name = profile.Name;
        }

        var key = string.IsNullOrEmpty(command.Key) ? null : _store.ProtectKey(command.Key);
        string id = "";
        _store.Update(data =>
        {
            if (data.Backends.Any(b => string.Equals(b.Address, address.Origin, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "An app with this address is already added.", "address");
            }

            var stem = profile.Id == BuiltInProfiles.GenericId ? BackendIds.FromName(name) : profile.Id;
            id = stem;
            for (var n = 2; data.Backends.Any(b => b.Id == id); n++)
            {
                id = stem + "-" + n.ToString(CultureInfo.InvariantCulture);
            }

            data.Backends.Add(new StoredBackend
            {
                Id = id, Name = name, ProfileId = profile.Id, Address = address.Origin, Enabled = true, KeyProtected = key,
                AddedAt = _o.Time.GetUtcNow(),
            });
        });
        _live.TryRemove(id, out _);
        _o.Log?.Invoke($"external backend {id}: added");
        await RefreshOneAsync(id, onlyIfStale: false, ct).ConfigureAwait(false);
        RaiseIfChanged();
        return GetListing();
    }

    /// <summary>Forgets a backend and its key (the record is removed from backends.json; nothing else is touched).</summary>
    public BackendListing Remove(string? id)
    {
        _store.Update(data =>
        {
            if (data.Backends.RemoveAll(b => b.Id == id) == 0)
            {
                throw new ApiException(ErrorCodes.NotFound, "Unknown app.");
            }
        });
        _live.TryRemove(id!, out _);
        _o.Log?.Invoke($"external backend {id}: removed");
        RaiseIfChanged();
        return GetListing();
    }

    /// <summary>One backend on or off, or the main switch when <see cref="BackendEnableCommand.Id"/> is null.</summary>
    public async Task<BackendListing> SetEnabledAsync(BackendEnableCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        _store.Update(data =>
        {
            if (string.IsNullOrEmpty(command.Id))
            {
                data.Enabled = command.Enabled;
                return;
            }

            var b = data.Backends.FirstOrDefault(x => x.Id == command.Id) ?? throw new ApiException(ErrorCodes.NotFound, "Unknown app.");
            b.Enabled = command.Enabled;
        });

        if (command.Enabled)
        {
            await RefreshAsync(command.Id, ct).ConfigureAwait(false);
        }

        RaiseIfChanged();
        return GetListing();
    }

    /// <summary>Asks one backend, or every enabled one, for its models now.</summary>
    public async Task<BackendListing> RefreshAsync(string? id, CancellationToken ct)
    {
        var data = _store.Snapshot();
        var targets = string.IsNullOrEmpty(id)
            ? data.Backends.Where(b => b.Enabled).Select(b => b.Id).ToList()
            : data.Backends.Any(b => b.Id == id) ? [id] : throw new ApiException(ErrorCodes.NotFound, "Unknown app.");
        await Task.WhenAll(targets.Select(t => RefreshOneAsync(t, onlyIfStale: false, ct))).ConfigureAwait(false);
        return GetListing();
    }

    /// <summary>Saves (or, with an empty key, removes) a backend's API key, then checks the backend again.</summary>
    public async Task<BackendListing> SetKeyAsync(BackendKeyCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var key = string.IsNullOrEmpty(command.Key) ? null : _store.ProtectKey(command.Key);
        _store.Update(data =>
        {
            var b = data.Backends.FirstOrDefault(x => x.Id == command.Id) ?? throw new ApiException(ErrorCodes.NotFound, "Unknown app.");
            b.KeyProtected = key;
        });
        _o.Log?.Invoke($"external backend {command.Id}: key {(key is null ? "removed" : "saved")}");
        await RefreshOneAsync(command.Id, onlyIfStale: false, ct).ConfigureAwait(false);
        return GetListing();
    }

    /// <summary>Hides or shows a model, or ticks capabilities its app does not report.</summary>
    public BackendListing SetModelFlags(BackendModelFlagsCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!ExternalModelIds.IsUsableRawId(command.Model))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Unknown model.", "model");
        }

        _store.Update(data =>
        {
            var b = data.Backends.FirstOrDefault(x => x.Id == command.Id) ?? throw new ApiException(ErrorCodes.NotFound, "Unknown app.");
            var m = b.Models.FirstOrDefault(x => x.Id == command.Model);
            if (m is null)
            {
                if (b.Models.Count >= BackendStore.MaxModelSettings)
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "Too many model settings for this app.");
                }

                m = new StoredBackendModel { Id = command.Model };
                b.Models.Add(m);
            }

            if (command.Hidden is { } hidden) m.Hidden = hidden;
            if (command.Tools is { } tools) m.Tools = tools;
            if (command.JsonSchema is { } schema) m.JsonSchema = schema;
            if (command.Vision is { } vision) m.Vision = vision;
            if (command.Reasoning is { } reasoning) m.Reasoning = reasoning;
            if (command.Embeddings is { } embeddings) m.Embeddings = embeddings;
            if (m.IsDefault)
            {
                b.Models.Remove(m);
            }
        });
        RaiseIfChanged();
        return GetListing();
    }

    // ---- refresh -------------------------------------------------------------------------------------------------

    private BackendLive Live(string id) => _live.GetOrAdd(id, static _ => BackendLive.Initial);

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);

    private async Task RefreshOneAsync(string id, bool onlyIfStale, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(id, static _ => new SemaphoreSlim(1, 1));
        var before = Live(id).CheckedAt;
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Someone else refreshed while this call waited: their answer is fresh enough.
            if (Live(id).CheckedAt != before)
            {
                return;
            }

            var stored = _store.Snapshot().Backends.FirstOrDefault(b => b.Id == id);
            if (stored is null || BuiltInProfiles.Find(stored.ProfileId) is not { } profile ||
                LoopbackGuard.Parse(stored.Address, out _) is not { } address)
            {
                return;
            }

            var key = _store.KeyFor(id);
            var prev = Live(id);
            var next = await QueryAsync(id, profile, address, key, ct).ConfigureAwait(false);
            if (next.Status != BackendStatuses.Running && address.IsRemote && prev.Models.Count > 0)
            {
                next = next with { Models = prev.Models };
            }

            if (_store.Snapshot().Backends.Any(b => b.Id == id))
            {
                _live[id] = next;
            }

            _o.Log?.Invoke($"external backend {id}: {next.Status}, {next.Models.Count.ToString(CultureInfo.InvariantCulture)} models");
        }
        finally
        {
            gate.Release();
        }

        RaiseIfChanged();
    }

    private async Task<BackendLive> QueryAsync(string id, BackendProfile profile, BackendAddress address, string? key, CancellationToken ct)
    {
        var now = _o.Time.GetUtcNow();
        List<string> ids;
        try
        {
            using var request = BackendHttp.Request(HttpMethod.Get, address.Resolve(profile.ModelsPath), key);
            var reply = await BackendHttp.SendAsync(Http, request, _o.MaxListBytes, _o.ListTimeout, ct).ConfigureAwait(false);
            if (reply.Status != 200)
            {
                throw BackendHttp.StatusFailure(reply.Status);
            }

            ids = ParseModelIds(reply.Body);
        }
        catch (BackendCallException ex)
        {
            return new BackendLive(ex.Status, now, null, []);
        }
        catch (JsonException)
        {
            return new BackendLive(BackendStatuses.Error, now, null, []);
        }

        var details = await ReadDetailsAsync(profile, address, key, ids, ct).ConfigureAwait(false);
        var version = await ReadVersionAsync(profile, address, key, _o.ProbeTimeout, ct).ConfigureAwait(false);
        var models = ids.Select(raw => details.TryGetValue(raw, out var d)
                ? new ExternalModel(id, raw, d.Kind, d.Loaded, d.Context, d.Features)
                : new ExternalModel(id, raw, null, null, null, DefaultFeatures(profile)))
            .ToList();
        return new BackendLive(BackendStatuses.Running, now, version, models);
    }

    private static ReportedFeatures DefaultFeatures(BackendProfile profile) =>
        profile.EmbeddingSupport ? ReportedFeatures.AllUnknown : ReportedFeatures.AllUnknown with { Embeddings = FeatureSupport.No };

    /// <summary>The usable ids of an OpenAI <c>/v1/models</c> answer, in order, without duplicates, capped.</summary>
    private List<string> ParseModelIds(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("No data array.");
        }

        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var idElement) &&
                idElement.ValueKind == JsonValueKind.String && idElement.GetString() is { } raw &&
                ExternalModelIds.IsUsableRawId(raw) && seen.Add(raw))
            {
                ids.Add(raw);
                if (ids.Count >= _o.MaxModels)
                {
                    break;
                }
            }
        }

        return ids;
    }

    private async Task<string?> ReadVersionAsync(BackendProfile profile, BackendAddress address, string? key, TimeSpan timeout,
        CancellationToken ct)
    {
        if (profile.Version is not { } v)
        {
            return null;
        }

        try
        {
            using var request = BackendHttp.Request(HttpMethod.Get, address.Resolve(v.Path), key);
            var reply = await BackendHttp.SendAsync(Http, request, _o.MaxProbeBytes, timeout, ct).ConfigureAwait(false);
            if (reply.Status != 200)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(reply.Body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(v.JsonKey, out var value) &&
                value.ValueKind == JsonValueKind.String
                ? BackendText.Clean(value.GetString(), 40)
                : null;
        }
        catch (Exception ex) when (ex is BackendCallException or JsonException)
        {
            return null;
        }
    }

    private sealed record ModelDetail(string? Kind, bool? Loaded, int? Context, ReportedFeatures Features);

    private async Task<Dictionary<string, ModelDetail>> ReadDetailsAsync(BackendProfile profile, BackendAddress address, string? key,
        List<string> ids, CancellationToken ct)
    {
        var details = new Dictionary<string, ModelDetail>(StringComparer.Ordinal);
        switch (profile.DetailKind)
        {
            case BackendDetailKind.LmStudioV0:
                try
                {
                    using var request = BackendHttp.Request(HttpMethod.Get, address.Resolve(profile.DetailPath!), key);
                    var reply = await BackendHttp.SendAsync(Http, request, _o.MaxListBytes, _o.ListTimeout, ct).ConfigureAwait(false);
                    if (reply.Status == 200)
                    {
                        ParseLmStudio(reply.Body, ids, details);
                    }
                }
                catch (Exception ex) when (ex is BackendCallException or JsonException)
                {
                    // Detail is optional: the models stay with unknown capabilities.
                }

                break;

            case BackendDetailKind.OllamaShow:
                using (var limit = new SemaphoreSlim(4, 4))
                {
                    var found = await Task.WhenAll(ids.Take(_o.MaxDetailCalls).Select(async raw =>
                    {
                        await limit.WaitAsync(ct).ConfigureAwait(false);
                        try
                        {
                            return (raw, Detail: await ReadOllamaShowAsync(profile, address, key, raw, ct).ConfigureAwait(false));
                        }
                        finally
                        {
                            limit.Release();
                        }
                    })).ConfigureAwait(false);
                    foreach (var (raw, detail) in found)
                    {
                        if (detail is not null)
                        {
                            details[raw] = detail;
                        }
                    }
                }

                break;
        }

        return details;
    }

    private async Task<ModelDetail?> ReadOllamaShowAsync(BackendProfile profile, BackendAddress address, string? key, string raw,
        CancellationToken ct)
    {
        try
        {
            var body = ModelBody(raw);
            using var request = BackendHttp.Request(HttpMethod.Post, address.Resolve(profile.DetailPath!), key, body);
            var reply = await BackendHttp.SendAsync(Http, request, _o.MaxListBytes, _o.DetailTimeout, ct).ConfigureAwait(false);
            if (reply.Status != 200)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(reply.Body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("capabilities", out var caps) ||
                caps.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var set = caps.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.String).Select(c => c.GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            int? context = null;
            if (root.TryGetProperty("model_info", out var info) && info.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in info.EnumerateObject())
                {
                    if (p.Name.EndsWith(".context_length", StringComparison.Ordinal) && p.Value.ValueKind == JsonValueKind.Number &&
                        p.Value.TryGetInt32(out var n) && n > 0)
                    {
                        context = n;
                        break;
                    }
                }
            }

            static string Has(HashSet<string> s, string name) => s.Contains(name) ? FeatureSupport.Yes : FeatureSupport.No;
            var embedding = set.Contains("embedding") && !set.Contains("completion");
            return new ModelDetail(embedding ? ModelKinds.Embedding : ModelKinds.Chat, null, context, new ReportedFeatures(
                Tools: Has(set, "tools"), JsonSchema: FeatureSupport.Unknown, Vision: Has(set, "vision"),
                Reasoning: Has(set, "thinking"), Embeddings: Has(set, "embedding")));
        }
        catch (Exception ex) when (ex is BackendCallException or JsonException)
        {
            return null;
        }
    }

    private static byte[] ModelBody(string raw)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", raw);
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void ParseLmStudio(byte[] body, List<string> ids, Dictionary<string, ModelDetail> details)
    {
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var idElement) ||
                idElement.ValueKind != JsonValueKind.String || idElement.GetString() is not { } raw || !wanted.Contains(raw))
            {
                continue;
            }

            var type = item.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            bool? loaded = item.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String
                ? string.Equals(s.GetString(), "loaded", StringComparison.Ordinal)
                : null;
            int? context = item.TryGetProperty("max_context_length", out var c) && c.ValueKind == JsonValueKind.Number &&
                c.TryGetInt32(out var n) && n > 0 ? n : null;
            var tools = FeatureSupport.Unknown;
            if (item.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Array)
            {
                tools = caps.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == "tool_use")
                    ? FeatureSupport.Yes : FeatureSupport.No;
            }

            var (kind, vision, embeddings) = type switch
            {
                "vlm" => (ModelKinds.Chat, FeatureSupport.Yes, FeatureSupport.No),
                "llm" => (ModelKinds.Chat, FeatureSupport.No, FeatureSupport.No),
                "embeddings" => (ModelKinds.Embedding, FeatureSupport.No, FeatureSupport.Yes),
                _ => ((string?)null, FeatureSupport.Unknown, FeatureSupport.Unknown),
            };
            details[raw] = new ModelDetail(kind, loaded, context, new ReportedFeatures(
                Tools: tools, JsonSchema: FeatureSupport.Unknown, Vision: vision, Reasoning: FeatureSupport.Unknown, Embeddings: embeddings));
        }
    }

    /// <summary>Raises <see cref="Changed"/> when what apps may see differs from the last time it was raised.</summary>
    private void RaiseIfChanged()
    {
        var sb = new StringBuilder();
        var data = _store.Snapshot();
        sb.Append(data.Enabled ? '1' : '0');
        foreach (var m in ListForApps())
        {
            sb.Append('|').Append(m.Id).Append(';').Append(m.Kind).Append(';').Append(m.Features.Tools).Append(m.Features.Vision)
                .Append(m.Features.JsonSchema).Append(m.Features.Reasoning).Append(m.Features.Embeddings);
        }

        var signature = sb.ToString();
        if (Interlocked.Exchange(ref _signature, signature) != signature)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>What one backend answered last. Replaced as a whole, never changed in place.</summary>
    private sealed record BackendLive(string Status, DateTimeOffset? CheckedAt, string? Version, IReadOnlyList<ExternalModel> Models)
    {
        public static BackendLive Initial { get; } = new(BackendStatuses.Unknown, null, null, []);
    }
}
