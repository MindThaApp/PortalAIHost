using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Store;

/// <summary>Outcome of <see cref="IModelStoreImporter.ImportGgufAsync"/>.</summary>
public enum ImportStatus
{
    /// <summary>The file was copied into the store and recorded.</summary>
    Imported,

    /// <summary>The same file (same SHA-256) was already added; nothing new was stored.</summary>
    AlreadyStored,

    SourceMissing,

    /// <summary>The source is a link; links are never followed.</summary>
    SourceIsLink,

    /// <summary>The store drive does not have room for the copy; <see cref="ImportResult.NeededBytes"/> says how much.</summary>
    NotEnoughSpace,
}

public sealed record ImportResult(ImportStatus Status, StoredModel? Model = null, GgufInfo? Info = null, long NeededBytes = 0, string? Message = null)
{
    public bool Succeeded => Status is ImportStatus.Imported or ImportStatus.AlreadyStored;
}

/// <summary>"Add your own model": copies a GGUF file the user has into the host's own store.</summary>
public interface IModelStoreImporter : IModelStore
{
    /// <summary>
    /// Checks that <paramref name="sourcePath"/> is a readable GGUF file (<see cref="GgufFormatException"/> otherwise),
    /// then copies it into the store under a new model record marked as user-added. The original is only read. The
    /// copy is written as a .part, its size and SHA-256 are checked, and only then renamed into place. A cancelled
    /// or failed import removes only the .part it created. <paramref name="onCopied"/> gets the bytes copied so far.
    /// </summary>
    Task<ImportResult> ImportGgufAsync(string sourcePath, Action<long>? onCopied, CancellationToken ct);
}

public sealed partial class ModelStore : IModelStoreImporter
{
    private static readonly HashSet<string> EmbeddingArchitectures = new(StringComparer.OrdinalIgnoreCase)
    {
        "bert", "nomic-bert", "nomic-bert-moe", "jina-bert-v2", "jina-bert-v3", "modern-bert", "neo-bert",
    };

    public async Task<ImportResult> ImportGgufAsync(string sourcePath, Action<long>? onCopied, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(sourcePath))
        {
            throw new ArgumentException("The source must be a full path.", nameof(sourcePath));
        }

        var source = Path.GetFullPath(sourcePath);
        if (_folder.IsStrictlyInside(source))
        {
            throw new StoreRefusedException("That file is already inside the model store.");
        }

        var info = new FileInfo(source);
        if (!info.Exists)
        {
            return new ImportResult(ImportStatus.SourceMissing);
        }

        if (info.LinkTarget is not null)
        {
            return new ImportResult(ImportStatus.SourceIsLink);
        }

        var shardsToImport = new List<(string SourcePath, string StoreFileName, long Size)>();
        string primarySource;
        string modelBaseName;
        string displayFallback;

        if (SplitGguf.TryParse(source, out var parsedSplit))
        {
            var shardSet = SplitGguf.FindSiblingShardsWithNearbyFolders(source);
            if (shardSet is null || !shardSet.IsComplete)
            {
                var missingIdx = shardSet?.MissingIndices.FirstOrDefault() ?? 1;
                var msg = SplitGguf.FormatMissingPartMessage(missingIdx, parsedSplit.TotalParts);
                return new ImportResult(ImportStatus.SourceMissing, Message: msg);
            }

            var safePrefix = SafeStoreStem(shardSet.Prefix, maxLength: 130);
            for (var i = 1; i <= shardSet.TotalParts; i++)
            {
                var shardPath = Path.GetFullPath(shardSet.ShardsByIndex[i]);
                if (_folder.IsStrictlyInside(shardPath))
                {
                    throw new StoreRefusedException("That file is already inside the model store.");
                }

                var shardInfo = new FileInfo(shardPath);
                if (!shardInfo.Exists)
                {
                    return new ImportResult(
                        ImportStatus.SourceMissing,
                        Message: SplitGguf.FormatMissingPartMessage(i, shardSet.TotalParts));
                }

                if (shardInfo.LinkTarget is not null)
                {
                    return new ImportResult(ImportStatus.SourceIsLink);
                }

                shardsToImport.Add((shardPath, SplitGguf.FormatShardFileName(safePrefix, i, shardSet.TotalParts), shardInfo.Length));
            }

            primarySource = shardsToImport[0].SourcePath;
            modelBaseName = safePrefix + ".gguf";
            displayFallback = shardSet.Prefix;
        }
        else
        {
            primarySource = source;
            modelBaseName = SafeStoreFileName(Path.GetFileNameWithoutExtension(source));
            displayFallback = Path.GetFileNameWithoutExtension(source);
            shardsToImport.Add((source, modelBaseName, info.Length));
        }

        var header = GgufReader.Read(primarySource);
        var totalSize = shardsToImport.Sum(s => s.Size);
        var needed = totalSize + (long)(totalSize * 0.02) + (256L << 20);
        if (_disk.GetFreeBytes(_folder.Root) < needed)
        {
            return new ImportResult(ImportStatus.NotEnoughSpace, Info: header, NeededBytes: needed);
        }

        var modelId = await Locked(ct, () => PickUserModelId(modelBaseName)).ConfigureAwait(false);
        using var session = AcquireDownload(modelId);

