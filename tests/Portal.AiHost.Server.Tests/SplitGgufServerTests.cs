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

    private static ModelCenter NewCenter(ModelStore store, ConcurrentQueue<StoreProgressEvent> events, ConcurrentQueue<DownloadProgressEvent>? downloads = null) =>
        new(store, null, null, null, () => new HostSettings(), _ => null, e => { downloads?.Enqueue(e); return Task.CompletedTask; })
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

    [Fact(Timeout = 30000)]
    public async Task MultiPathImport_IncompleteFindIt_MissingRemoveNoFilesDeleted_AndFolderRelink()
    {
        using var root = new TestRoot();
        var srcDir = root.Sub("multi-import");
        var extraDir = root.Sub("part3-dir");
        var p1 = Path.Combine(srcDir, "qwen-split-00001-of-00003.gguf");
        var p2 = Path.Combine(srcDir, "qwen-split-00002-of-00003.gguf");
        var p3 = Path.Combine(extraDir, "qwen-split-00003-of-00003.gguf");
        var b1 = GgufHeader("Qwen Split", filler: 2048);
        var b2 = new byte[3000];
        var b3 = new byte[4000];
        File.WriteAllBytes(p1, b1);
        File.WriteAllBytes(p2, b2);

        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "store"));
        var events = new ConcurrentQueue<StoreProgressEvent>();
        var center = NewCenter(store, events);

        // Multi-path import with part 3 missing links in place and surfaces SplitIncomplete + MissingParts = [3].
        await await center.StartImportAsync([p1, p2], CancellationToken.None, copyIntoStore: false, allowIncompleteSplit: true);
        var before = await center.ListAsync(CancellationToken.None);
        var partial = Assert.Single(before.Models);
        Assert.Equal(3, partial.SplitPartCount);
        Assert.Equal([3], partial.MissingParts);
        Assert.Equal(DiscoveryUnsupportedReasons.SplitIncomplete, partial.UnsupportedReason);

        // User locates part 3 in extraDir via "Find it..." / folder relink.
        File.WriteAllBytes(p3, b3);
        await center.RelinkAsync(partial.Id, [extraDir], CancellationToken.None);
        var after = await center.ListAsync(CancellationToken.None);
        var complete = Assert.Single(after.Models);
        Assert.Equal(3, complete.SplitPartCount);
        Assert.Null(complete.MissingParts);
        Assert.Null(complete.UnsupportedReason);

        // Bug 4 in ModelCenter: missing user-* model removal leaves identical copies elsewhere untouched and reports no files deleted.
        var userStoreDir = Path.Combine(root.Path, "user-store");
        Guid userStoreId;
        using (var init = ModelStore.OpenOrCreate(userStoreDir))
        {
            userStoreId = init.Location.StoreId;
        }
        var otherCopy = Path.Combine(root.Sub("intact-other"), "dup.gguf");
        File.WriteAllBytes(otherCopy, b1);
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(b1));
        var missingManifest = new
        {
            version = 1,
            store_id = userStoreId,
            models = new[]
            {
                new
                {
                    id = "user-missing",
                    display_name = "Missing User Model",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "Catalogue",
                    user_added = true,
                    folder = "user-missing",
                    files = new[]
                    {
                        new { name = "dup.gguf", path = Path.Combine("user-missing", "dup.gguf"), size = (long)b1.Length, sha256 = sha, state = "Verified" },
                    },
                },
            },
        };
        File.WriteAllText(Path.Combine(userStoreDir, "store.json"), JsonSerializer.Serialize(missingManifest));
        using var userStore = ModelStore.OpenOrCreate(userStoreDir);
        var userEvents = new ConcurrentQueue<StoreProgressEvent>();
        var downloadEvents = new ConcurrentQueue<DownloadProgressEvent>();
        var userCenter = NewCenter(userStore, userEvents, downloadEvents);
        await userCenter.RemoveAsync("user-missing", CancellationToken.None);
        Assert.Contains(downloadEvents, e => e.Message is { } m && m.Contains("no files deleted", StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(otherCopy));
    }
}
