using System.Text.Json;

namespace Portal.AiHost.Core.Music;

/// <summary>
/// What each music or stems model really costs on this PC: seconds of work per second of new audio, the last 20 jobs of each
/// model, kept across restarts in one small file of the Host's own data folder. After five jobs of a model the estimate uses the
/// median of them (<c>estimate_source: "measured"</c>). Nothing here ever throws: a missing or damaged file means no samples.
/// </summary>
public sealed class MusicRateStore
{
    public const int MaxSamples = 20;
    public const int MinSamplesForMeasured = 5;

    private readonly string _path;
    private readonly Lock _gate = new();
    private Dictionary<string, List<double>>? _rates;

    public MusicRateStore(string dataRoot)
    {
        _path = Path.Combine(dataRoot, "music-rates.json");
    }

    /// <summary>The median rate of a model when it has enough samples, else null.</summary>
    public double? Median(string modelId)
    {
        lock (_gate)
        {
            if (Load().TryGetValue(modelId, out var list) && list.Count >= MinSamplesForMeasured)
            {
                var sorted = list.Order().ToList();
                var mid = sorted.Count / 2;
                return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
            }

            return null;
        }
    }

    /// <summary>Remembers one finished job: seconds of work per second of new audio. Ignores values that make no sense.</summary>
    public void Record(string modelId, double secondsPerOutputSecond)
    {
        if (!double.IsFinite(secondsPerOutputSecond) || secondsPerOutputSecond <= 0 || secondsPerOutputSecond > 1000)
        {
            return;
        }

        lock (_gate)
        {
            var all = Load();
            if (!all.TryGetValue(modelId, out var list))
            {
                all[modelId] = list = [];
            }

            list.Add(Math.Round(secondsPerOutputSecond, 4));
            if (list.Count > MaxSamples)
            {
                list.RemoveRange(0, list.Count - MaxSamples);
            }

            Save(all);
        }
    }

    private Dictionary<string, List<double>> Load()
    {
        if (_rates is not null)
        {
            return _rates;
        }

        _rates = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        try
        {
            if (File.Exists(_path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(_path));
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array))
                    {
                        _rates[prop.Name] = [.. prop.Value.EnumerateArray()
                            .Where(x => x.ValueKind == JsonValueKind.Number)
                            .Select(x => x.GetDouble())
                            .Where(x => double.IsFinite(x) && x > 0)
                            .TakeLast(MaxSamples)];
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // Damaged or unreadable: start again from the model's own rate.
        }

        return _rates;
    }

    private void Save(Dictionary<string, List<double>> all)
    {
        // The Host's own file: written next to itself, then moved into place.
        var temp = _path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var ms = new MemoryStream())
            {
                using (var w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    foreach (var (model, list) in all)
                    {
                        w.WriteStartArray(model);
                        foreach (var v in list)
                        {
                            w.WriteNumberValue(v);
                        }

                        w.WriteEndArray();
                    }

                    w.WriteEndObject();
                }

                File.WriteAllBytes(temp, ms.ToArray());
            }

            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Rates are a convenience: a full or locked disk must not fail a music job.
        }
    }

}
