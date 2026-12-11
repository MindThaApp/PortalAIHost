using System.Text.Json;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Dashboard;

public sealed class DashboardStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _dir.Dispose();

    private DashboardStore Create(DashboardLimits? limits = null, int retention = 90) =>
        new(_dir.Path, _time, TimeZoneInfo.Utc, limits, retention);

    private string Folder => Path.Combine(_dir.Path, DashboardStore.FolderName);

    private string DayFile(string day) => Path.Combine(Folder, day + ".json");

    private static DateOnly D(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd");

    [Fact]
    public void Flush_writes_the_day_file_and_a_new_store_continues_from_it()
    {
        using (var store = Create())
        {
            store.RecordRequest("chat", "qwen3-8b", 100, 50, 1000, 200, 200, 1200);
            store.Flush();
        }

        Assert.True(File.Exists(DayFile("2026-11-20")));
        using var again = Create();
        again.RecordRequest("chat", "qwen3-8b", 10, 5, 1000, null, null, 1000);
        var day = Assert.Single(again.ReadDays(D("2026-11-20"), D("2026-11-20")));
        var row = Assert.Single(day.Models);
        Assert.Equal(2, row.Requests);
        Assert.Equal(110, row.PromptTokens);
        Assert.Equal(55, row.CompletionTokens);
    }

    [Fact]
    public void Writes_are_debounced_and_dispose_flushes()
    {
        var store = Create();
        store.RecordServiceStart();
        store.Tick();
        Assert.False(File.Exists(DayFile("2026-11-20")));

        _time.Advance(TimeSpan.FromSeconds(31));
        store.Tick();
        Assert.True(File.Exists(DayFile("2026-11-20")));

        store.RecordRequest("chat", "m1", 1, 1, 100, null, null, 100);
        File.Delete(DayFile("2026-11-20")); // test cleanup of our own file only
        store.Dispose();
        Assert.True(File.Exists(DayFile("2026-11-20")));
    }

    [Fact]
    public void Uptime_counts_ticks_but_not_a_long_sleep()
    {
        using var store = Create();
        store.Tick();
        _time.Advance(TimeSpan.FromSeconds(5));
        store.Tick();
        _time.Advance(TimeSpan.FromHours(3)); // the PC slept
        store.Tick();
        var day = Assert.Single(store.ReadDays(D("2026-11-20"), D("2026-11-20")));
        Assert.Equal(305, day.UptimeSeconds);
    }

    [Fact]
    public void Local_midnight_starts_a_new_day_and_writes_the_old_one()
    {
        using var store = Create();
        store.RecordRequest("chat", "m1", 1, 1, 100, null, null, 100);
        _time.Advance(TimeSpan.FromHours(13)); // 01:00 next day
        store.RecordRequest("chat", "m1", 2, 2, 100, null, null, 100);

        Assert.True(File.Exists(DayFile("2026-11-20")));
        var days = store.ReadDays(D("2026-11-20"), D("2026-11-21"));
        Assert.Equal(["2026-11-20", "2026-11-21"], days.Select(d => d.Day));
        Assert.Equal(1, days[0].Models[0].Requests);
        Assert.Equal(1, days[1].Models[0].Requests);
    }

    [Fact]
    public void Retention_window_is_respected_and_foreign_files_stay()
    {
        Directory.CreateDirectory(Folder);
        // today is 2026-11-20; a 30 day window keeps 2026-10-22 .. 2026-11-20
        foreach (var name in new[] { "2026-10-21.json", "2026-10-22.json", "2026-11-19.json" })
        {
            File.WriteAllText(Path.Combine(Folder, name), "{}");
        }

        var foreign = new[] { "notes.json", "2026-10-01.json.bak", "readme.txt", "20261001.json" };
        foreach (var name in foreign)
        {
            File.WriteAllText(Path.Combine(Folder, name), "x");
        }

        using var store = Create(retention: 30);
        store.RecordServiceStart();

        Assert.False(File.Exists(DayFile("2026-10-21")));
        Assert.True(File.Exists(DayFile("2026-10-22")));
        Assert.True(File.Exists(DayFile("2026-11-19")));
        Assert.All(foreign, name => Assert.True(File.Exists(Path.Combine(Folder, name)), name));
    }

    [Fact]
    public void Retention_setter_clamps_and_prunes_at_once()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(DayFile("2026-09-01"), "{}"); // 80 days old
        using var store = Create(retention: 365);
        store.RecordServiceStart();
        Assert.True(File.Exists(DayFile("2026-09-01")));

        store.RetentionDays = 30;
        Assert.False(File.Exists(DayFile("2026-09-01")));
        store.RetentionDays = 7; // not a choice
        Assert.Equal(90, store.RetentionDays);
    }

    [Fact]
    public void Model_rows_are_capped_and_the_rest_share_other()
    {
        using var store = Create(new DashboardLimits { MaxModelRowsPerDay = 3 });
        for (var i = 0; i < 8; i++)
        {
            store.RecordRequest("chat", "model-" + i, 1, 1, 100, null, null, 100);
        }

        var day = Assert.Single(store.ReadDays(D("2026-11-20"), D("2026-11-20")));
        Assert.Equal(4, day.Models.Count);
        Assert.Equal(5, day.Models.Single(m => m.ModelId == "other").Requests);
    }

    [Fact]
    public void Day_file_bytes_are_capped_and_fewest_requests_go_first()
    {
        using var store = Create(new DashboardLimits { MaxDayFileBytes = 3000, MaxModelRowsPerDay = 500 });
        for (var i = 0; i < 100; i++)
        {
            for (var n = 0; n <= i; n++)
            {
                store.RecordRequest("chat", "model-" + i, 1, 1, 100, null, null, 100);
            }
        }

        store.Flush();
        var length = new FileInfo(DayFile("2026-11-20")).Length;
        Assert.InRange(length, 1, 3000);
        var written = JsonSerializer.Deserialize<DashboardDayFile>(File.ReadAllText(DayFile("2026-11-20")), JsonOptions)!;
        Assert.Contains(written.Models, m => m.ModelId == "model-99");
        Assert.DoesNotContain(written.Models, m => m.ModelId == "model-0");
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    [Fact]
    public void Folder_cap_drops_the_oldest_days_first_and_keeps_today()
    {
        Directory.CreateDirectory(Folder);
        foreach (var day in new[] { "2026-11-10", "2026-11-11", "2026-11-12" })
        {
            File.WriteAllBytes(DayFile(day), new byte[400]);
        }

        using var store = Create(new DashboardLimits { MaxFolderBytes = 900 });
        store.RecordRequest("chat", "m1", 1, 1, 100, null, null, 100);
        store.Flush();

        Assert.False(File.Exists(DayFile("2026-11-10")));
        Assert.True(File.Exists(DayFile("2026-11-20")));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    public void A_corrupt_day_file_is_skipped_and_replaced_without_throwing(string content)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(DayFile("2026-11-20"), content);
        File.WriteAllText(DayFile("2026-11-19"), content);

        using var store = Create();
        store.RecordRequest("chat", "m1", 1, 1, 100, null, null, 100);
        var days = store.ReadDays(D("2026-11-19"), D("2026-11-20"));
        Assert.Equal(["2026-11-20"], days.Select(d => d.Day)); // the corrupt older day is skipped
        Assert.Equal(1, days[0].Models[0].Requests);

        store.Flush();
        var rewritten = JsonSerializer.Deserialize<DashboardDayFile>(File.ReadAllText(DayFile("2026-11-20")), JsonOptions);
        Assert.Equal(1, rewritten!.Models[0].Requests);
    }

    [Fact]
    public void An_oversized_day_file_is_treated_as_unreadable()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(DayFile("2026-11-20"), new byte[2000]);
        using var store = Create(new DashboardLimits { MaxReadBytes = 1000 });
        store.RecordRequest("chat", "m1", 1, 1, 100, null, null, 100);
        Assert.Equal(1, store.ReadDays(D("2026-11-20"), D("2026-11-20"))[0].Models[0].Requests);
    }

    [Fact]
    public void A_hand_edited_file_is_forced_back_inside_the_rules()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(DayFile("2026-11-19"), """
            { "schema_version": 1, "day": "wrong", "models": [
              { "model_id": "tell me about my medical history", "kind": "write my essay", "requests": -5,
                "error_codes": { "Please summarise this contract": 3, "rate_limited": 2 } } ] }
            """);
        using var store = Create();
        var day = Assert.Single(store.ReadDays(D("2026-11-19"), D("2026-11-19")));
        Assert.Equal("2026-11-19", day.Day);
        var row = Assert.Single(day.Models);
        Assert.Equal("other", row.ModelId);
        Assert.Equal("other", row.Kind);
        Assert.Equal(0, row.Requests);
        Assert.Equal(["rate_limited", "unknown_error"], row.ErrorCodes.Keys.Order());
    }

    [Fact]
    public void Clear_removes_only_own_day_files()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(DayFile("2026-11-18"), "{}");
        File.WriteAllText(DayFile("2026-11-19"), "{}");
        var untouched = new[] { "notes.json", "2026-11-19.json.bak", "readme.txt", "settings.json" };
        foreach (var name in untouched)
        {
            File.WriteAllText(Path.Combine(Folder, name), "keep");
        }

        // a folder that looks like a day file, with a matching file inside: no recursion, never deleted
        var lookalike = Path.Combine(Folder, "2026-11-17.json");
        Directory.CreateDirectory(lookalike);
        File.WriteAllText(Path.Combine(lookalike, "2026-11-16.json"), "keep");
        // neighbours the clear must never touch
        File.WriteAllText(Path.Combine(_dir.Path, "cloud-price-estimates.json"), "prices");
        File.WriteAllText(Path.Combine(_dir.Path, "settings.json"), "settings");
        Directory.CreateDirectory(Path.Combine(_dir.Path, "device-stats"));
        File.WriteAllText(Path.Combine(_dir.Path, "device-stats", "2026-11-19.json"), "devices");
        Directory.CreateDirectory(Path.Combine(_dir.Path, "models"));
        File.WriteAllText(Path.Combine(_dir.Path, "models", "m.gguf"), "model");

        using var store = Create();
        store.RecordRequest("chat", "m1", 1, 1, 100, null, null, 100);
        store.Flush();
        Assert.Equal(3, store.Clear()); // 2 old days + today's file

        Assert.False(File.Exists(DayFile("2026-11-18")));
        Assert.False(File.Exists(DayFile("2026-11-19")));
        Assert.False(File.Exists(DayFile("2026-11-20")));
        Assert.All(untouched, name => Assert.Equal("keep", File.ReadAllText(Path.Combine(Folder, name))));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(lookalike, "2026-11-16.json")));
        Assert.Equal("prices", File.ReadAllText(Path.Combine(_dir.Path, "cloud-price-estimates.json")));
        Assert.Equal("settings", File.ReadAllText(Path.Combine(_dir.Path, "settings.json")));
        Assert.Equal("devices", File.ReadAllText(Path.Combine(_dir.Path, "device-stats", "2026-11-19.json")));
        Assert.Equal("model", File.ReadAllText(Path.Combine(_dir.Path, "models", "m.gguf")));

        // today's numbers restart empty
        Assert.Empty(store.ReadDays(D("2026-11-20"), D("2026-11-20"))[0].Models);
    }

    [Fact]
    public void Clear_ignores_a_symbolic_link_named_like_a_day_file()
    {
        Directory.CreateDirectory(Folder);
        var outside = Path.Combine(_dir.Path, "outside.json");
        File.WriteAllText(outside, "precious");
        try
        {
            File.CreateSymbolicLink(DayFile("2026-11-18"), outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Symbolic links need developer mode or elevation on this machine.");
        }

        using var store = Create();
        Assert.Equal(0, store.Clear());
        Assert.Equal("precious", File.ReadAllText(outside));
        Assert.True(new FileInfo(DayFile("2026-11-18")).Exists);
        // a retention pass over the link must not delete through it either
        store.RetentionDays = 30;
        Assert.Equal("precious", File.ReadAllText(outside));
    }

    [Fact]
    public void A_linked_stats_folder_is_never_read_written_or_cleared()
    {
        var target = Path.Combine(_dir.Path, "elsewhere");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "2026-11-18.json"), "{}");
        try
        {
            Directory.CreateSymbolicLink(Folder, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Symbolic links need developer mode or elevation on this machine.");
        }

        using var store = Create();
        store.RecordRequest("chat", "m1", 1, 1, 100, null, null, 100);
        store.Flush();
        Assert.Equal(0, store.Clear());
        Assert.Equal(["2026-11-18.json"], Directory.GetFiles(target).Select(Path.GetFileName));
    }

    [Fact]
    public void Concurrent_writers_do_not_lose_counts()
    {
        using var store = Create();
        Parallel.For(0, 8, _ =>
        {
            for (var i = 0; i < 500; i++)
            {
                store.RecordRequest("chat", "m1", 2, 3, 100, null, null, 10);
                store.RecordMemory("chat", "m1", 100 + i, 200 + i);
                store.RecordIdleUnload("chat", "m1", i);
                store.RecordError("chat", "m1", "rate_limited");
                if (i % 100 == 0)
                {
                    store.Tick();
                    store.ReadDays(D("2026-11-20"), D("2026-11-20"));
                }
            }
        });

        var row = Assert.Single(Assert.Single(store.ReadDays(D("2026-11-20"), D("2026-11-20"))).Models);
        Assert.Equal(4000, row.Requests);
        Assert.Equal(8000, row.PromptTokens);
        Assert.Equal(12000, row.CompletionTokens);
        Assert.Equal(4000, row.IdleUnloads);
        Assert.Equal(4000, row.RequestErrors);
        Assert.Equal(599, row.RamPeakBytes);
        Assert.Equal(32, row.IdleLagSamples.Count);
    }

    [Fact]
    public void Invalid_inputs_never_produce_negative_or_non_finite_values()
    {
        using var store = Create();
        store.RecordRequest("chat", "m1", -5, -5, -1, -1, -1, -1);
        store.RecordMemory("chat", "m1", -1, -1);
        store.RecordGenerationJob("image", "sd-1.5", 20, -5, -5, -1, double.NaN);
        store.RecordAudioJob("speech", "voice-1", -10, double.PositiveInfinity);
        store.RecordGpuTemperature("chat", "m1", 0);
        store.RecordGpuTemperature("chat", "m1", -4);
        store.RecordGpuTemperature("chat", "m1", 900);
        var rows = store.ReadDays(D("2026-11-20"), D("2026-11-20"))[0].Models;
        Assert.All(rows, r =>
        {
            Assert.True(r.PromptTokens >= 0 && r.CompletionTokens >= 0 && r.RamLastBytes >= 0 && r.StepsDone >= 0);
            Assert.True(double.IsFinite(r.VideoSecondsCompleted) && double.IsFinite(r.AudioSecondsTotal));
            Assert.Null(r.GpuTempPeakC);
        });
    }

    [Fact]
    public void Snapshot_speeds_are_weighted_and_unknown_stays_null()
    {
        using var store = Create();
        store.RecordRequest("chat", "m1", 100, 100, 2000, 500, 500, 2500); // 50 tok/s gen, 200 tok/s prompt
        store.RecordRequest("chat", "m1", 100, 300, 2000, null, null, 2000); // 150 tok/s gen, no prompt speed
        store.RecordRequest("chat", "m2", 10, 10, 10, 10, null, 10); // under 50 ms: speeds unknown
        store.RecordGenerationJob("image", "sd-1.5", 20, 10_000, 12_000, 1, 0);
        store.RecordAudioJob("speech", "voice-1", 2000, 8);
        store.RecordAudioJob("speech", "voice-1", 500, 0); // zero audio: no rtf, no division by zero

        var days = store.ReadDays(D("2026-11-20"), D("2026-11-20"));
        var snap = DashboardAggregator.Build(days, DashboardRanges.Last7Days, null, _time.GetUtcNow(), 90, store.StartedAtUtc,
            new CloudPriceLoad(false, true, null, false, null), new DashboardLive());

        var m1 = snap.Models.Single(m => m.ModelId == "m1");
        Assert.Equal(100.0, m1.GenTokensPerSecond); // 400 tokens over 4 s
        Assert.Equal(200.0, m1.PromptTokensPerSecond);
        Assert.Equal(500.0, m1.TtftMs);
        var m2 = snap.Models.Single(m => m.ModelId == "m2");
        Assert.Null(m2.GenTokensPerSecond);
        Assert.Null(m2.PromptTokensPerSecond);
        Assert.Null(m2.TtftMs);
        var image = snap.Models.Single(m => m.ModelId == "sd-1.5");
        Assert.Equal(0.5, image.SecPerStep);
        Assert.Equal(12000.0, image.TotalRenderMs);
        var voice = snap.Models.Single(m => m.ModelId == "voice-1");
        Assert.Equal(0.25, voice.Rtf); // 2 s of work for 8 s of audio
        Assert.Equal(8.0, voice.AudioSecondsTotal);
        Assert.Null(snap.Live.GpuTempC);
    }

    [Fact]
    public void Idle_unload_median_max_and_error_codes_aggregate()
    {
        using var store = Create();
        foreach (var lag in new long[] { 100, 300, 200 })
        {
            store.RecordIdleUnload("chat", "m1", lag);
        }

        store.RecordRequest("chat", "m1", 1, 0, null, null, null, 0, "rate_limited");
        store.RecordRequest("chat", "m1", 1, 0, null, null, null, 0, "rate_limited");
        store.RecordError("chat", "m1", "engine_error");
        store.RecordEngineCrash("chat", "m1");
        store.RecordEngineRetry("chat", "m1");
        store.RecordBackendFallback("chat", "m1");

        var days = store.ReadDays(D("2026-11-20"), D("2026-11-20"));
        var row = DashboardAggregator.Build(days, "24h", "m1", _time.GetUtcNow(), 90, store.StartedAtUtc,
            new CloudPriceLoad(false, true, null, false, null), new DashboardLive()).Models.Single();
        Assert.Equal(3, row.IdleUnloadCount);
        Assert.Equal(200, row.IdleUnloadMedianLagMs);
        Assert.Equal(300, row.IdleUnloadMaxLagMs);
        Assert.Equal(3, row.RequestErrorCount);
        Assert.Equal(2, row.ErrorCodes["rate_limited"]);
        Assert.Equal(1, row.ErrorCodes["engine_error"]);
        Assert.Equal(1, row.EngineCrashCount);
        Assert.Equal(1, row.EngineRetryCount);
        Assert.Equal(1, row.BackendFallbackCount);
    }

    [Theory]
    [InlineData("24h", 1)]
    [InlineData("7d", 7)]
    [InlineData("30d", 30)]
    [InlineData("all", 90)]
    [InlineData("nonsense", 7)]
    public void Ranges_cover_the_expected_days(string range, int expectedDays)
    {
        var (from, to) = DashboardAggregator.RangeOf(DashboardAggregator.NormalizeRange(range), D("2026-11-20"), 90);
        Assert.Equal(expectedDays, to.DayNumber - from.DayNumber + 1);
    }
}
