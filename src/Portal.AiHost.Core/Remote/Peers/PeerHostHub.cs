using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Remote.Client;

namespace Portal.AiHost.Core.Remote.Peers;

public sealed class PeerHostHubOptions
{
    public IRemoteConnector? Connector { get; init; }

    /// <summary>Tests only: allow 127.0.0.1 / ::1 as a paired peer host address.</summary>
    public bool AllowLoopback { get; init; }

    /// <summary>Background health check interval (default 30s; TimeSpan.Zero disables the timer).</summary>
    public TimeSpan HealthCheckInterval { get; init; } = TimeSpan.FromSeconds(30);

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Reads the shared "Fall back to this PC" flag (from ExternalBackendHub when wired).</summary>
    public Func<bool>? FallbackToLocal { get; init; }

    /// <summary>Automatically starts the access-token request after pairing (default true).</summary>
    public bool AutoRequestToken { get; init; } = true;

    public int RetryAfterMs { get; init; } = 5000;

    public string DeviceName { get; init; } = "Portal AI Host";

    public string AppId { get; init; } = "com.mindthaapp.portalaihost.peer";

    public string AppName { get; init; } = "Portal AI Host (peer backend)";

    public Action<string>? Log { get; init; }
}

internal sealed record PeerLive(
    string Status,
    int? RttMs,
    DateTimeOffset? CheckedAt,
    string? Problem,
    HostCapabilities? Capabilities,
    List<BackendModelSummary> Models)
{
    public static PeerLive Initial { get; } = new(BackendStatuses.Unknown, null, null, null, null, []);
}

/// <summary>
/// Manages paired Portal AI Host peers on the LAN. Every peer MUST be cryptographically paired through
/// <see cref="DevicePairingClient"/> (certificate fingerprint pin + P-256 ECDSA key + device id) and verified by
/// <see cref="VerifyPairedPeer"/> before any job is ever dispatched.
/// </summary>
public sealed class PeerHostHub : IDisposable
{
    private readonly PeerHostStore _store;
    private readonly PeerHostHubOptions _o;
    private readonly IRemoteConnector _connector;
    private readonly ConcurrentDictionary<string, RemoteHostLink> _links = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PeerLive> _live = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _healthCts = new();
    private readonly PeriodicTimer? _healthTimer;
    private readonly Task? _healthLoop;
    private int _disposed;
    private string _signature = "";

    public PeerHostHub(PeerHostStore store, PeerHostHubOptions? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _o = options ?? new PeerHostHubOptions();
        _connector = _o.Connector ?? new LanConnector(LanConnector.LinkConnectTimeout);

        foreach (var peer in _store.Snapshot().Peers)
        {
            TryAttachLink(peer);
        }

        if (_o.HealthCheckInterval > TimeSpan.Zero)
        {
            _healthTimer = new PeriodicTimer(_o.HealthCheckInterval, _o.Time);
            _healthLoop = Task.Run(() => HealthLoopAsync(_healthTimer, _healthCts.Token));
        }
    }

    public event EventHandler? Changed;

    public bool FallbackToLocal => _o.FallbackToLocal?.Invoke() ?? _store.Snapshot().FallbackToLocal;

    public int RetryAfterMs => _o.RetryAfterMs;

    public void SetFallbackToLocal(bool enabled)
    {
        _store.Update(d => d.FallbackToLocal = enabled);
        RaiseIfChanged();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _healthCts.Cancel();
        _healthTimer?.Dispose();
        _healthCts.Dispose();
        foreach (var kv in _links)
        {
            kv.Value.StateChanged -= OnLinkStateChanged;
            kv.Value.Dispose();
        }

        _links.Clear();
        foreach (var kv in _gates)
        {
            kv.Value.Dispose();
        }

        _gates.Clear();
    }

    // ---- Security / Trust Verification ------------------------------------------------------------------------

