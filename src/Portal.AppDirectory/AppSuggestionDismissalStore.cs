using System.Text.Json;

namespace Portal.AppDirectory;

/// <summary>Persists per-app dismissal choices for contextual suite app suggestions.</summary>
public interface IAppSuggestionDismissalStore
{
    IReadOnlySet<string> DismissedIds { get; }

    bool IsDismissed(string appId);

    void Dismiss(string appId);

    void Reset();

    event Action? Changed;
}

/// <summary>In-memory dismissal store for tests and fake/transient runs.</summary>
public sealed class MemoryAppSuggestionDismissalStore : IAppSuggestionDismissalStore
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _dismissed = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlySet<string> DismissedIds
    {
        get
        {
            lock (_gate)
            {
                return new HashSet<string>(_dismissed, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public event Action? Changed;

    public bool IsDismissed(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        lock (_gate) return _dismissed.Contains(appId.Trim());
    }

    public void Dismiss(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return;
        bool added;
        lock (_gate) added = _dismissed.Add(appId.Trim());
        if (added) Changed?.Invoke();
    }

    public void Reset()
    {
        bool hadAny;
        lock (_gate)
        {
            hadAny = _dismissed.Count > 0;
            _dismissed.Clear();
        }
        if (hadAny) Changed?.Invoke();
    }
}

/// <summary>File-backed dismissal store saved under the app's local state directory.</summary>
public sealed class FileAppSuggestionDismissalStore : IAppSuggestionDismissalStore
{
    public const string FileName = "app-discovery.json";

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly Action<string, byte[]> _writeBytes;
    private readonly HashSet<string> _dismissed;

    public FileAppSuggestionDismissalStore(string folder, Action<string, byte[]>? writeBytes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _path = Path.Combine(folder, FileName);
        _writeBytes = writeBytes ?? File.WriteAllBytes;
        _dismissed = Read(_path);
    }

    public IReadOnlySet<string> DismissedIds
    {
        get
        {
            lock (_gate)
            {
                return new HashSet<string>(_dismissed, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public event Action? Changed;

    public bool IsDismissed(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        lock (_gate) return _dismissed.Contains(appId.Trim());
    }

    public void Dismiss(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return;
        bool added;
        lock (_gate)
        {
            added = _dismissed.Add(appId.Trim());
            if (added) Write(_path, _dismissed, _writeBytes);
        }

        if (added) Changed?.Invoke();
    }

    public void Reset()
    {
        bool hadAny;
        lock (_gate)
        {
            hadAny = _dismissed.Count > 0;
            _dismissed.Clear();
            if (hadAny) Write(_path, _dismissed, _writeBytes);
        }

        if (hadAny) Changed?.Invoke();
    }

    private static HashSet<string> Read(string path)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path)) return set;
            var json = File.ReadAllText(path);
            var doc = JsonSerializer.Deserialize(json, AppDirectoryJsonContext.Default.AppDiscoveryDismissalDocument);
            if (doc?.DismissedIds is null) return set;
            foreach (var id in doc.DismissedIds)
            {
                if (!string.IsNullOrWhiteSpace(id)) set.Add(id.Trim());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
        }

        return set;
    }

    private static void Write(string path, HashSet<string> dismissed, Action<string, byte[]> writeBytes)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var doc = new AppDiscoveryDismissalDocument
            {
                DismissedIds = dismissed.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(doc, AppDirectoryJsonContext.Default.AppDiscoveryDismissalDocument);
            writeBytes(path, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
    }
}
