using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

public sealed class SplitImportAndGuardsTests
{
    private const long GiB = 1L << 30;
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static byte[] SplitPartBytes(ulong tensors, uint splitCount, uint splitNo, string? arch = "qwen35moe", string? name = "Qwen3.5-122B", int filler = 4096)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8);
        w.Write("GGUF"u8.ToArray());
        w.Write(3u);
        w.Write(tensors);
        ulong kvCount = 2UL + (arch is null ? 0UL : 1UL) + (name is null ? 0UL : 1UL);
        w.Write(kvCount);
        void Str(string v) { w.Write((ulong)Encoding.UTF8.GetByteCount(v)); w.Write(Encoding.UTF8.GetBytes(v)); }
        if (arch is not null)
        {
            Str("general.architecture"); w.Write(8u); Str(arch);
        }

        if (name is not null)
        {
            Str("general.name"); w.Write(8u); Str(name);
        }

        Str("split.no"); w.Write(2u); w.Write((ushort)splitNo);
        Str("split.count"); w.Write(2u); w.Write((ushort)splitCount);
        w.Write(new byte[filler]);
        return ms.ToArray();
    }

    [Fact]
    public async Task LinkInPlace_PickPart2_OrAllThree_RegistersSingleEntryKeyedOnPart1WithoutCopying()
    {
        using var root = new TestRoot();
        var folder = root.Sub("downloads");
        var p1 = Path.Combine(folder, "Qwen3.5-35B-00001-of-00003.gguf");
        var p2 = Path.Combine(folder, "Qwen3.5-35B-00002-of-00003.gguf");
        var p3 = Path.Combine(folder, "Qwen3.5-35B-00003-of-00003.gguf");
        var b1 = SplitPartBytes(0, 3, 0, name: "Qwen3.5-35B", filler: 1024);
        var b2 = SplitPartBytes(12, 3, 1, arch: null, name: null, filler: 2048);
        var b3 = SplitPartBytes(12, 3, 2, arch: null, name: null, filler: 3072);
        await File.WriteAllBytesAsync(p1, b1, Ct);
        await File.WriteAllBytesAsync(p2, b2, Ct);
        await File.WriteAllBytesAsync(p3, b3, Ct);

        // Picking ONLY part 2 finds part 1 and part 3 automatically.
        var storeDir1 = Path.Combine(root.Path, "store1");
        using (var store1 = ModelStore.OpenOrCreate(storeDir1, new FakeDisk()))
        {
            var linked = await ((IModelStoreDiscovery)store1).LinkInPlaceAsync([p2], [folder], allowIncompleteSplit: true, Ct);
            Assert.Equal(3, linked.Files.Count);
            Assert.Equal(p1, linked.Files[0].Path);
            Assert.Equal(b1.Length + b2.Length + b3.Length, linked.TotalBytes);
            Assert.Null(linked.UnsupportedReason);
            Assert.False(store1.IsManagedHostPath(p1));
            Assert.Empty(Directory.GetFiles(storeDir1, "*.gguf", SearchOption.AllDirectories));
        }

        // Picking all 3 parts out of order also creates 1 entry keyed on part 1.
        var storeDir2 = Path.Combine(root.Path, "store2");
        using (var store2 = ModelStore.OpenOrCreate(storeDir2, new FakeDisk()))
        {
            var linked = await ((IModelStoreDiscovery)store2).LinkInPlaceAsync([p3, p1, p2], [folder], allowIncompleteSplit: true, Ct);
            var list = await store2.ListAsync(Ct);
            var single = Assert.Single(list);
            Assert.Equal(linked.Id, single.Id);
            Assert.Equal(3, single.Files.Count);
            Assert.Equal(p1, single.Files[0].Path);
        }
    }

    [Fact]
    public async Task LinkInPlace_WithPart3Missing_RecordsMissingPart3AndSupportsFindIt()
    {
        using var root = new TestRoot();
        var folder = root.Sub("picked");
        var elsewhere = root.Sub("another-drive-folder");
        var p1 = Path.Combine(folder, "DeepSeek-00001-of-00003.gguf");
        var p2 = Path.Combine(folder, "DeepSeek-00002-of-00003.gguf");
        var p3 = Path.Combine(elsewhere, "DeepSeek-00003-of-00003.gguf");
        await File.WriteAllBytesAsync(p1, SplitPartBytes(0, 3, 0, filler: 1024), Ct);
        await File.WriteAllBytesAsync(p2, SplitPartBytes(10, 3, 1, arch: null, name: null, filler: 1500), Ct);

        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "store"), new FakeDisk());
        var disc = (IModelStoreDiscovery)store;

        var linked = await disc.LinkInPlaceAsync([p1, p2], [folder], allowIncompleteSplit: true, Ct);
        Assert.Equal(DiscoveryUnsupportedReasons.SplitIncomplete, linked.UnsupportedReason);
        var summaryBefore = SplitGguf.SummarizeFiles(linked.Files.Select(f => f.Path).ToList());
        Assert.NotNull(summaryBefore);
        Assert.Equal(3, summaryBefore!.TotalParts);
        Assert.Equal([3], summaryBefore.MissingParts);

        // User finds part 3 later in another folder via "Find it..." (RelinkModelAsync).
        await File.WriteAllBytesAsync(p3, SplitPartBytes(10, 3, 2, arch: null, name: null, filler: 2500), Ct);
        var completed = await disc.RelinkModelAsync(linked.Id, [p3], [folder, elsewhere], Ct);
        Assert.Null(completed.UnsupportedReason);
        Assert.Equal(3, completed.Files.Count);
        Assert.Equal(p3, completed.Files[2].Path);
    }

    [Fact]
    public async Task AiMaxAcceptanceTest_StorePart1Only_AndSeparateUserFoldersPart2And3_AutoLoadsCompleteSet()
    {
        using var root = new TestRoot();
        var storeDir = Path.Combine(root.Path, "models");
        Guid storeId;
        using (var seed = ModelStore.OpenOrCreate(storeDir, new FakeDisk()))
        {
            storeId = seed.Location.StoreId;
        }

        var userPart2Dir = Path.Combine(storeDir, "user-qwen-part2");
        var userPart3Dir = Path.Combine(storeDir, "user-qwen-part3");
        var storeLayoutPart1Dir = Path.Combine(root.Path, "store-layout", "Qwen3.5-122B");
        Directory.CreateDirectory(userPart2Dir);
        Directory.CreateDirectory(userPart3Dir);
        Directory.CreateDirectory(storeLayoutPart1Dir);

        // Part 1 has tensor_count == 0 (header-only primary split part) living ONLY in a separate Store-layout folder.
        var p1Bytes = SplitPartBytes(tensors: 0, splitCount: 3, splitNo: 0, arch: "qwen35moe", name: "Qwen3.5-122B-A10B", filler: 4096);
        var p2Bytes = SplitPartBytes(tensors: 20, splitCount: 3, splitNo: 1, arch: null, name: null, filler: 5000);
        var p3Bytes = SplitPartBytes(tensors: 20, splitCount: 3, splitNo: 2, arch: null, name: null, filler: 6000);

        var p1Path = Path.Combine(storeLayoutPart1Dir, "Qwen3.5-122B-A10B-00001-of-00003.gguf");
        var p2Path = Path.Combine(userPart2Dir, "Qwen3.5-122B-A10B-00002-of-00003.gguf");
        var p3Path = Path.Combine(userPart3Dir, "Qwen3.5-122B-A10B-00003-of-00003.gguf");
        await File.WriteAllBytesAsync(p1Path, p1Bytes, Ct);
        await File.WriteAllBytesAsync(p2Path, p2Bytes, Ct);
        await File.WriteAllBytesAsync(p3Path, p3Bytes, Ct);

        // Legacy per-part user-* entries recorded separately for part 2 and part 3.
        var manifest = new
        {
            version = 1,
            store_id = storeId,
            models = new object[]
            {
                new
                {
                    id = "user-qwen-part2",
                    display_name = "Qwen3.5-122B-A10B-00002-of-00003",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "Catalogue",
                    user_added = true,
                    folder = "user-qwen-part2",
                    files = new[]
                    {
                        new { name = Path.GetFileName(p2Path), path = Path.Combine("user-qwen-part2", Path.GetFileName(p2Path)), size = (long)p2Bytes.Length, state = "Verified" },
                    },
                },
                new
                {
                    id = "user-qwen-part3",
                    display_name = "Qwen3.5-122B-A10B-00003-of-00003",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "Catalogue",
                    user_added = true,
                    folder = "user-qwen-part3",
                    files = new[]
                    {
                        new { name = Path.GetFileName(p3Path), path = Path.Combine("user-qwen-part3", Path.GetFileName(p3Path)), size = (long)p3Bytes.Length, state = "Verified" },
                    },
                },
            },
        };
        await File.WriteAllTextAsync(Path.Combine(storeDir, "store.json"), JsonSerializer.Serialize(manifest), Ct);

        using var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk());
        var reconciled = await ((IModelStoreDiscovery)store).ReconcileAndMigrateOnStartupAsync([Path.Combine(root.Path, "store-layout"), storeDir], Ct);
        Assert.NotEmpty(reconciled);

        var all = await store.ListAsync(Ct);
        var model = Assert.Single(all);
        Assert.Null(model.UnsupportedReason);
        Assert.Equal(3, model.Files.Count);
        Assert.Equal(p1Path, model.Files[0].Path);
        Assert.Equal(p2Path, model.Files[1].Path);
        Assert.Equal(p3Path, model.Files[2].Path);
        Assert.Equal(p1Bytes.Length + p2Bytes.Length + p3Bytes.Length, model.TotalBytes);
        Assert.True(File.Exists(p1Path));
        Assert.True(File.Exists(p2Path));
        Assert.True(File.Exists(p3Path));
    }

    [Fact]
    public async Task Bug4_MissingUserEntryRemove_NeverFollowsFileIdOrHashIntoAnotherFolder()
    {
        using var root = new TestRoot();
        var storeDir = Path.Combine(root.Path, "models");
        var missingUserDir = Path.Combine(storeDir, "user-old-missing");
        var intactOtherDir = Path.Combine(root.Path, "other-models", "qwen3.5-safe");
        Directory.CreateDirectory(intactOtherDir);

        var p1Bytes = SplitPartBytes(10, 2, 0, filler: 2048);
        var p2Bytes = SplitPartBytes(10, 2, 1, arch: null, name: null, filler: 2048);
        var safeP1 = Path.Combine(intactOtherDir, "qwen-00001-of-00002.gguf");
        var safeP2 = Path.Combine(intactOtherDir, "qwen-00002-of-00002.gguf");
        await File.WriteAllBytesAsync(safeP1, p1Bytes, Ct);
        await File.WriteAllBytesAsync(safeP2, p2Bytes, Ct);
        var p1Sha = TestData.Sha(p1Bytes);
        var p2Sha = TestData.Sha(p2Bytes);

        Guid storeId;
        using (var seed = ModelStore.OpenOrCreate(storeDir, new FakeDisk()))
        {
            storeId = seed.Location.StoreId;
        }

        // Owned paths under user-old-missing do NOT exist on disk, while identical bytes + hashes live in intactOtherDir.
        var manifest = new
        {
            version = 1,
            store_id = storeId,
            models = new[]
            {
                new
                {
                    id = "user-old-missing",
                    display_name = "Old Missing Qwen",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "Catalogue",
                    user_added = true,
                    folder = "user-old-missing",
                    files = new[]
                    {
                        new { name = "qwen-00001-of-00002.gguf", path = Path.Combine("user-old-missing", "qwen-00001-of-00002.gguf"), size = (long)p1Bytes.Length, sha256 = p1Sha, state = "Verified" },
                        new { name = "qwen-00002-of-00002.gguf", path = Path.Combine("user-old-missing", "qwen-00002-of-00002.gguf"), size = (long)p2Bytes.Length, sha256 = p2Sha, state = "Verified" },
                    },
                },
            },
        };
        await File.WriteAllTextAsync(Path.Combine(storeDir, "store.json"), JsonSerializer.Serialize(manifest), Ct);
        Assert.False(Directory.Exists(missingUserDir));

        using var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk());
        var deletedAny = await store.RemoveReportingAsync("user-old-missing", skipIdentity: true, Ct);

        Assert.False(deletedAny);
        Assert.Null(await store.GetAsync("user-old-missing", Ct));
        // Files in intactOtherDir MUST remain 100% untouched.
        Assert.True(File.Exists(safeP1));
        Assert.True(File.Exists(safeP2));
        Assert.Equal(p1Bytes, await File.ReadAllBytesAsync(safeP1, Ct));
        Assert.Equal(p2Bytes, await File.ReadAllBytesAsync(safeP2, Ct));
    }

    [Fact]
    public async Task Bug5_LooseCompleteSplitSetInOwnModelsFolder_IsIndexedOnStartupAsExternal()
    {
        using var root = new TestRoot();
        var storeDir = Path.Combine(root.Path, "models");
        using var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk());

        var b1 = SplitPartBytes(10, 2, 0, name: "Loose Split Model", filler: 2048);
        var b2 = SplitPartBytes(10, 2, 1, arch: null, name: null, filler: 3072);
        var loose1 = Path.Combine(storeDir, "LooseModel-00001-of-00002.gguf");
        var loose2 = Path.Combine(storeDir, "LooseModel-00002-of-00002.gguf");
        await File.WriteAllBytesAsync(loose1, b1, Ct);
        await File.WriteAllBytesAsync(loose2, b2, Ct);

        var reconciled = await ((IModelStoreDiscovery)store).ReconcileAndMigrateOnStartupAsync([storeDir], Ct);

        var indexed = Assert.Single(reconciled);
        Assert.Equal(ModelOrigin.External, indexed.Origin);
        Assert.False(store.IsManagedHostPath(loose1));
        Assert.Equal(2, indexed.Files.Count);
        Assert.Equal(b1.Length + b2.Length, indexed.TotalBytes);
    }

    [Fact]
    public async Task Bug6_AndStartupHealing_RelinksBySizeAndHashInPlaceWithoutCopying()
    {
        using var root = new TestRoot();
        var storeDir = Path.Combine(root.Path, "models");
        var originalDir = root.Sub("original");
        var movedDir = root.Sub("moved");

        var bytes = SplitPartBytes(5, 1, 0, name: "Relinked Single", filler: 4096);
        var b0 = GgufImportTests.Gguf(name: "Moved Model", arch: "llama", filler: 4096);
        var sha = TestData.Sha(b0);
        var origPath = Path.Combine(originalDir, "moved.gguf");
        await File.WriteAllBytesAsync(origPath, b0, Ct);

        string modelId;
        using (var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk()))
        {
            var ext = await store.AddExternalAsync(origPath, ModelKinds.Chat, EngineKinds.LlamaServer, Ct);
            modelId = ext.Id;
        }

        // Move the file on disk to a different folder.
        var movedPath = Path.Combine(movedDir, "moved.gguf");
        File.Move(origPath, movedPath);
        _ = sha;

        // Test 1: Bug 6 explicit RelinkModelAsync from folder updates store.json in place without copying.
        using (var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk()))
        {
            var relinked = await ((IModelStoreDiscovery)store).RelinkModelAsync(modelId, [movedDir], null, Ct);
            Assert.Equal(movedPath, relinked.Files[0].Path);
            Assert.False(store.IsManagedHostPath(movedPath));
            Assert.True(File.Exists(movedPath));
        }

        // Test 2: Move again, and verify Startup Reconcile heals automatically!
        var secondMovedDir = root.Sub("moved-again");
        var secondMovedPath = Path.Combine(secondMovedDir, "moved.gguf");
        File.Move(movedPath, secondMovedPath);

        using (var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk()))
        {
            var healed = await ((IModelStoreDiscovery)store).ReconcileAndMigrateOnStartupAsync([secondMovedDir], Ct);
            var item = Assert.Single(healed);
            Assert.Equal(secondMovedPath, item.Files[0].Path);
            Assert.Equal(b0.Length, item.TotalBytes);
        }

        _ = bytes;
    }

    [Fact]
    public void Bug7_DedicatedVulkanHeapUsedWithoutSharedDoubleCountOnUnifiedMemory()
    {
        var sharedBytes = (long)(31.6 * GiB);
        var unifiedHw = new HardwareProfile(
            "windows", "x64", 32, 128 * GiB,
            [new GpuProfile(
                "AMD Radeon 8060S Graphics", "amd", "0x2", "24.12.1",
                VramBytes: 96 * GiB,
                VramBudgetBytes: 96 * GiB,
                SharedMemoryBytes: sharedBytes,
                IsIntegrated: true,
                VulkanVramBytes: 96 * GiB,
                VulkanFreeBytes: 92 * GiB)],
            [new DriveProfile("C:\\", "NTFS", 1000 * GiB)],
            "unified-vgm");

        Assert.Equal(96 * GiB, unifiedHw.Gpus[0].DedicatedVramBytes);
        Assert.Equal(sharedBytes, unifiedHw.Gpus[0].EffectiveSharedMemoryBytes);
        Assert.Equal(96 * GiB + sharedBytes, unifiedHw.Gpus[0].EffectiveVramBytes);
        var (_, bestVram) = PerformanceModel.BestGpu(unifiedHw);
        Assert.Equal(96 * GiB + sharedBytes, bestVram);

        var limits = PerformanceModel.Resolve(new HostSettings(), unifiedHw);
        Assert.Equal(96 * GiB + sharedBytes, limits.GpuVramBytes);

        // Small-aperture UMA without Vulkan probe still pools VramBytes + SharedMemoryBytes.
        var smallApertureUma = new GpuProfile(
            "AMD Radeon 8060S Graphics", "amd", "0x2", "24.12.1",
            VramBytes: 512L << 20,
            VramBudgetBytes: 512L << 20,
            SharedMemoryBytes: 24 * GiB,
            IsIntegrated: true,
            VulkanVramBytes: 0,
            VulkanFreeBytes: 0);
        Assert.Equal((512L << 20) + 24 * GiB, smallApertureUma.EffectiveVramBytes);
    }
}
