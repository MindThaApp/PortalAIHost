using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Store;
using Portal.AiHost.FakeEngine;
using PortalAIHost.Service;

namespace Portal.AiHost.Server.Tests;

public sealed class OrphanActiveModelHealTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void TryReconcileFile_heals_preexisting_orphaned_id_by_normalized_slug_and_split_prefix()
    {
        using var root = new TestRoot();
        var activePath = Path.Combine(root.Path, "active-models.json");
        var modelDir = Path.Combine(root.Path, "Models", "Qwen3.5-122B");
        Directory.CreateDirectory(modelDir);

        var p1 = Path.Combine(modelDir, "Qwen3.5-122B-A10B-Q4_K_M-00001-of-00003.gguf");
        var p2 = Path.Combine(modelDir, "Qwen3.5-122B-A10B-Q4_K_M-00002-of-00003.gguf");
        var p3 = Path.Combine(modelDir, "Qwen3.5-122B-A10B-Q4_K_M-00003-of-00003.gguf");
        File.WriteAllBytes(p1, new byte[128]);
        File.WriteAllBytes(p2, new byte[128]);
        File.WriteAllBytes(p3, new byte[128]);

        // Pre-existing orphaned ID in active-models.json (not present in store.json).
        File.WriteAllText(activePath, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [ModelKinds.Chat] = "external-qwen3-5-122b-a10b-q4-k-m-3a6caef3",
        }));

        var q4Watched = new StoredModel(
            Id: "external-qwen3-5-122b-a10b-bf912f8c",
            DisplayName: "Qwen3.5-122B-A10B",
            Kind: ModelKinds.Chat,
            Engine: EngineKinds.LlamaServer,
            Origin: ModelOrigin.External,
            Files:
            [
                new StoredFile(Path.GetFileName(p1), p1, 128, null, StoredFileState.Verified),
                new StoredFile(Path.GetFileName(p2), p2, 128, null, StoredFileState.Verified),
                new StoredFile(Path.GetFileName(p3), p3, 128, null, StoredFileState.Verified),
            ],
            SourceApp: DiscoverySources.Watched);

        var q8Watched = new StoredModel(
            Id: "external-qwen3-5-122b-a10b-q8-0-11223344",
            DisplayName: "Qwen3.5-122B-A10B",
            Kind: ModelKinds.Chat,
            Engine: EngineKinds.LlamaServer,
            Origin: ModelOrigin.External,
            Files:
            [
                new StoredFile("Qwen3.5-122B-A10B-Q8_0-00001-of-00003.gguf", p1, 128, null, StoredFileState.Verified),
            ],
            SourceApp: DiscoverySources.Watched);

        var knownIds = new HashSet<string>(StringComparer.Ordinal) { q4Watched.Id, q8Watched.Id };
        var updated = ActiveModelsReconciler.TryReconcileFile(
            activePath,
            new Dictionary<string, string>(StringComparer.Ordinal),
            knownIds,
            [q8Watched, q4Watched],
            out var map);

        Assert.True(updated);
        Assert.Equal("external-qwen3-5-122b-a10b-bf912f8c", map[ModelKinds.Chat]);

        var persisted = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(activePath))!;
        Assert.Equal("external-qwen3-5-122b-a10b-bf912f8c", persisted[ModelKinds.Chat]);
        Assert.True(File.Exists(p1));
        Assert.True(File.Exists(p2));
        Assert.True(File.Exists(p3));
    }

    [Fact]
    public void TryMatchOrphan_prefers_unique_watched_match_and_avoids_ambiguous_or_unrelated_matches()
    {
        var watchedCopy = new StoredModel(
            Id: "external-llama-3-8b-q4-k-m-aaaaaaaa",
            DisplayName: "Llama-3-8B-Q4_K_M",
            Kind: ModelKinds.Chat,
            Engine: EngineKinds.LlamaServer,
            Origin: ModelOrigin.External,
            Files: [new StoredFile("Llama-3-8B-Q4_K_M.gguf", @"C:\Watched\Llama-3-8B-Q4_K_M.gguf", 1024, null, StoredFileState.Verified)],
            SourceApp: DiscoverySources.Watched);

        var otherCopy = new StoredModel(
            Id: "external-llama-3-8b-q4-k-m-bbbbbbbb",
            DisplayName: "Llama-3-8B-Q4_K_M",
            Kind: ModelKinds.Chat,
            Engine: EngineKinds.LlamaServer,
            Origin: ModelOrigin.External,
            Files: [new StoredFile("Llama-3-8B-Q4_K_M.gguf", @"C:\Other\Llama-3-8B-Q4_K_M.gguf", 1024, null, StoredFileState.Verified)],
            SourceApp: DiscoverySources.LmStudio);

        // Unique watched winner breaks duplicate tie cleanly.
        var picked = ActiveModelsReconciler.TryMatchOrphan(
            ModelKinds.Chat,
            "external-llama-3-8b-q4-k-m-cccccccc",
            [otherCopy, watchedCopy]);
        Assert.Equal(watchedCopy.Id, picked?.Id);

        // Unrelated orphan must not match an unrelated model.
        var unrelated = ActiveModelsReconciler.TryMatchOrphan(
            ModelKinds.Chat,
            "external-mistral-7b-instruct-dddddddd",
            [watchedCopy]);
        Assert.Null(unrelated);

        // Two distinct watched matches remain ambiguous and return null.
        var secondWatched = watchedCopy with { Id = "external-llama-3-8b-q4-k-m-eeeeeeee" };
        var ambiguous = ActiveModelsReconciler.TryMatchOrphan(
            ModelKinds.Chat,
            "external-llama-3-8b-q4-k-m-cccccccc",
            [watchedCopy, secondWatched]);
        Assert.Null(ambiguous);
    }

    [Fact]
    public async Task HostShell_startup_heals_preexisting_orphaned_active_models_entry_without_deleting_files()
    {
        using var root = new TestRoot();
        var dataRoot = root.Path;
        var modelsDir = Path.Combine(dataRoot, "models");
        var watchedDir = Path.Combine(root.Path, "Watched", "Qwen3.5-122B");
        Directory.CreateDirectory(watchedDir);

        var p1Bytes = SplitPartBytes(8, 3, 0, arch: "llama", name: "Qwen3.5-122B-A10B", filler: 2048);
        var p2Bytes = SplitPartBytes(8, 3, 1, arch: null, name: null, filler: 2048);
        var p3Bytes = SplitPartBytes(8, 3, 2, arch: null, name: null, filler: 2048);
        var p1 = Path.Combine(watchedDir, "Qwen3.5-122B-A10B-Q4_K_M-00001-of-00003.gguf");
        var p2 = Path.Combine(watchedDir, "Qwen3.5-122B-A10B-Q4_K_M-00002-of-00003.gguf");
        var p3 = Path.Combine(watchedDir, "Qwen3.5-122B-A10B-Q4_K_M-00003-of-00003.gguf");
        await File.WriteAllBytesAsync(p1, p1Bytes, Ct);
        await File.WriteAllBytesAsync(p2, p2Bytes, Ct);
        await File.WriteAllBytesAsync(p3, p3Bytes, Ct);

        Guid storeId;
        using (var seed = ModelStore.OpenOrCreate(modelsDir))
        {
            storeId = seed.Location.StoreId;
        }

        const string healthyId = "external-qwen3-5-122b-a10b-bf912f8c";
        const string orphanedActiveId = "external-qwen3-5-122b-a10b-q4-k-m-3a6caef3";

        var manifest = new
        {
            version = 1,
            store_id = storeId,
            models = new object[]
            {
                new
                {
                    id = healthyId,
                    display_name = "Qwen3.5-122B-A10B",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.Watched,
                    files = new[]
                    {
                        new { name = Path.GetFileName(p1), path = p1, size = (long)p1Bytes.Length, state = "Verified" },
                        new { name = Path.GetFileName(p2), path = p2, size = (long)p2Bytes.Length, state = "Verified" },
                        new { name = Path.GetFileName(p3), path = p3, size = (long)p3Bytes.Length, state = "Verified" },
                    },
                },
            },
        };
        await File.WriteAllTextAsync(Path.Combine(modelsDir, "store.json"), JsonSerializer.Serialize(manifest), Ct);

        var activeModelsPath = Path.Combine(dataRoot, "active-models.json");
        await File.WriteAllTextAsync(activeModelsPath, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [ModelKinds.Chat] = orphanedActiveId,
        }), Ct);

        var chatSup = new FakeEngineSupervisor(ModelKinds.Chat);
        var embedSup = new FakeEngineSupervisor(ModelKinds.Embedding);
        await using var shell = await HostShell.StartAsync(new HostShellOptions
        {
            Paths = HostPaths.Resolve(n => n == HostPaths.TestRootVariable ? dataRoot : null)!,
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chatSup, [ModelKinds.Embedding] = embedSup },
            KeyProtector = new TestKeyProtector(),
            Store = ModelStore.OpenOrCreate(modelsDir),
            DiscoveryOptions = new DiscoveryOptions
            {
                StartupTimeout = TimeSpan.FromSeconds(60), // A wall-clock budget for a one-folder scan; a busy machine must not cut it short.
                WatchedFolders = [watchedDir],
                KnownLocationsOverride = [],
            },
        }, Ct);

        Assert.NotNull(shell);
        Assert.Equal(healthyId, shell.Runtime.GetActive(ModelKinds.Chat)?.ModelId);
        var persisted = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(activeModelsPath, Ct))!;
        Assert.Equal(healthyId, persisted[ModelKinds.Chat]);
        Assert.True(File.Exists(p1));
        Assert.True(File.Exists(p2));
        Assert.True(File.Exists(p3));
    }

    [Fact]
    public async Task HostShell_startup_discovery_heals_preexisting_orphaned_active_models_entry()
    {
        using var root = new TestRoot();
        var dataRoot = root.Path;
        var modelsDir = Path.Combine(dataRoot, "models");
        var watchedDir = Path.Combine(root.Path, "Watched", "Qwen3.5-122B");
        Directory.CreateDirectory(watchedDir);

        var p1Bytes = SplitPartBytes(8, 3, 0, arch: "llama", name: "Qwen3.5-122B-A10B", filler: 2048);
        var p2Bytes = SplitPartBytes(8, 3, 1, arch: null, name: null, filler: 2048);
        var p3Bytes = SplitPartBytes(8, 3, 2, arch: null, name: null, filler: 2048);
        var p1 = Path.Combine(watchedDir, "Qwen3.5-122B-A10B-Q4_K_M-00001-of-00003.gguf");
        var p2 = Path.Combine(watchedDir, "Qwen3.5-122B-A10B-Q4_K_M-00002-of-00003.gguf");
        var p3 = Path.Combine(watchedDir, "Qwen3.5-122B-A10B-Q4_K_M-00003-of-00003.gguf");
        await File.WriteAllBytesAsync(p1, p1Bytes, Ct);
        await File.WriteAllBytesAsync(p2, p2Bytes, Ct);
        await File.WriteAllBytesAsync(p3, p3Bytes, Ct);

        const string orphanedActiveId = "external-qwen3-5-122b-a10b-q4-k-m-3a6caef3";
        var activeModelsPath = Path.Combine(dataRoot, "active-models.json");
        await File.WriteAllTextAsync(activeModelsPath, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [ModelKinds.Chat] = orphanedActiveId,
        }), Ct);

        var chatSup = new FakeEngineSupervisor(ModelKinds.Chat);
        var embedSup = new FakeEngineSupervisor(ModelKinds.Embedding);
        await using var shell = await HostShell.StartAsync(new HostShellOptions
        {
            Paths = HostPaths.Resolve(n => n == HostPaths.TestRootVariable ? dataRoot : null)!,
            Supervisors = new Dictionary<string, IEngineSupervisor> { [ModelKinds.Chat] = chatSup, [ModelKinds.Embedding] = embedSup },
            KeyProtector = new TestKeyProtector(),
            Store = ModelStore.OpenOrCreate(modelsDir),
            DiscoveryOptions = new DiscoveryOptions
            {
                StartupTimeout = TimeSpan.FromSeconds(60), // A wall-clock budget for a one-folder scan; a busy machine must not cut it short.
                WatchedFolders = [watchedDir],
                KnownLocationsOverride = [],
            },
        }, Ct);

        Assert.NotNull(shell);

        string? healedId = null;
        for (var i = 0; i < 1000; i++)
        {
            try
            {
                var currentMap = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(activeModelsPath, Ct));
                if (currentMap is not null
                    && currentMap.TryGetValue(ModelKinds.Chat, out var id)
                    && !string.Equals(id, orphanedActiveId, StringComparison.Ordinal))
                {
                    healedId = id;
                    break;
                }
            }
            catch (IOException)
            {
            }

            await Task.Delay(20, Ct);
        }

        Assert.NotNull(healedId);
        Assert.Equal(healedId, shell.Runtime.GetActive(ModelKinds.Chat)?.ModelId);
        Assert.True(File.Exists(p1));
        Assert.True(File.Exists(p2));
        Assert.True(File.Exists(p3));
    }

    private static byte[] SplitPartBytes(int nLayers, int totalParts, int partIndexZeroBased, string? arch, string? name, int filler)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true);
        bw.Write("GGUF"u8);
        bw.Write(3u);
        bw.Write((ulong)(partIndexZeroBased == 0 ? 1 : 0));
        var kvCount = 2UL + (arch is null ? 0UL : 2UL) + (name is null ? 0UL : 1UL);
        bw.Write(kvCount);
        void Str(string s) { var b = System.Text.Encoding.UTF8.GetBytes(s); bw.Write((ulong)b.Length); bw.Write(b); }
        if (arch is not null)
        {
            Str("general.architecture"); bw.Write(8u); Str(arch);
            Str($"{arch}.block_count"); bw.Write(4u); bw.Write((uint)nLayers);
        }

        if (name is not null)
        {
            Str("general.name"); bw.Write(8u); Str(name);
        }

        Str("split.no"); bw.Write(2u); bw.Write((ushort)partIndexZeroBased);
        Str("split.count"); bw.Write(2u); bw.Write((ushort)totalParts);
        bw.Write(new byte[filler]);
        bw.Flush();
        return ms.ToArray();
    }
}
