using System.Text.Json;
using System.Text.Json.Serialization;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Storage;

/// <summary>
/// Maps a Windows SMB/drive share prefix to a remote Linux/NAS mount prefix so large media is referenced in place
/// without copying user files.
/// </summary>
public sealed record NasPathMapping(
    string Id,
    string Label,
    string WindowsPrefix,
    string RemotePrefix,
    bool ReadOnly = true);

/// <summary>Validation outcome for a <see cref="NasPathMapping"/>.</summary>
public sealed record NasMappingValidation(bool IsValid, string? Error);

/// <summary>
/// Pure path-reference translator between Windows shares and remote NAS mounts.
/// Never reads, writes, copies, moves, or deletes user media files.
/// </summary>
public static class NasPathMapper
{
    public static NasMappingValidation Validate(NasPathMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);

        if (string.IsNullOrWhiteSpace(mapping.Id))
        {
            return new NasMappingValidation(false, "Mapping ID is required.");
        }

        if (string.IsNullOrWhiteSpace(mapping.WindowsPrefix))
        {
            return new NasMappingValidation(false, "Windows share or drive path is required.");
        }

        if (string.IsNullOrWhiteSpace(mapping.RemotePrefix))
        {
            return new NasMappingValidation(false, "Remote mount path is required.");
        }

        var win = mapping.WindowsPrefix.Trim();
        var rem = mapping.RemotePrefix.Trim();

        if (!IsWindowsRooted(win))
        {
            return new NasMappingValidation(false, "Windows path must be a drive path (e.g. Z:\\Media) or UNC share (\\\\nas\\media).");
        }

        if (!rem.StartsWith('/'))
        {
            return new NasMappingValidation(false, "Remote mount path must start with '/'.");
        }

        if (HasTraversalSegment(win) || HasTraversalSegment(rem))
        {
            return new NasMappingValidation(false, "Mapped paths cannot contain '..' segments.");
        }

        return new NasMappingValidation(true, null);
    }

    /// <summary>
    /// Translates a Windows file path under a configured share into its remote mount path.
    /// Uses longest-prefix matching and rejects path traversal.
    /// </summary>
    public static bool TryMapToRemote(
        string windowsPath,
        IReadOnlyList<NasPathMapping> mappings,
        out string remotePath,
        out string? matchedMappingId)
    {
        remotePath = string.Empty;
        matchedMappingId = null;

        if (string.IsNullOrWhiteSpace(windowsPath) || mappings is null || mappings.Count == 0)
        {
            return false;
        }

        var normalizedInput = NormalizeWindows(windowsPath);
        if (!IsWindowsRooted(normalizedInput) || HasTraversalSegment(normalizedInput))
        {
            return false;
        }

        NasPathMapping? best = null;
        string? bestPrefix = null;

        foreach (var m in mappings)
        {
            if (!Validate(m).IsValid)
            {
                continue;
            }

            var prefix = NormalizeWindows(m.WindowsPrefix);
            if (!IsPrefixMatch(normalizedInput, prefix, '\\', StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (bestPrefix is null || prefix.Length > bestPrefix.Length)
            {
                best = m;
                bestPrefix = prefix;
            }
        }

        if (best is null || bestPrefix is null)
        {
            return false;
        }

        var remainder = normalizedInput.Length == bestPrefix.Length
            ? string.Empty
            : normalizedInput[(bestPrefix.Length + 1)..].Replace('\\', '/');

        var remoteRoot = NormalizeRemote(best.RemotePrefix);
        remotePath = string.IsNullOrEmpty(remainder)
            ? remoteRoot
            : (remoteRoot == "/" ? "/" + remainder : remoteRoot + "/" + remainder);
        matchedMappingId = best.Id;
        return true;
    }

    /// <summary>
    /// Translates a remote mount path back into its Windows share path.
    /// Uses longest-prefix matching and rejects path traversal.
    /// </summary>
    public static bool TryMapToWindows(
        string remotePath,
        IReadOnlyList<NasPathMapping> mappings,
        out string windowsPath,
        out string? matchedMappingId)
    {
        windowsPath = string.Empty;
        matchedMappingId = null;

        if (string.IsNullOrWhiteSpace(remotePath) || mappings is null || mappings.Count == 0)
        {
            return false;
        }

        var normalizedInput = NormalizeRemote(remotePath);
        if (!normalizedInput.StartsWith('/') || HasTraversalSegment(normalizedInput))
        {
            return false;
        }

        NasPathMapping? best = null;
        string? bestPrefix = null;

        foreach (var m in mappings)
        {
            if (!Validate(m).IsValid)
            {
                continue;
            }

            var prefix = NormalizeRemote(m.RemotePrefix);
            if (!IsPrefixMatch(normalizedInput, prefix, '/', StringComparison.Ordinal))
            {
                continue;
            }

            if (bestPrefix is null || prefix.Length > bestPrefix.Length)
            {
                best = m;
                bestPrefix = prefix;
            }
        }

        if (best is null || bestPrefix is null)
        {
            return false;
        }

        var remainder = normalizedInput.Length == bestPrefix.Length
            ? string.Empty
            : (bestPrefix == "/" ? normalizedInput[1..] : normalizedInput[(bestPrefix.Length + 1)..]).Replace('/', '\\');

        var winRoot = NormalizeWindows(best.WindowsPrefix);
        windowsPath = string.IsNullOrEmpty(remainder) ? winRoot : winRoot + "\\" + remainder;
        matchedMappingId = best.Id;
        return true;
    }

    private static bool IsWindowsRooted(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) && path.Length > 3)
        {
            return true;
        }

        return path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/');
    }

    private static bool HasTraversalSegment(string path)
    {
        foreach (var seg in path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == "..")
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeWindows(string path)
    {
        var p = path.Trim().Replace('/', '\\');
        while (p.Length > 3 && p.EndsWith('\\'))
        {
            p = p[..^1];
        }

        return p;
    }

    private static string NormalizeRemote(string path)
    {
        var p = path.Trim().Replace('\\', '/');
        while (p.Length > 1 && p.EndsWith('/'))
        {
            p = p[..^1];
        }

        return p;
    }

    private static bool IsPrefixMatch(string full, string prefix, char sep, StringComparison comparison)
    {
        if (prefix.Length == 1 && prefix[0] == sep)
        {
            return full.StartsWith(sep);
        }

        if (!full.StartsWith(prefix, comparison))
        {
            return false;
        }

        return full.Length == prefix.Length || full[prefix.Length] == sep;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<NasPathMapping>))]
internal sealed partial class NasPathMappingJsonContext : JsonSerializerContext;

/// <summary>Persists NAS path mappings in a host-owned JSON file via <see cref="AtomicFile"/>.</summary>
public sealed class NasPathMappingStore
{
    private readonly string _filePath;

    public NasPathMappingStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public IReadOnlyList<NasPathMapping> Load()
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        var json = File.ReadAllText(_filePath);
        return JsonSerializer.Deserialize(json, NasPathMappingJsonContext.Default.ListNasPathMapping) ?? [];
    }

    public void Save(IReadOnlyList<NasPathMapping> mappings)
    {
        ArgumentNullException.ThrowIfNull(mappings);
        var list = mappings as List<NasPathMapping> ?? [.. mappings];
        var bytes = JsonSerializer.SerializeToUtf8Bytes(list, NasPathMappingJsonContext.Default.ListNasPathMapping);
        AtomicFile.WriteAllBytes(_filePath, bytes);
    }
}
