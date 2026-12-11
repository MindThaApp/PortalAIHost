using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;

namespace Portal.AiHost.Core.Store;

/// <summary>Result of startup model reconciliation, including any merged/renamed model ID redirects.</summary>
public sealed record ReconcileResult(
    IReadOnlyList<StoredModel> ChangedModels,
    IReadOnlyDictionary<string, string> IdRedirects);

/// <summary>Registers discovered external models in place without copying or writing to their files.</summary>
public interface IModelStoreDiscovery : IModelStore
{
    Task<IReadOnlyList<StoredModel>> RegisterDiscoveredAsync(IEnumerable<DiscoveredModelEntry> entries, CancellationToken ct);

    /// <summary>Updates the file path of an existing external (linked) model in place without touching files on disk.</summary>
    Task<StoredModel> RelinkExternalAsync(string modelId, string newPath, string? displayName, string kind, string engine, CancellationToken ct) =>
        throw new NotSupportedException();

    /// <summary>
    /// Relinks a missing model (or incomplete split set) from picked file(s) or folder(s), matching by FileId / size + hash,
    /// updating <c>store.json</c> paths in place without copying or deleting any files.
    /// </summary>
    Task<StoredModel> RelinkModelAsync(
        string modelId,
        IReadOnlyList<string> pickedPaths,
        IReadOnlyList<string>? extraSearchRoots,
        CancellationToken ct) =>
        throw new NotSupportedException();

    /// <summary>
    /// Links one or more user-picked GGUF files in place (registering split sets as one entry keyed on part 1),
    /// searching watched/known/own loose folders for missing parts. Never copies files.
    /// </summary>
    Task<StoredModel> LinkInPlaceAsync(
        IReadOnlyList<string> pickedPaths,
        IReadOnlyList<string> searchRoots,
        bool allowIncompleteSplit,
        CancellationToken ct) =>
        throw new NotSupportedException();

