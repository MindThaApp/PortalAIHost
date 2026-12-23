using System.Text.Json;
using System.Text.Json.Serialization;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Remote;

/// <summary>A device the user paired. PublicKey is its P-256 key (SubjectPublicKeyInfo, base64url).</summary>
public sealed class PairedDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }

    /// <summary>
    /// Model control (docs/client-mode-v1.md 4.7): the device may list, load and unload this PC's models. Off by default;
    /// removing the device removes it, and pairing again never brings it back.
    /// </summary>
    public bool ModelControl { get; set; }

    /// <summary>
    /// Explicit per-paired-device grant: allows a paired Portal AI Host in client mode on this device to use this PC's
    /// configured external models. Off by default; never applies to other apps on that device.
    /// </summary>
    public bool UseExternalModels { get; set; }

    /// <summary>The whole device is paused (docs/client-mode-v1.md 5.7): its calls get 503 device_paused.</summary>
    public bool Paused { get; set; }

    /// <summary>App labels paused on their own. Labels only; a label never grants access.</summary>
    public List<string> PausedApps { get; set; } = [];

    /// <summary>Priority option "Equal". False (default): this PC's own apps go first.</summary>
    public bool PriorityEqual { get; set; }

    public int? MaxRequestsPerDay { get; set; }
    public long? MaxTokensPerDay { get; set; }

    /// <summary>Quiet hours as local "HH:mm". Both null: none.</summary>
    public string? QuietStart { get; set; }
    public string? QuietEnd { get; set; }

    /// <summary>Model ids the device may use. Empty: every model.</summary>
    public List<string> AllowedModels { get; set; } = [];

    /// <summary>
    /// Capabilities the owner switched off for this device (<see cref="Contracts.DeviceCapabilities"/>). Empty: every
    /// capability, which is also what a file written before this field existed means, so older devices keep working.
    /// </summary>
    public List<string> DeniedCapabilities { get; set; } = [];

    internal PairedDevice Copy()
    {
        var copy = (PairedDevice)MemberwiseClone();
        copy.PausedApps = [.. PausedApps];
        copy.AllowedModels = [.. AllowedModels];
        copy.DeniedCapabilities = [.. DeniedCapabilities ?? []];
        return copy;
    }
}

internal sealed class DeviceFile
{
    public int SchemaVersion { get; set; } = 1;
    public List<PairedDevice> Devices { get; set; } = [];
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(DeviceFile))]
internal sealed partial class RemoteJsonContext : JsonSerializerContext
{
}

/// <summary>
/// The paired devices, kept in devices.json next to the host's other state. Writes are atomic. Only public keys are
/// stored, so the file holds nothing that lets anyone act as a device. A damaged file is kept as a backup and only its
/// readable devices are used (the others must pair again). A file that is locked at the start is never written over.
/// </summary>
public sealed class DeviceStore
{
    public const string FileName = "devices.json";
    public const int MaxDevices = 16;

    private static readonly TimeSpan LastSeenWriteInterval = TimeSpan.FromMinutes(1);

    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly List<PairedDevice> _devices = [];
    private DateTimeOffset _lastWrite;
    private bool _unavailable;
    private bool _keepCopyFirst;

    public DeviceStore(string directory, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _path = Path.Combine(Path.GetFullPath(directory), FileName);
        _time = time ?? TimeProvider.System;
        Load();
    }

    /// <summary>Raised after a device was added or removed (and after its settings changed).</summary>
    public event Action? Changed;

