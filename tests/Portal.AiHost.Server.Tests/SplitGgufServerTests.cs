using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Platform.Windows.Pipes;
using PortalAIHost.Service;

namespace Portal.AiHost.Server.Tests;

public sealed class SplitGgufServerTests
{
    private static byte[] GgufHeader(string name = "Server Split", int filler = 4096)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8);
        w.Write("GGUF"u8.ToArray());
        w.Write(3u);
        w.Write(1UL);
        w.Write(2UL);
        void Str(string v) { w.Write((ulong)v.Length); w.Write(Encoding.UTF8.GetBytes(v)); }
        Str("general.architecture"); w.Write(8u); Str("llama");
        Str("general.name"); w.Write(8u); Str(name);
        w.Write(new byte[filler]);
        return ms.ToArray();
    }

    private static ModelCenter NewCenter(ModelStore store, ConcurrentQueue<StoreProgressEvent> events) =>
        new(store, null, null, null, () => new HostSettings(), _ => null, _ => Task.CompletedTask)
        {
            Hooks = new ModelCenterHooks
            {
                PushStore = e => { events.Enqueue(e); return Task.CompletedTask; },
            },
        };

    [Fact(Timeout = 30000)]
    public async Task ImportAndOrphanMigrationAndMissingPartValidationInModelCenter()
    {
        using var root = new TestRoot();
        var srcDir = root.Sub("import-split");
        var p1 = Path.Combine(srcDir, "gemma-split-00001-of-00003.gguf");
        var p2 = Path.Combine(srcDir, "gemma-split-00002-of-00003.gguf");
        var p3 = Path.Combine(srcDir, "gemma-split-00003-of-00003.gguf");
        var b1 = GgufHeader("Gemma Split 3", filler: 4096);
        var b2 = new byte[5000];
        var b3 = new byte[6000];
        File.WriteAllBytes(p1, b1);
        File.WriteAllBytes(p2, b2);
        File.WriteAllBytes(p3, b3);

        var storeDir = Path.Combine(root.Path, "models");
        using (var store = ModelStore.OpenOrCreate(storeDir))
        {
            var events = new ConcurrentQueue<StoreProgressEvent>();
            var center = NewCenter(store, events);

            // Picking part 2 triggers import of all 3 shards into one grouped model.
            await await center.StartImportAsync(p2, CancellationToken.None);
            var listing = await center.ListAsync(CancellationToken.None);
            var imported = Assert.Single(listing.Models);
            Assert.Equal(b1.Length + b2.Length + b3.Length, imported.SizeBytes);
            Assert.EndsWith("00001-of-00003.gguf", imported.FilePath, StringComparison.OrdinalIgnoreCase);
            Assert.False(imported.Missing);
        }

        // Now verify missing shard detection before StartImportAsync.
        var brokenDir = root.Sub("missing-split");
        var mp1 = Path.Combine(brokenDir, "m-00001-of-00003.gguf");
        var mp3 = Path.Combine(brokenDir, "m-00003-of-00003.gguf");
        File.WriteAllBytes(mp1, b1);
        File.WriteAllBytes(mp3, b3);
        using (var store2 = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models2")))
        {
            var events2 = new ConcurrentQueue<StoreProgressEvent>();
            var center2 = NewCenter(store2, events2);
            var ex = await Assert.ThrowsAsync<ControlPipeException>(() => center2.StartImportAsync(mp1, CancellationToken.None));
            Assert.Equal("Part 2 of 3 missing", ex.Message);
            Assert.Empty(events2);
        }

        // Now verify orphan migration surfaced by ModelCenter.ListAsync -> GroupSplitModelsAsync.
        var orphanStoreDir = Path.Combine(root.Path, "orphan-store");
        Guid orphanStoreId;
        using (var init = ModelStore.OpenOrCreate(orphanStoreDir))
        {
            orphanStoreId = init.Location.StoreId;
            await init.ListAsync(CancellationToken.None);
        }

        var brokenStoreJson = new
        {
            version = 1,
            store_id = orphanStoreId,
            models = new[]
            {
                new
                {
                    id = "external-gemma-2",
                    display_name = "gemma-split-00002-of-00003",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    files = new[] { new { name = Path.GetFileName(p2), path = p2, size = (long)b2.Length, state = "Verified" } },
                },
                new
                {
                    id = "external-gemma-3",
                    display_name = "gemma-split-00003-of-00003",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    files = new[] { new { name = Path.GetFileName(p3), path = p3, size = (long)b3.Length, state = "Verified" } },
                },
            },
        };
        File.WriteAllText(Path.Combine(orphanStoreDir, "store.json"), JsonSerializer.Serialize(brokenStoreJson));

        using var orphanStore = ModelStore.OpenOrCreate(orphanStoreDir);
        var orphanCenter = NewCenter(orphanStore, new ConcurrentQueue<StoreProgressEvent>());
        var before = await orphanCenter.ListAsync(CancellationToken.None);
        Assert.Equal(1, before.OrphanSplitCount);
        Assert.Equal(2, before.Models.Count);

        var fix = await orphanCenter.GroupSplitModelsAsync(CancellationToken.None);
        Assert.Equal(1, fix.GroupedModelsCount);
        Assert.Equal(1, fix.RemovedDuplicateRecordsCount);

        var after = await orphanCenter.ListAsync(CancellationToken.None);
        Assert.Equal(0, after.OrphanSplitCount);
        var merged = Assert.Single(after.Models);
        Assert.Equal("Gemma Split 3", merged.DisplayName);
        Assert.Equal(b1.Length + b2.Length + b3.Length, merged.SizeBytes);
        Assert.Equal(p1, merged.FilePath);
        Assert.True(File.Exists(p1));
        Assert.True(File.Exists(p2));
        Assert.True(File.Exists(p3));
    }
}
