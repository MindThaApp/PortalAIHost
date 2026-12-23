using System.Text.Json;
using System.Text.Json.Serialization;

namespace Portal.AiHost.Core.Abstractions;

/// <summary>Hardware probe that supports explicit cache invalidation and forced re-probing.</summary>
public interface IReprobableHardwareProbe : IHardwareProbe
{
    Task<HardwareProfile> ReprobeAsync(CancellationToken ct);
    void Invalidate();
}

/// <summary>Persistent identity fields of one GPU used to detect hardware or driver changes across restarts.</summary>
public sealed record GpuCacheStamp(
    string Name,
    string Vendor,
    long VramBytes,
    string Driver,
    long SharedMemoryBytes = 0);

/// <summary>
/// Fast-to-read hardware identity stamp (OS, architecture, CPU cores, RAM size, and GPU/driver list).
/// Excludes boot-volatile LUIDs and live free-memory budgets so stable restarts hit the cache while any GPU,
/// driver, or memory size change invalidates it immediately.
/// </summary>
public sealed record HardwareEnvironmentStamp(
    string Os,
    string Arch,
    int CpuCores,
    long RamBytes,
    IReadOnlyList<GpuCacheStamp> Gpus)
{
    public static HardwareEnvironmentStamp FromProfile(HardwareProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var gpus = (profile.Gpus ?? [])
            .Select(g => new GpuCacheStamp(g.Name, g.Vendor, g.VramBytes, g.Driver, g.SharedMemoryBytes))
            .OrderBy(g => g.Name, StringComparer.Ordinal)
            .ThenBy(g => g.Vendor, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.VramBytes)
            .ThenBy(g => g.Driver, StringComparer.Ordinal)
            .ThenBy(g => g.SharedMemoryBytes)
            .ToList();
        return new HardwareEnvironmentStamp(profile.Os, profile.Arch, profile.CpuCores, profile.RamBytes, gpus);
    }

    public bool Matches(HardwareEnvironmentStamp? other)
    {
        if (other is null)
        {
            return false;
        }

        if (!string.Equals(Os, other.Os, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Arch, other.Arch, StringComparison.OrdinalIgnoreCase)
            || CpuCores != other.CpuCores
            || RamBytes != other.RamBytes)
        {
            return false;
        }

        if (Gpus is null || other.Gpus is null || Gpus.Count != other.Gpus.Count)
        {
            return false;
        }

        for (var i = 0; i < Gpus.Count; i++)
        {
            var a = Gpus[i];
            var b = other.Gpus[i];
            if (a is null || b is null
                || !string.Equals(a.Name, b.Name, StringComparison.Ordinal)
                || !string.Equals(a.Vendor, b.Vendor, StringComparison.OrdinalIgnoreCase)
                || a.VramBytes != b.VramBytes
                || !string.Equals(a.Driver, b.Driver, StringComparison.Ordinal)
                || a.SharedMemoryBytes != b.SharedMemoryBytes)
            {
                return false;
            }
        }

        return true;
    }
}

public sealed class HardwareCacheEntry
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string ProbeVersion { get; set; } = "1";
    public DateTimeOffset CachedAtUtc { get; set; }
    public HardwareEnvironmentStamp? Stamp { get; set; }
    public HardwareProfile? Profile { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(HardwareCacheEntry))]
internal sealed partial class HardwareCacheJsonContext : JsonSerializerContext;

/// <summary>
/// Coalesces concurrent <see cref="ProbeAsync"/> calls, caches the hardware inventory for a short in-memory TTL,
/// and optionally remembers it across restarts in a schema-versioned file validated against the live hardware stamp
/// (GPUs, drivers, RAM, CPU cores). Any mismatch, unreadable/corrupt file, schema/version mismatch, or stale timestamp
/// invalidates the cache and triggers a fresh probe. Live memory (<see cref="GetMemory"/>) and battery state
/// (<see cref="IsOnBattery"/>) are never cached.
/// </summary>
public sealed class CachingHardwareProbe : IReprobableHardwareProbe
{
    public const string CacheFileName = "hardware-cache.json";
    private const string TempSuffix = ".hwc-tmp";
    private static readonly TimeSpan MaxFutureClockSkew = TimeSpan.FromMinutes(5);

