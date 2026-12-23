using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Core.Settings;

/// <summary>Upgrades the settings object of an older schema version to the next one.</summary>
public interface ISettingsMigrator
{
    /// <summary>Returns the settings of version <paramref name="fromVersion"/> + 1.</summary>
    JsonNode Migrate(int fromVersion, JsonNode settings);
}

/// <summary>How the last load went, for the UI and logs.</summary>
public enum SettingsLoadState
{
    /// <summary>No file yet; defaults in use.</summary>
    Defaults,
    Loaded,

    /// <summary>An older schema was migrated; the old file was backed up first.</summary>
    Migrated,

    /// <summary>The file could not be read; it was backed up and defaults are in use.</summary>
    Corrupt,

    /// <summary>The file is from a newer host. It is left untouched and saving is refused.</summary>
    NewerSchema,

    /// <summary>The file exists but could not be opened (locked). Defaults in use, saving is refused.</summary>
    Unavailable,
}

/// <summary>
/// Typed settings file: <c>{"schema_version":N,"settings":{...}}</c>. Writes are atomic (temp, flush,
/// replace); the existing file is never truncated first. Before a migration or when the file is unreadable,
/// a copy is kept under a unique name (never overwriting an earlier backup).
/// </summary>
public sealed class SettingsStore<T>
    where T : class
{
    private readonly string _path;
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly Func<T> _defaults;
    private readonly ISettingsMigrator? _migrator;
    private readonly Func<T, SettingsLoadState, JsonObject?, bool>? _postLoad;
    private readonly Lock _gate = new();
    private T _current;

    public SettingsStore(string path, JsonTypeInfo<T> typeInfo, int schemaVersion, Func<T> defaults,
        ISettingsMigrator? migrator = null, Func<T, SettingsLoadState, JsonObject?, bool>? postLoad = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(schemaVersion, 1);
        _path = Path.GetFullPath(path);
        _typeInfo = typeInfo;
        SchemaVersion = schemaVersion;
        _defaults = defaults;
        _migrator = migrator;
        _postLoad = postLoad;
        _current = defaults();
    }

    /// <summary>A key that stands there twice makes the file damaged: the reader would silently use only the last one.</summary>
    private static readonly JsonDocumentOptions NoDuplicates = new() { AllowDuplicateProperties = false };

    public int SchemaVersion { get; }

    /// <summary>How often a read is tried when the file is locked, before the store reports Unavailable.</summary>
    public int ReadAttempts { get; init; } = 3;

    public TimeSpan ReadRetryDelay { get; init; } = TimeSpan.FromMilliseconds(50);

    public string FilePath => _path;

    public SettingsLoadState LoadState { get; private set; } = SettingsLoadState.Defaults;

    /// <summary>True when loading fell back to a safe state (unreadable, damaged, newer schema, or missing safety value).</summary>
    public bool FailClosedTriggered { get; private set; }

    /// <summary>Path of the backup made by the last load, if any.</summary>
    public string? LastBackupPath { get; private set; }

    public T Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public event EventHandler<T>? Changed;

    /// <summary>Reads the file (or defaults). Never deletes or rewrites the user's file on its own.</summary>
    public T Load()
    {
        lock (_gate)
        {
            LastBackupPath = null;
            if (!File.Exists(_path))
            {
                LoadState = SettingsLoadState.Defaults;
                _current = _defaults();
                FailClosedTriggered = _postLoad?.Invoke(_current, LoadState, null) ?? false;
                return _current;
            }

            byte[]? raw = null;
            for (var attempt = 1; raw is null && attempt <= Math.Max(1, ReadAttempts); attempt++)
            {
                try
                {
                    raw = File.ReadAllBytes(_path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt < ReadAttempts && ReadRetryDelay > TimeSpan.Zero)
                    {
                        Thread.Sleep(ReadRetryDelay);
                    }
                }
            }

            if (raw is null)
            {
                // Locked or unreadable: use defaults in memory, refuse to save over the file.
                LoadState = SettingsLoadState.Unavailable;
                _current = _defaults();
                FailClosedTriggered = _postLoad?.Invoke(_current, LoadState, null) ?? true;
                return _current;
            }

            try
            {
                var root = JsonNode.Parse(raw, documentOptions: NoDuplicates) as JsonObject ?? throw new JsonException("Not an object.");
                var version = root["schema_version"]?.GetValue<int>() ?? throw new JsonException("No schema_version.");
                var settings = root["settings"] as JsonObject ?? throw new JsonException("No settings object.");

                if (version > SchemaVersion)
                {
                    LoadState = SettingsLoadState.NewerSchema;
                    _current = _defaults();
                    FailClosedTriggered = _postLoad?.Invoke(_current, LoadState, settings) ?? true;
                    return _current;
                }

                if (version < SchemaVersion)
                {
                    if (_migrator is null || version < 1)
                    {
                        throw new JsonException("No migration path.");
                    }

                    LastBackupPath = AtomicFile.CopyToUniqueBackup(_path,
                        Path.GetFileNameWithoutExtension(_path) + $".v{version}.bak");
                    JsonNode migratedNode = settings;
                    for (var v = version; v < SchemaVersion; v++)
                    {
                        migratedNode = _migrator.Migrate(v, migratedNode);
                    }

                    var migratedObj = migratedNode as JsonObject ?? throw new JsonException("Migrated settings is not an object.");
                    _current = migratedObj.Deserialize(_typeInfo) ?? _defaults();
                    LoadState = SettingsLoadState.Migrated;
                    FailClosedTriggered = _postLoad?.Invoke(_current, LoadState, migratedObj) ?? false;
                    WriteLocked(_current);
                    return _current;
                }

                _current = settings.Deserialize(_typeInfo) ?? _defaults();
                LoadState = SettingsLoadState.Loaded;
                FailClosedTriggered = _postLoad?.Invoke(_current, LoadState, settings) ?? false;
                return _current;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException) // the last: a key that stands there twice
            {
                // Keep the unreadable file as a backup before anything can later replace it.
                try
                {
                    LastBackupPath = AtomicFile.CopyToUniqueBackupOnce(_path,
                        Path.GetFileNameWithoutExtension(_path) + ".corrupt.bak", raw);
                }
                catch (Exception copyFailed) when (copyFailed is IOException or UnauthorizedAccessException)
                {
                    LastBackupPath = null; // no copy could be made: tried again before the first save
                }
                LoadState = SettingsLoadState.Corrupt;
                _current = _defaults();
                FailClosedTriggered = _postLoad?.Invoke(_current, LoadState, null) ?? true;
                return _current;
            }
        }
    }

    /// <summary>Saves atomically. Throws InvalidOperationException when the file belongs to a newer schema.</summary>
    public void Save(T settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            if (LoadState is SettingsLoadState.NewerSchema or SettingsLoadState.Unavailable)
            {
                throw new InvalidOperationException(
                    "The settings file was written by a newer version or could not be read; it is not replaced.");
            }

            if (LoadState == SettingsLoadState.Corrupt && LastBackupPath is null && File.Exists(_path))
            {
                LastBackupPath = AtomicFile.CopyToUniqueBackupOnce(_path, Path.GetFileNameWithoutExtension(_path) + ".corrupt.bak"); // No copy: no save.
            }

            WriteLocked(settings);
            _current = settings;
            FailClosedTriggered = false;
            if (LoadState == SettingsLoadState.Defaults || LoadState == SettingsLoadState.Corrupt)
            {
                LoadState = SettingsLoadState.Loaded;
            }
        }

        Changed?.Invoke(this, settings);
    }

    private void WriteLocked(T settings)
    {
        AtomicFile.Write(_path, stream =>
        {
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            writer.WriteStartObject();
            writer.WriteNumber("schema_version", SchemaVersion);
            writer.WritePropertyName("settings");
            JsonSerializer.Serialize(writer, settings, _typeInfo);
            writer.WriteEndObject();
            writer.Flush();
        });
    }
}

