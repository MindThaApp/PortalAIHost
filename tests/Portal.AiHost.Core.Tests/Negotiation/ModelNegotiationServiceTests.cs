using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Negotiation;
using Portal.AiHost.Core.Runtime;
using static Portal.AiHost.Core.Tests.Negotiation.NegotiationMatcherTests;

namespace Portal.AiHost.Core.Tests.Negotiation;

/// <summary>
/// The negotiation service over a fake host and a hand-moved clock (docs/specs/model-negotiation.md 2.3, 3, 4, 8):
/// response states, consent tokens, leases, the remote installed-only rule and licence states that are never auto-accepted.
/// </summary>
public sealed class ModelNegotiationServiceTests
{
    private const long GiB = 1L << 30;
    private static readonly NegotiationCaller App = new("com.example.writer", null);
    private static readonly NegotiationCaller OtherApp = new("com.example.other", null);
    private static readonly NegotiationCaller Phone = new("com.example.writer", "dev_phone");

    internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeHost : INegotiationHost
    {
        public List<NegotiationCandidate> Candidates { get; } = [];
        public NegotiationHostState HostState { get; set; } = new() { RemoteGranted = true, AppName = "Writer" };
        public long? FreeDisk { get; set; } = 2000 * GiB;
        public Func<string, string>? Load { get; set; }
        public List<string> Loads { get; } = [];
        public List<string> Downloads { get; } = [];
        public List<string> Pauses { get; } = [];
        public NegotiationDownloadStatus? Status { get; set; }

        public NegotiationHostState State(NegotiationCaller caller) => HostState;

        public Task<NegotiationInventory> InventoryAsync(NegotiationCaller caller, string kind, CancellationToken ct) =>
            Task.FromResult(new NegotiationInventory { Candidates = [.. Candidates], FreeDiskBytes = FreeDisk });

        public Task<string> LoadAsync(NegotiationCaller caller, string modelId, int rank, CancellationToken ct)
        {
            lock (Loads)
            {
                Loads.Add(modelId);
            }

            return Task.FromResult(Load?.Invoke(modelId) ?? ModelKinds.Chat);
        }

        public Task StartDownloadAsync(string modelId, CancellationToken ct)
        {
            Downloads.Add(modelId);
            Status = new NegotiationDownloadStatus(false, "downloading", 0, 10 * GiB);
            return Task.CompletedTask;
        }

        public Task<NegotiationDownloadStatus?> DownloadStatusAsync(string modelId, CancellationToken ct) => Task.FromResult(Status);

        public Task PauseDownloadAsync(string modelId, CancellationToken ct)
        {
            Pauses.Add(modelId);
            Status = new NegotiationDownloadStatus(false, "paused", 0, 10 * GiB);
            return Task.CompletedTask;
        }
    }

