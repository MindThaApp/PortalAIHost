using Portal.AiHost.CrashReports;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.Tests;

public class AppStateStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "PortalAIHost.App.Tests-" + Guid.NewGuid().ToString("N"));

    public AppStateStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        // Only the folder this test created is removed.
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Remembers_first_run_and_writes_only_its_own_file()
    {
        var other = Path.Combine(_dir, "user-file.txt");
        File.WriteAllText(other, "keep me");
        var store = new AppStateStore(_dir);
        Assert.False(store.FirstRunDone);
        store.MarkFirstRunDone();
        Assert.True(new AppStateStore(_dir).FirstRunDone);
        Assert.Equal("keep me", File.ReadAllText(other));
        Assert.Equal(new[] { AppStateStore.FileName, "user-file.txt" }, Directory.GetFiles(_dir).Select(Path.GetFileName).Order().ToArray());
    }

    [Fact]
    public void Remembers_appearance_and_the_version_whose_news_was_shown()
    {
        var store = new AppStateStore(_dir);
        Assert.Equal(AppearancePrefs.Default, store.Appearance);
        Assert.Null(store.LastSeenVersion);
        var prefs = new AppearancePrefs { Theme = ThemeChoice.Dark, Corners = CornerChoice.ExtraRound, TextStep = 2 };
        store.SaveAppearance(prefs);
        store.MarkVersionSeen("1.0");
        store.MarkFirstRunDone();
        var again = new AppStateStore(_dir);
        Assert.Equal(prefs, again.Appearance);
        Assert.Equal("1.0", again.LastSeenVersion);
        Assert.True(again.FirstRunDone);
    }

    [Fact]
    public void An_older_file_with_only_the_first_run_flag_still_reads()
    {
        File.WriteAllText(Path.Combine(_dir, AppStateStore.FileName), "{\"firstRunDone\":true}");
        var store = new AppStateStore(_dir);
        Assert.True(store.FirstRunDone);
        Assert.Equal(AppearancePrefs.Default, store.Appearance);
    }

    [Fact]
    public void A_damaged_file_reads_as_not_done_and_is_not_deleted()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        File.WriteAllText(path, "{not json");
        Assert.False(new AppStateStore(_dir).FirstRunDone);
        Assert.Equal("{not json", File.ReadAllText(path));
    }

    [Fact]
    public void A_folder_that_cannot_be_created_does_not_throw()
    {
        var blocker = Path.Combine(_dir, "blocker");
        File.WriteAllText(blocker, "x");
        var store = new AppStateStore(Path.Combine(blocker, "sub"));
        store.MarkFirstRunDone();
        Assert.True(store.FirstRunDone);
        Assert.Equal("x", File.ReadAllText(blocker));
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Damaged_app_state_with_reports_off_fails_closed_and_stays_untouched(string damaged)
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        File.WriteAllText(path, """{"FirstRunDone":true,"SendCrashReports":false}""");
        File.WriteAllText(path, damaged);

        var store = new AppStateStore(_dir);

        Assert.False(store.SendCrashReports);
        Assert.True(store.CrashReportsReadFailed);
        Assert.Equal(damaged, File.ReadAllText(path));

        var initCalls = 0;
        CrashReporting.ApplyEnabled(store.SendCrashReports, available: true, () => { initCalls++; return null; }, _ => { });
        Assert.Equal(0, initCalls);
    }

    [Fact]
    public void Locked_app_state_with_reports_off_fails_closed()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        File.WriteAllText(path, """{"FirstRunDone":true,"SendCrashReports":false}""");
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        var store = new AppStateStore(_dir);

        Assert.False(store.SendCrashReports);
        Assert.True(store.CrashReportsReadFailed);
    }

    [Fact]
    public void A_locked_start_followed_by_one_change_never_writes_defaults_over_the_other_values()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        const string original = """{"SchemaVersion":1,"FirstRunDone":true,"Appearance":{"Theme":"Dark","Material":"Solid"},"LastSeenVersion":"1.0.9","SendCrashReports":true,"Language":"de-DE","ModelProfiles":{"chat":"Fast"}}""";
        File.WriteAllText(path, original);
        AppStateStore store;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store = new AppStateStore(_dir);
        }

        // The lock is gone; the user changes ONE setting in the running app.
        store.MarkVersionSeen("1.0.14");

        var after = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var before = System.Text.Json.Nodes.JsonNode.Parse(original)!.AsObject();
        foreach (var (key, value) in before)
        {
            if (key == "LastSeenVersion") continue;
            var got = after.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
            Assert.True(got is not null && got.ToJsonString().Contains(value!.ToJsonString().Trim('{', '}').Split(',')[0].Trim('"')),
                $"'{key}' was overwritten: now {got?.ToJsonString() ?? "missing"}, was {value!.ToJsonString()}");
        }
    }

    [Fact]
    public void A_file_that_is_still_locked_is_not_written_at_all()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        const string original = """{"SchemaVersion":1,"FirstRunDone":true,"Language":"de-DE"}""";
        File.WriteAllText(path, original);
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var store = new AppStateStore(_dir);

        store.SaveLanguage("fr-FR");
        store.MarkVersionSeen("1.0.14");

        held.Dispose();
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Equal(new[] { AppStateStore.FileName }, Directory.GetFiles(_dir).Select(Path.GetFileName).ToArray());
    }

    [Fact]
    public void A_second_reader_loading_fine_does_not_make_the_locked_start_write_defaults()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        const string original = """{"SchemaVersion":1,"FirstRunDone":true,"Language":"de-DE","SendCrashReports":false}""";
        File.WriteAllText(path, original);
        AppStateStore locked;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            locked = new AppStateStore(_dir);
        }

        var other = new AppStateStore(_dir); // another component reads the file successfully
        Assert.True(other.FirstRunDone);

        locked.MarkVersionSeen("1.0.14");

        var again = new AppStateStore(_dir);
        Assert.True(again.FirstRunDone);
        Assert.Equal("de-DE", again.Language);
        Assert.False(again.SendCrashReports);
        Assert.Equal("1.0.14", again.LastSeenVersion);
    }

    [Fact]
    public void A_refused_save_says_so_and_an_opt_out_still_applies_to_this_run()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        const string original = """{"SchemaVersion":1,"FirstRunDone":true,"SendCrashReports":true}""";
        File.WriteAllText(path, original);
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var store = new AppStateStore(_dir);
        var raised = 0;
        store.SaveRefusedChanged += () => raised++;

        store.SaveSendCrashReports(false);

        Assert.True(store.SaveRefused);
        Assert.Equal(1, raised);
        Assert.False(store.SendCrashReports);

        held.Dispose();
        store.SaveLanguage("fr-FR");
        Assert.False(store.SaveRefused);
        Assert.Equal(2, raised);
        var reloaded = new AppStateStore(_dir);
        Assert.Equal("fr-FR", reloaded.Language);
        Assert.False(reloaded.SendCrashReports);
        Assert.False(reloaded.CrashReportsReadFailed);
    }

    [Fact]
    public void A_damaged_file_is_not_written_over_when_its_backup_cannot_be_made()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        const string damaged = "{ this is not json";
        File.WriteAllText(path, damaged);
        var store = new AppStateStore(_dir, _ => throw new IOException("disk full"));

        store.SaveLanguage("fr-FR");

        Assert.Equal(damaged, File.ReadAllText(path));
        Assert.True(store.SaveRefused);
        Assert.Equal(new[] { AppStateStore.FileName }, Directory.GetFiles(_dir).Select(Path.GetFileName).ToArray());

        // Once a backup works, the next change is written and the damaged copy is kept aside.
        var again = new AppStateStore(_dir);
        again.SaveLanguage("fr-FR");
        Assert.Equal("fr-FR", new AppStateStore(_dir).Language);
        Assert.Contains(Directory.GetFiles(_dir), f => Path.GetFileName(f).StartsWith("app-state.corrupt", StringComparison.Ordinal));
    }

    [Fact]
    public void Newer_schema_app_state_fails_closed_and_is_not_overwritten()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        const string newer = """{"SchemaVersion":99,"FirstRunDone":true,"SendCrashReports":true}""";
        File.WriteAllText(path, newer);

        var store = new AppStateStore(_dir);

        Assert.False(store.SendCrashReports);
        Assert.True(store.CrashReportsReadFailed);
        store.SaveSendCrashReports(true);
        Assert.False(store.CrashReportsReadFailed);
        Assert.Equal(newer, File.ReadAllText(path));
    }

    [Theory]
    [InlineData("""{"FirstRunDone":true}""")]
    [InlineData("""{"FirstRunDone":true,"SendCrashReports":null}""")]
    [InlineData("""{"FirstRunDone":true,"SendCrashReports":"invalid"}""")]
    public void Existing_app_state_missing_crash_choice_fails_closed(string json)
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        File.WriteAllText(path, json);

        var store = new AppStateStore(_dir);

        Assert.False(store.SendCrashReports);
        Assert.True(store.CrashReportsReadFailed);
    }

    [Fact]
    public void Saving_another_setting_while_crash_choice_is_unreadable_keeps_crash_reports_off_and_backs_up_corrupt_file()
    {
        var path = Path.Combine(_dir, AppStateStore.FileName);
        File.WriteAllText(path, "{not json");

        var store = new AppStateStore(_dir);
        Assert.True(store.CrashReportsReadFailed);
        store.MarkFirstRunDone();

        var reloaded = new AppStateStore(_dir);
        Assert.True(reloaded.FirstRunDone);
        Assert.False(reloaded.SendCrashReports);
        Assert.True(reloaded.CrashReportsReadFailed);
        Assert.Single(Directory.GetFiles(_dir, "app-state.corrupt*.bak"));

        reloaded.SaveSendCrashReports(true);
        var chosen = new AppStateStore(_dir);
        Assert.True(chosen.SendCrashReports);
        Assert.False(chosen.CrashReportsReadFailed);
    }

    [Fact]
    public void Fresh_app_state_defaults_crash_reports_on()
    {
        var store = new AppStateStore(_dir);
        Assert.True(store.SendCrashReports);
        Assert.False(store.CrashReportsReadFailed);
    }
}

