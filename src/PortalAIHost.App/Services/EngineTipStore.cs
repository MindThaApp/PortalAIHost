using System.Text.Json;
using Portal.AiHost.Core.Settings;

namespace PortalAIHost.App.Services;

/// <summary>Remembers which hardware fingerprint the "NVIDIA card found" tip was dismissed for.</summary>
public interface IEngineTipState
{
    string? DismissedFingerprint { get; }

    void SaveDismissed(string fingerprint);
}

/// <summary>
/// Keeps the dismissed fingerprint in engine-tip.json inside the app's own state folder. It only ever writes that one
/// fixed file name, atomically (temp file, then replace); it never deletes or moves anything.
/// </summary>
public sealed class EngineTipStore : IEngineTipState
{
    public const string FileName = "engine-tip.json";

    private readonly string _path;
    private readonly object _gate = new();
    private bool _loaded;
    private string? _dismissedFingerprint;

    public EngineTipStore(string folder) => _path = Path.Combine(folder, FileName);

    public string? DismissedFingerprint
    {
        get
        {
            lock (_gate)
            {
                if (!_loaded)
                {
                    _dismissedFingerprint = Read();
                    _loaded = true;
                }

                return _dismissedFingerprint;
            }
        }
    }

    public void SaveDismissed(string fingerprint)
    {
        lock (_gate)
        {
            _dismissedFingerprint = fingerprint;
            _loaded = true;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                AtomicFile.WriteAllBytes(_path, JsonSerializer.SerializeToUtf8Bytes(new Data { DismissedFingerprint = fingerprint }));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The tip stays dismissed for this session even if it cannot be remembered.
            }
        }
    }

    private sealed class Data
    {
        public string? DismissedFingerprint { get; set; }
    }

    private string? Read()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            return JsonSerializer.Deserialize<Data>(File.ReadAllBytes(_path))?.DismissedFingerprint;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
