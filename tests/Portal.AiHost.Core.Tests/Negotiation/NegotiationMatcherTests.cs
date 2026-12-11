using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Negotiation;

namespace Portal.AiHost.Core.Tests.Negotiation;

/// <summary>Ranking and matching (docs/specs/model-negotiation.md 2.2 and 8). Pure, deterministic, table-driven.</summary>
public sealed class NegotiationMatcherTests
{
    internal static NegotiationCandidate C(string id, CandidateAvailability a, double quality, double? tps = null, int context = 32768,
        string[]? caps = null, bool fits = true, double ready = 5, bool storeAllowed = true, bool clickThrough = false,
        bool engine = true, long bytes = 10L << 30, bool evict = false) => new()
    {
        ModelId = id, DisplayName = id.ToUpperInvariant(), Kind = ModelKinds.Chat, Availability = a, Quality = quality,
        TokensPerSecond = tps, ContextMax = context, Capabilities = caps ?? [], FitsHardware = fits,
        EstimatedReadySec = a == CandidateAvailability.Resident ? 0 : ready, StoreAllowed = storeAllowed,
        ClickThroughRequired = clickThrough, EngineAvailable = engine, BytesTotal = bytes, MemoryBytes = bytes, NeedsEviction = evict,
        LicenceSpdx = "Apache-2.0", CommercialOk = true,
    };

    private static NormalizedNegotiation Req(string quality = NegotiationQualities.Balanced, int minContext = 0, string[]? needs = null,
        int maxWait = 60, string? preferred = null, string task = "chat") =>
        NormalizedNegotiation.From(new ModelNegotiateRequest
        {
            Task = task, Quality = quality, MinContext = minContext, Needs = needs is null ? null : [.. needs], MaxWaitSec = maxWait, PreferredModelId = preferred,
        }, null);

    private static readonly NegotiationCandidate[] Pool =
    [
        C("small-resident", CandidateAvailability.Resident, 0.55, tps: 90),
        C("mid-installed", CandidateAvailability.Installed, 0.75, tps: 40, ready: 6),
        C("big-installed", CandidateAvailability.Installed, 0.85, tps: 20, ready: 15),
        C("huge-catalogue", CandidateAvailability.Catalogue, 0.95, tps: 12, ready: 600),
    ];

    [Theory]
    [InlineData(NegotiationQualities.Fast, 60, "small-resident")]
    [InlineData(NegotiationQualities.Best, 60, "huge-catalogue")]
    [InlineData(NegotiationQualities.Best, 0, "big-installed")] // no waiting: a download is never the answer then
    [InlineData(NegotiationQualities.Balanced, 60, "big-installed")] // the fastest installed one is below the 15% floor
    [InlineData(NegotiationQualities.Balanced, 0, "small-resident")]
    public void Ranking_table(string quality, int maxWait, string expected)
    {
        var outcome = NegotiationMatcher.Match(Req(quality, maxWait: maxWait), Pool, new MatchPolicy());
        Assert.Equal(expected, outcome.Selected?.ModelId);
    }

    [Fact]
    public void Ranking_is_deterministic_whatever_the_input_order()
    {
        var reversed = Pool.Reverse().ToArray();
        foreach (var q in new[] { NegotiationQualities.Best, NegotiationQualities.Balanced, NegotiationQualities.Fast })
        {
            var a = NegotiationMatcher.Match(Req(q), Pool, new MatchPolicy()).Ranked.Select(c => c.ModelId);
            var b = NegotiationMatcher.Match(Req(q), reversed, new MatchPolicy()).Ranked.Select(c => c.ModelId);
            Assert.Equal(a, b);
        }

        // Equal scores fall back to the model id.
        var twins = new[] { C("b", CandidateAvailability.Installed, 0.7, tps: 30), C("a", CandidateAvailability.Installed, 0.7, tps: 30) };
        Assert.Equal("a", NegotiationMatcher.Match(Req(NegotiationQualities.Best), twins, new MatchPolicy()).Selected!.ModelId);
    }

