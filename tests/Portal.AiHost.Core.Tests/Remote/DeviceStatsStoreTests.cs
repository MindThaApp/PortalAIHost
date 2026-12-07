using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Remote;

public sealed class DeviceStatsStoreTests : IDisposable
{
    private const string Dev = "dev_abc123";

    private readonly TempDir _dir = new();
    private readonly ManualTimeProvider _time = new();
    private readonly HashSet<string> _paired = new(StringComparer.Ordinal) { Dev, "dev_other" };

    public void Dispose() => _dir.Dispose();

    private DeviceStatsStore Create(TimeZoneInfo? zone = null) =>
        new(_dir.Path, _paired.Contains, _time, zone ?? TimeZoneInfo.Utc);

    private string StatsFolder => Path.Combine(_dir.Path, DeviceStatsStore.FolderName);

    [Theory]
    [InlineData("dev_a")]
    [InlineData("dev_ABC-xyz_09")]
    public void PathOf_valid_ids_map_into_the_stats_folder(string id)
    {
        var path = Create().PathOf(id);
        Assert.NotNull(path);
        Assert.Equal(Path.Combine(StatsFolder, id + ".json"), path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("dev_")]
    [InlineData("abc")]
    [InlineData("dev_..\\evil")]
    [InlineData("dev_../evil")]
    [InlineData("dev_a b")]
    [InlineData("dev_a.json")]
    [InlineData("DEV_abc")]
    public void PathOf_rejects_ids_that_could_point_elsewhere(string id) => Assert.Null(Create().PathOf(id));

    [Fact]
    public void PathOf_accepts_64_character_suffix_and_rejects_65()
    {
        var store = Create();
        Assert.NotNull(store.PathOf("dev_" + new string('a', 64)));
        Assert.Null(store.PathOf("dev_" + new string('a', 65)));
    }

    [Fact]
    public void PathOf_null_id_is_rejected_without_throwing() => Assert.Null(Create().PathOf(null!));

    [Fact]
    public void Constructor_validates_arguments()
    {
        Assert.Throws<ArgumentException>(() => new DeviceStatsStore("", _paired.Contains));
        Assert.Throws<ArgumentNullException>(() => new DeviceStatsStore(_dir.Path, null!));
    }

    [Fact]
    public void Unknown_device_has_zero_totals_and_empty_view()
    {
        var store = Create();
        Assert.Equal((0, 0L), store.TodayTotal(Dev));
        var view = store.View(Dev);
        Assert.Empty(view.Today);
        Assert.Empty(view.Last7Days);
        Assert.Null(view.LastRoute);
        Assert.Null(view.TokensPerSecond);
        Assert.Null(view.LatencyMs);
    }

    [Fact]
    public void BeginRequest_counts_per_app_and_sums_in_total()
    {
        var store = Create();
        store.BeginRequest(Dev, "chat");
        store.BeginRequest(Dev, "chat");
        store.BeginRequest(Dev, "ocr");

        Assert.Equal((3, 0L), store.TodayTotal(Dev));
        var view = store.View(Dev);
        Assert.Equal((2, 0L), view.Today["chat"]);
        Assert.Equal((1, 0L), view.Today["ocr"]);
    }

    [Fact]
    public void BeginRequest_is_in_memory_only_until_the_call_completes()
    {
        var store = Create();
        store.BeginRequest(Dev, "chat");
        Assert.False(File.Exists(store.PathOf(Dev)!));
    }

    [Fact]
    public void BeginRequest_with_invalid_id_is_ignored()
    {
        var store = Create();
        store.BeginRequest("../evil", "chat");
        Assert.Equal((0, 0L), store.TodayTotal("../evil"));
        Assert.False(Directory.Exists(StatsFolder));
    }

    [Fact]
    public void CompleteRequest_adds_tokens_and_saves_file()
    {
        var store = Create();
        store.BeginRequest(Dev, "chat");
        store.CompleteRequest(Dev, "chat", 120, "lan", "m1", "Model One", 42.5, 300);

        Assert.Equal((1, 120L), store.TodayTotal(Dev));
        Assert.True(File.Exists(store.PathOf(Dev)!));
    }

    [Fact]
    public void CompleteRequest_clamps_negative_tokens_to_zero()
    {
        var store = Create();
        store.CompleteRequest(Dev, "chat", 50, "lan", null, null, null, null);
        store.CompleteRequest(Dev, "chat", -500, "lan", null, null, null, null);
        Assert.Equal(50L, store.TodayTotal(Dev).Tokens);
    }

    [Fact]
    public void CompleteRequest_remembers_last_call_details()
    {
        var store = Create();
        store.CompleteRequest(Dev, "chat", 1, "relay", "m1", "Model One", 10.0, 250);
        var view = store.View(Dev);
        Assert.Equal("relay", view.LastRoute);
        Assert.Equal("m1", view.LastModel);
        Assert.Equal("Model One", view.LastModelName);
        Assert.Equal(10.0, view.TokensPerSecond);
        Assert.Equal(250, view.LatencyMs);
    }

    [Fact]
    public void CompleteRequest_keeps_previous_optional_values_when_new_ones_are_null()
    {
        var store = Create();
        store.CompleteRequest(Dev, "chat", 1, "lan", "m1", "Model One", 10.0, 250);
        store.CompleteRequest(Dev, "chat", 1, "relay", null, null, null, null);

        var view = store.View(Dev);
        Assert.Equal("relay", view.LastRoute);
        Assert.Equal("m1", view.LastModel);
        Assert.Equal("Model One", view.LastModelName);
        Assert.Equal(10.0, view.TokensPerSecond);
        Assert.Equal(250, view.LatencyMs);
    }

    [Fact]
    public void CompleteRequest_for_unpaired_device_writes_nothing()
    {
        var store = Create();
        _paired.Remove(Dev);
        store.CompleteRequest(Dev, "chat", 10, "lan", null, null, null, null);
        Assert.False(File.Exists(store.PathOf(Dev)!));
        Assert.Equal(0L, store.TodayTotal(Dev).Tokens);
    }

    [Fact]
    public void Stats_persist_across_store_instances()
    {
        var first = Create();
        first.BeginRequest(Dev, "chat");
        first.CompleteRequest(Dev, "chat", 77, "lan", "m1", null, null, null);

        var second = Create();
        Assert.Equal(77L, second.TodayTotal(Dev).Tokens);
        Assert.Equal("m1", second.View(Dev).LastModel);
    }

    [Fact]
    public void Devices_are_isolated_from_each_other()
    {
        var store = Create();
        store.CompleteRequest(Dev, "chat", 5, "lan", null, null, null, null);
        store.CompleteRequest("dev_other", "chat", 9, "lan", null, null, null, null);
        Assert.Equal(5L, store.TodayTotal(Dev).Tokens);
        Assert.Equal(9L, store.TodayTotal("dev_other").Tokens);
    }

    [Fact]
    public void Counts_reset_on_the_next_day_and_old_day_shows_in_bars()
    {
        var store = Create();
        store.BeginRequest(Dev, "chat");
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Equal((0, 0L), store.TodayTotal(Dev));

        store.BeginRequest(Dev, "chat");
        store.BeginRequest(Dev, "chat");
        var bars = store.View(Dev).Last7Days["chat"];
        Assert.Equal(DeviceStatsStore.DaysKept, bars.Length);
        Assert.Equal(1, bars[DeviceStatsStore.DaysKept - 2]);
        Assert.Equal(2, bars[DeviceStatsStore.DaysKept - 1]);
    }

    [Fact]
    public void Day_rolls_over_at_local_midnight_not_utc_midnight()
    {
        // Clock is 12:00 UTC; at UTC+13 that is 01:00 on the next local date.
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus13", TimeSpan.FromHours(13), "plus13", "plus13");
        var store = Create(zone);
        Assert.Equal(new DateOnly(2026, 11, 21), store.Today());
        Assert.Equal(new DateOnly(2026, 11, 20), Create().Today());
    }

    [Fact]
    public void Days_older_than_seven_are_dropped_when_a_new_day_is_added()
    {
        var store = Create();
        store.CompleteRequest(Dev, "chat", 1, "lan", null, null, null, null);
        _time.Advance(TimeSpan.FromDays(7));
        store.BeginRequest(Dev, "chat");

        // The first day is now 7 days back: outside the 7 kept, so it must not appear in the bars.
        var bars = store.View(Dev).Last7Days["chat"];
        Assert.Equal(1, bars.Sum());
        Assert.Equal(1, bars[DeviceStatsStore.DaysKept - 1]);
    }

    [Fact]
    public void Day_exactly_six_days_back_is_still_kept()
    {
        var store = Create();
        store.BeginRequest(Dev, "chat");
        _time.Advance(TimeSpan.FromDays(6));
        store.BeginRequest(Dev, "chat");
        var bars = store.View(Dev).Last7Days["chat"];
        Assert.Equal(1, bars[0]);
        Assert.Equal(1, bars[DeviceStatsStore.DaysKept - 1]);
    }

    [Fact]
    public void Corrupt_stats_file_starts_empty_and_is_replaced_on_next_save()
    {
        var store = Create();
        Directory.CreateDirectory(StatsFolder);
        File.WriteAllText(store.PathOf(Dev)!, "{ not json");

        Assert.Equal((0, 0L), store.TodayTotal(Dev));
        store.CompleteRequest(Dev, "chat", 4, "lan", null, null, null, null);

        var fresh = Create();
        Assert.Equal(4L, fresh.TodayTotal(Dev).Tokens);
    }

    [Fact]
    public void Non_date_day_keys_in_the_file_are_pruned_on_load()
    {
        var store = Create();
        Directory.CreateDirectory(StatsFolder);
        File.WriteAllText(store.PathOf(Dev)!,
            "{\"schema_version\":1,\"days\":{\"garbage\":{\"chat\":{\"requests\":5,\"tokens\":5}},\"2026-11-20\":{\"chat\":{\"requests\":2,\"tokens\":3}}}}");

        Assert.Equal((2, 3L), store.TodayTotal(Dev));
        Assert.Equal(2, store.View(Dev).Last7Days["chat"].Sum());
    }

    [Fact]
    public void Future_days_are_not_shown_in_the_view()
    {
        var store = Create();
        Directory.CreateDirectory(StatsFolder);
        File.WriteAllText(store.PathOf(Dev)!,
            "{\"schema_version\":1,\"days\":{\"2026-11-25\":{\"chat\":{\"requests\":9,\"tokens\":9}}}}");

        Assert.Empty(store.View(Dev).Last7Days);
    }

    [Fact]
    public void Delete_removes_only_that_devices_file()
    {
        var store = Create();
        store.CompleteRequest(Dev, "chat", 1, "lan", null, null, null, null);
        store.CompleteRequest("dev_other", "chat", 1, "lan", null, null, null, null);

        Assert.True(store.Delete(Dev));
        Assert.False(File.Exists(store.PathOf(Dev)!));
        Assert.True(File.Exists(store.PathOf("dev_other")!));
    }

    [Fact]
    public void Delete_returns_false_when_there_is_no_file_or_id_is_invalid()
    {
        var store = Create();
        Assert.False(store.Delete(Dev));
        Assert.False(store.Delete("..\\..\\x"));
    }

    [Fact]
    public void Delete_clears_cache_so_counts_start_over()
    {
        var store = Create();
        store.CompleteRequest(Dev, "chat", 30, "lan", null, null, null, null);
        store.Delete(Dev);
        Assert.Equal(0L, store.TodayTotal(Dev).Tokens);
    }

    [Fact]
    public void Saved_file_stores_counts_only_no_prompt_text()
    {
        var store = Create();
        store.CompleteRequest(Dev, "chat", 3, "lan", "m1", "Model One", 1.5, 10);
        var text = File.ReadAllText(store.PathOf(Dev)!);
        Assert.Contains("\"requests\"", text);
        Assert.Contains("\"tokens\"", text);
        Assert.DoesNotContain("prompt", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void No_temp_files_are_left_after_saving()
    {
        var store = Create();
        for (var i = 0; i < 5; i++)
        {
            store.CompleteRequest(Dev, "chat", 1, "lan", null, null, null, null);
        }

        Assert.Single(Directory.GetFiles(StatsFolder));
    }

    [Fact]
    public async Task Concurrent_requests_are_all_counted()
    {
        var store = Create();
        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => store.BeginRequest(Dev, "chat"))));
        Assert.Equal(50, store.TodayTotal(Dev).Requests);
    }
}
