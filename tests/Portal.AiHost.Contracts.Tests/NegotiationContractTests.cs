using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Contracts.Tests;

/// <summary>Wire contracts of capability negotiation (docs/specs/model-negotiation.md 2.1, 2.3, 2.4).</summary>
public class NegotiationContractTests
{
    private static readonly AiHostJsonContext Ctx = AiHostJsonContext.Default;

    [Fact]
    public void Request_reads_the_spec_example_with_snake_case_names()
    {
        var json = """
            { "task": "long-document-assembly", "kind": "chat", "min_context": 32000, "needs": ["vision", "tools", "json_schema"],
              "quality": "best", "max_wait_sec": 120, "priority": "interactive", "preferred_model_id": null, "lease_ttl_sec": 300,
              "allow_external_backends": false, "allow_peer_hosts": false }
            """;
        var r = JsonSerializer.Deserialize(json, Ctx.ModelNegotiateRequest)!;
        Assert.Equal("long-document-assembly", r.Task);
        Assert.Equal(32000, r.MinContext);
        Assert.Equal(["vision", "tools", "json_schema"], r.Needs);
        Assert.Equal(NegotiationQualities.Best, r.Quality);
        Assert.Equal(120, r.MaxWaitSec);
        Assert.Equal(300, r.LeaseTtlSec);
        Assert.Null(r.PreferredModelId);

        var back = JsonSerializer.Serialize(r, Ctx.ModelNegotiateRequest);
        Assert.Contains("\"min_context\":32000", back, StringComparison.Ordinal);
        Assert.DoesNotContain("preferred_model_id", back, StringComparison.Ordinal);
    }

    [Fact]
    public void Response_round_trips_every_part()
    {
        var response = new ModelNegotiateResponse
        {
            NegotiationId = "neg_8f21c0a4",
            State = NegotiationStates.NeedsDownload,
            Model = new NegotiatedModel
            {
                ModelId = "qwen3-32b-q4km", DisplayName = "Qwen3 32B", Kind = ModelKinds.Chat, ContextTokens = 32768,
                Capabilities = ["json_schema", "reasoning", "tools"], EstimatedTps = 28.4,
            },
            MemoryImpact = new NegotiationMemoryImpact { VramBytes = 20401094656, RamBytes = 1073741824, GpuBudgetPercentAfter = 62 },
            WouldUnload = [new NegotiationUnloadPreview { Slot = "chat", ModelId = "qwen3-14b-q4km", DisplayName = "Qwen3 14B", VramBytes = 11811160064 }],
            Download = new NegotiationDownloadOffer
            {
                ModelId = "qwen3-32b-q4km", DisplayName = "Qwen3 32B", BytesTotal = 20401094656, SizeDisplay = "19.0 GB",
                LicenceSpdx = "Apache-2.0", LicenceUrl = "https://www.apache.org/licenses/LICENSE-2.0", CommercialOk = true,
                SuggestedPrompt = "This needs Qwen3 32B (19.0 GB, Apache-2.0). Download it?", ConsentToken = "cns_abc",
                ConsentExpiresAt = DateTimeOffset.Parse("2026-12-11T10:15:00Z"),
            },
            AlternativeInstalled = new NegotiationAlternative { ModelId = "qwen3-14b-q4km", DisplayName = "Qwen3 14B", ContextTokens = 32768 },
            ExpiresAt = DateTimeOffset.Parse("2026-12-11T10:30:00Z"),
        };

        var json = JsonSerializer.Serialize(response, Ctx.ModelNegotiateResponse);
        var node = JsonNode.Parse(json)!.AsObject();
        foreach (var key in new[] { "negotiation_id", "state", "model", "eta_sec", "memory_impact", "would_unload", "download", "alternative_installed", "expires_at" })
        {
            Assert.True(node.ContainsKey(key), key);
        }

        Assert.Equal("needs-download", node["state"]!.GetValue<string>());
        Assert.False(node.ContainsKey("lease"));
        Assert.False(node.ContainsKey("refusal"));
        Assert.Equal("19.0 GB", node["download"]!["size_display"]!.GetValue<string>());
        Assert.False(node["download"]!["click_through_required"]!.GetValue<bool>());
        Assert.Equal(62, node["memory_impact"]!["gpu_budget_percent_after"]!.GetValue<int>());

        var back = JsonSerializer.Deserialize(json, Ctx.ModelNegotiateResponse)!;
        Assert.Equal("cns_abc", back.Download!.ConsentToken);
        Assert.Equal("qwen3-14b-q4km", back.AlternativeInstalled!.ModelId);
        Assert.Equal(28.4, back.Model!.EstimatedTps);
        Assert.Equal("qwen3-14b-q4km", Assert.Single(back.WouldUnload).ModelId);
    }

