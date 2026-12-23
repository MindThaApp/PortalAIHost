using System.Text.Json;

namespace Portal.AiHost.Core.Generation;

/// <summary>
/// Learned upscale throughput on this PC: output megapixels per second for each (tier, device) pair, keeping the last
/// <see cref="MaxSamples"/> finished jobs in one small file inside the Host's own data folder. Once a bucket has at least
/// <see cref="MinSamplesForMeasured"/> samples, estimates use its median instead of the built-in default. Nothing here
/// ever throws: a missing, damaged or locked file falls back cleanly to defaults.
/// </summary>
public sealed class UpscaleRateStore
{
    public const string FileName = "upscale-rates.json";
    public const int MaxSamples = 20;
    public const int MinSamplesForMeasured = 3;

    private readonly string _path;
    private readonly Lock _gate = new();
    private Dictionary<string, List<double>>? _rates;

    public UpscaleRateStore(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _path = Path.Combine(dataRoot, FileName);
    }

    internal static string Key(string tier, bool gpu) =>
        $"{(tier ?? "balanced").Trim().ToLowerInvariant()}:{(gpu ? "gpu" : "cpu")}";

    /// <summary>The median output megapixels per second for a tier and device when enough samples exist, else null.</summary>
    public double? Median(string tier, bool gpu)
    {
        var key = Key(tier, gpu);
        lock (_gate)
        {
            if (Load().TryGetValue(key, out var list) && list.Count >= MinSamplesForMeasured)
            {
                var sorted = list.Order().ToList();
                var mid = sorted.Count / 2;
                return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
            }

            return null;
        }
    }

    /// <summary>Returns the learned median rate when available, else <paramref name="fallback"/>.</summary>
    public double GetRate(string tier, bool gpu, Func<string, bool, double> fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return Median(tier, gpu) ?? fallback(tier, gpu);
    }

    /// <summary>Remembers one finished upscale rate (output megapixels per second). Ignores values that make no sense.</summary>
    public void Record(string tier, bool gpu, double megapixelsPerSecond)
    {
        if (!double.IsFinite(megapixelsPerSecond) || megapixelsPerSecond <= 0 || megapixelsPerSecond > 1000)
        {
            return;
        }

        var key = Key(tier, gpu);
        lock (_gate)
        {
            var all = Load();
            if (!all.TryGetValue(key, out var list))
            {
                all[key] = list = [];
            }

            list.Add(Math.Round(megapixelsPerSecond, 4));
            if (list.Count > MaxSamples)
            {
                list.RemoveRange(0, list.Count - MaxSamples);
            }

            Save(all);
        }
    }

    /// <summary>Records one finished upscale job from its output megapixels and elapsed wall-clock seconds.</summary>
    public void RecordJob(string tier, bool gpu, double outputMegapixels, double elapsedSeconds)
    {
        if (!double.IsFinite(outputMegapixels) || !double.IsFinite(elapsedSeconds) || outputMegapixels <= 0 || elapsedSeconds <= 0.01)
        {
            return;
        }

        Record(tier, gpu, outputMegapixels / elapsedSeconds);
    }

    /// <summary>Clears all learned upscale rates and removes the Host's own rate file if present.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _rates = new Dictionary<string, List<double>>(StringComparer.Ordinal);
            try
            {
                if (File.Exists(_path))
                {
                    File.Delete(_path);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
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
                            .Where(x => double.IsFinite(x) && x > 0 && x <= 1000)
                            .TakeLast(MaxSamples)];
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // Damaged or unreadable: start again from built-in defaults.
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
                    foreach (var (bucket, list) in all)
                    {
                        w.WriteStartArray(bucket);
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
            // Rates are a convenience: a full or locked disk must not fail an upscale job.
        }
    }
}
