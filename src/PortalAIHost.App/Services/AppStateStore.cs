using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Portal.AiHost.Core.Settings;

namespace PortalAIHost.App.Services;

/// <summary>
/// Remembers small window facts in one file, app-state.json, inside a folder the app owns.
/// It only ever writes that one fixed file name; it never deletes or moves anything.
/// </summary>
public sealed class AppStateStore : IAppState
{
    public const string FileName = "app-state.json";
    public const int CurrentSchemaVersion = 1;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly Dictionary<string, ModelProfileTier> _modelProfiles = new(StringComparer.Ordinal);
    private bool _newerSchema;
    private bool _wasCorrupt;
    private bool _wasUnavailable;
    private bool _pendingOptOut;
    private readonly Func<string, string> _backup;

    public AppStateStore(string folder)
        : this(folder, static path => AtomicFile.CopyToUniqueBackupOnce(path, "app-state.corrupt.bak"))
    {
    }

    /// <param name="backup">Copies a damaged file aside before it is written over; a failure leaves the file untouched.</param>
    public AppStateStore(string folder, Func<string, string> backup)
    {
        _backup = backup;
        _path = Path.Combine(folder, FileName);
        Apply(Read());
    }

    private void Apply((Data Data, bool CrashReportsFailed, bool NewerSchema, bool WasCorrupt, bool WasUnavailable) read)
    {
        var (d, crashReadFailed, newerSchema, wasCorrupt, wasUnavailable) = read;
        _newerSchema = newerSchema;
        _wasCorrupt = wasCorrupt;
        _wasUnavailable = wasUnavailable;
        CrashReportsReadFailed = crashReadFailed;
        FirstRunDone = d.FirstRunDone;
        Appearance = (d.Appearance ?? AppearancePrefs.Default).Normalized();
        LastSeenVersion = d.LastSeenVersion;
        SendCrashReports = crashReadFailed ? false : (d.SendCrashReports ?? true);
        Language = LanguageCatalog.Normalize(d.Language);
        _modelProfiles.Clear();
        if (d.ModelProfiles is not null)
        {
            foreach (var (key, tier) in d.ModelProfiles)
            {
                if (Services.ModelProfiles.IsKnownCapability(key) && Enum.IsDefined(tier))
                {
                    _modelProfiles[Services.ModelProfiles.NormalizeCapability(key)] = tier;
                }
            }
        }
    }

    /// <summary>
    /// A start that could not read the file holds only defaults. Before any change is saved, read the file again:
    /// when it is readable now, take every stored value from it so one change never writes defaults over the rest;
    /// when it is still unreadable, report that nothing may be saved.
    /// </summary>
    private bool ReadyToSave()
    {
        if (!_wasUnavailable)
        {
            return true;
        }

        var again = Read();
        if (again.WasUnavailable)
        {
            SaveRefused = true;
            SaveRefusedChanged?.Invoke();
            return false;
        }

        Apply(again);
        if (_pendingOptOut)
        {
            // An opt-out made while the file was locked is written with the next successful save, never dropped.
            SendCrashReports = false;
            CrashReportsReadFailed = false;
            _pendingOptOut = false;
        }

        if (SaveRefused)
        {
            SaveRefused = false;
            SaveRefusedChanged?.Invoke();
        }

        return true;
    }

    public bool FirstRunDone { get; private set; }
    public AppearancePrefs Appearance { get; private set; } = AppearancePrefs.Default;
    public string? LastSeenVersion { get; private set; }
    public bool SendCrashReports { get; private set; } = true;
    public bool CrashReportsReadFailed { get; private set; }
    public IReadOnlyDictionary<string, ModelProfileTier> ModelProfiles => _modelProfiles;
    public event Action? ModelProfilesChanged;

    /// <summary>True while the last change could not be saved because the settings file is still locked or unreadable.</summary>
    public bool SaveRefused { get; private set; }

    public event Action? SaveRefusedChanged;

    /// <summary>Chosen app language tag; empty follows Windows.</summary>
    public string Language { get; private set; } = "";

    public void SaveModelProfile(string capability, ModelProfileTier tier)
    {
        if (!ReadyToSave()) return;
        var key = Services.ModelProfiles.NormalizeCapability(capability);
        if (!Enum.IsDefined(tier)) tier = ModelProfileTier.Balanced;
        _modelProfiles[key] = tier;
        Write();
        ModelProfilesChanged?.Invoke();
    }

    public void SaveLanguage(string tag)
    {
        if (!ReadyToSave()) return;
        Language = LanguageCatalog.Normalize(tag);
        Write();
    }

