using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;

namespace Portal.AiHost.Core.Store;

/// <summary>Registers discovered external models in place without copying or writing to their files.</summary>
public interface IModelStoreDiscovery : IModelStore
{
    Task<IReadOnlyList<StoredModel>> RegisterDiscoveredAsync(IEnumerable<DiscoveredModelEntry> entries, CancellationToken ct);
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

                    var info = new FileInfo(full);
                    if (!info.Exists || info.LinkTarget is not null || !seenPaths.Add(full))
                    {
                        continue;
                    }

                    resolvedShards.Add((full, info.Name, info.Length));
                }

                if (resolvedShards.Count == 0)
                {
                    continue;
                }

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

                    if (!string.Equals(existing.SourceApp, entry.SourceApp, StringComparison.Ordinal))
                    {
                        existing.SourceApp = entry.SourceApp;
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
                    SourceApp = entry.SourceApp,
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