/// <summary>The host's settings.json (architecture section 10).</summary>
public static class HostSettingsFile
{
    public const string FileName = "settings.json";
    public const int CurrentSchemaVersion = 1;

    public static SettingsStore<HostSettings> Create(string dataDirectory, ISettingsMigrator? migrator = null) =>
        new(Path.Combine(dataDirectory, FileName), AiHostJsonContext.Default.HostSettings, CurrentSchemaVersion,
            static () => new HostSettings(), migrator, postLoad: static (settings, state, raw) =>
            {
                FillNulls(settings);
                return FailClosedCrashReports(settings, state, raw);
            });

    /// <summary>An explicit null in the file counts as a missing value: the default applies. A null entry in a list is dropped.</summary>
    private static void FillNulls(HostSettings s)
    {
        var d = new HostSettings();
        s.Mode ??= d.Mode;
        s.RelayMode ??= d.RelayMode;
        s.Backend ??= d.Backend;
        s.ChatBackend ??= d.ChatBackend;
        s.GenerationBackend ??= d.GenerationBackend;
        s.Preset ??= d.Preset;
        s.Compute ??= d.Compute;
        s.Priority ??= d.Priority;
        s.EaseOff ??= d.EaseOff;
        s.Remote ??= d.Remote;
        s.Media ??= d.Media;
        s.Media.Encoder ??= d.Media.Encoder;
        s.Media.Codec ??= d.Media.Codec;
        s.Media.Preset ??= d.Media.Preset;
        s.Media.Mode ??= d.Media.Mode;
        s.Kinds ??= d.Kinds;
        foreach (var kind in s.Kinds.Where(k => k.Value is null).Select(k => k.Key).ToList())
        {
            s.Kinds.Remove(kind);
        }

        foreach (var list in new[] { s.EaseOff, s.PreviousStoreFolders, s.MutedNotifications, s.WatchedModelFolders, s.SharedMemoryOptInModels })
        {
            list?.RemoveAll(v => v is null);
        }
    }

    private static bool FailClosedCrashReports(HostSettings settings, SettingsLoadState state, JsonObject? rawSettings)
    {
        if (state is SettingsLoadState.Unavailable or SettingsLoadState.NewerSchema or SettingsLoadState.Corrupt)
        {
            settings.SendCrashReports = false;
            return true;
        }

        if (state is SettingsLoadState.Loaded or SettingsLoadState.Migrated)
        {
            if (rawSettings is null
                || !rawSettings.TryGetPropertyValue("send_crash_reports", out var node)
                || node is not JsonValue value
                || !value.TryGetValue<bool>(out _))
            {
                settings.SendCrashReports = false;
                return true;
            }
        }

        return false;
    }
}