    [Theory]
    [InlineData(0.81, "installed")] // 0.81 >= 0.95 * 0.85 = 0.8075: within the 15% tolerance
    [InlineData(0.80, "catalogue")]
    public void Balanced_prefers_an_installed_model_within_15_percent_of_the_best_download(double installedQuality, string expected)
    {
        var list = new[]
        {
            C("installed", CandidateAvailability.Installed, installedQuality, tps: 30),
            C("catalogue", CandidateAvailability.Catalogue, 0.95, tps: 30),
        };
        var outcome = NegotiationMatcher.Match(Req(), list, new MatchPolicy());
        Assert.Equal(expected, outcome.Selected!.ModelId);
        if (expected == "catalogue")
        {
            Assert.Equal("installed", outcome.AlternativeInstalled?.ModelId);
        }
    }

    [Fact]
    public void Min_context_and_needs_are_hard_floors()
    {
        var list = new[]
        {
            C("short", CandidateAvailability.Resident, 0.9, context: 8192, caps: [NegotiationNeeds.Vision]),
            C("no-vision", CandidateAvailability.Installed, 0.9, context: 65536),
            C("fits", CandidateAvailability.Installed, 0.5, context: 65536, caps: [NegotiationNeeds.Vision, NegotiationNeeds.Tools]),
        };
        var outcome = NegotiationMatcher.Match(Req(NegotiationQualities.Best, 32000, [NegotiationNeeds.Vision]), list, new MatchPolicy());
        Assert.Equal("fits", outcome.Selected!.ModelId);

        var none = NegotiationMatcher.Match(Req(needs: [NegotiationNeeds.Reasoning]), list, new MatchPolicy());
        Assert.Null(none.Selected);
        Assert.Equal(NegotiationRefusalReasons.NoMatchingModel, none.RefusalReason);
    }

    [Fact]
    public void Vision_task_implies_the_vision_need()
    {
        var r = Req(task: "vision-qa");
        Assert.Contains(NegotiationNeeds.Vision, r.Needs);
        Assert.Equal(ModelKinds.Chat, r.Kind);
        Assert.Equal(ModelKinds.Embedding, NegotiationMatcher.KindForTask("embeddings"));
    }

    [Fact]
    public void Remote_devices_get_installed_models_only()
    {
        var onlyCatalogue = new[] { C("dl", CandidateAvailability.Catalogue, 0.9) };
        var outcome = NegotiationMatcher.Match(Req(), onlyCatalogue, new MatchPolicy { InstalledOnly = true });
        Assert.Null(outcome.Selected);
        Assert.Equal(NegotiationRefusalReasons.NeedsDownloadOnHost, outcome.RefusalReason);

        // With an installed model a remote device gets it, even when a better download exists.
        var both = new[] { C("dl", CandidateAvailability.Catalogue, 0.99), C("here", CandidateAvailability.Installed, 0.4) };
        Assert.Equal("here", NegotiationMatcher.Match(Req(NegotiationQualities.Best), both, new MatchPolicy { InstalledOnly = true }).Selected!.ModelId);
    }

    [Fact]
    public void Allowed_list_filters_remote_candidates()
    {
        var list = new[] { C("a", CandidateAvailability.Installed, 0.9), C("b", CandidateAvailability.Installed, 0.5) };
        Assert.Equal("b", NegotiationMatcher.Match(Req(NegotiationQualities.Best), list,
            new MatchPolicy { InstalledOnly = true, AllowedModels = ["b"] }).Selected!.ModelId);
        Assert.Equal(NegotiationRefusalReasons.RemoteNotGranted, NegotiationMatcher.Match(Req(), list,
            new MatchPolicy { InstalledOnly = true, AllowedModels = ["zzz"] }).RefusalReason);
    }