    /// <summary>
    /// On startup: heals moved files in <c>store.json</c>, migrates and self-arranges legacy per-part split entries
    /// across any valid folders, and indexes loose complete split sets inside Host's own <c>models\</c> folder.
    /// </summary>
    Task<IReadOnlyList<StoredModel>> ReconcileAndMigrateOnStartupAsync(
        IReadOnlyList<string> searchRoots,
        CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<StoredModel>>([]);

    /// <summary>
    /// Startup reconciliation returning both changed models and any old-to-surviving model ID redirects so callers
    /// such as <c>active-models.json</c> can re-point seamlessly.
    /// </summary>
    async Task<ReconcileResult> ReconcileStartupAsync(
        IReadOnlyList<string> searchRoots,
        IReadOnlyList<string>? watchedFolders,
        CancellationToken ct)
    {
        var changed = await ReconcileAndMigrateOnStartupAsync(searchRoots, ct).ConfigureAwait(false);
        return new ReconcileResult(changed, new Dictionary<string, string>(StringComparer.Ordinal));
    }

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
                    if (IsCatalogueOwnedPathLocked(full)
                        || ModelDiscoveryScanner.IsCrossPackagePrivatePath(full, _folder.Root))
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

                    var preserveCompleteSet = existing.Files.Count > resolvedShards.Count
                        && existing.UnsupportedReason is null
                        && SplitGguf.VerifyShardsComplete(existing.Files.Select(f => f.Path).ToList()).IsComplete;

                    if (!preserveCompleteSet && !string.Equals(existing.UnsupportedReason, entry.UnsupportedReason, StringComparison.Ordinal))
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

                            if (file.FileId is null && TryExternalFileId(shard.Path) is { } fid)
                            {
                                file.FileId = fid;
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
                                FileId = TryExternalFileId(shard.Path),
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
                        FileId = TryExternalFileId(shard.Path),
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

                    if (SplitGguf.TryParse(primary, out var splitAnchor) && ordered.Count < splitAnchor.TotalParts)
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

            if (ModelDiscoveryScanner.IsCrossPackagePrivatePath(full, _folder.Root))
            {
                throw new StoreSafetyException("Files inside another app's private package folder cannot be linked.");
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
                FileId = TryExternalFileId(full),
                State = StoredFileState.Verified,
            });
            SaveManifest();
            return ToStored(m);
        });
    }

    public async Task<StoredModel> RelinkModelAsync(
        string modelId,
        IReadOnlyList<string> pickedPaths,
        IReadOnlyList<string>? extraSearchRoots,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pickedPaths);
        var cleanPicked = pickedPaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.FromComparison(PathComparison))
            .ToList();
        if (cleanPicked.Count == 0)
        {
            throw new ArgumentException("Pick a model file or folder.", nameof(pickedPaths));
        }

        if (cleanPicked.Any(p => ModelDiscoveryScanner.IsCrossPackagePrivatePath(p, _folder.Root)))
        {
            throw new StoreSafetyException("Files inside another app's private package folder cannot be linked.");
        }

        var snapshot = await GetAsync(modelId, ct).ConfigureAwait(false) ?? throw new KeyNotFoundException(modelId);
        var recordedMeta = await Locked(ct, () =>
        {
            var m = Find(modelId) ?? throw new KeyNotFoundException(modelId);
            return m.Files.Select(f => (f.Name, f.Path, f.Size, f.Sha256, f.FileId)).ToList();
        }).ConfigureAwait(false);

        var isSplit = recordedMeta.Any(f => SplitGguf.IsSplitPart(f.Name))
            || cleanPicked.Any(p => File.Exists(p) && SplitGguf.IsSplitPart(p));

        if (!isSplit)
        {
            var target = recordedMeta.FirstOrDefault();
            string matchedPath;
            if (cleanPicked.Count == 1 && Directory.Exists(cleanPicked[0]))
            {
                matchedPath = await FindMatchingFileInFolderAsync(cleanPicked[0], target.Size, target.Sha256, target.FileId, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("No matching model file (same size and checksum) was found in that folder.");
            }
            else
            {
                var file = cleanPicked.FirstOrDefault(File.Exists)
                    ?? throw new FileNotFoundException("Model file not found.", cleanPicked[0]);
                var fi = new FileInfo(file);
                if (fi.LinkTarget is not null || fi.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new StoreSafetyException("Links cannot be added. Pick the model file itself.");
                }

                if (target.Size > 0 && fi.Length != target.Size)
                {
                    throw new InvalidOperationException("That file is a different size than the missing model.");
                }

                if (!string.IsNullOrWhiteSpace(target.Sha256))
                {
                    var actualHash = await HashFileAsync(file, ct).ConfigureAwait(false);
                    if (!string.Equals(actualHash, target.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("That file does not match the missing model's checksum.");
                    }
                }

                matchedPath = file;
            }

            var header = GgufReader.Read(matchedPath);
            var arch = header.Architecture ?? "";
            var kind = EmbeddingArchitectures.Contains(arch) ? ModelKinds.Embedding : ModelKinds.Chat;
            var matchedInfo = new FileInfo(matchedPath);
            if (matchedInfo.LinkTarget is not null || matchedInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new StoreSafetyException("Links cannot be added. Pick the model file itself.");
            }

            return await Locked(ct, () =>
            {
                var m = Find(modelId) ?? throw new KeyNotFoundException(modelId);
                if (IsCatalogueOwnedPathLocked(matchedPath, exceptModelId: modelId))
                {
                    throw new StoreSafetyException("That file belongs to another host-managed model.");
                }

                if (m.Origin == ModelOrigin.Catalogue)
                {
                    m.Origin = ModelOrigin.External;
                    m.Folder = null;
                }

                if (!string.IsNullOrWhiteSpace(header.Name))
                {
                    m.DisplayName = header.Name;
                }

                m.Kind = kind;
                m.Engine = EngineKinds.LlamaServer;
                m.UnsupportedReason = null;
                m.Files.Clear();
                m.Files.Add(new ManifestFile
                {
                    Name = matchedInfo.Name,
                    Path = matchedPath,
                    Size = matchedInfo.Length,
                    Sha256 = target.Sha256,
                    FileId = TryExternalFileId(matchedPath),
                    State = StoredFileState.Verified,
                });
                SaveManifest();
                return ToStored(m);
            }).ConfigureAwait(false);
        }

        // Split GGUF relink / "Find it..."
        return await RelinkSplitModelAsync(modelId, snapshot, recordedMeta, cleanPicked, extraSearchRoots ?? [], ct).ConfigureAwait(false);
    }

    private async Task<StoredModel> RelinkSplitModelAsync(
        string modelId,
        StoredModel snapshot,
        List<(string Name, string Path, long Size, string? Sha256, string? FileId)> recordedMeta,
        List<string> cleanPicked,
        IReadOnlyList<string> extraSearchRoots,
        CancellationToken ct)
    {
        var anchorPath = snapshot.Files.Select(f => f.Path).FirstOrDefault(SplitGguf.IsSplitPart)
            ?? cleanPicked.FirstOrDefault(p => File.Exists(p) && SplitGguf.IsSplitPart(p));

        var seedFiles = new List<string>();
        var folderRoots = new List<string>(extraSearchRoots);
        foreach (var f in snapshot.Files)
        {
            if (File.Exists(f.Path))
            {
                seedFiles.Add(f.Path);
            }
        }

        foreach (var p in cleanPicked)
        {
            if (Directory.Exists(p))
            {
                folderRoots.Add(p);
            }
            else if (File.Exists(p))
            {
                seedFiles.Add(p);
                var dir = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(dir))
                {
                    folderRoots.Add(dir);
                }
            }
        }

        var shardsByIndex = new Dictionary<int, string>();
        SplitGgufPart? anchorPart = null;
        if (anchorPath is not null && SplitGguf.TryParse(anchorPath, out var parsedAnchor))
        {
            anchorPart = parsedAnchor;
            if (seedFiles.Count > 0)
            {
                var foundSet = SplitGguf.FindSiblingShardsWithNearbyFolders(seedFiles[0], folderRoots, seedFiles);
                if (foundSet is not null)
                {
                    foreach (var kv in foundSet.ShardsByIndex)
                    {
                        if (!ModelDiscoveryScanner.IsCrossPackagePrivatePath(kv.Value, _folder.Root))
                        {
                            shardsByIndex[kv.Key] = kv.Value;
                        }
                    }
                }
            }
        }

        // Also match any missing recorded shard by FileId or Size+Sha256 inside picked folders (even if renamed).
        var folderFiles = CollectCandidateFiles(folderRoots, maxDepth: 4, excludeCatalogueDirs: null, ownAllowedRoot: _folder.Root, ct);
        foreach (var rec in recordedMeta)
        {
            if (File.Exists(rec.Path))
            {
                continue;
            }

            if (SplitGguf.TryParse(rec.Name, out var recPart) && shardsByIndex.TryGetValue(recPart.PartIndex, out var already))
            {
                if (rec.Size > 0 && new FileInfo(already).Length != rec.Size)
                {
                    throw new InvalidOperationException($"Part {recPart.PartIndex} does not match the expected size.");
                }

                if (!string.IsNullOrWhiteSpace(rec.Sha256))
                {
                    var actual = await HashFileAsync(already, ct).ConfigureAwait(false);
                    if (!string.Equals(actual, rec.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"Part {recPart.PartIndex} does not match the missing model's checksum.");
                    }
                }

                continue;
            }

            var matched = await FindBestCandidateMatchAsync(rec, folderFiles, ct).ConfigureAwait(false);
            if (matched is not null && SplitGguf.TryParse(rec.Name, out var targetPart))
            {
                shardsByIndex[targetPart.PartIndex] = matched.FullPath;
            }
        }

        if (shardsByIndex.Count == 0)
        {
            throw new InvalidOperationException("No matching model files were found in that location.");
        }

        var orderedPaths = shardsByIndex.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
        var totalParts = anchorPart?.TotalParts ?? orderedPaths.Count;
        var primary = shardsByIndex.TryGetValue(1, out var p1) ? p1 : orderedPaths[0];

        string? unsupported = null;
        string? display = null;
        var kind = snapshot.Kind;
        if (shardsByIndex.ContainsKey(1))
        {
            var totalBytes = orderedPaths.Sum(p => new FileInfo(p).Length);
            var inspected = ModelDiscoveryScanner.InspectModelFile(primary, totalBytes, snapshot.SourceApp ?? DiscoverySources.Watched, null, orderedPaths);
            if (inspected is not null)
            {
                unsupported = inspected.UnsupportedReason;
                if (unsupported is null)
                {
                    display = inspected.DisplayName;
                    kind = inspected.Kind;
                }
            }

            if (unsupported is null && orderedPaths.Count < totalParts)
            {
                unsupported = DiscoveryUnsupportedReasons.SplitIncomplete;
            }
        }
        else
        {
            unsupported = DiscoveryUnsupportedReasons.SplitIncomplete;
        }

        if (display is null && anchorPart is not null)
        {
            display = anchorPart.Prefix;
        }

        return await Locked(ct, () =>
        {
            var m = Find(modelId) ?? throw new KeyNotFoundException(modelId);
            if (m.Origin == ModelOrigin.Catalogue)
            {
                m.Origin = ModelOrigin.External;
                m.Folder = null;
            }

            if (!string.IsNullOrWhiteSpace(display))
            {
                m.DisplayName = display;
            }

            m.Kind = kind;
            m.Engine = EngineKinds.LlamaServer;
            m.UnsupportedReason = unsupported;
            m.Files.Clear();
            foreach (var sp in orderedPaths)
            {
                var fi = new FileInfo(sp);
                if (!fi.Exists || fi.LinkTarget is not null)
                {
                    continue;
                }

                var oldRec = recordedMeta.FirstOrDefault(r => string.Equals(r.Name, fi.Name, StringComparison.OrdinalIgnoreCase));
                m.Files.Add(new ManifestFile
                {
                    Name = fi.Name,
                    Path = sp,
                    Size = fi.Length,
                    Sha256 = oldRec.Sha256,
                    FileId = TryExternalFileId(sp),
                    State = StoredFileState.Verified,
                });
            }

            SaveManifest();
            return ToStored(m);
        }).ConfigureAwait(false);
    }

    private bool IsCatalogueOwnedPathLocked(string fullPath, string? exceptModelId = null)
    {
        var norm = OwnedFolder.Normalize(fullPath);
        return _manifest.Models.Any(m =>
            m.Origin == ModelOrigin.Catalogue
            && !string.Equals(m.Id, exceptModelId, StringComparison.Ordinal)
            && (!string.IsNullOrWhiteSpace(m.Folder)
                && norm.StartsWith(OwnedFolder.Normalize(_folder.Resolve(m.Folder)) + Path.DirectorySeparatorChar, PathComparison)
                || m.Files.Any(f => string.Equals(OwnedFolder.Normalize(Path.Combine(_folder.Root, f.Path)), norm, PathComparison))));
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