    public void SaveSendCrashReports(bool on)
    {
        if (!ReadyToSave())
        {
            // An opt-out still takes effect for this run; the file cannot hold it yet, and the notice says so.
            if (!on)
            {
                SendCrashReports = false;
                _pendingOptOut = true;
            }
            return;
        }

        SendCrashReports = on;
        CrashReportsReadFailed = false;
        Write();
    }

    public void MarkFirstRunDone()
    {
        if (!ReadyToSave()) return;
        FirstRunDone = true;
        Write();
    }

    public void SaveAppearance(AppearancePrefs prefs)
    {
        if (!ReadyToSave()) return;
        Appearance = prefs.Normalized();
        Write();
    }

    public void MarkVersionSeen(string version)
    {
        if (!ReadyToSave()) return;
        LastSeenVersion = version;
        Write();
    }

    private sealed class Data
    {
        public int? SchemaVersion { get; set; }
        public bool FirstRunDone { get; set; }
        public AppearancePrefs? Appearance { get; set; }
        public string? LastSeenVersion { get; set; }
        public bool? SendCrashReports { get; set; }
        public string? Language { get; set; }
        public Dictionary<string, ModelProfileTier>? ModelProfiles { get; set; }
    }

    private void Write()
    {
        if (_newerSchema)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if ((_wasCorrupt || _wasUnavailable) && File.Exists(_path))
            {
                try
                {
                    _backup(_path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // No copy of the damaged file could be made: it stays exactly as it is, and nothing is written this time.
                    SaveRefused = true;
                    SaveRefusedChanged?.Invoke();
                    return;
                }

                _wasCorrupt = false;
                _wasUnavailable = false;
            }

            var data = new Data
            {
                SchemaVersion = CurrentSchemaVersion,
                FirstRunDone = FirstRunDone,
                Appearance = Appearance,
                LastSeenVersion = LastSeenVersion,
                SendCrashReports = CrashReportsReadFailed ? null : SendCrashReports,
                Language = Language,
                ModelProfiles = _modelProfiles.Count == 0 ? null : new Dictionary<string, ModelProfileTier>(_modelProfiles, StringComparer.Ordinal),
            };
            AtomicFile.WriteAllBytes(_path, JsonSerializer.SerializeToUtf8Bytes(data, Json));
        }
        catch (IOException)
        {
            // Not being able to remember this only means the welcome screen or a choice shows once more.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private (Data Data, bool CrashReportsFailed, bool NewerSchema, bool WasCorrupt, bool WasUnavailable) Read()
    {
        if (!File.Exists(_path))
        {
            return (new Data(), false, false, false, false);
        }

        string text;
        try
        {
            text = File.ReadAllText(_path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (new Data { SendCrashReports = false }, true, false, false, true);
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return (new Data { SendCrashReports = false }, true, false, true, false);
        }

        try
        {
            if (JsonNode.Parse(text) is not JsonObject obj)
            {
                return (new Data { SendCrashReports = false }, true, false, true, false);
            }

            if (TryReadSchemaVersion(obj, out var schemaVersion, out var invalidSchema))
            {
                if (invalidSchema)
                {
                    return (new Data { SendCrashReports = false }, true, false, true, false);
                }

                if (schemaVersion > CurrentSchemaVersion)
                {
                    return (new Data { SendCrashReports = false }, true, true, false, false);
                }
            }

            var crashFailed = !TryReadBoolProperty(obj, nameof(Data.SendCrashReports), out var crashValue);
            // Older files only held {"firstRunDone":true}; missing crash choice fails closed for safety.
            var data = obj.Deserialize<Data>(new JsonSerializerOptions(Json) { PropertyNameCaseInsensitive = true }) ?? new Data();
            data.SendCrashReports = !crashFailed && crashValue;
            return (data, crashFailed, false, false, false);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or FormatException)
        {
            return (new Data { SendCrashReports = false }, true, false, true, false);
        }
    }

    private static bool TryReadSchemaVersion(JsonObject obj, out int version, out bool invalid)
    {
        version = 0;
        invalid = false;
        foreach (var prop in obj)
        {
            if (!string.Equals(prop.Key, nameof(Data.SchemaVersion), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(prop.Key, "schema_version", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (prop.Value is JsonValue val && val.TryGetValue<int>(out var v) && v >= 1)
            {
                version = v;
                return true;
            }

            invalid = true;
            return true;
        }

        return false;
    }

    private static bool TryReadBoolProperty(JsonObject obj, string propertyName, out bool value)
    {
        value = false;
        foreach (var prop in obj)
        {
            if (!string.Equals(prop.Key, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (prop.Value is JsonValue val && val.TryGetValue<bool>(out var b))
            {
                value = b;
                return true;
            }

            return false;
        }

        return false;
    }
}