public class TextTests
{
    [Fact]
    public void Pseudo_loc_keeps_placeholders_and_grows_text()
    {
        var p = PseudoLoc.Convert("Allow {0} now");
        Assert.Contains("{0}", p);
        Assert.StartsWith("[", p);
        Assert.EndsWith("]", p);
        Assert.True(p.Length > "Allow {0} now".Length * 1.3);
        Assert.DoesNotContain("Allow", p);
    }

    [Fact]
    public void Sizes_and_stars_read_plainly()
    {
        Assert.Equal("9 GB", Fmt.Bytes(9L * 1024 * 1024 * 1024));
        Assert.Equal("100 MB", Fmt.Bytes(100L * 1024 * 1024));
        Assert.Equal("★★★★☆", Fmt.Stars(4.2));
        Assert.Equal(3.5, Fmt.StarScale(70));
        Assert.Equal(5, Fmt.StarScale(250));
        string? Env(string n) => n switch
        {
            "LOCALAPPDATA" => @"C:\Users\sam\AppData\Local",
            "USERPROFILE" => @"C:\Users\sam",
            _ => null,
        };
        Assert.Equal(@"%LOCALAPPDATA%\Portal AI Host\models", Fmt.PrivatePath(@"C:\Users\sam\AppData\Local\Portal AI Host\models", Env));
        Assert.Equal(@"%USERPROFILE%\Models", Fmt.PrivatePath(@"c:\users\SAM\Models", Env));
        Assert.Equal(@"D:\Models", Fmt.PrivatePath(@"D:\Models", Env));
        Assert.Equal(@"C:\Users\samantha\x", Fmt.PrivatePath(@"C:\Users\samantha\x", Env));
    }
}