    [Fact]
    public void Ready_lease_and_refusal_round_trip()
    {
        var ready = new ModelNegotiateResponse
        {
            NegotiationId = "neg_1", State = NegotiationStates.Ready,
            Lease = new ModelLeaseInfo
            {
                LeaseId = "lease_1", ModelId = "m", Slot = "chat.2", Priority = PriorityValues.Batch, TtlSec = 300, HeartbeatIntervalSec = 100,
                ExpiresAt = DateTimeOffset.Parse("2026-12-11T10:05:00Z"),
            },
        };
        var json = JsonSerializer.Serialize(ready, Ctx.ModelNegotiateResponse);
        Assert.Contains("\"heartbeat_interval_sec\":100", json, StringComparison.Ordinal);
        Assert.DoesNotContain("app_id", json, StringComparison.Ordinal); // holder fields are for the admin pipe only
        Assert.Equal("chat.2", JsonSerializer.Deserialize(json, Ctx.ModelNegotiateResponse)!.Lease!.Slot);

        var refused = new ModelNegotiateResponse
        {
            State = NegotiationStates.Refused,
            Refusal = new NegotiationRefusal
            {
                Reason = NegotiationRefusalReasons.LowDisk, Message = "m", SuggestedActions = [NegotiationSuggestedActions.OpenModelsToRemove],
                FreeBytes = 1, NeededBytes = 2, MinFreeBytes = NegotiationDefaults.MinFreeDiskBytes,
            },
        };
        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(refused, Ctx.ModelNegotiateResponse), Ctx.ModelNegotiateResponse)!;
        Assert.Equal("low_disk", back.Refusal!.Reason);
        Assert.Equal(53687091200, back.Refusal.MinFreeBytes);
        Assert.Equal(["open_models_to_remove"], back.Refusal.SuggestedActions);
    }

    [Fact]
    public void Download_request_and_pipe_payloads_round_trip()
    {
        var body = JsonSerializer.Serialize(new NegotiationDownloadRequest { ModelId = "m", ConsentToken = "cns_1", UserConsented = true },
            Ctx.NegotiationDownloadRequest);
        Assert.Contains("\"user_consented\":true", body, StringComparison.Ordinal);
        Assert.Contains("\"licence_accepted\":false", body, StringComparison.Ordinal);
        Assert.Equal("cns_1", JsonSerializer.Deserialize(body, Ctx.NegotiationDownloadRequest)!.ConsentToken);

        var snapshot = new NegotiationSnapshot
        {
            Negotiations = [new NegotiationSummary { NegotiationId = "neg_1", State = NegotiationStates.Downloading, AppName = "AI Portal", Kind = "chat", BytesDone = 5, BytesTotal = 10 }],
        };
        var s = JsonSerializer.Deserialize(JsonSerializer.Serialize(snapshot, Ctx.NegotiationSnapshot), Ctx.NegotiationSnapshot)!;
        Assert.Equal("AI Portal", Assert.Single(s.Negotiations).AppName);

        var leases = new ModelLeaseList { Leases = [new ModelLeaseInfo { LeaseId = "lease_1", ModelId = "m", Slot = "chat", AppId = "com.x", AppName = "X" }] };
        Assert.Equal("com.x", JsonSerializer.Deserialize(JsonSerializer.Serialize(leases, Ctx.ModelLeaseList), Ctx.ModelLeaseList)!.Leases[0].AppId);
        Assert.Equal("neg_9", JsonSerializer.Deserialize("""{"negotiation_id":"neg_9"}""", Ctx.CancelNegotiationCommand)!.NegotiationId);
        Assert.Equal("lease_9", JsonSerializer.Deserialize("""{"lease_id":"lease_9"}""", Ctx.ForceReleaseLeaseCommand)!.LeaseId);
    }

    [Fact]
    public void Settings_default_to_no_automatic_downloads_and_a_50_gb_reserve()
    {
        var fresh = new HostSettings();
        Assert.False(fresh.AutoDownloadModels);
        Assert.Equal(50L * 1024 * 1024 * 1024, fresh.MinFreeDiskBytes);
        Assert.Null(fresh.MaxAutoDownloadBytes);

        // An older settings file without the fields keeps the defaults.
        var old = JsonSerializer.Deserialize("""{ "mode": "server" }""", Ctx.HostSettings)!;
        Assert.False(old.AutoDownloadModels);
        Assert.Equal(NegotiationDefaults.MinFreeDiskBytes, old.MinFreeDiskBytes);

        var json = JsonSerializer.Serialize(new HostSettings { AutoDownloadModels = true, MaxAutoDownloadBytes = 10 }, Ctx.HostSettings);
        var back = JsonSerializer.Deserialize(json, Ctx.HostSettings)!;
        Assert.True(back.AutoDownloadModels);
        Assert.Equal(10, back.MaxAutoDownloadBytes);
    }

    [Fact]
    public void Final_states_are_refused_failed_and_cancelled_only()
    {
        Assert.True(NegotiationStates.IsFinal(NegotiationStates.Refused));
        Assert.True(NegotiationStates.IsFinal(NegotiationStates.Cancelled));
        Assert.False(NegotiationStates.IsFinal(NegotiationStates.Ready));
        Assert.False(NegotiationStates.IsFinal(NegotiationStates.NeedsDownload));
        Assert.Equal("models.negotiate", EndpointNames.ModelsNegotiate);
        Assert.Equal("/host/models/negotiate", Routes.ModelsNegotiate);
        Assert.Equal("negotiation.list", ControlTypes.NegotiationList);
    }
}
