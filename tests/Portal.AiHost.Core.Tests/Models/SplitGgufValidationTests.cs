using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

/// <summary>A split GGUF whose first file holds only metadata (zero tensors) is judged as a set, not file by file.</summary>
public class SplitGgufValidationTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static byte[] Part(ulong tensors, uint splitCount, uint splitNo, string? arch, int filler = 4096, bool badMagic = false)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8);
        w.Write(badMagic ? "XXXX"u8.ToArray() : "GGUF"u8.ToArray());
        w.Write(3u);
        w.Write(tensors);
        w.Write(arch is null ? 2UL : 3UL);
        void Str(string v) { w.Write((ulong)Encoding.UTF8.GetByteCount(v)); w.Write(Encoding.UTF8.GetBytes(v)); }
        if (arch is not null)
        {
            Str("general.architecture"); w.Write(8u); Str(arch);
        }

        Str("split.no"); w.Write(2u); w.Write((ushort)splitNo);
        Str("split.count"); w.Write(2u); w.Write((ushort)splitCount);
        w.Write(new byte[filler]);
        return ms.ToArray();
    }

    private static string[] WriteSet(string dir, ulong t1, ulong t2, ulong t3, bool part2 = true, bool part3 = true, string arch2 = "qwen35moe")
    {
        Directory.CreateDirectory(dir);
        var p = Enumerable.Range(1, 3).Select(i => Path.Combine(dir, $"Qwen3.5-122B-Q4-0000{i}-of-00003.gguf")).ToArray();
        File.WriteAllBytes(p[0], Part(t1, 3, 0, "qwen35moe"));
        if (part2)
        {
            File.WriteAllBytes(p[1], Part(t2, 3, 1, arch2 == "none" ? null : arch2));
        }

        if (part3)
        {
            File.WriteAllBytes(p[2], Part(t3, 3, 2, null));
        }

        return p;
    }

    private static async Task<DiscoveredModelEntry> ScanOne(string dir)
    {
        var result = await ModelDiscoveryScanner.ScanFolderAsync(dir, DiscoverySources.Watched, ct: Ct);
        return Assert.Single(result.Models);
    }

    [Fact]
    public void ReaderAcceptsEmptyFirstSplitPartAndReportsSplitInfo()
    {
        var info = GgufReader.Read(new MemoryStream(Part(0, 3, 0, "qwen35moe")));
        Assert.Equal(0UL, info.TensorCount);
        Assert.Equal(3, info.SplitCount);
        Assert.Equal(0, info.SplitNo);
        Assert.Equal("qwen35moe", info.Architecture);
    }

    [Fact]
    public void ReaderStillRejectsEmptyFilesThatAreNotTheFirstSplitPart()
    {
        Assert.Throws<GgufFormatException>(() => GgufReader.Read(new MemoryStream(Part(0, 1, 0, "llama"))));
        Assert.Throws<GgufFormatException>(() => GgufReader.Read(new MemoryStream(Part(0, 3, 1, "llama"))));
        Assert.Throws<GgufFormatException>(() => GgufReader.Read(new MemoryStream(Part(0, 3, 0, "llama").Take(10).ToArray())));
    }

    [Fact]
    public async Task ThreePartSetWithEmptyFirstPartIsUsable()
    {
        using var root = new TestRoot();
        var dir = root.Sub("qwen");
        var shards = WriteSet(dir, 0, 700, 300);

        var entry = await ScanOne(dir);

        Assert.Null(entry.UnsupportedReason);
        Assert.Equal(shards[0], entry.FilePath);
        Assert.Equal(shards, entry.ShardPaths);
        Assert.Equal(EngineKinds.LlamaServer, entry.Engine);
    }

    [Fact]
    public async Task MissingPartIsRejectedAsIncomplete()
    {
        using var root = new TestRoot();
        var dir = root.Sub("qwen");
        WriteSet(dir, 0, 700, 300, part3: false);

        Assert.Equal(DiscoveryUnsupportedReasons.SplitIncomplete, (await ScanOne(dir)).UnsupportedReason);
    }

    [Fact]
    public async Task CorruptHeaderInAnotherPartIsRejectedAsCorrupt()
    {
        using var root = new TestRoot();
        var dir = root.Sub("qwen");
        var shards = WriteSet(dir, 0, 700, 300);
        File.WriteAllBytes(shards[2], Part(300, 3, 2, null, badMagic: true));

        Assert.Equal(DiscoveryUnsupportedReasons.CorruptGguf, (await ScanOne(dir)).UnsupportedReason);
    }

    [Fact]
    public async Task CorruptFirstPartIsStillRejected()
    {
        using var root = new TestRoot();
        var dir = root.Sub("qwen");
        var shards = WriteSet(dir, 0, 700, 300);
        File.WriteAllBytes(shards[0], Part(0, 3, 0, "qwen35moe", badMagic: true));

        Assert.Equal(DiscoveryUnsupportedReasons.CorruptGguf, (await ScanOne(dir)).UnsupportedReason);
    }

    [Fact]
    public async Task SummedTensorCountOfZeroIsRejected()
    {
        using var root = new TestRoot();
        var dir = root.Sub("qwen");
        WriteSet(dir, 0, 0, 0);

        Assert.Equal(DiscoveryUnsupportedReasons.SplitInvalid, (await ScanOne(dir)).UnsupportedReason);
    }

    [Fact]
    public async Task ArchitectureMismatchBetweenPartsIsRejected()
    {
        using var root = new TestRoot();
        var dir = root.Sub("qwen");
        WriteSet(dir, 0, 700, 300, arch2: "llama");

        Assert.Equal(DiscoveryUnsupportedReasons.SplitInvalid, (await ScanOne(dir)).UnsupportedReason);
    }

    [Fact]
    public async Task SingleFileWithZeroTensorsIsStillCorrupt()
    {
        using var root = new TestRoot();
        var dir = root.Sub("plain");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "plain.gguf"), Part(0, 1, 0, "llama"));

        Assert.Equal(DiscoveryUnsupportedReasons.CorruptGguf, (await ScanOne(dir)).UnsupportedReason);
    }

    [Fact]
    public async Task StartupRevalidationFlipsAnOldCorruptSplitEntryToUsable()
    {
        using var root = new TestRoot();
        var dir = root.Sub("qwen");
        var shards = WriteSet(dir, 0, 700, 300);
        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "store"), new FakeDisk());
        var discovery = (IModelStoreDiscovery)store;
        await discovery.RegisterDiscoveredAsync(
            [new DiscoveredModelEntry(shards[0], "Qwen3.5-122B", ModelKinds.Chat, "", 5000, DiscoverySources.Watched,
                DiscoveryUnsupportedReasons.CorruptGguf, ShardPaths: shards)], Ct);
        Assert.Equal(DiscoveryUnsupportedReasons.CorruptGguf, Assert.Single(await store.ListAsync(Ct)).UnsupportedReason);

        var changed = await discovery.RevalidateUnsupportedAsync(Ct);

        var model = Assert.Single(changed);
        Assert.Null(model.UnsupportedReason);
        Assert.Equal(EngineKinds.LlamaServer, model.Engine);
        Assert.Equal(3, model.Files.Count);
        Assert.Null(Assert.Single(await store.ListAsync(Ct)).UnsupportedReason);
    }

    [Fact]
    public async Task StartupRevalidationKeepsEntriesThatAreStillBroken()
    {
        using var root = new TestRoot();
        var dir = root.Sub("qwen");
        var shards = WriteSet(dir, 0, 0, 0);
        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "store"), new FakeDisk());
        var discovery = (IModelStoreDiscovery)store;
        await discovery.RegisterDiscoveredAsync(
            [new DiscoveredModelEntry(shards[0], "Qwen3.5-122B", ModelKinds.Chat, "", 5000, DiscoverySources.Watched,
                DiscoveryUnsupportedReasons.CorruptGguf, ShardPaths: shards)], Ct);

        var changed = await discovery.RevalidateUnsupportedAsync(Ct);

        // Still unusable, but now with the clearer reason.
        Assert.Equal(DiscoveryUnsupportedReasons.SplitInvalid, Assert.Single(changed).UnsupportedReason);

        File.Delete(shards[2]);
        Assert.Empty(await discovery.RevalidateUnsupportedAsync(Ct));
        Assert.Equal(DiscoveryUnsupportedReasons.SplitInvalid, Assert.Single(await store.ListAsync(Ct)).UnsupportedReason);
    }
}