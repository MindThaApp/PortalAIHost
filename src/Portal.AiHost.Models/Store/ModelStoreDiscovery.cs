using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;

namespace Portal.AiHost.Core.Store;

/// <summary>Registers discovered external models in place without copying or writing to their files.</summary>
public interface IModelStoreDiscovery : IModelStore
{
    Task<IReadOnlyList<StoredModel>> RegisterDiscoveredAsync(IEnumerable<DiscoveredModelEntry> entries, CancellationToken ct);

    /// <summary>Updates the file path of an existing external (linked) model in place without touching files on disk.</summary>
    Task<StoredModel> RelinkExternalAsync(string modelId, string newPath, string? displayName, string kind, string engine, CancellationToken ct) =>
        throw new NotSupportedException();

    /// <summary>
    /// Looks again at linked models marked unsupported because their GGUF could not be read (including split sets) and
    /// clears the mark for any that now pass. Read-only on the files; returns the models that changed.
    /// </summary>
    Task<IReadOnlyList<StoredModel>> RevalidateUnsupportedAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<StoredModel>>([]);
}

public sealed partial class ModelStore : IModelStoreDiscovery
{
    public Task<IReadOnlyList<StoredModel>> RegisterDiscoveredAsync(IEnumerable<DiscoveredModelEntry> entries, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Locked<IReadOnlyList<StoredModel>>(ct, () =>
        {
            var addedOrUpdated = new List<StoredModel>();
            var dirty = false;

            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.FilePath) || !Path.IsPathFullyQualified(entry.FilePath))
                {
                    continue;
                }

                var candidatePaths = entry.ShardPaths is { Count: > 0 }
                    ? entry.ShardPaths
                    : (SplitGguf.TryParse(entry.FilePath, out _)
                        ? (SplitGguf.FindSiblingShardsWithNearbyFolders(entry.FilePath)?.OrderedPresentPaths ?? [entry.FilePath])
                        : [entry.FilePath]);

                var resolvedShards = new List<(string Path, string Name, long Size)>();
                var seenPaths = new HashSet<string>(StringComparer.FromComparison(PathComparison));
                foreach (var candidate in SplitGguf.OrderFiles(candidatePaths, p => p))
                {
                    if (string.IsNullOrWhiteSpace(candidate) || !Path.IsPathFullyQualified(candidate))
                    {
                        continue;
                    }

                    var full = Path.GetFullPath(candidate);
                    if (_folder.IsStrictlyInside(full) || string.Equals(OwnedFolder.Normalize(full), _folder.Root, PathComparison))
                    {
                        continue;
                    }

                    FileInfo info;
                    try
                    {
                        info = new FileInfo(full);
                        if (!info.Exists || info.LinkTarget is not null || !seenPaths.Add(full))
                        {
                            continue;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        continue;
                    }

                    resolvedShards.Add((full, info.Name, info.Length));
                }

                if (resolvedShards.Count == 0)
                {
                    continue;
                }

                var sourceApp = string.IsNullOrWhiteSpace(entry.SourceApp) ? null : entry.SourceApp;
                var matchingModels = _manifest.Models.Where(m =>
                    m.Origin == ModelOrigin.External &&
                    m.Files.Any(f => resolvedShards.Any(s => string.Equals(OwnedFolder.Normalize(f.Path), OwnedFolder.Normalize(s.Path), PathComparison)))).ToList();

                if (matchingModels.Count == 1)
                {
                    var existing = matchingModels[0];
                    var changed = false;
                    if (!string.Equals(existing.DisplayName, entry.DisplayName, StringComparison.Ordinal))
                    {
                        existing.DisplayName = entry.DisplayName;
                        changed = true;
                    }

                    if (!string.Equals(existing.Kind, entry.Kind, StringComparison.Ordinal))
                    {
                        existing.Kind = entry.Kind;
                        changed = true;
                    }

                    if (!string.Equals(existing.Engine, entry.Engine, StringComparison.Ordinal))
                    {
                        existing.Engine = entry.Engine;
                        changed = true;
                    }

                    if (!string.Equals(existing.SourceApp, sourceApp, StringComparison.Ordinal))
                    {
                        existing.SourceApp = sourceApp;
                        changed = true;
                    }

                    if (!string.Equals(existing.UnsupportedReason, entry.UnsupportedReason, StringComparison.Ordinal))
                    {
                        existing.UnsupportedReason = entry.UnsupportedReason;
                        changed = true;
                    }

                    foreach (var shard in resolvedShards)
                    {
                        var normShard = OwnedFolder.Normalize(shard.Path);
                        var file = existing.Files.FirstOrDefault(f => string.Equals(OwnedFolder.Normalize(f.Path), normShard, PathComparison));
                        if (file is not null)
                        {
                            if (file.Size != shard.Size)
                            {
                                file.Size = shard.Size;
                                changed = true;
                            }
                        }
                        else if (_manifest.Models.All(other => !other.Files.Any(f => string.Equals(OwnedFolder.Normalize(f.Path), normShard, PathComparison))))
                        {
                            existing.Files.Add(new ManifestFile
                            {
                                Name = shard.Name,
                                Path = shard.Path,
                                Size = shard.Size,
                                State = StoredFileState.Verified,
                            });
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        dirty = true;
                        addedOrUpdated.Add(ToStored(existing));
                    }

                    continue;
                }

                if (matchingModels.Count > 1)
                {
                    // Legacy duplicate orphan shard records remain visible so the explicit Fix migration action can merge them.
                    var updatedAny = false;
                    foreach (var existing in matchingModels)
                    {
                        foreach (var shard in resolvedShards)
                        {
                            var file = existing.Files.FirstOrDefault(f => string.Equals(f.Path, shard.Path, PathComparison));
                            if (file is not null && file.Size != shard.Size)
                            {
                                file.Size = shard.Size;
                                dirty = true;
                                updatedAny = true;
                            }
                        }
                    }

                    if (updatedAny)
                    {
                        addedOrUpdated.Add(ToStored(matchingModels[0]));
                    }

                    continue;
                }

                var primaryPath = SplitGguf.SelectPrimaryModelFile(resolvedShards.Select(s => s.Path).ToList());
                var id = PickDiscoveredId(entry.DisplayName, primaryPath);
                var model = new ManifestModel
                {
                    Id = id,
                    DisplayName = entry.DisplayName,
                    Kind = entry.Kind,
                    Engine = entry.Engine,
                    Origin = ModelOrigin.External,
                    SourceApp = sourceApp,
                    UnsupportedReason = entry.UnsupportedReason,
                };
                foreach (var shard in resolvedShards)
                {
                    model.Files.Add(new ManifestFile
                    {
                        Name = shard.Name,
                        Path = shard.Path,
                        Size = shard.Size,
                        State = StoredFileState.Verified,
                    });
                }

                _manifest.Models.Add(model);
                dirty = true;
                addedOrUpdated.Add(ToStored(model));
            }

            if (dirty)
            {
                SaveManifest();
            }

            return addedOrUpdated;
        });
    }

    public Task<IReadOnlyList<StoredModel>> RevalidateUnsupportedAsync(CancellationToken ct) =>
        Locked<IReadOnlyList<StoredModel>>(ct, () =>
        {
            var changed = new List<StoredModel>();
            foreach (var m in _manifest.Models)
            {
                if (m.Origin != ModelOrigin.External
                    || m.UnsupportedReason is not (DiscoveryUnsupportedReasons.CorruptGguf
                        or DiscoveryUnsupportedReasons.SplitIncomplete
                        or DiscoveryUnsupportedReasons.SplitInvalid)
                    || m.Files.Count == 0)
                {
                    continue;
                }

                var ordered = SplitGguf.OrderFiles(m.Files.Select(f => f.Path).ToList(), p => p);
                var primary = SplitGguf.SelectPrimaryModelFile(ordered);
                try
                {
                    if (!ordered.All(File.Exists))
                    {
                        continue;
                    }

                    var total = ordered.Sum(p => new FileInfo(p).Length);
                    var entry = ModelDiscoveryScanner.InspectModelFile(
                        primary, total, m.SourceApp ?? DiscoverySources.Watched, displayNameOverride: m.DisplayName,
                        shardPaths: ordered.Count > 1 ? ordered : null);
                    if (entry is null || entry.UnsupportedReason is not null)
                    {
                        if (entry?.UnsupportedReason is { } reason && reason != m.UnsupportedReason)
                        {
                            m.UnsupportedReason = reason;
                            changed.Add(ToStored(m));
                        }

                        continue;
                    }

                    m.UnsupportedReason = null;
                    m.Kind = entry.Kind;
                    m.Engine = entry.Engine;
                    changed.Add(ToStored(m));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    continue;
                }
            }

            if (changed.Count > 0)
            {
                SaveManifest();
            }

            return changed;
        });

    public Task<StoredModel> RelinkExternalAsync(string modelId, string newPath, string? displayName, string kind, string engine, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(newPath) || !Path.IsPathFullyQualified(newPath))
        {
            throw new ArgumentException("The path must be a full path.", nameof(newPath));
        }

        return Locked(ct, () =>
        {
            var m = Find(modelId) ?? throw new KeyNotFoundException(modelId);
            if (m.Origin != ModelOrigin.External)
            {
                throw new StoreSafetyException($"'{modelId}' is not a linked model and cannot be relinked.");
            }

            var full = Path.GetFullPath(newPath);
            if (_folder.IsStrictlyInside(full) || string.Equals(OwnedFolder.Normalize(full), _folder.Root, PathComparison))
            {
                throw new StoreSafetyException("Files inside the host's own store cannot be linked.");
            }

            var info = new FileInfo(full);
            if (!info.Exists)
            {
                throw new FileNotFoundException("Model file not found.", full);
            }

            if (info.LinkTarget is not null)
            {
                throw new StoreSafetyException("Links cannot be added. Pick the model file itself.");
            }

            if (!string.IsNullOrWhiteSpace(displayName))
            {
                m.DisplayName = displayName;
            }

            m.Kind = kind;
            m.Engine = engine;
            m.UnsupportedReason = null;
            m.Files.Clear();
            m.Files.Add(new ManifestFile
            {
                Name = info.Name,
                Path = full,
                Size = info.Length,
                State = StoredFileState.Verified,
            });
            SaveManifest();
            return ToStored(m);
        });
    }

    private string PickDiscoveredId(string displayName, string fullPath)
    {
        var stem = SafeIdChars().Replace((displayName.Length > 0 ? displayName : Path.GetFileNameWithoutExtension(fullPath)).ToLowerInvariant(), "-").Trim('-');
        if (stem.Length == 0)
        {
            stem = "model";
        }

        if (stem.Length > 40)
        {
            stem = stem[..40].Trim('-');
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fullPath.ToUpperInvariant())))[..8];
        var baseId = $"external-{stem}-{hash}";
        for (var i = 1; ; i++)
        {
            var candidate = i == 1 ? baseId : $"{baseId}-{i}";
            if (Find(candidate) is null)
            {
                return candidate;
            }
        }
    }
}