        var architecture = header.Architecture ?? "";
        var kind = EmbeddingArchitectures.Contains(architecture) ? ModelKinds.Embedding : ModelKinds.Chat;
        var display = header.Name ?? displayFallback;
        var copiedParts = new List<(string PartPath, string Sha256, long Size)>();
        var committed = false;
        try
        {
            await Locked(ct, () =>
            {
                var m = GetOrCreateCatalogueModel(modelId);
                m.DisplayName = display;
                m.Kind = kind;
                m.Engine = EngineKinds.LlamaServer;
                m.UserAdded = true;
                SaveManifest();
            }).ConfigureAwait(false);

            long copiedBeforeCurrentShard = 0;
            foreach (var shard in shardsToImport)
            {
                await using var src = new FileStream(shard.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, useAsync: true);
                var (_, sourceId) = FileIdentity.Read(src.SafeFileHandle);
                if (sourceId is not null && await HasFileIdAsync(sourceId, ct).ConfigureAwait(false))
                {
                    throw new StoreRefusedException("That file is already inside the model store.");
                }

                if (src.Length != shard.Size)
                {
                    throw new IOException("The file changed while it was being read. Try again once it is finished.");
                }

                var part = await BeginFileAsync(modelId, shard.StoreFileName, ct).ConfigureAwait(false);
                // Track immediately so cancellation or an error during copying always removes this .part too.
                copiedParts.Add((part, "", shard.Size));

                string sha;
                long shardCopied = 0;
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    await using var dst = await OpenPartForWriteAsync(modelId, part, 1 << 20, ct).ConfigureAwait(false);
                    dst.SetLength(0); // a part this call just created, nothing to lose
                    var buffer = new byte[1 << 20];
                    var lastReport = Environment.TickCount64;
                    int n;
                    while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        hash.AppendData(buffer, 0, n);
                        await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                        shardCopied += n;
                        if (onCopied is not null && Environment.TickCount64 - lastReport > 150)
                        {
                            lastReport = Environment.TickCount64;
                            onCopied(copiedBeforeCurrentShard + shardCopied);
                        }
                    }

                    await dst.FlushAsync(ct).ConfigureAwait(false);
                    dst.Flush(flushToDisk: true);
                    sha = Convert.ToHexStringLower(hash.GetHashAndReset());
                }

                if (shardCopied != shard.Size || new FileInfo(part).Length != shard.Size)
                {
                    throw new IOException("The copy is not the same size as the original, so it was discarded.");
                }

                copiedBeforeCurrentShard += shardCopied;
                copiedParts[^1] = (part, sha, shard.Size);
                onCopied?.Invoke(copiedBeforeCurrentShard);
            }

            var importedShas = copiedParts.Select(p => p.Sha256).ToList();
            var twin = await Locked(ct, () => _manifest.Models.FirstOrDefault(m =>
                m.UserAdded && m.Id != modelId && m.Files.Count == importedShas.Count &&
                importedShas.All(sha => m.Files.Any(f =>
                    f.State != StoredFileState.Partial &&
                    string.Equals(f.Sha256, sha, StringComparison.OrdinalIgnoreCase))))).ConfigureAwait(false);
            if (twin is not null)
            {
                return new ImportResult(ImportStatus.AlreadyStored, ToStored(twin), header);
            }

            foreach (var (part, sha, shardSize) in copiedParts)
            {
                await CommitFileAsync(modelId, part, sha, shardSize, ct).ConfigureAwait(false);
            }

            committed = true;
            var stored = await GetAsync(modelId, ct).ConfigureAwait(false);
            return new ImportResult(ImportStatus.Imported, stored, header);
        }
        finally
        {
            if (!committed)
            {
                try
                {
                    foreach (var (part, _, _) in copiedParts)
                    {
                        if (part is not null)
                        {
                            await DiscardPartAsync(modelId, part, CancellationToken.None).ConfigureAwait(false);
                        }
                    }

                    await ForgetIfEmptyAsync(modelId, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException)
                {
                    // Cleanup trouble must not hide the real result; anything left is this store's own .part.
                }
            }
        }
    }

    /// <summary>A store file name from the user's file name: letters, digits, dot, dash and underscore, ending in .gguf.</summary>
    internal static string SafeStoreFileName(string stem) =>
        SafeStoreStem(stem, maxLength: 150) + ".gguf";

    internal static string SafeStoreStem(string stem, int maxLength = 150)
    {
        var s = DotRuns().Replace(UnsafeNameChars().Replace(stem, "-"), ".").Trim('-', '.', '_');
        if (s.Length == 0 || OwnedFolder.IsReservedDeviceName(s))
        {
            s = "model";
        }

        if (s.Length > maxLength)
        {
            s = s[..maxLength].Trim('-', '.', '_');
            if (s.Length == 0) s = "model";
        }

        return s;
    }

    private string PickUserModelId(string fileName)
    {
        var stem = SafeIdChars().Replace(Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant(), "-").Trim('-');
        if (stem.Length == 0)
        {
            stem = "model";
        }

        if (stem.Length > 60)
        {
            stem = stem[..60].Trim('-');
        }

        var baseId = "user-" + stem;
        for (var i = 1; ; i++)
        {
            var id = i == 1 ? baseId : baseId + "-" + i;
            if (Find(id) is null && !IsDownloading(id) && !Exists(Path.Combine(_folder.Root, id)))
            {
                return id;
            }
        }
    }

    [GeneratedRegex(@"\.{2,}")]
    private static partial Regex DotRuns();

    [GeneratedRegex("[^A-Za-z0-9._-]+")]
    private static partial Regex UnsafeNameChars();
}