    [Fact]
    public void Store_build_never_offers_a_download_its_licence_forbids_but_keeps_installed_files()
    {
        var blocked = new[] { C("nc", CandidateAvailability.Catalogue, 0.9, storeAllowed: false) };
        Assert.Equal(NegotiationRefusalReasons.LicenceDisallowedInStore,
            NegotiationMatcher.Match(Req(), blocked, new MatchPolicy { IsStoreBuild = true }).RefusalReason);
        Assert.Equal("nc", NegotiationMatcher.Match(Req(), blocked, new MatchPolicy { IsStoreBuild = false }).Selected!.ModelId);

        var installed = new[] { C("nc", CandidateAvailability.Installed, 0.9, storeAllowed: false) };
        Assert.Equal("nc", NegotiationMatcher.Match(Req(), installed, new MatchPolicy { IsStoreBuild = true }).Selected!.ModelId);
    }

    [Fact]
    public void Hardware_engine_and_offline_refusals()
    {
        Assert.Equal(NegotiationRefusalReasons.InsufficientMemory,
            NegotiationMatcher.Match(Req(), [C("x", CandidateAvailability.Catalogue, 0.9, fits: false)], new MatchPolicy()).RefusalReason);
        Assert.Equal(NegotiationRefusalReasons.EngineMissing,
            NegotiationMatcher.Match(Req(), [C("x", CandidateAvailability.Installed, 0.9, engine: false)], new MatchPolicy()).RefusalReason);
        Assert.Equal(NegotiationRefusalReasons.OfflineCatalogueUnavailable,
            NegotiationMatcher.Match(Req(), [], new MatchPolicy { CatalogueAvailable = false }).RefusalReason);
    }

    [Fact]
    public void Preferred_model_breaks_ties_but_never_beats_quality_under_best()
    {
        var list = new[] { C("a", CandidateAvailability.Installed, 0.7, tps: 30), C("b", CandidateAvailability.Installed, 0.7, tps: 30) };
        Assert.Equal("b", NegotiationMatcher.Match(Req(NegotiationQualities.Best, preferred: "b"), list, new MatchPolicy()).Selected!.ModelId);

        var better = new[] { C("a", CandidateAvailability.Installed, 0.9), C("b", CandidateAvailability.Installed, 0.7) };
        Assert.Equal("a", NegotiationMatcher.Match(Req(NegotiationQualities.Best, preferred: "b"), better, new MatchPolicy()).Selected!.ModelId);
    }

    [Fact]
    public void Fairness_cooldown_protects_a_fresh_load_from_equal_or_lower_ranks_only()
    {
        var t0 = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var fg = NegotiationFairness.ForegroundRank;
        Assert.True(NegotiationFairness.IsCooldownProtected(fg, t0, NegotiationFairness.BatchRank, t0.AddSeconds(10)));
        Assert.True(NegotiationFairness.IsCooldownProtected(fg, t0, fg, t0.AddSeconds(59)));
        Assert.False(NegotiationFairness.IsCooldownProtected(fg, t0, fg, t0.AddSeconds(61)));
        Assert.False(NegotiationFairness.IsCooldownProtected(NegotiationFairness.BatchRank, t0, fg, t0.AddSeconds(5))); // foreground beats batch
        Assert.False(NegotiationFairness.IsCooldownProtected(fg, t0, NegotiationFairness.OwnerRank, t0.AddSeconds(5))); // the owner always wins
        Assert.False(NegotiationFairness.IsCooldownProtected(fg, t0, null, t0.AddSeconds(5))); // plain requests ignore it

        Assert.Equal(NegotiationFairness.BatchRank, NegotiationFairness.RankOf(PriorityValues.Batch, false));
        Assert.Equal(NegotiationFairness.BackgroundRank, NegotiationFairness.RankOf(PriorityValues.Interactive, true));
        Assert.Equal(NegotiationFairness.ForegroundRank, NegotiationFairness.RankOf(PriorityValues.Interactive, false));
    }
}
