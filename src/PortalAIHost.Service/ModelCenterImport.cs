using System.Diagnostics;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Platform.Windows.Pipes;

namespace PortalAIHost.Service;

/// <summary>
/// "Add your own model": links a GGUF file in place by default (zero copy, read-only), or explicitly copies it into
/// the host's models folder when <c>copyIntoStore</c> is true. Also handles relinking missing external models.
/// </summary>
internal sealed partial class ModelCenter
{
    private static readonly HashSet<string> ImportEmbeddingArchitectures = new(StringComparer.OrdinalIgnoreCase)
    {
        "bert", "nomic-bert", "nomic-bert-moe", "jina-bert-v2", "jina-bert-v3", "modern-bert", "neo-bert",
    };

    /// <summary>
    /// Checks the file up front (a path, a readable GGUF header) and either links it in place (default) or starts
    /// copying it into the models folder (<paramref name="copyIntoStore"/> = true).
    /// </summary>
    public Task<Task> StartImportAsync(string path, CancellationToken ct, bool copyIntoStore = false) =>
        StartImportAsync([path], ct, copyIntoStore, allowIncompleteSplit: false);

    /// <summary>
    /// Links one or more user-picked GGUF files in place (registering split sets as one entry keyed on part 1),
    /// or copies into the models folder when <paramref name="copyIntoStore"/> is true.
    /// </summary>
    public async Task<Task> StartImportAsync(
        IReadOnlyList<string> paths,
        CancellationToken ct,
        bool copyIntoStore = false,
        bool allowIncompleteSplit = true)
    {
        if (_store is null || (copyIntoStore && _store is not IModelStoreImporter))
        {
            throw new ControlPipeException(ErrorCodes.FeatureDisabled, "The models folder is not available.");
        }

        if (_disposed)
        {
            throw new ControlPipeException(ErrorCodes.HostStopping, "The host is shutting down.");
        }

        if (paths is null || paths.Count == 0)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "Pick a model file from a drive on this PC.");
        }

        var cleanPaths = new List<string>(paths.Count);
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathFullyQualified(raw))
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "Pick a model file from a drive on this PC.");
            }

            if (!string.Equals(Path.GetExtension(raw), ".gguf", StringComparison.OrdinalIgnoreCase))
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "This is not a GGUF model file. Pick a file that ends in .gguf.");
            }

            var info = new FileInfo(raw);
            if (!info.Exists)
            {
                throw new ControlPipeException(ErrorCodes.NotFound, "That file was not found.");
            }

            if (info.LinkTarget is not null)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "Links cannot be added. Pick the model file itself.");
            }

            cleanPaths.Add(Path.GetFullPath(raw));
        }

        var primaryPicked = cleanPaths[0];
        if (!copyIntoStore)
        {
            if (_store is ModelStore ms)
            {
                foreach (var p in cleanPaths)
                {
                    if (ms.IsManagedHostPath(p))
                    {
                        throw new ControlPipeException(ErrorCodes.InvalidRequest, "That file is already inside the model store.");
                    }
                }
            }

            StoredModel linked;
            try
            {
                if (_store is IModelStoreDiscovery discovery)
                {
                    linked = await discovery.LinkInPlaceAsync(cleanPaths, SearchRootsForSplitDiscovery(), allowIncompleteSplit, ct).ConfigureAwait(false);
                }
                else
                {
                    var header = GgufReader.Read(primaryPicked);
                    var kind = ImportEmbeddingArchitectures.Contains(header.Architecture ?? "") ? ModelKinds.Embedding : ModelKinds.Chat;
                    linked = await _store.AddExternalAsync(primaryPicked, kind, EngineKinds.LlamaServer, ct).ConfigureAwait(false);
                }
            }
            catch (GgufFormatException ex)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
            }
            catch (FileNotFoundException ex)
            {
                throw new ControlPipeException(ErrorCodes.NotFound, ex.Message);
            }
            catch (StoreSafetyException ex)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
            }
            catch (StoreRefusedException ex)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "The file could not be linked: " + ex.Message);
            }

            foreach (var f in linked.Files)
            {
                ClearDismissedPath(f.Path);
            }

            _lastStored = null;
            var splitSummary = SplitGguf.SummarizeFiles(linked.Files.Select(f => f.Path).ToList());
            var message = splitSummary is { MissingParts.Count: > 0 }
                ? $"Linked {linked.DisplayName} in place ({SplitGguf.FormatMissingPartsMessage(splitSummary.MissingParts, splitSummary.TotalParts)})."
                : $"Linked {linked.DisplayName} in place.";
            await PushStoreSafeAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Import,
                State = StoreStates.Done,
                CatalogueId = linked.Id,
                Fraction = 1,
                BytesDone = 0,
                BytesTotal = linked.TotalBytes,
                Message = message,
            }).ConfigureAwait(false);
            return Task.CompletedTask;
        }

        var path = primaryPicked;
        var headerPath = path;
        var total = new FileInfo(path).Length;
        if (SplitGguf.TryParse(path, out _))
        {
            var shardSet = SplitGguf.FindSiblingShardsWithNearbyFolders(path, SearchRootsForSplitDiscovery(), cleanPaths);
            var candidatePaths = shardSet?.OrderedPresentPaths ?? [path];
            var verification = SplitGguf.VerifyShardsComplete(candidatePaths);
            if (!verification.IsComplete)
            {
                throw new ControlPipeException(ErrorCodes.NotFound, verification.ErrorMessage!);
            }

            headerPath = shardSet!.PrimaryPath!;
            total = shardSet.OrderedPresentPaths.Sum(p => new FileInfo(p).Length);
        }

        try
        {
            _ = GgufReader.Read(headerPath);
        }
        catch (GgufFormatException ex)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "The file could not be read: " + ex.Message);
        }

        var importer = (IModelStoreImporter)_store;
        var cts = BeginOperation(StoreOperations.Import);
        try
        {
            await PushStoreAsync(new StoreProgressEvent { Operation = StoreOperations.Import, State = StoreStates.Running, BytesTotal = total }).ConfigureAwait(false);
        }
        catch
        {
            EndOperation(cts);
            throw;
        }

        return Task.Run(() => ImportCoreAsync(importer, path, total, cts), CancellationToken.None);
    }

    /// <summary>Updates the file path(s) of a missing linked/user model in place without copying or deleting files.</summary>
    public Task<StoredModel> RelinkAsync(string modelId, string newPath, CancellationToken ct) =>
        RelinkAsync(modelId, [newPath], ct);

    /// <summary>Updates the file path(s) of a missing linked/user model from picked file(s) or folder(s), matching by size and hash.</summary>
    public async Task<StoredModel> RelinkAsync(string modelId, IReadOnlyList<string> paths, CancellationToken ct)
    {
        if (_store is not IModelStoreDiscovery discovery)
        {
            throw new ControlPipeException(ErrorCodes.FeatureDisabled, "The models folder is not available.");
        }

        if (_disposed)
        {
            throw new ControlPipeException(ErrorCodes.HostStopping, "The host is shutting down.");
        }

        if (paths is null || paths.Count == 0)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "Pick a model file or folder on this PC.");
        }

        var cleanPaths = new List<string>(paths.Count);
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathFullyQualified(raw))
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "Pick a model file or folder on this PC.");
            }

            var full = Path.GetFullPath(raw);
            if (!File.Exists(full) && !Directory.Exists(full))
            {
                throw new ControlPipeException(ErrorCodes.NotFound, "That file or folder was not found.");
            }

            if (File.Exists(full) && new FileInfo(full).LinkTarget is not null)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "Links cannot be added. Pick the model file itself.");
            }

            cleanPaths.Add(full);
        }

        StoredModel updated;
        try
        {
            updated = await discovery.RelinkModelAsync(modelId, cleanPaths, SearchRootsForSplitDiscovery(), ct).ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            throw new ControlPipeException(ErrorCodes.NotFound, "That model is not on this PC.");
        }
        catch (GgufFormatException ex)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
        }
        catch (StoreSafetyException ex)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
        }
        catch (FileNotFoundException ex)
        {
            throw new ControlPipeException(ErrorCodes.NotFound, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "The model could not be relinked: " + ex.Message);
        }

        foreach (var f in updated.Files)
        {
            ClearDismissedPath(f.Path);
        }

        _lastStored = null;
        if (_activeId(updated.Kind) == updated.Id && Hooks.RefreshActive is { } refresh)
        {
            await refresh(ct).ConfigureAwait(false);
        }

        return updated;
    }

    private async Task ImportCoreAsync(IModelStoreImporter importer, string path, long total, CancellationTokenSource cts)
    {
        try
        {
            var result = await importer.ImportGgufAsync(path, copied =>
            {
                PushStoreAsync(new StoreProgressEvent
                {
                    Operation = StoreOperations.Import, State = StoreStates.Running,
                    Fraction = Math.Min(1.0, (double)copied / Math.Max(1, total)), BytesDone = copied, BytesTotal = total,
                }).Observe("import_progress");
            }, cts.Token).ConfigureAwait(false);

            switch (result.Status)
            {
                case ImportStatus.Imported:
                case ImportStatus.AlreadyStored:
                    await ReplaceMatchingExternalLinkAsync(path, result.Model).ConfigureAwait(false);
                    _lastStored = null;
                    await PushStoreAsync(new StoreProgressEvent
                    {
                        Operation = StoreOperations.Import, State = StoreStates.Done, CatalogueId = result.Model?.Id, Fraction = 1,
                        BytesDone = total, BytesTotal = total,
                        Message = result.Status == ImportStatus.AlreadyStored
                            ? "That model was already added."
                            : "Added " + (result.Model?.DisplayName ?? "your model") + ".",
                    }).ConfigureAwait(false);
                    break;
                default:
                    await PushStoreAsync(new StoreProgressEvent
                    {
                        Operation = StoreOperations.Import, State = StoreStates.Failed,
                        Message = result.Message ?? (result.Status switch
                        {
                            ImportStatus.NotEnoughSpace => $"Not enough space in the models folder: this file needs about {result.NeededBytes / 1e9:0.0} GB free.",
                            ImportStatus.SourceMissing => "That file was not found.",
                            _ => "Links cannot be added. Pick the model file itself.",
                        }),
                    }).ConfigureAwait(false);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            await PushStoreSafeAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Import, State = StoreStates.Cancelled, Message = "Adding the model was cancelled.",
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            BackgroundTasks.Breadcrumb("import_model:" + ex.GetType().Name);
            await PushStoreSafeAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Import, State = StoreStates.Failed, Message = ex.Message,
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Anything unexpected (a busy model, a missing record): still end the operation so the page is not left busy.
            Trace.WriteLine("Portal AI Host: import failed: " + ex.GetType().Name);
            BackgroundTasks.Breadcrumb("import_model:" + ex.GetType().Name);
            await PushStoreSafeAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Import, State = StoreStates.Failed,
                Message = "Something went wrong while adding the model. Nothing was kept, and your original file was not changed.",
            }).ConfigureAwait(false);
        }
        finally
        {
            EndOperation(cts);
        }
    }

    private async Task ReplaceMatchingExternalLinkAsync(string sourcePath, StoredModel? copiedModel)
    {
        if (_store is null || copiedModel is null)
        {
            return;
        }

        try
        {
            var full = Path.GetFullPath(sourcePath);
            var stored = await _store.ListAsync(CancellationToken.None).ConfigureAwait(false);
            var ext = stored.FirstOrDefault(m => m.Origin == ModelOrigin.External
                && m.Files.Any(f => string.Equals(f.Path, full, StringComparison.OrdinalIgnoreCase)));
            if (ext is null)
            {
                return;
            }

            RememberDismissedExternal(ext);
            if (_activeId(ext.Kind) == ext.Id)
            {
                if (Hooks.Activate is not { } activate)
                {
                    return;
                }

                await activate(copiedModel.Id, CancellationToken.None).ConfigureAwait(false);
            }

            // External models are only unregistered from store.json; the original file is never touched.
            await _store.RemoveAsync(ext.Id, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }
}
