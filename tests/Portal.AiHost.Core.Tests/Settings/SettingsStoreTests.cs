using System.Text;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string[] FilesInDir() =>
        Directory.GetFiles(_dir.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        var store = HostSettingsFile.Create(_dir.Path);
        Assert.Equal(80, store.Load().MaxMemoryPercent);
        Assert.Equal(SettingsLoadState.Defaults, store.LoadState);

        HostSettings? changed = null;
        store.Changed += (_, s) => changed = s;
        store.Save(new HostSettings { MaxMemoryPercent = 60, Backend = "cpu" });
        Assert.Equal(60, changed!.MaxMemoryPercent);

        var reopened = HostSettingsFile.Create(_dir.Path);
        var loaded = reopened.Load();
        Assert.Equal(SettingsLoadState.Loaded, reopened.LoadState);
        Assert.Equal(60, loaded.MaxMemoryPercent);
        Assert.Equal("cpu", loaded.Backend);

        var json = JsonNode.Parse(File.ReadAllText(store.FilePath))!;
        Assert.Equal(1, json["schema_version"]!.GetValue<int>());
        Assert.Equal(60, json["settings"]!["max_memory_percent"]!.GetValue<int>());
    }

    [Fact]
    public void AKeyThatStandsThereTwiceIsADamagedFile()
    {
        const string Json = """{"schema_version":1,"settings":{},"settings":{}}""";
        File.WriteAllText(_dir.File(HostSettingsFile.FileName), Json);
        var store = HostSettingsFile.Create(_dir.Path);
        Assert.False(store.Load().SendCrashReports);
        Assert.Equal(SettingsLoadState.Corrupt, store.LoadState);
        Assert.Equal(Json, File.ReadAllText(store.LastBackupPath!));
    }

    [Fact]
    public void AKeyThatStandsThereTwiceDeeperDownIsADamagedFileToo()
    {
        File.WriteAllText(_dir.File(HostSettingsFile.FileName),
            """{"schema_version":1,"settings":{"remote":{"enabled":false,"enabled":true}}}""");
        var store = HostSettingsFile.Create(_dir.Path);
        Assert.False(store.Load().Remote.Enabled);
        Assert.Equal(SettingsLoadState.Corrupt, store.LoadState);
    }

    [Fact]
    public void AnExplicitNullReadsAsTheDefault()
    {
        File.WriteAllText(_dir.File(HostSettingsFile.FileName), """
            {"schema_version":1,"settings":{"send_crash_reports":true,"max_memory_percent":60,"mode":null,"remote":null,"media":null,
            "ease_off":null,"kinds":{"chat":null,"embedding":{"keep_loaded":true}},"previous_store_folders":[null,"C:\\old"]}}
            """);
        var store = HostSettingsFile.Create(_dir.Path);
        var s = store.Load();
        Assert.Equal(SettingsLoadState.Loaded, store.LoadState);
        Assert.Equal(60, s.MaxMemoryPercent);
        Assert.True(s.SendCrashReports);
        Assert.Equal(new HostSettings().Mode, s.Mode);
        Assert.False(s.Remote.Enabled);
        Assert.NotNull(s.Media);
        Assert.NotNull(s.EaseOff);
        Assert.Equal("embedding", Assert.Single(s.Kinds).Key);
        Assert.Equal(@"C:\old", Assert.Single(s.PreviousStoreFolders!));
    }

    [Fact]
    public void FailedWriteKeepsTheExistingFileAndLeavesNoTemp()
    {
        var target = _dir.File("state.json");
        File.WriteAllText(target, "original");
        File.WriteAllText(_dir.File("neighbour.txt"), "keep me");
        var before = FilesInDir();

        Assert.Throws<InvalidOperationException>(() => AtomicFile.Write(target, stream =>
        {
            stream.Write("partial"u8);
            throw new InvalidOperationException("disk full");
        }));

        Assert.Equal("original", File.ReadAllText(target));
        Assert.Equal("keep me", File.ReadAllText(_dir.File("neighbour.txt")));
        Assert.Equal(before, FilesInDir());
    }

    [Fact]
    public void AtomicWriteReplacesOnlyTheTarget()
    {
        var target = _dir.File("state.json");
        File.WriteAllText(target, "old");
        File.WriteAllText(_dir.File("state.json.bak"), "user backup");
        File.WriteAllText(_dir.File("other.pah-tmp"), "not ours");
        var before = FilesInDir();

        AtomicFile.WriteAllBytes(target, "new"u8);

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal("user backup", File.ReadAllText(_dir.File("state.json.bak")));
        Assert.Equal("not ours", File.ReadAllText(_dir.File("other.pah-tmp")));
        Assert.Equal(before, FilesInDir());
    }

    [Fact]
    public void ReadOnlyTargetIsNotReplacedAndTempIsRemoved()
    {
        var target = _dir.File("locked.json");
        File.WriteAllText(target, "original");
        var before = FilesInDir();
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<IOException>(() => AtomicFile.WriteAllBytes(target, "new"u8));
        }

        Assert.Equal("original", File.ReadAllText(target));
        Assert.Equal(before, FilesInDir());
    }

    [Fact]
    public void UniquePathNeverReturnsAnExistingFile()
    {
        File.WriteAllText(_dir.File("a.bak"), "1");
        File.WriteAllText(_dir.File("a (2).bak"), "2");
        Assert.Equal(_dir.File("a (3).bak"), AtomicFile.UniquePath(_dir.Path, "a.bak"));

        var copy = AtomicFile.CopyToUniqueBackup(_dir.File("a.bak"), "a.bak");
        Assert.Equal(_dir.File("a (3).bak"), copy);
        Assert.Equal("1", File.ReadAllText(_dir.File("a.bak")));
        Assert.Equal("2", File.ReadAllText(_dir.File("a (2).bak")));
    }

    [Fact]
    public void CorruptFileIsBackedUpAndKeptUntilSaved()
    {
        var store = HostSettingsFile.Create(_dir.Path);
        File.WriteAllText(store.FilePath, "{ not json");

        store.Load();
        Assert.Equal(SettingsLoadState.Corrupt, store.LoadState);
        Assert.Equal("{ not json", File.ReadAllText(store.LastBackupPath!));
        Assert.Equal("{ not json", File.ReadAllText(store.FilePath));

        // Reading the same damaged file again keeps the one copy; different damaged content gets its own copy and never overwrites the first.
        var first = store.LastBackupPath;
        store.Load();
        Assert.Equal(first, store.LastBackupPath);
        Assert.Single(Directory.GetFiles(_dir.Path, "*.corrupt*.bak"));
        File.WriteAllText(store.FilePath, "{ still not json");
        store.Load();
        Assert.NotEqual(first, store.LastBackupPath);
        Assert.True(File.Exists(first));
        Assert.Equal("{ not json", File.ReadAllText(first!));

        store.Save(new HostSettings());
        Assert.Equal(SettingsLoadState.Loaded, HostSettingsFile.Create(_dir.Path).Let(s => { s.Load(); return s.LoadState; }));
    }

    [Fact]
    public void NewerSchemaIsLeftUntouched()
    {
        var store = HostSettingsFile.Create(_dir.Path);
        const string newer = "{\"schema_version\":99,\"settings\":{\"future\":true}}";
        File.WriteAllText(store.FilePath, newer);

        store.Load();
        Assert.Equal(SettingsLoadState.NewerSchema, store.LoadState);
        Assert.Throws<InvalidOperationException>(() => store.Save(new HostSettings()));
        Assert.Equal(newer, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void MigrationBacksUpTheOldFileFirst()
    {
        var path = _dir.File("settings.json");
        const string v1 = "{\"schema_version\":1,\"settings\":{\"max_mem\":55}}";
        File.WriteAllText(path, v1);

        var store = new SettingsStore<HostSettings>(path,
            Portal.AiHost.Contracts.AiHostJsonContext.Default.HostSettings, 2, () => new HostSettings(), new RenameMigrator());
        var loaded = store.Load();

        Assert.Equal(SettingsLoadState.Migrated, store.LoadState);
        Assert.Equal(55, loaded.MaxMemoryPercent);
        Assert.Equal(v1, File.ReadAllText(store.LastBackupPath!, Encoding.UTF8));
        Assert.Equal(2, JsonNode.Parse(File.ReadAllText(path))!["schema_version"]!.GetValue<int>());
    }

    private sealed class RenameMigrator : ISettingsMigrator
    {
        public JsonNode Migrate(int fromVersion, JsonNode settings)
        {
            var obj = settings.AsObject();
            var value = obj["max_mem"]!.GetValue<int>();
            obj.Remove("max_mem");
            obj["max_memory_percent"] = value;
            return obj;
        }
    }

    [Fact]
    public void The_backup_comparison_survives_an_unreadable_older_backup_and_uses_the_bytes_already_read()
    {
        var path = Path.Combine(_dir.Path, "x.json");
        File.WriteAllText(path, "{ not json");
        var first = AtomicFile.CopyToUniqueBackupOnce(path, "x.corrupt.bak");

        // An older copy that cannot be opened must not stop the next start.
        using (new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var second = AtomicFile.CopyToUniqueBackupOnce(path, "x.corrupt.bak", System.Text.Encoding.UTF8.GetBytes("{ not json"));
            Assert.NotNull(second);
        }

        // The bytes that were parsed are the bytes compared, even if the file changed since.
        File.WriteAllText(path, "{ changed after parsing");
        var again = AtomicFile.CopyToUniqueBackupOnce(path, "x.corrupt.bak", System.Text.Encoding.UTF8.GetBytes("{ not json"));
        Assert.Equal("{ not json", File.ReadAllText(again));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"schema_version":1,"settings":null}""")]
    public void Damaged_settings_with_reports_off_fails_closed(string damaged)
    {
        var store = HostSettingsFile.Create(_dir.Path);
        store.Save(new HostSettings { SendCrashReports = false });
        File.WriteAllText(store.FilePath, damaged);

        var loaded = store.Load();

        Assert.Equal(SettingsLoadState.Corrupt, store.LoadState);
        Assert.False(loaded.SendCrashReports);
        Assert.False(store.Current.SendCrashReports);
    }

    [Fact]
    public void Unreadable_locked_settings_with_reports_off_fails_closed()
    {
        var store = HostSettingsFile.Create(_dir.Path);
        store.Save(new HostSettings { SendCrashReports = false });

        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var reopened = HostSettingsFile.Create(_dir.Path);
            var result = reopened.Load();
            Assert.Equal(SettingsLoadState.Unavailable, reopened.LoadState);
            Assert.False(result.SendCrashReports);
        }
    }

    [Fact]
    public void A_second_reader_loading_fine_does_not_let_the_locked_start_write_defaults()
    {
        var seed = HostSettingsFile.Create(_dir.Path);
        seed.Save(new HostSettings { SendCrashReports = false });
        var before = File.ReadAllText(seed.FilePath);

        HostSettingsFile.Create(_dir.Path).Load(); // nothing locked yet, so this one reads the real file
        var locked = HostSettingsFile.Create(_dir.Path);
        using (new FileStream(seed.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            locked.Load();
        }

        var other = HostSettingsFile.Create(_dir.Path);
        other.Load();
        Assert.Equal(SettingsLoadState.Loaded, other.LoadState);

        Assert.Throws<InvalidOperationException>(() => locked.Save(new HostSettings { SendCrashReports = true }));
        Assert.Equal(before, File.ReadAllText(seed.FilePath));
    }

    [Fact]
    public void Newer_schema_settings_fails_closed()
    {
        var store = HostSettingsFile.Create(_dir.Path);
        const string newer = """{"schema_version":99,"settings":{"send_crash_reports":true}}""";
        File.WriteAllText(store.FilePath, newer);

        var loaded = store.Load();

        Assert.Equal(SettingsLoadState.NewerSchema, store.LoadState);
        Assert.False(loaded.SendCrashReports);
        Assert.Equal(newer, File.ReadAllText(store.FilePath));
    }

    [Theory]
    [InlineData("""{"schema_version":1,"settings":{"max_memory_percent":60}}""", SettingsLoadState.Loaded)]
    [InlineData("""{"schema_version":1,"settings":{"send_crash_reports":null}}""", SettingsLoadState.Corrupt)]
    [InlineData("""{"schema_version":1,"settings":{"send_crash_reports":"invalid"}}""", SettingsLoadState.Corrupt)]
    public void Existing_settings_missing_crash_choice_fails_closed(string json, SettingsLoadState expectedState)
    {
        var store = HostSettingsFile.Create(_dir.Path);
        File.WriteAllText(store.FilePath, json);

        var loaded = store.Load();

        Assert.Equal(expectedState, store.LoadState);
        Assert.False(loaded.SendCrashReports);
        Assert.True(store.FailClosedTriggered);
    }

    [Fact]
    public void Fresh_install_without_settings_file_defaults_crash_reports_on()
    {
        var store = HostSettingsFile.Create(_dir.Path);
        var loaded = store.Load();

        Assert.Equal(SettingsLoadState.Defaults, store.LoadState);
        Assert.True(loaded.SendCrashReports);
        Assert.False(store.FailClosedTriggered);
    }
}

internal static class LetExtensions
{
    public static TOut Let<TIn, TOut>(this TIn value, Func<TIn, TOut> f) => f(value);
}
