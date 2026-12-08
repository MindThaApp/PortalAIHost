using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Store;

/// <summary>Result of grouping broken orphan split-GGUF registrations in <c>store.json</c>.</summary>
public sealed record SplitMigrationResult(
    int GroupedModelsCount,
    int RemovedDuplicateRecordsCount,
    IReadOnlyList<StoredModel> UpdatedModels)
{
    public IReadOnlyDictionary<string, string> IdRedirects { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>Detects and repairs broken separate split-GGUF registrations without touching any files on disk.</summary>
public interface IModelStoreSplitMigration : IModelStore
{
    Task<int> CountOrphanSplitGroupsAsync(CancellationToken ct);

    Task<SplitMigrationResult> GroupOrphanSplitModelsAsync(CancellationToken ct);
}

public sealed partial class ModelStore : IModelStoreSplitMigration
{
    public Task<int> CountOrphanSplitGroupsAsync(CancellationToken ct) =>
        Locked(ct, () => FindOrphanSplitPlans().Count);

    public Task<SplitMigrationResult> GroupOrphanSplitModelsAsync(CancellationToken ct) =>
        Locked(ct, () =>
        {
            var plans = FindOrphanSplitPlans();
            if (plans.Count == 0)
            {
                return new SplitMigrationResult(0, 0, Array.Empty<StoredModel>());
            }

            var updated = new List<StoredModel>(plans.Count);
            var idRedirects = new Dictionary<string, string>(StringComparer.Ordinal);
            var removedRecords = 0;

            foreach (var plan in plans)
            {
                var survivor = plan.Survivor;
                var seenPaths = new HashSet<string>(
                    survivor.Files.Select(f => OwnedFolder.Normalize(f.Path)),
                    StringComparer.FromComparison(PathComparison));
                var seenIndices = survivor.Files
                    .Select(f => SplitGguf.TryParse(f.Name, out var p) ? p.PartIndex : 0)
                    .Where(idx => idx > 0)
                    .ToHashSet();

                foreach (var orphan in plan.Orphans)
                {
                    foreach (var file in orphan.Files)
                    {
                        var normPath = OwnedFolder.Normalize(file.Path);
                        var partIdx = SplitGguf.TryParse(file.Name, out var p) ? p.PartIndex : 0;
                        var newIndex = partIdx == 0 || seenIndices.Add(partIdx);
                        if (seenPaths.Add(normPath) && newIndex)
                        {
                            survivor.Files.Add(file);
                        }
                    }

                    // Metadata-only cleanup: never call RemoveAsync or touch files on disk.
                    if (_manifest.Models.Remove(orphan))
                    {
                        idRedirects[orphan.Id] = survivor.Id;
                        removedRecords++;
                    }
                }

                foreach (var diskShard in plan.MissingDiskShards)
                {
                    var normPath = OwnedFolder.Normalize(diskShard);
                    var partIdx = SplitGguf.TryParse(diskShard, out var dp) ? dp.PartIndex : 0;
                    if (!seenPaths.Add(normPath) || (partIdx > 0 && !seenIndices.Add(partIdx)))
                    {
                        continue;
                    }

                    var fi = new FileInfo(diskShard);
                    if (!fi.Exists || fi.LinkTarget is not null)
                    {
                        continue;
                    }

                    survivor.Files.Add(new ManifestFile
                    {
                        Name = fi.Name,
                        Path = diskShard,
                        Size = fi.Length,
                        State = StoredFileState.Verified,
                    });
                }

                // Keep survivor files ordered 00001..0000M in store.json too.
                var orderedFiles = SplitGguf.OrderFiles(survivor.Files, f => f.Name);
                survivor.Files.Clear();
                survivor.Files.AddRange(orderedFiles);

                // Upgrade display name if it still has a shard suffix like "model-00002-of-00003".
                if (SplitGguf.TryParse(survivor.DisplayName + ".gguf", out var nameAsPart))
                {
                    survivor.DisplayName = nameAsPart.Prefix;
                }
                else if (SplitGguf.TryParse(survivor.DisplayName, out var exactNamePart))
                {
                    survivor.DisplayName = exactNamePart.Prefix;
                }

                // If shards live across multiple folders or outside survivor.Folder, keep the grouped record as External
                // so host-store path confinement is preserved and Remove never deletes user files.
                if (survivor.Origin == ModelOrigin.Catalogue && SpansOutsideOwnFolder(survivor))
                {
                    survivor.Origin = ModelOrigin.External;
                    survivor.Folder = null;
                }

                var primaryFile = survivor.Files.FirstOrDefault(f => SplitGguf.IsPrimaryPart(f.Name));
                var primaryFull = primaryFile is null ? null : ResolveStoredPath(survivor, primaryFile);
                if (primaryFull is not null && File.Exists(primaryFull))
                {
                    try
                    {
                        var info = GgufReader.Read(primaryFull);
                        if (!string.IsNullOrWhiteSpace(info.Name))
                        {
                            survivor.DisplayName = info.Name;
                        }

                        var arch = info.Architecture ?? "";
                        if (!string.IsNullOrEmpty(arch))
                        {
                            survivor.Kind = EmbeddingArchitectures.Contains(arch) ? ModelKinds.Embedding : ModelKinds.Chat;
                            survivor.Engine = EngineKinds.LlamaServer;
                        }

                        var orderedPaths = SplitGguf.OrderFiles(survivor.Files, f => f.Name)
                            .Select(f => ResolveStoredPath(survivor, f))
                            .ToList();
                        var totalParts = SplitGguf.TryParse(primaryFull, out var pp) ? pp.TotalParts : orderedPaths.Count;
                        if (orderedPaths.Count < totalParts || !orderedPaths.All(File.Exists))
                        {
                            survivor.UnsupportedReason = DiscoveryUnsupportedReasons.SplitIncomplete;
                        }
                        else if (info.TensorCount == 0)
                        {
                            survivor.UnsupportedReason = Discovery.ModelDiscoveryScanner.ValidateSplitSet(primaryFull, info, orderedPaths);
                        }
                        else
                        {
                            survivor.UnsupportedReason = null;
                        }
                    }
                    catch (Exception ex) when (ex is GgufFormatException or IOException or UnauthorizedAccessException)
                    {
                    }
                }
                else if (survivor.Files.Count > 0)
                {
                    survivor.UnsupportedReason = DiscoveryUnsupportedReasons.SplitIncomplete;
                }

                updated.Add(ToStored(survivor));
            }

            SaveManifest();
            return new SplitMigrationResult(plans.Count, removedRecords, updated)
            {
                IdRedirects = idRedirects,
            };
        });

    private sealed record OrphanSplitPlan(
        ManifestModel Survivor,
        List<ManifestModel> Orphans,
        List<string> MissingDiskShards);

    private List<OrphanSplitPlan> FindOrphanSplitPlans()
    {
        var splitRecords = new List<(ManifestModel Model, string SequenceKey, int TotalParts, HashSet<int> Indices, int LowestIndex)>();
        foreach (var model in _manifest.Models)
        {
            if (model.Files.Count == 0)
            {
                continue;
            }

            SplitGgufPart? anchor = null;
            var indices = new HashSet<int>();
            var allSameSequence = true;
            foreach (var file in model.Files)
            {
                if (!SplitGguf.TryParse(file.Name, out var part))
                {
                    allSameSequence = false;
                    break;
                }

                anchor ??= part;
                if (!string.Equals(part.SequenceKey, anchor.SequenceKey, StringComparison.OrdinalIgnoreCase))
                {
                    allSameSequence = false;
                    break;
                }

                indices.Add(part.PartIndex);
            }

            if (allSameSequence && anchor is not null && indices.Count > 0)
            {
                splitRecords.Add((model, anchor.SequenceKey, anchor.TotalParts, indices, indices.Min()));
            }
        }

        if (splitRecords.Count == 0)
        {
            return [];
        }

        // Partition by (Origin, SequenceKey) and build disjoint groups.
        var plans = new List<OrphanSplitPlan>();
        foreach (var bucket in splitRecords.GroupBy(r => (r.Model.Origin, Key: r.SequenceKey.ToUpperInvariant())))
        {
            var remaining = bucket.OrderBy(r => r.LowestIndex).ThenBy(r => r.Model.Id, StringComparer.Ordinal).ToList();
            var used = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < remaining.Count; i++)
            {
                var seed = remaining[i];
                if (!used.Add(seed.Model.Id))
                {
                    continue;
                }

                var members = new List<(ManifestModel Model, HashSet<int> Indices, int LowestIndex)>
                {
                    (seed.Model, new HashSet<int>(seed.Indices), seed.LowestIndex),
                };
                var combinedIndices = new HashSet<int>(seed.Indices);

                for (var j = i + 1; j < remaining.Count; j++)
                {
                    var candidate = remaining[j];
                    if (used.Contains(candidate.Model.Id))
                    {
                        continue;
                    }

                    if (!combinedIndices.Overlaps(candidate.Indices) &&
                        combinedIndices.Count + candidate.Indices.Count <= seed.TotalParts)
                    {
                        used.Add(candidate.Model.Id);
                        members.Add((candidate.Model, candidate.Indices, candidate.LowestIndex));
                        foreach (var idx in candidate.Indices)
                        {
                            combinedIndices.Add(idx);
                        }
                    }
                }

                var orderedMembers = members.OrderBy(m => m.LowestIndex).ThenBy(m => m.Model.Id, StringComparer.Ordinal).ToList();
                var survivor = orderedMembers[0].Model;
                var orphans = orderedMembers.Skip(1).Select(m => m.Model).ToList();

                var missingDiskShards = new List<string>();
                if (survivor.Origin == ModelOrigin.External && combinedIndices.Count < seed.TotalParts)
                {
                    var registeredPaths = members
                        .SelectMany(m => m.Model.Files)
                        .Select(f => OwnedFolder.Normalize(f.Path))
                        .ToHashSet(StringComparer.FromComparison(PathComparison));

                    var anchorPath = survivor.Files[0].Path;
                    var shardSet = SplitGguf.FindSiblingShardsWithNearbyFolders(anchorPath);
                    if (shardSet is not null)
                    {
                        foreach (var shardPath in shardSet.OrderedPresentPaths)
                        {
                            var normShard = OwnedFolder.Normalize(shardPath);
                            if (SplitGguf.TryParse(shardPath, out var diskPart) && combinedIndices.Contains(diskPart.PartIndex))
                            {
                                continue;
                            }

                            if (!registeredPaths.Contains(normShard) &&
                                !Discovery.ModelDiscoveryScanner.IsCrossPackagePrivatePath(shardPath, _folder.Root) &&
                                !_folder.IsStrictlyInside(shardPath) &&
                                !string.Equals(normShard, _folder.Root, PathComparison) &&
                                _manifest.Models.All(other => !other.Files.Any(f => string.Equals(OwnedFolder.Normalize(f.Path), normShard, PathComparison))))
                            {
                                missingDiskShards.Add(shardPath);
                            }
                        }
                    }
                }

                if (orphans.Count > 0 || missingDiskShards.Count > 0)
                {
                    plans.Add(new OrphanSplitPlan(survivor, orphans, missingDiskShards));
                }
            }
        }

        return plans;
    }

    private string ResolveStoredPath(ManifestModel m, ManifestFile f) =>
        m.Origin == ModelOrigin.External
            ? f.Path
            : Path.Combine(_folder.Root, f.State == StoredFileState.Partial && f.PartPath is not null ? f.PartPath : f.Path);

    private bool SpansOutsideOwnFolder(ManifestModel m)
    {
        if (string.IsNullOrWhiteSpace(m.Folder))
        {
            return true;
        }

        var folderPrefix = OwnedFolder.Normalize(_folder.Resolve(m.Folder)) + Path.DirectorySeparatorChar;
        foreach (var f in m.Files)
        {
            var full = Path.IsPathRooted(f.Path)
                ? OwnedFolder.Normalize(f.Path)
                : OwnedFolder.Normalize(Path.Combine(_folder.Root, f.Path));
            if (!full.StartsWith(folderPrefix, PathComparison))
            {
                return true;
            }
        }

        return false;
    }
}