    /// <summary>
    /// Verifies that <paramref name="peerId"/> is a genuinely paired, trusted peer host with valid pinned credentials
    /// on disk and an active <see cref="RemoteHostLink"/>. Rejects unpaired, removed, revoked, or tampered targets cleanly
    /// with <see cref="ErrorCodes.AccessDenied"/> (HTTP 403) before any network byte is ever sent.
    /// </summary>
    public RemoteHostLink VerifyPairedPeer(string? peerId)
    {
        if (!TryVerifyPairedPeer(peerId, out var link, out _, out var reason))
        {
            throw new ApiException(ErrorCodes.AccessDenied, reason ?? "This peer host is not paired. Pair with it first.");
        }

        return link!;
    }

    internal bool TryVerifyPairedPeer(string? peerId, out RemoteHostLink? link, out StoredPeerHost? stored, out string? error)
    {
        link = null;
        stored = null;
        error = null;

        if (string.IsNullOrWhiteSpace(peerId))
        {
            error = "Peer host id is required.";
            return false;
        }

        stored = _store.Snapshot().Peers.FirstOrDefault(p => string.Equals(p.Id, peerId, StringComparison.Ordinal));
        if (stored is null)
        {
            error = "This host is not paired. Only paired Portal AI Hosts can be used as peer backends.";
            return false;
        }

        if (!_store.ValidatePairedFiles(stored.Id, _o.AllowLoopback, out var remote) || remote is null)
        {
            error = "Pairing credentials for this peer host are missing or invalid.";
            return false;
        }

        if (!string.Equals(remote.DeviceId, stored.DeviceId, StringComparison.Ordinal) ||
            !string.Equals(remote.Fingerprint, stored.Fingerprint, StringComparison.Ordinal))
        {
            error = "Pairing trust check failed for this peer host.";
            return false;
        }

        if (!_links.TryGetValue(stored.Id, out var existing) || existing.Remote is null)
        {
            error = "No paired link is established for this peer host.";
            return false;
        }

        if (!string.Equals(existing.Remote.DeviceId, remote.DeviceId, StringComparison.Ordinal) ||
            !string.Equals(existing.Remote.Fingerprint, remote.Fingerprint, StringComparison.Ordinal))
        {
            error = "Paired link fingerprint mismatch.";
            return false;
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            error = "Peer host hub has stopped.";
            return false;
        }

        var state = existing.Status.State;
        if (state is RemoteLinkState.NotPaired or RemoteLinkState.Revoked or RemoteLinkState.FingerprintChanged)
        {
            error = state switch
            {
                RemoteLinkState.Revoked => "This PC was removed from the peer host's paired devices.",
                RemoteLinkState.FingerprintChanged => "The peer host's security certificate changed.",
                _ => "This peer host is not paired.",
            };
            return false;
        }

        link = existing;
        return true;
    }

    /// <summary>True when <paramref name="model"/> names a model prefixed with a known peer host id.</summary>
    public bool OwnsModel(string? model)
    {
        if (!ExternalModelIds.TrySplit(model, out var peerId, out _))
        {
            return false;
        }

        return _store.Snapshot().Peers.Any(p => p.Id == peerId);
    }

    /// <summary>Returns the enabled peer host for a job, or null if none is enabled. Throws 403 if an explicit unpaired peer was named.</summary>
    public (string PeerId, string? StrippedModel, StoredPeerHost Stored)? ResolveTarget(string? explicitPeerHeader, string? explicitModel)
    {
        if (!string.IsNullOrWhiteSpace(explicitPeerHeader))
        {
            var requestedId = explicitPeerHeader.Trim();
            _ = VerifyPairedPeer(requestedId);
            var storedExplicit = _store.Snapshot().Peers.First(p => p.Id == requestedId);
            if (!storedExplicit.Enabled)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, $"{storedExplicit.Name} is turned off.");
            }

