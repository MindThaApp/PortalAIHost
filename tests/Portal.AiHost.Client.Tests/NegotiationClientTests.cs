using Portal.AiHost.Contracts;

namespace Portal.AiHost.Client.Tests;

/// <summary>Client library methods of model negotiation (docs/specs/model-negotiation.md 5.1) against the stub host.</summary>
public sealed class NegotiationClientTests
{
    private static Task<bool> Done(Task t) => t.ContinueWith(_ => true, TaskScheduler.Default);

    private static string Json(ModelNegotiateResponse r) => AiHostJson.Serialize(r, AiHostJsonContext.Default.ModelNegotiateResponse);

    private static ModelLeaseInfo Lease(int interval = 1) => new()
    {
        LeaseId = "lease_1", ModelId = "qwen3-14b", Slot = "chat", Priority = PriorityValues.Interactive, TtlSec = interval * 3,
        HeartbeatIntervalSec = interval, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
    };

    private static readonly NegotiationDownloadOffer Offer = new()
    {
        ModelId = "qwen3-32b", DisplayName = "Qwen3 32B", BytesTotal = 20L << 30, SizeDisplay = "20.0 GB", LicenceSpdx = "Apache-2.0",
        SuggestedPrompt = "This needs Qwen3 32B (20.0 GB, Apache-2.0). Download it?", ConsentToken = "cns_1",
        ConsentExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15),
    };

    [Fact]
    public async Task Negotiate_posts_the_request_and_batch_priority_goes_in_the_header_too()
    {
        using var host = new StubHost();
        host.Handler = (ctx, _) => ctx.Request.Url!.AbsolutePath == "/host/models/negotiate"
            ? Done(StubHost.WriteJsonAsync(ctx, 200, Json(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.NeedsDownload, Download = Offer })))
            : Task.FromResult(false);
        using var client = TestKit.Client(host);

        var r = await client.NegotiateAsync(new ModelNegotiateRequest { Task = "summarize", MinContext = 32000, Needs = ["tools"], Priority = PriorityValues.Batch });
        Assert.Equal(NegotiationStates.NeedsDownload, r.State);
        Assert.Equal("cns_1", r.Download!.ConsentToken);
        var seen = host.Requests.Single(x => x.PathAndQuery == "/host/models/negotiate");
        Assert.Equal("POST", seen.Method);
        Assert.Equal("Bearer " + TestKit.Token, seen.Headers["Authorization"]);
        Assert.Contains("\"min_context\":32000", seen.Body, StringComparison.Ordinal);
        Assert.Contains("\"needs\":[\"tools\"]", seen.Body, StringComparison.Ordinal);
        Assert.Equal("batch", seen.Headers["X-Portal-Priority"]);
    }

    [Fact]
    public async Task An_older_host_answers_not_supported_instead_of_throwing()
    {
        using var host = new StubHost();
        host.Handler = (_, _) => Task.FromResult(false);
        using var client = TestKit.Client(host);

        var r = await client.NegotiateAsync(new ModelNegotiateRequest { Task = "chat" });
        Assert.Equal(NegotiationStates.Refused, r.State);
        Assert.Equal(NegotiationRefusalReasons.NotSupported, r.Refusal!.Reason);
    }

    [Fact]
    public async Task Confirm_sends_the_token_for_the_offered_model_then_waits_until_ready()
    {
        using var host = new StubHost();
        var polls = 0;
        host.Handler = (ctx, body) =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            if (ctx.Request.HttpMethod == "POST" && path == "/host/models/negotiate/neg_1/download")
            {
                return Done(StubHost.WriteJsonAsync(ctx, 202, Json(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.Downloading })));
            }

            if (ctx.Request.HttpMethod == "GET" && path == "/host/models/negotiate/neg_1")
            {
                var ready = Interlocked.Increment(ref polls) >= 3;
                return Done(StubHost.WriteJsonAsync(ctx, ready ? 200 : 202, Json(new ModelNegotiateResponse
                {
                    NegotiationId = "neg_1", State = ready ? NegotiationStates.Ready : NegotiationStates.Downloading, BytesDone = polls,
                    Lease = ready ? Lease() : null,
                })));
            }

            return Task.FromResult(false);
        };
        using var client = TestKit.Client(host);

        var seenStates = new List<string>();
        var r = await client.ConfirmDownloadAndWaitAsync(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.NeedsDownload, Download = Offer },
            progress: new SyncProgress(x => seenStates.Add(x.State)), pollInterval: TimeSpan.FromMilliseconds(5));
        Assert.Equal(NegotiationStates.Ready, r.State);
        Assert.Contains(NegotiationStates.Downloading, seenStates);
        var post = host.Requests.Single(x => x.Method == "POST");
        Assert.Contains("\"model_id\":\"qwen3-32b\"", post.Body, StringComparison.Ordinal);
        Assert.Contains("\"consent_token\":\"cns_1\"", post.Body, StringComparison.Ordinal);
        Assert.Contains("\"user_consented\":true", post.Body, StringComparison.Ordinal);
        Assert.Contains("\"licence_accepted\":false", post.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lease_heartbeats_while_held_and_is_released_on_dispose()
    {
        using var host = new StubHost();
        host.Handler = (ctx, _) =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            return (ctx.Request.HttpMethod, path) switch
            {
                ("POST", "/host/models/leases/lease_1/heartbeat") => Done(StubHost.WriteJsonAsync(ctx, 200,
                    AiHostJson.Serialize(Lease(), AiHostJsonContext.Default.ModelLeaseInfo))),
                ("DELETE", "/host/models/leases/lease_1") => Done(StubHost.WriteJsonAsync(ctx, 204, "")),
                _ => Task.FromResult(false),
            };
        };
        using var client = TestKit.Client(host);

        var lease = await client.AcquireNegotiatedLeaseAsync(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.Ready, Lease = Lease() });
        Assert.Equal("qwen3-14b", lease.ModelId);
        for (var i = 0; i < 100 && host.Count("/host/models/leases/lease_1/heartbeat") == 0; i++)
        {
            await Task.Delay(50);
        }

        Assert.True(host.Count("/host/models/leases/lease_1/heartbeat") > 0);
        await lease.DisposeAsync();
        Assert.Single(host.Requests, x => x.Method == "DELETE" && x.PathAndQuery == "/host/models/leases/lease_1");
        await lease.DisposeAsync(); // twice is harmless
        Assert.Single(host.Requests, x => x.Method == "DELETE");
    }

    [Fact]
    public async Task Refused_negotiation_throws_with_the_reason_as_code()
    {
        using var host = new StubHost();
        using var client = TestKit.Client(host);
        var ex = await Assert.ThrowsAsync<AiHostException>(() => client.AcquireNegotiatedLeaseAsync(new ModelNegotiateResponse
        {
            NegotiationId = "neg_1", State = NegotiationStates.Refused,
            Refusal = new NegotiationRefusal { Reason = NegotiationRefusalReasons.LowDisk, Message = "Not enough free disk space." },
        }));
        Assert.Equal(NegotiationRefusalReasons.LowDisk, ex.Code);
        Assert.Empty(host.Requests);
    }

    [Fact]
    public async Task Ensure_asks_the_app_and_cancels_when_the_user_says_no()
    {
        using var host = new StubHost();
        host.Handler = (ctx, _) =>
        {
            var path = ctx.Request.Url!.AbsolutePath;
            return (ctx.Request.HttpMethod, path) switch
            {
                ("POST", "/host/models/negotiate") => Done(StubHost.WriteJsonAsync(ctx, 200,
                    Json(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.NeedsDownload, Download = Offer }))),
                ("DELETE", "/host/models/negotiate/neg_1") => Done(StubHost.WriteJsonAsync(ctx, 200,
                    Json(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.Cancelled }))),
                _ => Task.FromResult(false),
            };
        };
        using var client = TestKit.Client(host);

        NegotiationDownloadOffer? asked = null;
        var lease = await client.NegotiateAndEnsureAsync(new ModelNegotiateRequest { Task = "chat" }, o =>
        {
            asked = o;
            return Task.FromResult(false);
        });
        Assert.Null(lease);
        Assert.Equal("qwen3-32b", asked!.ModelId);
        Assert.DoesNotContain(host.Requests, x => x.PathAndQuery.EndsWith("/download", StringComparison.Ordinal));
        Assert.Single(host.Requests, x => x.Method == "DELETE");
    }

    private static NegotiationDownloadOffer OfferWithLicence(bool clickThrough) => new()
    {
        ModelId = Offer.ModelId, DisplayName = Offer.DisplayName, BytesTotal = Offer.BytesTotal, SizeDisplay = Offer.SizeDisplay,
        LicenceSpdx = "LicenseRef-Custom", LicenceUrl = "https://example.test/licence", SuggestedPrompt = Offer.SuggestedPrompt,
        ConsentToken = Offer.ConsentToken, ConsentExpiresAt = Offer.ConsentExpiresAt, ClickThroughRequired = clickThrough,
    };

    private static void DownloadFlow(StubHost host, NegotiationDownloadOffer offer) => host.Handler = (ctx, _) =>
    {
        var path = ctx.Request.Url!.AbsolutePath;
        return (ctx.Request.HttpMethod, path) switch
        {
            ("POST", "/host/models/negotiate") => Done(StubHost.WriteJsonAsync(ctx, 200,
                Json(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.NeedsDownload, Download = offer }))),
            ("POST", "/host/models/negotiate/neg_1/download") => Done(StubHost.WriteJsonAsync(ctx, 202,
                Json(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.Ready, Lease = Lease(30) }))),
            ("GET", "/host/models/negotiate/neg_1") => Done(StubHost.WriteJsonAsync(ctx, 200,
                Json(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.Ready, Lease = Lease(30) }))),
            ("DELETE", "/host/models/negotiate/neg_1") => Done(StubHost.WriteJsonAsync(ctx, 200,
                Json(new ModelNegotiateResponse { NegotiationId = "neg_1", State = NegotiationStates.Cancelled }))),
            _ => Task.FromResult(false),
        };
    };

    [Fact]
    public async Task Ensure_with_a_click_through_licence_needs_the_separate_licence_yes()
    {
        foreach (var licenceCallback in new Func<NegotiationDownloadOffer, Task<bool>>?[] { null, _ => Task.FromResult(false) })
        {
            using var host = new StubHost();
            DownloadFlow(host, OfferWithLicence(true));
            using var client = TestKit.Client(host);

            var lease = await client.NegotiateAndEnsureAsync(new ModelNegotiateRequest { Task = "chat" }, _ => Task.FromResult(true),
                onLicenceConsent: licenceCallback);
            Assert.Null(lease);
            Assert.DoesNotContain(host.Requests, x => x.PathAndQuery.EndsWith("/download", StringComparison.Ordinal));
            Assert.Single(host.Requests, x => x.Method == "DELETE");
        }
    }

    [Fact]
    public async Task Ensure_with_a_click_through_licence_downloads_when_both_say_yes()
    {
        using var host = new StubHost();
        DownloadFlow(host, OfferWithLicence(true));
        using var client = TestKit.Client(host);

        var licenceAsked = 0;
        await using var lease = await client.NegotiateAndEnsureAsync(new ModelNegotiateRequest { Task = "chat" }, _ => Task.FromResult(true),
            pollInterval: TimeSpan.FromMilliseconds(5), onLicenceConsent: o =>
            {
                licenceAsked++;
                Assert.True(o.ClickThroughRequired);
                return Task.FromResult(true);
            });
        Assert.NotNull(lease);
        Assert.Equal(1, licenceAsked);
        var post = host.Requests.Single(x => x.Method == "POST" && x.PathAndQuery.EndsWith("/download", StringComparison.Ordinal));
        Assert.Contains("\"licence_accepted\":true", post.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ensure_without_a_click_through_licence_never_asks_for_the_licence()
    {
        using var host = new StubHost();
        DownloadFlow(host, OfferWithLicence(false));
        using var client = TestKit.Client(host);

        await using var lease = await client.NegotiateAndEnsureAsync(new ModelNegotiateRequest { Task = "chat" }, _ => Task.FromResult(true),
            pollInterval: TimeSpan.FromMilliseconds(5), onLicenceConsent: _ => throw new InvalidOperationException("not asked"));
        Assert.NotNull(lease);
        var post = host.Requests.Single(x => x.Method == "POST" && x.PathAndQuery.EndsWith("/download", StringComparison.Ordinal));
        Assert.Contains("\"licence_accepted\":false", post.Body, StringComparison.Ordinal);
    }

    private sealed class SyncProgress(Action<ModelNegotiateResponse> report) : IProgress<ModelNegotiateResponse>
    {
        public void Report(ModelNegotiateResponse value) => report(value);
    }
}