    /// <summary>Raised after a new device was paired and saved.</summary>
    public event Action<PairedDevice>? Added;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _devices.Count;
            }
        }
    }

    public IReadOnlyList<PairedDevice> List()
    {
        lock (_gate)
        {
            return [.. _devices.Select(d => d.Copy())];
        }
    }

    public PairedDevice? Find(string? id)
    {
        lock (_gate)
        {
            return _devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal))?.Copy();
        }
    }

    /// <summary>Adds a device with a new random id and saves. Nothing is added when the save fails.</summary>
    public PairedDevice Add(string name, byte[] publicKeySpki)
    {
        PairedDevice device;
        lock (_gate)
        {
            if (_devices.Count >= MaxDevices)
            {
                throw new InvalidOperationException("Too many paired devices.");
            }

            var now = _time.GetUtcNow();
            device = new PairedDevice
            {
                Id = "dev_" + RemoteCodec.Encode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)),
                Name = name,
                PublicKey = RemoteCodec.Encode(publicKeySpki),
                CreatedAt = now,
            };
            _devices.Add(device);
            try
            {
                Save(now);
            }
            catch
            {
                _devices.Remove(device);
                throw;
            }

            device = device.Copy();
        }

        Added?.Invoke(device);
        Changed?.Invoke();
        return device;
    }

    /// <summary>Forgets a device. Its requests are refused from this moment. Returns false for an unknown id.</summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            var index = _devices.FindIndex(d => string.Equals(d.Id, id, StringComparison.Ordinal));
            if (index < 0)
            {
                return false;
            }

            var removed = _devices[index];
            _devices.RemoveAt(index);
            try
            {
                Save(_time.GetUtcNow());
            }
            catch
            {
                // The device stays refused only if the file is rewritten; undo so what is shown matches what is saved.
                _devices.Insert(index, removed);
                throw;
            }
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Turns Model control on or off for a device and saves (atomic). The next request of that device sees the new value.
    /// Returns false for an unknown id. Nothing changes when the save fails.
    /// </summary>
    public bool SetModelControl(string id, bool enabled)
    {
        lock (_gate)
        {
            var device = _devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));
            if (device is null)
            {
                return false;
            }

            if (device.ModelControl == enabled)
            {
                return true;
            }

            device.ModelControl = enabled;
            try
            {
                Save(_time.GetUtcNow());
            }
            catch
            {
                device.ModelControl = !enabled;
                throw;
            }
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>Turns per-device external model access on or off and saves (atomic with rollback). Returns false for an unknown id.</summary>
    public bool SetUseExternalModels(string id, bool enabled)
    {
        lock (_gate)
        {
            var device = _devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));
            if (device is null)
            {
                return false;
            }

            if (device.UseExternalModels == enabled)
            {
                return true;
            }

            device.UseExternalModels = enabled;
            try
            {
                Save(_time.GetUtcNow());
            }
            catch
            {
                device.UseExternalModels = !enabled;
                throw;
            }
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Changes the settings of a device and saves (atomic). Nothing changes when the save fails. Returns false for an
    /// unknown id.
    /// </summary>
    public bool Update(string id, Action<PairedDevice> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var index = _devices.FindIndex(d => string.Equals(d.Id, id, StringComparison.Ordinal));
            if (index < 0)
            {
                return false;
            }

            var before = _devices[index];
            var after = before.Copy();
            change(after);
            _devices[index] = after;
            try
            {
                Save(_time.GetUtcNow());
            }
            catch
            {
                _devices[index] = before;
                throw;
            }
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>Changes the name shown for a device. The name is trimmed, cleaned of control characters and cut to 64 characters.</summary>
    public bool Rename(string id, string name)
    {
        var clean = CleanName(name);
        if (clean.Length == 0)
        {
            return false;
        }

        return Update(id, d => d.Name = clean);
    }

    internal static string CleanName(string? name)
    {
        var text = new string([.. (name ?? "").Where(c => !char.IsControl(c))]).Trim();
        return text.Length > 64 ? text[..64].TrimEnd() : text;
    }

    /// <summary>Records that the device was seen. Kept in memory; written to disk at most once a minute.</summary>
    public void Touch(string id)
    {
        lock (_gate)
        {
            var device = _devices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));
            if (device is null)
            {
                return;
            }

            var now = _time.GetUtcNow();
            device.LastSeenAt = now;
            if (now - _lastWrite >= LastSeenWriteInterval)
            {
                try
                {
                    Save(now);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Written with the next change.
                }
            }
        }
    }

    private void Save(DateTimeOffset now)
    {
        if (_unavailable)
        {
            throw new IOException("The list of paired devices could not be read when the app started; it is not replaced. Restart the app and try again.");
        }

        if (_keepCopyFirst && File.Exists(_path))
        {
            AtomicFile.CopyToUniqueBackupOnce(_path, BackupName); // No copy: no save.
        }

        var file = new DeviceFile { Devices = _devices };
        AtomicFile.Write(_path, stream => JsonSerializer.Serialize(stream, file, RemoteJsonContext.Default.DeviceFile));
        _keepCopyFirst = false;
        _lastWrite = now;
    }

    private const string BackupName = "devices.corrupt.bak";

    private void Load()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        const int Attempts = 3;
        byte[]? raw = null;
        for (var attempt = 1; raw is null && attempt <= Attempts; attempt++)
        {
            try
            {
                raw = File.ReadAllBytes(_path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < Attempts)
                {
                    Thread.Sleep(50);
                }
            }
        }

        if (raw is null)
        {
            // Locked: no device is known until the next start, and no save may wipe the pairings meanwhile.
            _unavailable = true;
            return;
        }

        try
        {
            // A key that stands there twice: the reader would use only the last list, or drop a restriction. Damaged, then.
            using (JsonDocument.Parse(raw, new JsonDocumentOptions { AllowDuplicateProperties = false }))
            {
            }

            var devices = JsonSerializer.Deserialize(raw, RemoteJsonContext.Default.DeviceFile)?.Devices;
            _keepCopyFirst = devices is null;
            foreach (var d in devices ?? [])
            {
                if (d is not { Id.Length: > 0, PublicKey.Length: > 0 } || _devices.Count >= MaxDevices)
                {
                    _keepCopyFirst = true;
                    continue;
                }

                // An explicit null in the file reads as "nothing switched off", the same as a missing field.
                d.Name ??= "";
                d.DeniedCapabilities ??= [];
                d.PausedApps ??= [];
                d.AllowedModels ??= [];
                _devices.Add(d);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            _keepCopyFirst = true;
        }

        if (_keepCopyFirst)
        {
            // Not read in full: keep a copy under a new name (never over an earlier one).
            try
            {
                AtomicFile.CopyToUniqueBackupOnce(_path, BackupName, raw);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tried again before the first save.
            }
        }
    }
}