            var stripped = ExternalModelIds.TrySplit(explicitModel, out var prefix, out var raw) && prefix == requestedId
                ? raw
                : explicitModel;
            return (requestedId, stripped, storedExplicit);
        }

        if (ExternalModelIds.TrySplit(explicitModel, out var modelPrefix, out var rawModel))
        {
            if (_store.Snapshot().Peers.FirstOrDefault(p => p.Id == modelPrefix) is { } named)
            {
                _ = VerifyPairedPeer(named.Id);
                if (!named.Enabled)
                {
                    throw new ApiException(ErrorCodes.NotFound, $"{named.Name} is turned off.");
                }

                return (named.Id, rawModel, named);
            }

            // Explicit "peer:<id>/..." or "peer/<model>" targeting an unpaired peer must be rejected cleanly.
            if (modelPrefix.StartsWith("peer:", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(modelPrefix, "peer", StringComparison.OrdinalIgnoreCase))
            {
                throw new ApiException(ErrorCodes.AccessDenied, "This host is not paired. Only paired Portal AI Hosts can be used as peer backends.");
            }
        }

        var enabled = _store.Snapshot().Peers.Where(p => p.Enabled).ToList();
        if (enabled.Count == 0)
        {
            return null;
        }

        if (enabled.Count > 1)
        {
            var names = string.Join(", ", enabled.Select(p => p.Name));
            throw new ApiException(ErrorCodes.InvalidRequest,
                $"Multiple peer hosts are enabled ({names}). Specify {HeaderNames.PeerHost} or prefix the model with the peer id.");
        }

        var active = enabled[0];
        _ = VerifyPairedPeer(active.Id);
        return (active.Id, explicitModel, active);
    }

    public bool IsKnownOffline(string peerId)
    {
        if (_links.TryGetValue(peerId, out var link) && link.Status.State == RemoteLinkState.Unreachable)
        {
            return true;
        }

        return Live(peerId).Status is BackendStatuses.NotRunning or BackendStatuses.Error;
    }

    public void MarkOffline(string peerId, string? problem = null)
    {
        var prev = Live(peerId);
        _live[peerId] = prev with
        {
            Status = BackendStatuses.NotRunning,
            CheckedAt = _o.Time.GetUtcNow(),
            Problem = problem ?? RemoteLinkReasons.Offline,
        };
        RaiseIfChanged();
    }

    // ---- Pairing & Lifecycle ----------------------------------------------------------------------------------

    public async Task<PeerHostListing> PairAsync(PeerPairCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!_store.CanStoreSecrets)
        {
            throw new ApiException(ErrorCodes.FeatureDisabled, "Pairing keys cannot be stored on this PC.");
        }

        var deviceName = string.IsNullOrWhiteSpace(command.DeviceName) ? _o.DeviceName : command.DeviceName.Trim();
        PairingTarget target;
        if (!string.IsNullOrWhiteSpace(command.Link))
        {
            if (!PairingLink.TryParse(command.Link.Trim(), out var parsed) || parsed is null)
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "The pairing link is not valid.");
            }

            target = PairingTarget.FromLink(parsed, deviceName);
        }
        else
        {
            target = PairingTarget.FromTypedCode(command.Address ?? "", command.Port, command.Code ?? "", deviceName);
        }

        var stemSeed = !string.IsNullOrWhiteSpace(command.Name)
            ? command.Name
            : !string.IsNullOrWhiteSpace(target.HostNameHint) ? target.HostNameHint : target.Address;
        var stem = BackendIds.FromName(stemSeed);
        var existing = _store.Snapshot().Peers;
        var peerId = stem;
        for (var n = 2; existing.Any(p => p.Id == peerId); n++)
        {
            peerId = stem + "-" + n.ToString(CultureInfo.InvariantCulture);
        }

        var clientStore = _store.ClientStoreFor(peerId)
            ?? throw new ApiException(ErrorCodes.InvalidRequest, "Could not create peer storage.");
        var pairingClient = new DevicePairingClient(_connector, clientStore, _o.Time) { AllowLoopback = _o.AllowLoopback };
        var outcome = await pairingClient.PairAsync(target, ct).ConfigureAwait(false);
        if (!outcome.Succeeded || outcome.Remote is null)
        {
            _store.DeletePeerFiles(peerId);
            throw new ApiException(ErrorCodes.PairingFailed, outcome.Message);
        }

        var remote = outcome.Remote;
        var name = BackendText.Clean(string.IsNullOrWhiteSpace(command.Name) ? remote.PcName : command.Name, BackendProfileValidator.MaxNameLength);
        if (name.Length == 0)
        {
            name = remote.PcName;
        }

        var stored = new StoredPeerHost
        {
            Id = peerId,
            Name = name,
            Address = remote.Address,
            Port = remote.Port,
            Fingerprint = remote.Fingerprint,
            DeviceId = remote.DeviceId,
            Enabled = true,
            AddedAt = _o.Time.GetUtcNow(),
        };
        try
        {
            _store.Update(d => d.Peers.Add(stored));
        }
        catch
        {
            _store.DeletePeerFiles(peerId);
            throw;
        }

        var link = TryAttachLink(stored);
        _o.Log?.Invoke($"peer host {peerId}: paired");
        await RefreshOneAsync(peerId, ct).ConfigureAwait(false);
        if (link is not null && _o.AutoRequestToken && !link.Status.HasToken)
        {
            _ = link.RequestTokenAsync(_healthCts.Token);
        }

        RaiseIfChanged();
        return GetListing();
    }

    /// <summary>Explicitly requests an API access token from an already-paired peer host (waits for peer approval).</summary>
    public Task<TokenOutcome> RequestTokenAsync(string peerId, CancellationToken ct = default)
    {
        var link = VerifyPairedPeer(peerId);
        return link.RequestTokenAsync(ct);
    }

    public PeerHostListing Remove(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ApiException(ErrorCodes.NotFound, "Unknown peer host.");
        }

        _store.Update(d =>
        {
            if (d.Peers.RemoveAll(p => p.Id == id) == 0)
            {
                throw new ApiException(ErrorCodes.NotFound, "Unknown peer host.");
            }
        });

        if (_links.TryRemove(id, out var link))
        {
            link.StateChanged -= OnLinkStateChanged;
            link.Dispose();
        }

        _live.TryRemove(id, out _);
        _store.DeletePeerFiles(id);
        _o.Log?.Invoke($"peer host {id}: removed");
        RaiseIfChanged();
        return GetListing();
    }

    public async Task<PeerHostListing> SetEnabledAsync(string id, bool enabled, CancellationToken ct = default)
    {
        _store.Update(d =>
        {
            var peer = d.Peers.FirstOrDefault(p => p.Id == id) ?? throw new ApiException(ErrorCodes.NotFound, "Unknown peer host.");
            peer.Enabled = enabled;
        });

        if (enabled)
        {
            await RefreshOneAsync(id, ct).ConfigureAwait(false);
        }

        RaiseIfChanged();
        return GetListing();
    }

    public async Task<PeerHostListing> TestAsync(string id, CancellationToken ct = default)
    {
        if (!_store.Snapshot().Peers.Any(p => p.Id == id))
        {
            throw new ApiException(ErrorCodes.NotFound, "Unknown peer host.");
        }

        await RefreshOneAsync(id, ct).ConfigureAwait(false);
        return GetListing();
    }

    public async Task RunHealthCheckAsync(CancellationToken ct = default)
    {
        var peers = _store.Snapshot().Peers.Where(p => p.Enabled).ToList();
        if (peers.Count == 0)
        {
            return;
        }

        await Task.WhenAll(peers.Select(p => RefreshOneAsync(p.Id, ct))).ConfigureAwait(false);
    }

    public async Task RefreshOneAsync(string peerId, CancellationToken ct = default)
    {
        var gate = _gates.GetOrAdd(peerId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!TryVerifyPairedPeer(peerId, out var link, out _, out var err) || link is null)
            {
                var prevErr = Live(peerId);
                _live[peerId] = prevErr with
                {
                    Status = BackendStatuses.Error,
                    CheckedAt = _o.Time.GetUtcNow(),
                    Problem = err,
                };
                return;
            }

            var prev = Live(peerId);
            var ok = await link.ReconnectAsync(ct).ConfigureAwait(false);
            if (!ok)
            {
                var state = link.Status.State;
                var status = state is RemoteLinkState.Revoked or RemoteLinkState.FingerprintChanged
                    ? BackendStatuses.Error
                    : BackendStatuses.NotRunning;
                _live[peerId] = prev with
                {
                    Status = status,
                    RttMs = null,
                    CheckedAt = _o.Time.GetUtcNow(),
                    Problem = link.Status.Reason ?? RemoteLinkReasons.Offline,
                };
                return;
            }

            if (!link.Status.HasToken)
            {
                _live[peerId] = prev with
                {
                    Status = BackendStatuses.NeedsKey,
                    RttMs = link.Status.RttMs,
                    CheckedAt = _o.Time.GetUtcNow(),
                    Problem = "needs_approval",
                };
                return;
            }

            HostCapabilities? caps = prev.Capabilities;
            List<BackendModelSummary> models = prev.Models;
            try
            {
                var capsReply = await link.SendAsync(new RemoteRequest("GET", Routes.Capabilities, []), ct).ConfigureAwait(false);
                if (capsReply.Status == 200)
                {
                    caps = JsonSerializer.Deserialize(capsReply.Body, AiHostJsonContext.Default.HostCapabilities);
                }

                var modelsReply = await link.SendAsync(new RemoteRequest("GET", Routes.Models, []), ct).ConfigureAwait(false);
                if (modelsReply.Status == 200)
                {
                    var parsed = JsonSerializer.Deserialize(modelsReply.Body, AiHostJsonContext.Default.ModelList);
                    if (parsed is not null)
                    {
                        models = parsed.Data.Select(m => new BackendModelSummary
                        {
                            Id = peerId + "/" + m.Id,
                            RawId = m.Id,
                            DisplayId = m.Id,
                            Kind = m.Kind,
                            Loaded = m.Loaded == true,
                            ContextTokens = m.ContextTokens,
                            Features = new ExternalModelFeatures
                            {
                                Streaming = true,
                                Embeddings = m.Kind == ModelKinds.Embedding ? FeatureSupport.Yes : FeatureSupport.No,
                            },
                        }).ToList();
                    }
                }
            }
            catch (RemoteUnreachableException ex)
            {
                _live[peerId] = prev with
                {
                    Status = BackendStatuses.NotRunning,
                    RttMs = null,
                    CheckedAt = _o.Time.GetUtcNow(),
                    Problem = ex.Reason,
                };
                return;
            }
            catch (JsonException)
            {
            }

            _live[peerId] = new PeerLive(BackendStatuses.Running, link.Status.RttMs, _o.Time.GetUtcNow(), null, caps, models);
        }
        finally
        {
            gate.Release();
            RaiseIfChanged();
        }
    }

    // ---- Listing & Capabilities -------------------------------------------------------------------------------

    public PeerHostListing GetListing()
    {
        var data = _store.Snapshot();
        var listing = new PeerHostListing { FallbackToLocal = FallbackToLocal };
        foreach (var p in data.Peers)
        {
            var live = Live(p.Id);
            var hasLink = _links.TryGetValue(p.Id, out var link);
            var paired = _store.ValidatePairedFiles(p.Id, _o.AllowLoopback, out _);
            var caps = live.Capabilities;
            var status = !p.Enabled ? BackendStatuses.Disabled
                : !paired ? BackendStatuses.Error
                : live.Status;
            listing.Peers.Add(new PeerHostSummary
            {
                Id = p.Id,
                Name = p.Name,
                Address = p.Address,
                Port = p.Port,
                DeviceId = p.DeviceId,
                Enabled = p.Enabled,
                Paired = paired,
                HasToken = hasLink && link!.Status.HasToken,
                Status = status,
                RttMs = live.RttMs,
                CheckedAt = live.CheckedAt,
                Problem = live.Problem,
                SupportsChat = caps?.Chat.Available == true,
                SupportsImage = caps?.Generation?.Image == true,
                SupportsVideo = caps?.Generation?.Video == true,
                SupportsSpeech = caps?.Voice?.Speech == true,
                Models = [.. live.Models],
            });
        }

        return listing;
    }

    /// <summary>Models of enabled, online, paired peer hosts (omitted when offline).</summary>
    public IEnumerable<ModelEntry> ModelEntries()
    {
        foreach (var p in _store.Snapshot().Peers.Where(p => p.Enabled))
        {
            if (!TryVerifyPairedPeer(p.Id, out var link, out _, out _) || link is null || !link.Status.HasToken)
            {
                continue;
            }

            var live = Live(p.Id);
            if (live.Status != BackendStatuses.Running)
            {
                continue;
            }

            foreach (var m in live.Models)
            {
                yield return new ModelEntry
                {
                    Id = m.Id,
                    OwnedBy = p.Id,
                    Kind = m.Kind,
                    Active = true,
                    Loaded = m.Loaded == true,
                    ContextTokens = m.ContextTokens,
                    Source = ModelSources.External,
                    Backend = p.Id,
                    ServesFrom = ServesFromValues.PairedPc,
                    FitsThisPc = FitLevels.Unknown,
                    FitsThisPcReason = FitReasons.ExternalApp,
                };
            }
        }
    }

    public IReadOnlyList<ExternalModelInfo> ListForApps()
    {
        var list = new List<ExternalModelInfo>();
        foreach (var p in _store.Snapshot().Peers.Where(p => p.Enabled))
        {
            if (!TryVerifyPairedPeer(p.Id, out var link, out _, out _) || link is null || !link.Status.HasToken)
            {
                continue;
            }

            var live = Live(p.Id);
            if (live.Status != BackendStatuses.Running)
            {
                continue;
            }

            foreach (var m in live.Models)
            {
                list.Add(new ExternalModelInfo
                {
                    Id = m.Id,
                    Backend = p.Id,
                    BackendName = p.Name,
                    Kind = m.Kind,
                    ContextTokens = m.ContextTokens,
                    Features = m.Features,
                    ServesFrom = ServesFromValues.PairedPc,
                });
            }
        }

        return list;
    }

    /// <summary>Returns the capabilities of the single enabled online paired peer host, or null if zero or multiple peers are enabled.</summary>
    public HostCapabilities? ActiveCapabilities()
    {
        var enabled = _store.Snapshot().Peers.Where(p => p.Enabled).ToList();
        if (enabled.Count != 1)
        {
            return null;
        }

        var p = enabled[0];
        if (TryVerifyPairedPeer(p.Id, out var link, out _, out _) && link is not null && link.Status.HasToken)
        {
            var live = Live(p.Id);
            if (live.Status == BackendStatuses.Running && live.Capabilities is { } caps)
            {
                return caps;
            }
        }

        return null;
    }

    // ---- Helpers ----------------------------------------------------------------------------------------------

    private RemoteHostLink? TryAttachLink(StoredPeerHost peer)
    {
        if (_store.ClientStoreFor(peer.Id) is not { } clientStore ||
            !_store.ValidatePairedFiles(peer.Id, _o.AllowLoopback, out _))
        {
            return null;
        }

        var link = new RemoteHostLink(clientStore, _connector, _o.Time, new RemoteHostLinkOptions
        {
            AppId = _o.AppId,
            AppName = _o.AppName,
            WatchNetwork = false,
        });
        link.StateChanged += OnLinkStateChanged;
        _links[peer.Id] = link;
        return link;
    }

    private void OnLinkStateChanged(object? sender, RemoteLinkStatus status)
    {
        if (sender is not RemoteHostLink link)
        {
            return;
        }

        var peerId = _links.FirstOrDefault(kv => ReferenceEquals(kv.Value, link)).Key;
        if (peerId is null)
        {
            return;
        }

        var prev = Live(peerId);
        var mapped = status.State switch
        {
            RemoteLinkState.Connected => status.HasToken ? BackendStatuses.Running : BackendStatuses.NeedsKey,
            RemoteLinkState.Revoked or RemoteLinkState.FingerprintChanged or RemoteLinkState.NotPaired => BackendStatuses.Error,
            RemoteLinkState.Unreachable => BackendStatuses.NotRunning,
            _ => prev.Status,
        };
        _live[peerId] = prev with
        {
            Status = mapped,
            RttMs = status.RttMs ?? prev.RttMs,
            Problem = status.Reason ?? (!status.HasToken && status.State == RemoteLinkState.Connected ? "needs_approval" : null),
        };
        RaiseIfChanged();
    }

    private PeerLive Live(string peerId) => _live.GetOrAdd(peerId, static _ => PeerLive.Initial);

    private async Task HealthLoopAsync(PeriodicTimer timer, CancellationToken ct)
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

    private void RaiseIfChanged()
    {
        var listing = GetListing();
        var sig = string.Join("|", listing.FallbackToLocal,
            string.Join(";", listing.Peers.Select(p => $"{p.Id}:{p.Enabled}:{p.Status}:{p.HasToken}:{p.Models.Count}")));
        if (sig != _signature)
        {
            _signature = sig;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
