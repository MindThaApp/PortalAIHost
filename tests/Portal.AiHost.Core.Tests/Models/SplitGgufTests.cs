using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

public class SplitGgufTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static (string Dir, string[] Paths, long TotalBytes) CreateFakeThreePartSplitSet(
        string rootDir,
        string prefix = "DeepSeek-R1-Distill-Q4_K_M",
        int shardFiller = 2048,
        bool createPart1 = true,
        bool createPart2 = true,
        bool createPart3 = true,
        string extension = ".gguf")
    {
        Directory.CreateDirectory(rootDir);
        var p1 = Path.Combine(rootDir, $"{prefix}-00001-of-00003{extension}");
        var p2 = Path.Combine(rootDir, $"{prefix}-00002-of-00003{extension}");
        var p3 = Path.Combine(rootDir, $"{prefix}-00003-of-00003{extension}");

        long total = 0;
        if (createPart1)
        {
            var b1 = GgufImportTests.Gguf(name: "Split Test 7B", arch: "llama", filler: shardFiller);
            File.WriteAllBytes(p1, b1);
            total += b1.Length;
        }

        if (createPart2)
        {
            var b2 = new byte[shardFiller + 321];
            Array.Fill(b2, (byte)0x22);
            File.WriteAllBytes(p2, b2);
            total += b2.Length;
        }

        if (createPart3)
        {
            var b3 = new byte[shardFiller + 654];
            Array.Fill(b3, (byte)0x33);
            File.WriteAllBytes(p3, b3);
            total += b3.Length;
        }

        return (rootDir, [p1, p2, p3], total);
    }

    [Fact]
    public async Task DiscoveryGroupsThreePartSplitIntoOneModelWithSummedSizeAndPrimaryPartOne()
    {
        using var root = new TestRoot();
        var scanDir = root.Sub("lmstudio");
        var (_, shards, expectedTotal) = CreateFakeThreePartSplitSet(scanDir, extension: ".GGUF");

        var result = await ModelDiscoveryScanner.ScanFolderAsync(scanDir, DiscoverySources.LmStudio, ct: Ct);

        var entry = Assert.Single(result.Models);
        Assert.Equal(shards[0], entry.FilePath);
        Assert.Equal(expectedTotal, entry.SizeBytes);
        Assert.NotNull(entry.ShardPaths);
        Assert.Equal(shards, entry.ShardPaths);
        Assert.Null(entry.UnsupportedReason);

        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "store"), new FakeDisk());
        var registered = await ((IModelStoreDiscovery)store).RegisterDiscoveredAsync(result.Models, Ct);
        var stored = Assert.Single(registered);
        Assert.Equal(3, stored.Files.Count);
        Assert.Equal(expectedTotal, stored.TotalBytes);
        Assert.Equal(shards[0], stored.Files[0].Path);
        Assert.Equal(shards[1], stored.Files[1].Path);
        Assert.Equal(shards[2], stored.Files[2].Path);
    }

    [Fact]
    public async Task DiscoveryGroupsCrossFolderSplitShardsAndAppliesMinBytesToSummedSize()
    {
        using var root = new TestRoot();
        var d1 = root.Sub("drive-a");
        var d2 = root.Sub("drive-b");
        var d3 = root.Sub("drive-c");

        var b1 = GgufImportTests.Gguf(name: "Cross Folder Split", arch: "llama", filler: 400);
        var b2 = new byte[1200];
        var b3 = new byte[1400];
        var p1 = Path.Combine(d1, "cross-00001-of-00003.gguf");
        var p2 = Path.Combine(d2, "cross-00002-of-00003.gguf");
        var p3 = Path.Combine(d3, "cross-00003-of-00003.gguf");
        File.WriteAllBytes(p1, b1);
        File.WriteAllBytes(p2, b2);
        File.WriteAllBytes(p3, b3);

        // Each individual shard is < 2000 bytes, while the summed total (> 3000) exceeds minBytes.
        var scan = await ModelDiscoveryScanner.ScanDrivesAsync(
            new DiscoveryOptions { DeepScanMinBytes = 2000 },
            rootsOverride: [d1, d2, d3],
            ct: Ct);

        var model = Assert.Single(scan.Models);
        Assert.Equal(p1, model.FilePath);
        Assert.Equal(b1.Length + b2.Length + b3.Length, model.SizeBytes);
        Assert.Equal([p1, p2, p3], model.ShardPaths);
    }

    [Fact]
    public async Task ImportFromPickingPartTwoGroupsAllThreeShardsIntoOneModel()
    {
        using var root = new TestRoot();
        var srcDir = root.Sub("downloads");
        var (_, shards, expectedTotal) = CreateFakeThreePartSplitSet(srcDir, prefix: "qwen-split");
        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"), new FakeDisk());

        var result = await store.ImportGgufAsync(shards[1], null, Ct);

        Assert.Equal(ImportStatus.Imported, result.Status);
        Assert.NotNull(result.Model);
        Assert.Equal(3, result.Model!.Files.Count);
        Assert.Equal(expectedTotal, result.Model.TotalBytes);
        Assert.EndsWith("00001-of-00003.gguf", result.Model.Files[0].Name, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("00002-of-00003.gguf", result.Model.Files[1].Name, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("00003-of-00003.gguf", result.Model.Files[2].Name, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("qwen-split-00001-of-00003.gguf", SplitGguf.SelectPrimaryModelFile(result.Model.Files.Select(f => f.Name).ToList()));
        Assert.Single(await store.ListAsync(Ct));
        Assert.Empty(Directory.EnumerateFiles(store.Location.Path, "*.part*", SearchOption.AllDirectories));

        // Re-importing from part 3 detects the duplicate set without creating another model.
        var again = await store.ImportGgufAsync(shards[2], null, Ct);
        Assert.Equal(ImportStatus.AlreadyStored, again.Status);
        Assert.Equal(result.Model.Id, again.Model!.Id);
        Assert.Single(await store.ListAsync(Ct));
    }

    [Fact]
    public async Task MissingShardVerificationAndImportReportExactMissingPartAndTotal()
    {
        using var root = new TestRoot();
        var dirMissingTwo = root.Sub("missing2");
        var (_, shardsTwoMissing, _) = CreateFakeThreePartSplitSet(dirMissingTwo, prefix: "SetMissingTwo", createPart2: false);
        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"), new FakeDisk());

        var verifyTwo = SplitGguf.VerifyShardsComplete(shardsTwoMissing);
        Assert.False(verifyTwo.IsComplete);
        Assert.Equal(2, verifyTwo.MissingOrUnreadablePart);
        Assert.Equal(3, verifyTwo.TotalParts);
        Assert.Equal("Part 2 of 3 missing", verifyTwo.ErrorMessage);

        var importMissingTwo = await store.ImportGgufAsync(shardsTwoMissing[0], null, Ct);
        Assert.Equal(ImportStatus.SourceMissing, importMissingTwo.Status);
        Assert.Equal("Part 2 of 3 missing", importMissingTwo.Message);

        var dirMissingOne = root.Sub("missing1");
        var (_, shardsOneMissing, _) = CreateFakeThreePartSplitSet(dirMissingOne, prefix: "SetMissingOne", createPart1: false);

        var verifyOne = SplitGguf.VerifyShardsComplete(shardsOneMissing);
        Assert.False(verifyOne.IsComplete);
        Assert.Equal(1, verifyOne.MissingOrUnreadablePart);
        Assert.Equal(3, verifyOne.TotalParts);
        Assert.Equal("Part 1 of 3 missing", verifyOne.ErrorMessage);

        var importMissingOne = await store.ImportGgufAsync(shardsOneMissing[1], null, Ct);
        Assert.Equal(ImportStatus.SourceMissing, importMissingOne.Status);
        Assert.Equal("Part 1 of 3 missing", importMissingOne.Message);
    }

    [Fact]
    public async Task StoreJsonOrphanMigrationMergesSeparateShardsIntoOneModelWithoutDeletingDiskFiles()
    {
        using var root = new TestRoot();
        var extDir = root.Sub("external-split");
        var (_, shards, expectedTotal) = CreateFakeThreePartSplitSet(extDir, prefix: "Mistral-Split");
        var storeDir = Path.Combine(root.Path, "store");

        // Create store, then seed broken store.json with 00002 and 00003 registered separately while 00001 sits on disk.
        Guid storeId;
        using (var init = ModelStore.OpenOrCreate(storeDir, new FakeDisk()))
        {
            storeId = init.Location.StoreId;
            await init.ListAsync(Ct);
        }

        var brokenManifest = new
        {
            version = 1,
            store_id = storeId,
            models = new[]
            {
                new
                {
                    id = "external-orphan-2",
                    display_name = "Mistral-Split-00002-of-00003",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.LmStudio,
                    files = new[]
                    {
                        new { name = Path.GetFileName(shards[1]), path = shards[1], size = new FileInfo(shards[1]).Length, state = "Verified" },
                    },
                },
                new
                {
                    id = "external-orphan-3",
                    display_name = "Mistral-Split-00003-of-00003",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.LmStudio,
                    files = new[]
                    {
                        new { name = Path.GetFileName(shards[2]), path = shards[2], size = new FileInfo(shards[2]).Length, state = "Verified" },
                    },
                },
            },
        };
        File.WriteAllText(Path.Combine(storeDir, "store.json"), JsonSerializer.Serialize(brokenManifest));

        using var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk());
        Assert.Equal(1, await ((IModelStoreSplitMigration)store).CountOrphanSplitGroupsAsync(Ct));
        Assert.Equal(2, (await store.ListAsync(Ct)).Count);

        var migration = await ((IModelStoreSplitMigration)store).GroupOrphanSplitModelsAsync(Ct);
        Assert.Equal(1, migration.GroupedModelsCount);
        Assert.Equal(1, migration.RemovedDuplicateRecordsCount);
        Assert.Equal(0, await ((IModelStoreSplitMigration)store).CountOrphanSplitGroupsAsync(Ct));

        var models = await store.ListAsync(Ct);
        var grouped = Assert.Single(models);
        Assert.Equal("Split Test 7B", grouped.DisplayName);
        Assert.Equal(3, grouped.Files.Count);
        Assert.Equal(shards[0], grouped.Files[0].Path);
        Assert.Equal(shards[1], grouped.Files[1].Path);
        Assert.Equal(shards[2], grouped.Files[2].Path);
        Assert.Equal(expectedTotal, grouped.TotalBytes);

        // 100% of files on disk remain intact.
        foreach (var shardPath in shards)
        {
            Assert.True(File.Exists(shardPath), $"Expected shard on disk to remain untouched: {shardPath}");
        }
    }
}