    private readonly IHardwareProbe _inner;
    private readonly TimeSpan _memoryTtl;
    private readonly TimeSpan _diskTtl;
    private readonly string? _cachePath;
    private readonly Func<HardwareEnvironmentStamp?>? _stampProvider;
    private readonly TimeProvider _time;
    private readonly string _probeVersion;
    private readonly Lock _gate = new();
    private HardwareProfile? _cached;
    private HardwareEnvironmentStamp? _cachedStamp;
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;
    private bool _diskChecked;
    private Task<HardwareProfile>? _inFlight;

    public CachingHardwareProbe(IHardwareProbe inner, TimeSpan ttl, TimeProvider? time = null)
        : this(inner, ttl, cachePath: null, TimeSpan.Zero, stampProvider: null, time: time)
    {
    }

    public CachingHardwareProbe(
        IHardwareProbe inner,
        TimeSpan memoryTtl,
        string? cachePath,
        TimeSpan diskTtl,
        Func<HardwareEnvironmentStamp?>? stampProvider = null,
        TimeProvider? time = null,
        string probeVersion = "1")
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _memoryTtl = memoryTtl < TimeSpan.Zero ? TimeSpan.Zero : memoryTtl;
        _diskTtl = diskTtl < TimeSpan.Zero ? TimeSpan.Zero : diskTtl;
        _cachePath = string.IsNullOrWhiteSpace(cachePath) ? null : Path.GetFullPath(cachePath);
        _stampProvider = stampProvider;
        _time = time ?? TimeProvider.System;
        _probeVersion = probeVersion ?? "1";
    }

    public bool IsOnBattery => _inner.IsOnBattery;

    public MemorySnapshot GetMemory() => _inner.GetMemory();

    public void Invalidate()
    {
        lock (_gate)
        {
            _cached = null;
            _cachedStamp = null;
            _cachedAt = DateTimeOffset.MinValue;
            _diskChecked = true;
        }
    }

    public Task<HardwareProfile> ProbeAsync(CancellationToken ct) => ProbeInternalAsync(forceReprobe: false, ct);

    public Task<HardwareProfile> ReprobeAsync(CancellationToken ct) => ProbeInternalAsync(forceReprobe: true, ct);

    private Task<HardwareProfile> ProbeInternalAsync(bool forceReprobe, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        HardwareEnvironmentStamp? liveStamp = null;
        var stampChecked = false;
        if (!forceReprobe && _stampProvider is not null)
        {
            // Read the fast live stamp outside _gate so lock contention never occurs around DXGI calls.
            liveStamp = ReadLiveStampSafe();
            stampChecked = true;
        }

        Task<HardwareProfile> task;
        lock (_gate)
        {
            if (forceReprobe)
            {
                _cached = null;
                _cachedStamp = null;
                _cachedAt = DateTimeOffset.MinValue;
                _diskChecked = true;
            }
            else
            {
                var now = _time.GetUtcNow();
                var stampValid = !stampChecked || liveStamp is not null;
                if (stampValid && _cached is { } hit && now - _cachedAt < _memoryTtl)
                {
                    if (_stampProvider is null || (_cachedStamp is not null && liveStamp!.Matches(_cachedStamp)))
                    {
                        return Task.FromResult(hit);
                    }

                    _cached = null;
                    _cachedStamp = null;
                    _cachedAt = DateTimeOffset.MinValue;
                }

                if (!_diskChecked && _cachePath is not null)
                {
                    _diskChecked = true;
                    if (stampValid && TryLoadValidDiskCache(now, liveStamp) is { } loaded)
                    {
                        _cached = loaded.Profile;
                        _cachedStamp = loaded.Stamp;
                        _cachedAt = now;
                        return Task.FromResult(loaded.Profile!);
                    }
                }
            }

            if (_inFlight is { IsCompleted: false } running && !forceReprobe)
            {
                task = running;
            }
            else
            {
                var capturedStamp = stampChecked ? liveStamp : ReadLiveStampSafe();
                task = ProbeCoreAsync(capturedStamp);
                _inFlight = task;
            }
        }

        return ct.CanBeCanceled ? task.WaitAsync(ct) : task;
    }

    private async Task<HardwareProfile> ProbeCoreAsync(HardwareEnvironmentStamp? preReadStamp)
    {
        try
        {
            var profile = await _inner.ProbeAsync(CancellationToken.None).ConfigureAwait(false);
            var now = _time.GetUtcNow();
            var stamp = preReadStamp ?? ReadLiveStampSafe() ?? HardwareEnvironmentStamp.FromProfile(profile);

            lock (_gate)
            {
                _cached = profile;
                _cachedStamp = stamp;
                _cachedAt = now;
                _diskChecked = true;
                _inFlight = null;
            }

            TrySaveDiskCache(now, stamp, profile);
            return profile;
        }
        catch
        {
            lock (_gate)
            {
                _inFlight = null;
            }

            throw;
        }
    }

    private HardwareEnvironmentStamp? ReadLiveStampSafe()
    {
        if (_stampProvider is null)
        {
            return null;
        }

        try
        {
            return _stampProvider();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private HardwareCacheEntry? TryLoadValidDiskCache(DateTimeOffset now, HardwareEnvironmentStamp? liveStamp)
    {
        if (_cachePath is null || _diskTtl <= TimeSpan.Zero || !File.Exists(_cachePath))
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(_cachePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (bytes.Length == 0)
        {
            return null;
        }

        HardwareCacheEntry? entry;
        try
        {
            entry = JsonSerializer.Deserialize(bytes, HardwareCacheJsonContext.Default.HardwareCacheEntry);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }

        if (entry is null
            || entry.SchemaVersion != HardwareCacheEntry.CurrentSchemaVersion
            || string.IsNullOrEmpty(_probeVersion)
            || !string.Equals(entry.ProbeVersion, _probeVersion, StringComparison.Ordinal)
            || entry.CachedAtUtc == default)
        {
            return null;
        }

        var age = now - entry.CachedAtUtc;
        if (age >= _diskTtl || age < -MaxFutureClockSkew)
        {
            return null;
        }

        if (!IsValidProfile(entry.Profile) || entry.Stamp is null)
        {
            return null;
        }

        var profile = entry.Profile!;
        var stamp = entry.Stamp;
        if (profile.CpuCores != stamp.CpuCores || profile.Gpus.Count != stamp.Gpus.Count)
        {
            return null;
        }

        if (_stampProvider is not null && (liveStamp is null || !stamp.Matches(liveStamp)))
        {
            return null;
        }

        return entry;
    }

    private static bool IsValidProfile(HardwareProfile? p) =>
        p is not null
        && !string.IsNullOrWhiteSpace(p.Os)
        && !string.IsNullOrWhiteSpace(p.Arch)
        && p.CpuCores > 0
        && p.RamBytes > 0
        && !string.IsNullOrWhiteSpace(p.Fingerprint)
        && p.Gpus is not null
        && p.Drives is not null
        && p.Gpus.All(g => g is not null && !string.IsNullOrWhiteSpace(g.Name));

    private void TrySaveDiskCache(DateTimeOffset now, HardwareEnvironmentStamp stamp, HardwareProfile profile)
    {
        if (_cachePath is null || _diskTtl <= TimeSpan.Zero || !IsValidProfile(profile))
        {
            return;
        }

        try
        {
            var entry = new HardwareCacheEntry
            {
                SchemaVersion = HardwareCacheEntry.CurrentSchemaVersion,
                ProbeVersion = _probeVersion,
                CachedAtUtc = now,
                Stamp = stamp,
                Profile = profile,
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(entry, HardwareCacheJsonContext.Default.HardwareCacheEntry);
            WriteAllBytesAtomic(_cachePath, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or JsonException)
        {
            // Remembering hardware is an optimization; never fail the probe if the cache cannot be written.
        }
    }

    private static void WriteAllBytesAtomic(string fullPath, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var temp = fullPath + "." + Guid.NewGuid().ToString("N") + TempSuffix;
        var created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       bufferSize: 4096, FileOptions.WriteThrough))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(fullPath))
            {
                File.Replace(temp, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, fullPath, overwrite: false);
            }

            created = false;
        }
        finally
        {
            if (created && temp.EndsWith(TempSuffix, StringComparison.Ordinal))
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
