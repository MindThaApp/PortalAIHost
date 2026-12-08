using System.Security.Cryptography;
using System.Text;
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

                var full = Path.GetFullPath(entry.FilePath);
                if (_folder.IsStrictlyInside(full) || string.Equals(OwnedFolder.Normalize(full), _folder.Root, PathComparison))
                {
                    continue;
                }

                FileInfo info;
                try
                {
                    info = new FileInfo(full);
                    if (!info.Exists || info.LinkTarget is not null)
                    {
                        continue;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    continue;
                }

                var sourceApp = string.IsNullOrWhiteSpace(entry.SourceApp) ? null : entry.SourceApp;
                var existing = _manifest.Models.FirstOrDefault(m =>
                    m.Origin == ModelOrigin.External && m.Files.Any(f => string.Equals(f.Path, full, PathComparison)));
                if (existing is not null)
                {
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

                    var file = existing.Files.FirstOrDefault(f => string.Equals(f.Path, full, PathComparison));
                    if (file is not null && file.Size != info.Length)
                    {
                        file.Size = info.Length;
                        changed = true;
                    }

                    if (changed)
                    {
                        dirty = true;
                        addedOrUpdated.Add(ToStored(existing));
                    }

                    continue;
                }

                var id = PickDiscoveredId(entry.DisplayName, full);
                var model = new ManifestModel
                {
                    Id = id,
                    DisplayName = entry.DisplayName,
                    Kind = entry.Kind,
                    Engine = entry.Engine,
                    Origin = ModelOrigin.External,
                    SourceApp = sourceApp,
                    UnsupportedReason = entry.UnsupportedReason,
                    Files =
                    {
                        new ManifestFile
                        {
                            Name = info.Name,
                            Path = full,
                            Size = info.Length,
                            State = StoredFileState.Verified,
                        },
                    },
                };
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
