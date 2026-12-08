using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;

namespace Portal.AiHost.Core.Store;

public sealed partial class ModelStore
{
    private const FileAttributes SkipCloudOrLinkMask =
        FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    private sealed record DiskCandidate(string FullPath, string Name, long Size, string? FileId);

    private sealed record MissingFileQuery(
        string ModelId,
        ModelOrigin Origin,
        string? Folder,
        int FileIndex,
        string Name,
        string RecordedPath,
        long Size,
        string? Sha256,
        string? FileId);

    public async Task<StoredModel> LinkInPlaceAsync(
        IReadOnlyList<string> pickedPaths,
        IReadOnlyList<string> searchRoots,
        bool allowIncompleteSplit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pickedPaths);
        var clean = pickedPaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.FromComparison(PathComparison))
            .ToList();
        if (clean.Count == 0)
        {
            throw new ArgumentException("Pick a model file from a drive on this PC.", nameof(pickedPaths));
        }

        foreach (var p in clean)
        {
            var fi = new FileInfo(p);
            if (!fi.Exists)
            {
                throw new FileNotFoundException("That file was not found.", p);
            }

            if (fi.LinkTarget is not null || fi.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new StoreSafetyException("Links cannot be added. Pick the model file itself.");
            }

            if (ModelDiscoveryScanner.IsCrossPackagePrivatePath(p, _folder.Root))
            {
                throw new StoreSafetyException("Files inside another app's private package folder cannot be linked.");
            }
        }

        var first = clean[0];
        if (!SplitGguf.TryParse(first, out var anchorPart))
        {
            var singleInfo = new FileInfo(first);
            var singleHeader = GgufReader.Read(first);
            var arch = singleHeader.Architecture ?? "";
            var kind = EmbeddingArchitectures.Contains(arch) ? ModelKinds.Embedding : ModelKinds.Chat;
            var display = !string.IsNullOrWhiteSpace(singleHeader.Name) ? singleHeader.Name : Path.GetFileNameWithoutExtension(first);
            var entry = new DiscoveredModelEntry(first, display, kind, EngineKinds.LlamaServer, singleInfo.Length, "", null, null);
            var added = await RegisterDiscoveredAsync([entry], ct).ConfigureAwait(false);
            if (added.Count > 0)
            {
                return added[0];
            }

            var all = await ListAsync(ct).ConfigureAwait(false);
            return all.FirstOrDefault(m => m.Origin == ModelOrigin.External
                    && m.Files.Any(f => string.Equals(OwnedFolder.Normalize(f.Path), OwnedFolder.Normalize(first), PathComparison)))
                ?? await AddExternalAsync(first, kind, EngineKinds.LlamaServer, ct).ConfigureAwait(false);
        }

        // Gather all shards for this split sequence across picked paths, nearby folders, watched/known folders, and loose own models\.
        var expandedRoots = new List<string>(searchRoots);
        expandedRoots.Add(_folder.Root);
        var shardSet = SplitGguf.FindSiblingShardsWithNearbyFolders(first, expandedRoots, clean);

        var shardsByIndex = new Dictionary<int, string>();
        if (shardSet is not null)
        {
            foreach (var kv in shardSet.ShardsByIndex)
            {
                if (!await IsCatalogueManagedAsync(kv.Value, ct).ConfigureAwait(false)
                    && !ModelDiscoveryScanner.IsCrossPackagePrivatePath(kv.Value, _folder.Root))
                {
                    shardsByIndex[kv.Key] = kv.Value;
                }
            }
        }

        // Also check any already-registered shards in store.json for the same sequence (in case a sibling lives in user-*).
        var existingStored = await ListAsync(ct).ConfigureAwait(false);
        foreach (var m in existingStored)
        {
            foreach (var f in m.Files)
            {
                if (SplitGguf.TryParse(f.Path, out var fp)
                    && string.Equals(fp.SequenceKey, anchorPart.SequenceKey, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(f.Path)
                    && !ModelDiscoveryScanner.IsCrossPackagePrivatePath(f.Path, _folder.Root))
                {
                    shardsByIndex.TryAdd(fp.PartIndex, Path.GetFullPath(f.Path));
                }
            }
        }

        if (shardsByIndex.Count == 0)
        {
            foreach (var p in clean)
            {
                if (SplitGguf.TryParse(p, out var cp)
                    && string.Equals(cp.SequenceKey, anchorPart.SequenceKey, StringComparison.OrdinalIgnoreCase))
                {
                    shardsByIndex.TryAdd(cp.PartIndex, p);
                }
            }
        }

        var orderedShards = shardsByIndex.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
        var missing = new List<int>();
        for (var i = 1; i <= anchorPart.TotalParts; i++)
        {
            if (!shardsByIndex.ContainsKey(i))
            {
                missing.Add(i);
            }
        }

        if (missing.Count > 0 && !allowIncompleteSplit)
        {
            throw new FileNotFoundException(SplitGguf.FormatMissingPartMessage(missing[0], anchorPart.TotalParts));
        }

        var totalBytes = orderedShards.Sum(p => new FileInfo(p).Length);
        var anchorDir = Path.GetDirectoryName(orderedShards[0]) ?? "";
        var expectedPart1Path = shardsByIndex.TryGetValue(1, out var actualPart1)
            ? actualPart1
            : Path.Combine(anchorDir, SplitGguf.FormatShardFileName(anchorPart.Prefix, 1, anchorPart.TotalParts));

        string displayName = anchorPart.Prefix;
        string modelKind = ModelKinds.Chat;
        string modelEngine = EngineKinds.LlamaServer;
        string? unsupported = null;

        if (actualPart1 is not null)
        {
            var inspected = ModelDiscoveryScanner.InspectModelFile(actualPart1, totalBytes, "", null, orderedShards);
            if (inspected is not null)
            {
                if (inspected.UnsupportedReason is DiscoveryUnsupportedReasons.CorruptGguf or DiscoveryUnsupportedReasons.DiffusionGguf or DiscoveryUnsupportedReasons.SplitInvalid)
                {
                    if (!allowIncompleteSplit || inspected.UnsupportedReason != DiscoveryUnsupportedReasons.SplitIncomplete)
                    {
                        throw new GgufFormatException("The GGUF file could not be validated as a supported model.");
                    }
                }

                unsupported = inspected.UnsupportedReason;
                modelKind = inspected.Kind;
                modelEngine = string.IsNullOrEmpty(inspected.Engine) ? EngineKinds.LlamaServer : inspected.Engine;
                if (!string.IsNullOrWhiteSpace(inspected.DisplayName)
                    && !string.Equals(inspected.DisplayName, Path.GetFileNameWithoutExtension(actualPart1), StringComparison.OrdinalIgnoreCase))
                {
                    displayName = inspected.DisplayName;
                }
            }
        }

        if (missing.Count > 0)
        {
            unsupported ??= DiscoveryUnsupportedReasons.SplitIncomplete;
        }

        return await Locked(ct, () =>
        {
            var existing = _manifest.Models.FirstOrDefault(m =>
                m.Origin == ModelOrigin.External
                && m.Files.Any(f => orderedShards.Any(s => string.Equals(OwnedFolder.Normalize(f.Path), OwnedFolder.Normalize(s), PathComparison))));

            if (existing is not null)
            {
                var seenPaths = new HashSet<string>(existing.Files.Select(f => OwnedFolder.Normalize(f.Path)), StringComparer.FromComparison(PathComparison));
                foreach (var sp in orderedShards)
                {
                    var norm = OwnedFolder.Normalize(sp);
                    if (seenPaths.Add(norm))
                    {
                        var fi = new FileInfo(sp);
                        existing.Files.Add(new ManifestFile
                        {
                            Name = fi.Name,
                            Path = sp,
                            Size = fi.Length,
                            FileId = TryExternalFileId(sp),
                            State = StoredFileState.Verified,
                        });
                    }
                }

                var reordered = SplitGguf.OrderFiles(existing.Files, f => f.Name);
                existing.Files.Clear();
                existing.Files.AddRange(reordered);
                existing.DisplayName = displayName;
                existing.Kind = modelKind;
                existing.Engine = modelEngine;
                existing.UnsupportedReason = unsupported;
                SaveManifest();
                return ToStored(existing);
            }

            // Key the single entry on part 1 (or canonical expected part 1 path when part 1 is missing).
            var id = PickDiscoveredId(displayName, expectedPart1Path);
            var model = new ManifestModel
            {
                Id = id,
                DisplayName = displayName,
                Kind = modelKind,
                Engine = modelEngine,
                Origin = ModelOrigin.External,
                UnsupportedReason = unsupported,
            };
            foreach (var sp in orderedShards)
            {
                var fi = new FileInfo(sp);
                model.Files.Add(new ManifestFile
                {
                    Name = fi.Name,
                    Path = sp,
                    Size = fi.Length,
                    FileId = TryExternalFileId(sp),
                    State = StoredFileState.Verified,
                });
            }

            _manifest.Models.Add(model);
            SaveManifest();
            return ToStored(model);
        }).ConfigureAwait(false);
    }

    private static int GetPathPriority(string path, IReadOnlyList<string> watchedRoots, string ownStoreRoot)
    {
        if (ModelDiscoveryScanner.IsCrossPackagePrivatePath(path, ownStoreRoot))
        {
            return 999;
        }

        var norm = OwnedFolder.Normalize(Path.GetFullPath(path));
        foreach (var w in watchedRoots)
        {
            if (string.Equals(norm, w, PathComparison)
                || norm.StartsWith(w + Path.DirectorySeparatorChar, PathComparison))
            {
                return 0;
            }
        }

        if (string.Equals(norm, ownStoreRoot, PathComparison)
            || norm.StartsWith(ownStoreRoot + Path.DirectorySeparatorChar, PathComparison))
        {
            return 1;
        }

        return 2;
    }

    public async Task<IReadOnlyList<StoredModel>> ReconcileAndMigrateOnStartupAsync(
        IReadOnlyList<string> searchRoots,
        CancellationToken ct) =>
        (await ReconcileStartupAsync(searchRoots, watchedFolders: null, ct).ConfigureAwait(false)).ChangedModels;

    public async Task<ReconcileResult> ReconcileStartupAsync(
        IReadOnlyList<string> searchRoots,
        IReadOnlyList<string>? watchedFolders,
        CancellationToken ct)
    {
        var normalizedWatched = (watchedFolders ?? [])
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Select(w => OwnedFolder.Normalize(Path.GetFullPath(w)))
            .Where(w => !ModelDiscoveryScanner.IsCrossPackagePrivatePath(w, _folder.Root))
            .Distinct(StringComparer.FromComparison(PathComparison))
            .ToList();

        // Phase 1: Snapshot manifest state under gate so disk I/O & hashing never block the store gate.
        var snapshot = await Locked(ct, () =>
        {
            var catDirs = new HashSet<string>(StringComparer.FromComparison(PathComparison));
            var missing = new List<MissingFileQuery>();
            var crossPackage = new List<MissingFileQuery>();
            foreach (var m in _manifest.Models)
            {
                if (m.Origin == ModelOrigin.Catalogue && !string.IsNullOrWhiteSpace(m.Folder))
                {
                    try
                    {
                        catDirs.Add(OwnedFolder.Normalize(_folder.Resolve(m.Folder)));
                    }
                    catch (StoreSafetyException)
                    {
                    }
                }

                for (var i = 0; i < m.Files.Count; i++)
                {
                    var f = m.Files[i];
                    var resolved = m.Origin == ModelOrigin.External
                        ? f.Path
                        : Path.Combine(_folder.Root, f.State == StoredFileState.Partial && f.PartPath is not null ? f.PartPath : f.Path);
                    if (f.State != StoredFileState.Partial && !File.Exists(resolved))
                    {
                        missing.Add(new MissingFileQuery(m.Id, m.Origin, m.Folder, i, f.Name, resolved, f.Size, f.Sha256, f.FileId));
                    }
                    else if (m.Origin == ModelOrigin.External && ModelDiscoveryScanner.IsCrossPackagePrivatePath(resolved, _folder.Root))
                    {
                        crossPackage.Add(new MissingFileQuery(m.Id, m.Origin, m.Folder, i, f.Name, resolved, f.Size, f.Sha256, f.FileId));
                    }
                }
            }

            return (CatalogueDirs: catDirs, Missing: missing, CrossPackage: crossPackage);
        }).ConfigureAwait(false);

        // Scan watched folders first, then other searchRoots (excluding cross-package private paths), plus loose folders inside own models\.
        var externalRoots = normalizedWatched
            .Concat(searchRoots
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(Path.GetFullPath))
            .Where(r => !ModelDiscoveryScanner.IsCrossPackagePrivatePath(r, _folder.Root))
            .Where(r => !string.Equals(OwnedFolder.Normalize(r), _folder.Root, PathComparison)
                        && !OwnedFolder.Normalize(r).StartsWith(_folder.Root + Path.DirectorySeparatorChar, PathComparison))
            .Distinct(StringComparer.FromComparison(PathComparison))
            .ToList();

        var externalCandidates = CollectCandidateFiles(externalRoots, maxDepth: 5, excludeCatalogueDirs: null, ownAllowedRoot: _folder.Root, ct);
        var looseStoreCandidates = CollectCandidateFiles([_folder.Root], maxDepth: 5, excludeCatalogueDirs: snapshot.CatalogueDirs, ownAllowedRoot: _folder.Root, ct);

        var allCandidates = new List<DiskCandidate>(externalCandidates.Count + looseStoreCandidates.Count);
        var seenCandidatePaths = new HashSet<string>(StringComparer.FromComparison(PathComparison));
        foreach (var c in externalCandidates
            .Concat(looseStoreCandidates)
            .Where(c => !ModelDiscoveryScanner.IsCrossPackagePrivatePath(c.FullPath, _folder.Root))
            .OrderBy(c => GetPathPriority(c.FullPath, normalizedWatched, _folder.Root)))
        {
            if (seenCandidatePaths.Add(OwnedFolder.Normalize(c.FullPath)))
            {
                allCandidates.Add(c);
            }
        }

        // Resolve moved-file matches and cross-package replacements outside the gate (SHA-256 verification when needed).
        var healedMatches = new Dictionary<(string ModelId, int FileIndex), DiskCandidate>();
        foreach (var query in snapshot.Missing.Concat(snapshot.CrossPackage))
        {
            ct.ThrowIfCancellationRequested();
            var match = await FindBestCandidateMatchAsync(
                (query.Name, query.RecordedPath, query.Size, query.Sha256, query.FileId),
                allCandidates,
                ct).ConfigureAwait(false);
            if (match is not null)
            {
                healedMatches[(query.ModelId, query.FileIndex)] = match;
            }
        }

        // Phase 2: Apply healed paths, self-arrange/migrate legacy split entries, and index loose complete sets in models\.
        return await Locked(ct, () =>
        {
            var changedModels = new HashSet<ManifestModel>();
            var idRedirects = new Dictionary<string, string>(StringComparer.Ordinal);
            var healedFromCrossPackage = new HashSet<string>(StringComparer.Ordinal);
            var dirty = false;

            // 2a. Heal moved files and replace cross-package private paths in store.json.
            foreach (var (key, match) in healedMatches)
            {
                var model = Find(key.ModelId);
                if (model is null || key.FileIndex < 0 || key.FileIndex >= model.Files.Count)
                {
                    continue;
                }

                var f = model.Files[key.FileIndex];
                var currentPath = model.Origin == ModelOrigin.External
                    ? f.Path
                    : Path.Combine(_folder.Root, f.State == StoredFileState.Partial && f.PartPath is not null ? f.PartPath : f.Path);
                var isCrossPackage = model.Origin == ModelOrigin.External
                    && ModelDiscoveryScanner.IsCrossPackagePrivatePath(currentPath, _folder.Root);
                if ((!isCrossPackage && File.Exists(currentPath)) || !File.Exists(match.FullPath))
                {
                    continue;
                }

                if (isCrossPackage)
                {
                    healedFromCrossPackage.Add(model.Id);
                }

                if (model.Origin == ModelOrigin.Catalogue)
                {
                    // File moved out of its host-managed folder: convert to External (preserving UserAdded) so Remove never deletes user-moved files.
                    model.Origin = ModelOrigin.External;
                    model.Folder = null;
                    foreach (var other in model.Files)
                    {
                        if (!Path.IsPathRooted(other.Path))
                        {
                            other.Path = Path.Combine(_folder.Root, other.Path);
                        }
                    }
                }

                f.Path = match.FullPath;
                f.Name = match.Name;
                f.Size = match.Size;
                f.FileId = match.FileId ?? TryExternalFileId(match.FullPath);
                if (GetPathPriority(match.FullPath, normalizedWatched, _folder.Root) == 0)
                {
                    model.SourceApp = DiscoverySources.Watched;
                }

                dirty = true;
                changedModels.Add(model);
            }

            // 2a-bis. Deduplicate external single-file entries that refer to the exact same model file (name + size),
            // preferring user watched folders > own models folder > other valid locations (never cross-package private paths).
            var singleFileGroups = _manifest.Models
                .Where(m => m.Origin == ModelOrigin.External
                    && m.Files.Count == 1
                    && m.Files[0].State != StoredFileState.Partial
                    && !SplitGguf.IsSplitPart(m.Files[0].Name))
                .GroupBy(m => (Name: m.Files[0].Name.ToUpperInvariant(), m.Files[0].Size))
                .Where(g => g.Count() > 1)
                .ToList();
            foreach (var dupGroup in singleFileGroups)
            {
                var ordered = dupGroup
                    .OrderBy(m => GetPathPriority(m.Files[0].Path, normalizedWatched, _folder.Root))
                    .ThenBy(m => healedFromCrossPackage.Contains(m.Id) ? 1 : 0)
                    .ThenBy(m => m.Id, StringComparer.Ordinal)
                    .ToList();
                var survivor = ordered[0];
                foreach (var orphan in ordered.Skip(1))
                {
                    if (orphan.UserAdded)
                    {
                        survivor.UserAdded = true;
                    }

                    // Metadata-only merge: NEVER touch or delete files on disk.
                    _manifest.Models.Remove(orphan);
                    idRedirects[orphan.Id] = survivor.Id;
                    dirty = true;
                    changedModels.Add(survivor);
                }
            }

            // 2b. Self-arrange & migrate legacy per-part split entries across any valid folders (legacy layouts).
            var diskSplitMap = new Dictionary<string, List<(SplitGgufPart Part, DiskCandidate Candidate)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in allCandidates)
            {
                if (!SplitGguf.TryParse(c.FullPath, out var part))
                {
                    continue;
                }

                if (!diskSplitMap.TryGetValue(part.SequenceKey, out var list))
                {
                    list = [];
                    diskSplitMap[part.SequenceKey] = list;
                }

                list.Add((part, c));
            }

            var splitModelGroups = new Dictionary<string, List<(ManifestModel Model, SplitGgufPart Anchor)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var model in _manifest.Models)
            {
                if (model.Files.Count == 0 || model.Files.Any(f => f.State == StoredFileState.Partial))
                {
                    continue;
                }

                SplitGgufPart? anchor = null;
                var sameSeq = true;
                foreach (var f in model.Files)
                {
                    if (!SplitGguf.TryParse(f.Name, out var p))
                    {
                        sameSeq = false;
                        break;
                    }

                    anchor ??= p;
                    if (!string.Equals(p.SequenceKey, anchor.SequenceKey, StringComparison.OrdinalIgnoreCase))
                    {
                        sameSeq = false;
                        break;
                    }
                }

                if (sameSeq && anchor is not null)
                {
                    if (!splitModelGroups.TryGetValue(anchor.SequenceKey, out var group))
                    {
                        group = [];
                        splitModelGroups[anchor.SequenceKey] = group;
                    }

                    group.Add((model, anchor));
                }
            }

            foreach (var (seqKey, group) in splitModelGroups)
            {
                var totalParts = group[0].Anchor.TotalParts;
                int ModelPriority(ManifestModel m) =>
                    m.Files.Count == 0
                        ? int.MaxValue
                        : m.Files.Min(f =>
                        {
                            var full = m.Origin == ModelOrigin.External ? f.Path : Path.Combine(_folder.Root, f.Path);
                            return GetPathPriority(full, normalizedWatched, _folder.Root);
                        });

                var orderedGroup = group
                    .OrderBy(g => ModelPriority(g.Model))
                    .ThenBy(g => healedFromCrossPackage.Contains(g.Model.Id) ? 1 : 0)
                    .ThenBy(g => g.Model.Files.Min(f => SplitGguf.TryParse(f.Name, out var p) ? p.PartIndex : int.MaxValue))
                    .ThenBy(g => g.Model.Id, StringComparer.Ordinal)
                    .ToList();

                var survivor = orderedGroup[0].Model;
                var orphans = orderedGroup.Skip(1).Select(g => g.Model).ToList();

                // Gather all present shards by 1-based index, preferring user watched folders > own models folder > other valid paths,
                // and NEVER preferring or keeping a cross-package private path when a valid copy exists.
                var byIndex = new Dictionary<int, (string Path, string Name, long Size, string? Sha256, string? FileId, int Priority)>();
                void ConsiderShard(int partIndex, string path, string name, long size, string? sha256, string? fileId, bool allowCrossPackageFallback)
                {
                    var prio = GetPathPriority(path, normalizedWatched, _folder.Root);
                    if (!allowCrossPackageFallback && prio >= 999)
                    {
                        return;
                    }

                    if (!byIndex.TryGetValue(partIndex, out var existing) || prio < existing.Priority)
                    {
                        byIndex[partIndex] = (path, name, size, sha256 ?? existing.Sha256, fileId, prio);
                    }
                }

                foreach (var g in orderedGroup)
                {
                    foreach (var f in g.Model.Files)
                    {
                        var full = g.Model.Origin == ModelOrigin.External ? f.Path : Path.Combine(_folder.Root, f.Path);
                        if (SplitGguf.TryParse(f.Name, out var p) && File.Exists(full))
                        {
                            ConsiderShard(p.PartIndex, Path.GetFullPath(full), f.Name, new FileInfo(full).Length, f.Sha256, f.FileId ?? TryExternalFileId(full), allowCrossPackageFallback: true);
                        }
                    }
                }

                if (diskSplitMap.TryGetValue(seqKey, out var diskMatches))
                {
                    foreach (var (part, cand) in diskMatches)
                    {
                        ConsiderShard(part.PartIndex, cand.FullPath, cand.Name, cand.Size, null, cand.FileId, allowCrossPackageFallback: false);
                    }
                }

                // Also check nearby folders of any existing shard in the group.
                if (byIndex.Count < totalParts && byIndex.Count > 0)
                {
                    var anyPath = byIndex.Values.First().Path;
                    if (SplitGguf.FindSiblingShardsWithNearbyFolders(anyPath) is { } nearby)
                    {
                        foreach (var kv in nearby.ShardsByIndex)
                        {
                            var fi = new FileInfo(kv.Value);
                            if (fi.Exists && fi.LinkTarget is null)
                            {
                                ConsiderShard(kv.Key, Path.GetFullPath(kv.Value), fi.Name, fi.Length, null, TryExternalFileId(kv.Value), allowCrossPackageFallback: false);
                            }
                        }
                    }
                }

                var survivorCurrentPaths = survivor.Files
                    .Select(f => OwnedFolder.Normalize(survivor.Origin == ModelOrigin.External ? f.Path : Path.Combine(_folder.Root, f.Path)))
                    .ToList();
                var targetPaths = byIndex.OrderBy(kv => kv.Key).Select(kv => kv.Value.Path).ToList();
                var pathsChanged = targetPaths.Count > 0
                    && !survivorCurrentPaths.SequenceEqual(targetPaths.Select(OwnedFolder.Normalize), StringComparer.FromComparison(PathComparison));

                var needsMerge = orphans.Count > 0 || byIndex.Count > survivor.Files.Count || pathsChanged;
                var isLegacyShardName = SplitGguf.TryParse(survivor.DisplayName + ".gguf", out _) || SplitGguf.TryParse(survivor.DisplayName, out _);
                var hadMissing = byIndex.Count < totalParts;

                if (!needsMerge && !isLegacyShardName && !hadMissing && survivor.UnsupportedReason is null)
                {
                    continue;
                }

                // Only convert Catalogue -> External if shards span multiple folders or outside survivor.Folder.
                var spansOutsideOwn = survivor.Origin == ModelOrigin.Catalogue && (
                    string.IsNullOrWhiteSpace(survivor.Folder)
                    || targetPaths.Any(p => !OwnedFolder.Normalize(p).StartsWith(OwnedFolder.Normalize(_folder.Resolve(survivor.Folder!)) + Path.DirectorySeparatorChar, PathComparison)));

                if (spansOutsideOwn)
                {
                    survivor.Origin = ModelOrigin.External;
                    survivor.Folder = null;
                }

                if (byIndex.Count > 0)
                {
                    survivor.Files.Clear();
                    foreach (var kv in byIndex.OrderBy(k => k.Key))
                    {
                        var item = kv.Value;
                        var storedPath = survivor.Origin == ModelOrigin.Catalogue
                            ? _folder.ToRelative(item.Path)
                            : item.Path;
                        survivor.Files.Add(new ManifestFile
                        {
                            Name = item.Name,
                            Path = storedPath,
                            Size = item.Size,
                            Sha256 = item.Sha256,
                            FileId = item.FileId,
                            State = StoredFileState.Verified,
                        });
                    }

                    if (survivor.Origin == ModelOrigin.External
                        && byIndex.Values.Any(v => v.Priority == 0))
                    {
                        survivor.SourceApp = DiscoverySources.Watched;
                    }
                }

                foreach (var orphan in orphans)
                {
                    if (orphan.UserAdded)
                    {
                        survivor.UserAdded = true;
                    }

                    // Metadata-only removal: NEVER touch or delete any files on disk.
                    _manifest.Models.Remove(orphan);
                    idRedirects[orphan.Id] = survivor.Id;
                }

                if (isLegacyShardName)
                {
                    survivor.DisplayName = orderedGroup[0].Anchor.Prefix;
                }

                if (byIndex.TryGetValue(1, out var p1))
                {
                    var orderedAll = byIndex.OrderBy(k => k.Key).Select(k => k.Value.Path).ToList();
                    var totalBytes = byIndex.Values.Sum(v => v.Size);
                    var inspected = ModelDiscoveryScanner.InspectModelFile(p1.Path, totalBytes, survivor.SourceApp ?? DiscoverySources.Watched, null, orderedAll);
                    if (inspected is not null)
                    {
                        survivor.UnsupportedReason = inspected.UnsupportedReason;
                        if (!string.IsNullOrWhiteSpace(inspected.DisplayName)
                            && !string.Equals(inspected.DisplayName, Path.GetFileNameWithoutExtension(p1.Path), StringComparison.OrdinalIgnoreCase))
                        {
                            survivor.DisplayName = inspected.DisplayName;
                        }

                        if (inspected.UnsupportedReason is null)
                        {
                            survivor.Kind = inspected.Kind;
                            survivor.Engine = inspected.Engine;
                        }
                    }

                    if (survivor.UnsupportedReason is null && byIndex.Count < totalParts)
                    {
                        survivor.UnsupportedReason = DiscoveryUnsupportedReasons.SplitIncomplete;
                    }
                }
                else
                {
                    survivor.UnsupportedReason = DiscoveryUnsupportedReasons.SplitIncomplete;
                }

                dirty = true;
                changedModels.Add(survivor);
            }

            // 2c. Bug 5: Index loose complete split sets sitting inside Host's own models\ folder
            // (skipping any split sequence already registered from a watched/external location).
            var registeredPaths = new HashSet<string>(StringComparer.FromComparison(PathComparison));
            var registeredSplitSequences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in _manifest.Models)
            {
                foreach (var f in m.Files)
                {
                    var resolved = m.Origin == ModelOrigin.External ? f.Path : Path.Combine(_folder.Root, f.Path);
                    registeredPaths.Add(OwnedFolder.Normalize(resolved));
                    if (SplitGguf.TryParse(f.Name, out var regPart))
                    {
                        registeredSplitSequences.Add(regPart.SequenceKey);
                    }
                }
            }

            var looseSplits = new Dictionary<string, Dictionary<int, (SplitGgufPart Part, DiskCandidate Candidate)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in looseStoreCandidates)
            {
                if (registeredPaths.Contains(OwnedFolder.Normalize(c.FullPath)) || !SplitGguf.TryParse(c.FullPath, out var part))
                {
                    continue;
                }

                if (registeredSplitSequences.Contains(part.SequenceKey))
                {
                    continue;
                }

                if (!looseSplits.TryGetValue(part.SequenceKey, out var map))
                {
                    map = [];
                    looseSplits[part.SequenceKey] = map;
                }

                map.TryAdd(part.PartIndex, (part, c));
            }

            foreach (var (seqKey, map) in looseSplits)
            {
                var totalParts = map.Values.First().Part.TotalParts;
                if (map.Count < totalParts && diskSplitMap.TryGetValue(seqKey, out var extra))
                {
                    foreach (var (part, cand) in extra)
                    {
                        if (!registeredPaths.Contains(OwnedFolder.Normalize(cand.FullPath)))
                        {
                            map.TryAdd(part.PartIndex, (part, cand));
                        }
                    }
                }

                if (map.Count < totalParts || !map.ContainsKey(1))
                {
                    continue;
                }

                var ordered = map.OrderBy(k => k.Key).Select(k => k.Value.Candidate).ToList();
                var orderedPaths = ordered.Select(c => c.FullPath).ToList();
                var totalBytes = ordered.Sum(c => c.Size);
                var inspected = ModelDiscoveryScanner.InspectModelFile(ordered[0].FullPath, totalBytes, DiscoverySources.Watched, null, orderedPaths);
                if (inspected is null || inspected.UnsupportedReason is not null)
                {
                    continue;
                }

                var display = string.Equals(inspected.DisplayName, Path.GetFileNameWithoutExtension(ordered[0].FullPath), StringComparison.OrdinalIgnoreCase)
                    ? map[1].Part.Prefix
                    : inspected.DisplayName;

                var id = PickDiscoveredId(display, ordered[0].FullPath);
                var model = new ManifestModel
                {
                    Id = id,
                    DisplayName = display,
                    Kind = inspected.Kind,
                    Engine = inspected.Engine,
                    Origin = ModelOrigin.External,
                    SourceApp = DiscoverySources.Watched,
                };
                foreach (var c in ordered)
                {
                    model.Files.Add(new ManifestFile
                    {
                        Name = c.Name,
                        Path = c.FullPath,
                        Size = c.Size,
                        FileId = c.FileId,
                        State = StoredFileState.Verified,
                    });
                    registeredPaths.Add(OwnedFolder.Normalize(c.FullPath));
                }

                _manifest.Models.Add(model);
                dirty = true;
                changedModels.Add(model);
            }

            if (dirty)
            {
                SaveManifest();
            }

            // Resolve transitive redirect chains cleanly.
            var resolvedRedirects = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (fromId, initialTarget) in idRedirects)
            {
                var target = initialTarget;
                var seen = new HashSet<string>(StringComparer.Ordinal) { fromId };
                while (idRedirects.TryGetValue(target, out var next) && seen.Add(next))
                {
                    target = next;
                }

                if (!string.Equals(fromId, target, StringComparison.Ordinal))
                {
                    resolvedRedirects[fromId] = target;
                }
            }

            return new ReconcileResult(changedModels.Select(ToStored).ToList(), resolvedRedirects);
        }).ConfigureAwait(false);
    }

    private Task<bool> IsCatalogueManagedAsync(string fullPath, CancellationToken ct) =>
        Locked(ct, () => IsCatalogueOwnedPathLocked(fullPath));

    private static async Task<string?> FindMatchingFileInFolderAsync(
        string folder,
        long expectedSize,
        string? expectedSha256,
        string? expectedFileId,
        CancellationToken ct)
    {
        var candidates = CollectCandidateFiles([folder], maxDepth: 4, excludeCatalogueDirs: null, ownAllowedRoot: null, ct);
        var match = await FindBestCandidateMatchAsync(("", "", expectedSize, expectedSha256, expectedFileId), candidates, ct).ConfigureAwait(false);
        return match?.FullPath;
    }

    private static async Task<DiskCandidate?> FindBestCandidateMatchAsync(
        (string Name, string Path, long Size, string? Sha256, string? FileId) recorded,
        IReadOnlyList<DiskCandidate> candidates,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(recorded.FileId))
        {
            var byId = candidates.FirstOrDefault(c => string.Equals(c.FileId, recorded.FileId, StringComparison.Ordinal));
            if (byId is not null && (recorded.Size <= 0 || byId.Size == recorded.Size))
            {
                return byId;
            }
        }

        if (recorded.Size <= 0)
        {
            return null;
        }

        var sizeMatches = candidates.Where(c => c.Size == recorded.Size).ToList();
        if (sizeMatches.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(recorded.Sha256))
        {
            foreach (var c in sizeMatches)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var actual = await HashFileAsync(c.FullPath, ct).ConfigureAwait(false);
                    if (string.Equals(actual, recorded.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        return c;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            return null;
        }

        if (!string.IsNullOrWhiteSpace(recorded.Name))
        {
            var exactName = sizeMatches.FirstOrDefault(c => string.Equals(c.Name, recorded.Name, StringComparison.OrdinalIgnoreCase));
            if (exactName is not null)
            {
                return exactName;
            }

            if (SplitGguf.TryParse(recorded.Name, out var recSplit))
            {
                var sameSplit = sizeMatches.FirstOrDefault(c =>
                    SplitGguf.TryParse(c.Name, out var candSplit)
                    && string.Equals(candSplit.SequenceKey, recSplit.SequenceKey, StringComparison.OrdinalIgnoreCase)
                    && candSplit.PartIndex == recSplit.PartIndex);
                if (sameSplit is not null)
                {
                    return sameSplit;
                }
            }
        }

        return sizeMatches.Count == 1 ? sizeMatches[0] : null;
    }

    private static List<DiskCandidate> CollectCandidateFiles(
        IReadOnlyList<string> roots,
        int maxDepth,
        HashSet<string>? excludeCatalogueDirs,
        string? ownAllowedRoot,
        CancellationToken ct)
    {
        var results = new List<DiskCandidate>();
        var seenDirs = new HashSet<string>(StringComparer.FromComparison(PathComparison));

        foreach (var root in roots)
        {
            if (ct.IsCancellationRequested || string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            if (ModelDiscoveryScanner.IsCrossPackagePrivatePath(root, ownAllowedRoot))
            {
                continue;
            }

            var queue = new Queue<(string Dir, int Depth)>();
            queue.Enqueue((Path.GetFullPath(root), 0));

            while (queue.Count > 0 && !ct.IsCancellationRequested)
            {
                var (dir, depth) = queue.Dequeue();
                var normDir = OwnedFolder.Normalize(dir);
                if (!seenDirs.Add(normDir))
                {
                    continue;
                }

                if (ModelDiscoveryScanner.IsCrossPackagePrivatePath(normDir, ownAllowedRoot))
                {
                    continue;
                }

                if (excludeCatalogueDirs is not null && excludeCatalogueDirs.Contains(normDir))
                {
                    continue;
                }

                try
                {
                    var di = new DirectoryInfo(dir);
                    if (!di.Exists || (di.Attributes & SkipCloudOrLinkMask) != 0)
                    {
                        continue;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    continue;
                }

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(dir, "*.gguf", SearchOption.TopDirectoryOnly);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    files = [];
                }

                foreach (var file in files)
                {
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    try
                    {
                        var fi = new FileInfo(file);
                        if (!fi.Exists || (fi.Attributes & SkipCloudOrLinkMask) != 0)
                        {
                            continue;
                        }

                        var full = Path.GetFullPath(file);
                        results.Add(new DiskCandidate(full, fi.Name, fi.Length, TryExternalFileId(full)));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                    }
                }

                if (depth >= maxDepth)
                {
                    continue;
                }

                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                    {
                        queue.Enqueue((sub, depth + 1));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        return results;
    }
}
