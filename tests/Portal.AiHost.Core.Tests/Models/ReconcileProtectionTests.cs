using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

public sealed class ReconcileProtectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] SplitPartBytes(int nLayers, int totalParts, int partIndexZeroBased, string? arch = "llama", string? name = "Qwen-UMA-Split", int filler = 2048)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, System.Text.Encoding.UTF8);
        w.Write("GGUF"u8.ToArray());
        w.Write(3u);
        w.Write(partIndexZeroBased == 0 ? 1UL : 0UL);
        var kvCount = 2UL + (arch is null ? 0UL : 2UL) + (name is null ? 0UL : 1UL);
        w.Write(kvCount);
        void Str(string v) { w.Write((ulong)System.Text.Encoding.UTF8.GetByteCount(v)); w.Write(System.Text.Encoding.UTF8.GetBytes(v)); }
        if (arch is not null)
        {
            Str("general.architecture"); w.Write(8u); Str(arch);
            Str($"{arch}.block_count"); w.Write(4u); w.Write((uint)nLayers);
        }

        if (name is not null)
        {
            Str("general.name"); w.Write(8u); Str(name);
        }

        Str("split.no"); w.Write(2u); w.Write((ushort)partIndexZeroBased);
        Str("split.count"); w.Write(2u); w.Write((ushort)totalParts);
        w.Write(new byte[filler]);
        return ms.ToArray();
    }

    [Fact]
    public async Task Rejects_WindowsApps_and_other_package_LocalState_in_link_and_discovery()
    {
        using var root = new TestRoot();
        var ownStoreDir = Path.Combine(root.Path, "own-host", "models");
        using var store = ModelStore.OpenOrCreate(ownStoreDir, new FakeDisk());

        var pkgFile = Path.Combine(root.Path, "Packages", "34458MindtheApp.PortalAIHost_24e29cj9741rt", "LocalState", "models", "qwen-pkg", "qwen.gguf");
        Directory.CreateDirectory(Path.GetDirectoryName(pkgFile)!);
        var bytes = GgufImportTests.Gguf("Package Copy", filler: 1024);
        await File.WriteAllBytesAsync(pkgFile, bytes, Ct);

        var winAppsFile = Path.Combine(root.Path, "Program Files", "WindowsApps", "SomeVendor.App_1.0_x64", "models", "winapps.gguf");
        Directory.CreateDirectory(Path.GetDirectoryName(winAppsFile)!);
        await File.WriteAllBytesAsync(winAppsFile, bytes, Ct);

        Assert.True(ModelDiscoveryScanner.IsCrossPackagePrivatePath(pkgFile, ownStoreDir));
        Assert.True(ModelDiscoveryScanner.IsCrossPackagePrivatePath(winAppsFile, ownStoreDir));
        Assert.False(ModelDiscoveryScanner.IsCrossPackagePrivatePath(Path.Combine(ownStoreDir, "loose.gguf"), ownStoreDir));

        await Assert.ThrowsAsync<StoreSafetyException>(() => store.AddExternalAsync(pkgFile, ModelKinds.Chat, EngineKinds.LlamaServer, Ct));
        await Assert.ThrowsAsync<StoreSafetyException>(() => store.AddExternalAsync(winAppsFile, ModelKinds.Chat, EngineKinds.LlamaServer, Ct));
        await Assert.ThrowsAsync<StoreSafetyException>(() => store.LinkInPlaceAsync([pkgFile], [], allowIncompleteSplit: false, Ct));

        // Discovery scan ignores cross-package private paths even when explicitly passed in KnownLocationsOverride or WatchedFolders.
        var scan = await ModelDiscoveryScanner.ScanKnownLocationsAsync(new DiscoveryOptions
        {
            StartupTimeout = TimeSpan.FromSeconds(5),
            ExcludeStoreRoot = ownStoreDir,
            WatchedFolders = [Path.GetDirectoryName(pkgFile)!],
            KnownLocationsOverride = [new DiscoveryKnownLocation(Path.GetDirectoryName(winAppsFile)!, DiscoverySources.PortalStore)],
        }, ct: Ct);

        Assert.Empty(scan.Models);
        Assert.True(File.Exists(pkgFile));
        Assert.True(File.Exists(winAppsFile));
    }

    [Fact]
    public async Task Reconcile_heals_legacy_package_path_to_watched_folder_and_prefers_watched_over_own_store_without_deleting_files()
    {
        using var root = new TestRoot();
        var ownStoreDir = Path.Combine(root.Path, "portable", "models");
        var watchedDir = Path.Combine(root.Path, "WatchedModels", "qwen-set");
        var pkgDir = Path.Combine(root.Path, "Packages", "34458MindtheApp.PortalAIHost_24e29cj9741rt", "LocalState", "models", "qwen-set");
        Directory.CreateDirectory(watchedDir);
        Directory.CreateDirectory(pkgDir);

        var p1Bytes = SplitPartBytes(12, 2, 0, name: "Qwen-UMA-Split", filler: 2048);
        var p2Bytes = SplitPartBytes(12, 2, 1, arch: null, name: null, filler: 3072);

        // Create identical shards in: (1) user watched folder, (2) Store package LocalState, (3) own store loose folder.
        var watchedP1 = Path.Combine(watchedDir, "Qwen-00001-of-00002.gguf");
        var watchedP2 = Path.Combine(watchedDir, "Qwen-00002-of-00002.gguf");
        await File.WriteAllBytesAsync(watchedP1, p1Bytes, Ct);
        await File.WriteAllBytesAsync(watchedP2, p2Bytes, Ct);

        var pkgP1 = Path.Combine(pkgDir, "Qwen-00001-of-00002.gguf");
        var pkgP2 = Path.Combine(pkgDir, "Qwen-00002-of-00002.gguf");
        await File.WriteAllBytesAsync(pkgP1, p1Bytes, Ct);
        await File.WriteAllBytesAsync(pkgP2, p2Bytes, Ct);

        Guid storeId;
        using (var seed = ModelStore.OpenOrCreate(ownStoreDir, new FakeDisk()))
        {
            storeId = seed.Location.StoreId;
        }

        var ownLooseP1 = Path.Combine(ownStoreDir, "Qwen-00001-of-00002.gguf");
        var ownLooseP2 = Path.Combine(ownStoreDir, "Qwen-00002-of-00002.gguf");
        await File.WriteAllBytesAsync(ownLooseP1, p1Bytes, Ct);
        await File.WriteAllBytesAsync(ownLooseP2, p2Bytes, Ct);

        // Seed store.json with a legacy Store-package entry AND an orphan shard entry pointing to watchedP2.
        var manifest = new
        {
            version = 1,
            store_id = storeId,
            models = new[]
            {
                new
                {
                    id = "external-qwen-pkg",
                    display_name = "Qwen-UMA-Split",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.PortalStore,
                    files = new[]
                    {
                        new { name = "Qwen-00001-of-00002.gguf", path = pkgP1, size = (long)p1Bytes.Length, state = "Verified" },
                    },
                },
                new
                {
                    id = "external-qwen-watched-p2",
                    display_name = "Qwen-00002-of-00002",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.Watched,
                    files = new[]
                    {
                        new { name = "Qwen-00002-of-00002.gguf", path = watchedP2, size = (long)p2Bytes.Length, state = "Verified" },
                    },
                },
            },
        };
        await File.WriteAllTextAsync(Path.Combine(ownStoreDir, "store.json"), JsonSerializer.Serialize(manifest), Ct);

        using var store = ModelStore.OpenOrCreate(ownStoreDir, new FakeDisk());
        var result = await ((IModelStoreDiscovery)store).ReconcileStartupAsync(
            [pkgDir, watchedDir, ownStoreDir],
            [watchedDir],
            Ct);

        Assert.NotEmpty(result.ChangedModels);
        Assert.Equal("external-qwen-watched-p2", Assert.Single(result.IdRedirects).Value);
        Assert.Equal("external-qwen-watched-p2", Assert.Single(result.IdRedirects).Key == "external-qwen-pkg" ? result.IdRedirects["external-qwen-pkg"] : "");

        var all = await store.ListAsync(Ct);
        var model = Assert.Single(all);
        Assert.Equal(2, model.Files.Count);
        Assert.Equal(watchedP1, model.Files[0].Path);
        Assert.Equal(watchedP2, model.Files[1].Path);
        Assert.DoesNotContain(model.Files, f => ModelDiscoveryScanner.IsCrossPackagePrivatePath(f.Path, ownStoreDir));

        // Zero files deleted anywhere on disk.
        Assert.True(File.Exists(watchedP1));
        Assert.True(File.Exists(watchedP2));
        Assert.True(File.Exists(pkgP1));
        Assert.True(File.Exists(pkgP2));
        Assert.True(File.Exists(ownLooseP1));
        Assert.True(File.Exists(ownLooseP2));
    }

    [Fact]
    public async Task Reconcile_prefers_watched_folder_over_own_store_for_single_file_duplicates()
    {
        using var root = new TestRoot();
        var ownStoreDir = Path.Combine(root.Path, "own-host", "models");
        var watchedDir = Path.Combine(root.Path, "Watched");
        Directory.CreateDirectory(watchedDir);

        var bytes = GgufImportTests.Gguf("Single Model", filler: 2048);
        var ownCopy = Path.Combine(ownStoreDir, "single.gguf");
        var watchedCopy = Path.Combine(watchedDir, "single.gguf");

        using var store = ModelStore.OpenOrCreate(ownStoreDir, new FakeDisk());
        await File.WriteAllBytesAsync(ownCopy, bytes, Ct);
        await File.WriteAllBytesAsync(watchedCopy, bytes, Ct);

        await ((IModelStoreDiscovery)store).RegisterDiscoveredAsync(
            [
                new DiscoveredModelEntry(ownCopy, "Single Model", ModelKinds.Chat, EngineKinds.LlamaServer, bytes.Length, DiscoverySources.PortalPortable),
                new DiscoveredModelEntry(watchedCopy, "Single Model", ModelKinds.Chat, EngineKinds.LlamaServer, bytes.Length, DiscoverySources.Watched),
            ],
            Ct);

        var result = await ((IModelStoreDiscovery)store).ReconcileStartupAsync([watchedDir, ownStoreDir], [watchedDir], Ct);
        Assert.Single(result.IdRedirects);

        var surviving = Assert.Single(await store.ListAsync(Ct));
        Assert.Equal(watchedCopy, surviving.Files[0].Path);
        Assert.True(File.Exists(ownCopy));
        Assert.True(File.Exists(watchedCopy));
    }
}