    private static (ModelNegotiationService Service, FakeHost Host, ManualTime Time) Make(Action<FakeHost>? setup = null)
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        var host = new FakeHost();
        setup?.Invoke(host);
        var service = new ModelNegotiationService(host, time, new ModelResidencyPool(time), new ModelNegotiationOptions { InitialWait = TimeSpan.FromSeconds(1) });
        return (service, host, time);
    }

    private static ModelNegotiateRequest Ask(string quality = NegotiationQualities.Balanced, int maxWait = 60, string? priority = null) =>
        new() { Task = "chat", Quality = quality, MaxWaitSec = maxWait, Priority = priority };

    private static async Task<ModelNegotiateResponse> WaitAsync(ModelNegotiationService s, NegotiationCaller caller, ModelNegotiateResponse r)
    {
        for (var i = 0; i < 100 && r.State is NegotiationStates.Loading; i++)
        {
            await Task.Delay(10);
            r = (await s.GetAsync(caller, r.NegotiationId, default)).Response;
        }

        return r;
    }

    [Fact]
    public async Task Installed_model_becomes_ready_with_a_lease()
    {
        var (s, host, _) = Make(h => h.Candidates.Add(C("mid", CandidateAvailability.Installed, 0.7, tps: 30)));
        var (status, r) = await s.NegotiateAsync(App, Ask(), null, default);
        r = await WaitAsync(s, App, r);
        Assert.Equal(NegotiationStates.Ready, r.State);
        Assert.Equal("mid", r.Model!.ModelId);
        Assert.NotNull(r.Lease);
        Assert.Equal(100, r.Lease!.HeartbeatIntervalSec);
        Assert.Null(r.Lease.AppId); // holder fields are for the PC owner only
        Assert.Equal(["mid"], host.Loads.Distinct());
        Assert.True(status is 200 or 202);
        Assert.Single(s.ListLeases(App).Leases);
        Assert.Empty(s.ListLeases(OtherApp).Leases);
    }

    [Fact]
    public async Task Download_needed_answers_with_an_offer_and_never_starts_one()
    {
        var (s, host, _) = Make(h =>
        {
            h.Candidates.Add(C("installed", CandidateAvailability.Installed, 0.5, tps: 30));
            h.Candidates.Add(C("big", CandidateAvailability.Catalogue, 0.95, tps: 30, bytes: 19 * GiB));
        });
        var (status, r) = await s.NegotiateAsync(App, Ask(NegotiationQualities.Best), null, default);
        Assert.Equal(200, status);
        Assert.Equal(NegotiationStates.NeedsDownload, r.State);
        Assert.Equal("big", r.Download!.ModelId);
        Assert.Equal("19.0 GB", r.Download.SizeDisplay);
        Assert.Equal("Apache-2.0", r.Download.LicenceSpdx);
        Assert.StartsWith("cns_", r.Download.ConsentToken, StringComparison.Ordinal);
        Assert.Equal("installed", r.AlternativeInstalled!.ModelId);
        Assert.Empty(host.Downloads);
        Assert.Empty(host.Loads);
    }

    [Fact]
    public async Task Responses_carry_no_paths_or_prompts()
    {
        var (s, _, _) = Make(h => h.Candidates.Add(C("big", CandidateAvailability.Catalogue, 0.95)));
        var request = Ask();
        request.Task = "chat";
        var (_, r) = await s.NegotiateAsync(App, request, null, default);
        var json = JsonSerializer.Serialize(r, AiHostJsonContext.Default.ModelNegotiateResponse);
        Assert.DoesNotContain(":\\\\", json, StringComparison.Ordinal);
        Assert.DoesNotContain("/Users/", json, StringComparison.Ordinal);
        Assert.DoesNotContain(".gguf", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"messages\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"prompt\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Consent_token_starts_the_download_once_and_binds_to_model_app_and_negotiation()
    {
        var (s, host, _) = Make(h => h.Candidates.Add(C("big", CandidateAvailability.Catalogue, 0.95)));
        var (_, r) = await s.NegotiateAsync(App, Ask(), null, default);
        var token = r.Download!.ConsentToken;

        // Another app cannot see the negotiation at all.
        var notFound = await Assert.ThrowsAsync<ApiException>(() => s.ConsentAsync(OtherApp, r.NegotiationId,
            new NegotiationDownloadRequest { ModelId = "big", ConsentToken = token, UserConsented = true }, default));
        Assert.Equal(ErrorCodes.NotFound, notFound.Code);

        // A different model is refused and does not use the token up.
        var wrongModel = await Assert.ThrowsAsync<ApiException>(() => s.ConsentAsync(App, r.NegotiationId,
            new NegotiationDownloadRequest { ModelId = "other", ConsentToken = token, UserConsented = true }, default));
        Assert.Equal(ErrorCodes.InvalidRequest, wrongModel.Code);

        // No "yes" from the user: nothing happens.
        var no = await Assert.ThrowsAsync<ApiException>(() => s.ConsentAsync(App, r.NegotiationId,
            new NegotiationDownloadRequest { ModelId = "big", ConsentToken = token, UserConsented = false }, default));
        Assert.Equal(ErrorCodes.ConsentRequired, no.Code);
        Assert.Empty(host.Downloads);

        var (status, started) = await s.ConsentAsync(App, r.NegotiationId,
            new NegotiationDownloadRequest { ModelId = "big", ConsentToken = token, UserConsented = true }, default);
        Assert.Equal(202, status);
        Assert.Equal(NegotiationStates.Downloading, started.State);
        Assert.Equal(["big"], host.Downloads);
        Assert.Null(started.Download);
    }

    [Fact]
    public void Consent_tokens_are_single_use_bound_and_expire_after_15_minutes()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        var tokens = new ConsentTokens(time);
        var (token, expires) = tokens.Issue("neg_1", "m", "app", null);
        Assert.Equal(time.GetUtcNow().AddMinutes(15), expires);

        Assert.Equal(ConsentCheck.Mismatch, tokens.Redeem(token, "neg_2", "m", "app", null));
        Assert.Equal(ConsentCheck.Mismatch, tokens.Redeem(token, "neg_1", "x", "app", null));
        Assert.Equal(ConsentCheck.Mismatch, tokens.Redeem(token, "neg_1", "m", "other", null));
        Assert.Equal(ConsentCheck.Mismatch, tokens.Redeem(token, "neg_1", "m", "app", "dev_1"));
        Assert.Equal(ConsentCheck.Unknown, tokens.Redeem("cns_nope", "neg_1", "m", "app", null));
        Assert.Equal(ConsentCheck.Ok, tokens.Redeem(token, "neg_1", "m", "app", null));
        Assert.Equal(ConsentCheck.Used, tokens.Redeem(token, "neg_1", "m", "app", null));

        var (late, _) = tokens.Issue("neg_3", "m", "app", null);
        time.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(1));
        Assert.Equal(ConsentCheck.Expired, tokens.Redeem(late, "neg_3", "m", "app", null));
    }

    [Fact]
    public async Task Expired_consent_is_refused_at_the_service()
    {
        var (s, host, time) = Make(h => h.Candidates.Add(C("big", CandidateAvailability.Catalogue, 0.95)));
        var (_, r) = await s.NegotiateAsync(App, Ask(), null, default);
        time.Advance(TimeSpan.FromMinutes(16));
        var ex = await Assert.ThrowsAsync<ApiException>(() => s.ConsentAsync(App, r.NegotiationId,
            new NegotiationDownloadRequest { ModelId = "big", ConsentToken = r.Download!.ConsentToken, UserConsented = true }, default));
        Assert.Equal(ErrorCodes.ConsentRequired, ex.Code);
        Assert.Empty(host.Downloads);
    }

    [Fact]
    public async Task Licence_click_through_is_never_accepted_automatically()
    {
        var (s, host, _) = Make(h =>
        {
            h.Candidates.Add(C("gated", CandidateAvailability.Catalogue, 0.95, clickThrough: true));
            h.HostState = h.HostState with { Settings = new HostSettings { AutoDownloadModels = true } };
        });
        var (_, r) = await s.NegotiateAsync(App, Ask(), null, default);
        Assert.Equal(NegotiationStates.NeedsConsent, r.State);
        Assert.True(r.Consent!.ClickThroughRequired);
        Assert.Null(r.Download);
        Assert.Empty(host.Downloads);

        var ex = await Assert.ThrowsAsync<ApiException>(() => s.ConsentAsync(App, r.NegotiationId,
            new NegotiationDownloadRequest { ModelId = "gated", ConsentToken = r.Consent.ConsentToken, UserConsented = true }, default));
        Assert.Equal(ErrorCodes.ConsentRequired, ex.Code);
        Assert.Empty(host.Downloads);

        var (_, started) = await s.ConsentAsync(App, r.NegotiationId, new NegotiationDownloadRequest
        {
            ModelId = "gated", ConsentToken = r.Consent.ConsentToken, UserConsented = true, LicenceAccepted = true,
        }, default);
        Assert.Equal(NegotiationStates.Downloading, started.State);
        Assert.Equal(["gated"], host.Downloads);
    }

    [Fact]
    public async Task Automatic_downloads_follow_the_setting_and_the_size_cap_for_local_apps_only()
    {
        var (s, host, _) = Make(h =>
        {
            h.Candidates.Add(C("big", CandidateAvailability.Catalogue, 0.95, bytes: 20 * GiB));
            h.HostState = h.HostState with { Settings = new HostSettings { AutoDownloadModels = true, MaxAutoDownloadBytes = 30 * GiB } };
        });
        var (_, r) = await s.NegotiateAsync(App, Ask(), null, default);
        Assert.Equal(NegotiationStates.Downloading, r.State);
        Assert.Equal(["big"], host.Downloads);

        // Over the cap: interactive apps get the question, batch jobs a refusal.
        host.HostState = host.HostState with { Settings = new HostSettings { AutoDownloadModels = true, MaxAutoDownloadBytes = 1 * GiB } };
        host.Downloads.Clear();
        Assert.Equal(NegotiationStates.NeedsDownload, (await s.NegotiateAsync(App, Ask(), null, default)).Response.State);
        var batch = (await s.NegotiateAsync(App, Ask(priority: PriorityValues.Batch), null, default)).Response;
        Assert.Equal(NegotiationRefusalReasons.ExceedsSizeCap, batch.Refusal!.Reason);
        Assert.Empty(host.Downloads);

        // Off by default.
        host.HostState = host.HostState with { Settings = new HostSettings() };
        Assert.Equal(NegotiationStates.NeedsDownload, (await s.NegotiateAsync(App, Ask(), null, default)).Response.State);
        Assert.Empty(host.Downloads);
    }

    [Fact]
    public async Task Remote_devices_never_trigger_downloads()
    {
        var (s, host, _) = Make(h =>
        {
            h.Candidates.Add(C("big", CandidateAvailability.Catalogue, 0.95));
            h.HostState = h.HostState with { Settings = new HostSettings { AutoDownloadModels = true } };
        });
        var (_, r) = await s.NegotiateAsync(Phone, Ask(), null, default);
        Assert.Equal(NegotiationStates.Refused, r.State);
        Assert.Equal(NegotiationRefusalReasons.NeedsDownloadOnHost, r.Refusal!.Reason);
        Assert.Null(r.Download);
        Assert.Empty(host.Downloads);

        // Not granted Model control: refused before anything is looked at.
        host.HostState = host.HostState with { RemoteGranted = false };
        Assert.Equal(NegotiationRefusalReasons.RemoteNotGranted, (await s.NegotiateAsync(Phone, Ask(), null, default)).Response.Refusal!.Reason);
    }

    [Fact]
    public async Task Remote_device_cannot_use_a_consent_route()
    {
        var (s, _, _) = Make(h => h.Candidates.Add(C("mid", CandidateAvailability.Installed, 0.7)));
        var (_, r) = await s.NegotiateAsync(Phone, Ask(), null, default);
        var ex = await Assert.ThrowsAsync<ApiException>(() => s.ConsentAsync(Phone, r.NegotiationId,
            new NegotiationDownloadRequest { ModelId = "mid", UserConsented = true }, default));
        Assert.Equal(ErrorCodes.AccessDenied, ex.Code);
    }

    [Fact]
    public async Task Low_disk_is_refused_with_the_numbers()
    {
        var (s, host, _) = Make(h =>
        {
            h.Candidates.Add(C("big", CandidateAvailability.Catalogue, 0.95, bytes: 20 * GiB));
            h.FreeDisk = 60 * GiB; // 20 + 2% + 2 + 50 reserve > 60
        });
        var (_, r) = await s.NegotiateAsync(App, Ask(), null, default);
        Assert.Equal(NegotiationRefusalReasons.LowDisk, r.Refusal!.Reason);
        Assert.Equal(60 * GiB, r.Refusal.FreeBytes);
        Assert.Equal(NegotiationDefaults.MinFreeDiskBytes, r.Refusal.MinFreeBytes);
        Assert.Contains(NegotiationSuggestedActions.OpenModelsToRemove, r.Refusal.SuggestedActions);
        Assert.Empty(host.Downloads);
    }

    [Fact]
    public async Task Busy_slot_with_no_wait_is_refused_and_with_wait_is_queued()
    {
        var (s, _, time) = Make(h =>
        {
            h.Candidates.Add(C("mid", CandidateAvailability.Installed, 0.7));
            h.Load = _ => throw new ApiException(ErrorCodes.ModelConflict, "busy");
        });
        var refused = await WaitAsync(s, App, (await s.NegotiateAsync(App, Ask(maxWait: 0), null, default)).Response);
        Assert.Equal(NegotiationStates.Refused, refused.State);
        Assert.Equal(NegotiationRefusalReasons.ActiveLeaseConflict, refused.Refusal!.Reason);

        var queued = await WaitAsync(s, App, (await s.NegotiateAsync(App, Ask(maxWait: 30), null, default)).Response);
        Assert.Equal(NegotiationStates.Queued, queued.State);
        Assert.Equal(1, queued.QueuePosition);

        time.Advance(TimeSpan.FromSeconds(31));
        var late = (await s.GetAsync(App, queued.NegotiationId, default)).Response;
        Assert.Equal(NegotiationStates.Refused, late.State);
    }

    [Fact]
    public async Task Paused_app_and_gaming_are_refused()
    {
        var (s, host, _) = Make(h =>
        {
            h.Candidates.Add(C("mid", CandidateAvailability.Installed, 0.7));
            h.HostState = h.HostState with { AppPaused = true };
        });
        Assert.Equal(NegotiationRefusalReasons.AppPaused, (await s.NegotiateAsync(App, Ask(), null, default)).Response.Refusal!.Reason);

        host.HostState = host.HostState with { AppPaused = false, GamingPaused = true };
        Assert.Equal(NegotiationRefusalReasons.HostBusyGaming, (await s.NegotiateAsync(App, Ask(), null, default)).Response.Refusal!.Reason);
        Assert.Empty(host.Loads);
    }

    [Fact]
    public async Task Cancel_pauses_only_its_own_download_and_deletes_nothing()
    {
        var (s, host, _) = Make(h => h.Candidates.Add(C("big", CandidateAvailability.Catalogue, 0.95)));
        var (_, r) = await s.NegotiateAsync(App, Ask(), null, default);
        await s.ConsentAsync(App, r.NegotiationId, new NegotiationDownloadRequest { ModelId = "big", ConsentToken = r.Download!.ConsentToken, UserConsented = true }, default);
        var (_, cancelled) = await s.CancelAsync(App, r.NegotiationId, default);
        Assert.Equal(NegotiationStates.Cancelled, cancelled.State);
        Assert.Equal(["big"], host.Pauses);
    }

    [Fact]
    public async Task Leases_expire_without_heartbeats_and_end_when_the_app_stops()
    {
        var (s, _, time) = Make(h => h.Candidates.Add(C("mid", CandidateAvailability.Installed, 0.7)));
        var r = await WaitAsync(s, App, (await s.NegotiateAsync(App, new ModelNegotiateRequest { LeaseTtlSec = 60 }, null, default)).Response);
        var lease = r.Lease!;
        Assert.Equal(60, lease.TtlSec);

        time.Advance(TimeSpan.FromSeconds(50));
        var renewed = s.Heartbeat(App, lease.LeaseId);
        Assert.Equal(time.GetUtcNow().AddSeconds(60), renewed.ExpiresAt);
        Assert.Throws<ApiException>(() => s.Heartbeat(OtherApp, lease.LeaseId)); // another app cannot renew it

        time.Advance(TimeSpan.FromSeconds(59));
        s.Sweep();
        Assert.Single(s.ListLeases(App).Leases);
        time.Advance(TimeSpan.FromSeconds(2));
        s.Sweep();
        Assert.Empty(s.ListLeases(App).Leases);
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<ApiException>(() => s.Heartbeat(App, lease.LeaseId)).Code);

        var again = await WaitAsync(s, App, (await s.NegotiateAsync(App, Ask(), null, default)).Response);
        Assert.NotNull(again.Lease);
        s.OnAppStopped(App.AppId);
        Assert.Empty(s.ListLeases(App).Leases);
    }

    [Fact]
    public void Lease_table_holds_the_slot_in_the_pool_and_owner_unload_ends_it()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        var pool = new ModelResidencyPool(time);
        var table = new ModelLeaseTable(time, pool);
        var a = table.Acquire("app", "App", null, "m", "chat.2", PriorityValues.Interactive, 5); // clamped to 30
        Assert.Equal(30, a.TtlSec);
        Assert.Equal(10, a.HeartbeatIntervalSec);
        Assert.Equal(1, pool.ActiveLeases("chat.2"));
        Assert.True(pool.HeldByLease("chat.2", TimeSpan.FromMinutes(10)));

        Assert.Equal(1, table.ExpireForSlot("chat.2"));
        Assert.Equal(0, pool.ActiveLeases("chat.2"));
        Assert.Equal(1800, table.Acquire("app", "App", null, "m", "chat", PriorityValues.Batch, 9999).TtlSec); // clamped to 30 minutes
        Assert.Equal(1, table.ExpireInactive((app, _) => app != "app"));
    }

    [Fact]
    public void Leased_or_cooldown_protected_engines_are_never_eviction_candidates()
    {
        var t = DateTimeOffset.UtcNow;
        var residents = new[]
        {
            new ResidentModel("chat", "a", GiB, 0, t, t, 0, ActiveLeases: 1),
            new ResidentModel("chat.2", "b", GiB, 0, t, t, 0, CooldownProtected: true),
            new ResidentModel("embedding", "c", GiB, 0, t, t, 0),
        };
        var candidates = LruEviction.Candidates(residents, "image");
        Assert.Equal(["embedding"], candidates.Select(c => c.Slot));
    }
}
