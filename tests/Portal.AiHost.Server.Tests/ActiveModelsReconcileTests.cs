using System.Security.Cryptography;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Store;
using Portal.AiHost.FakeEngine;
using PortalAIHost.Service;

namespace Portal.AiHost.Server.Tests;

public sealed class ActiveModelsReconcileTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] SplitPartBytes(int nLayers, int totalParts, int partIndexZeroBased, string? arch = "llama", string? name = "Chat-Split", int filler = 2048)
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

    [Fact]
    public void ActiveModelsReconciler_atomically_repoints_chat_and_embedding_roles()
    {
        using var root = new TestRoot();
        var activePath = Path.Combine(root.Path, "active-models.json");
        var initial = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ModelKinds.Chat] = "chat-old-orphan",
            [ModelKinds.Embedding] = "embed-old-pkg",
        };
        File.WriteAllText(activePath, JsonSerializer.Serialize(initial));

        var redirects = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["chat-old-orphan"] = "chat-intermediate",
            ["chat-intermediate"] = "chat-survivor-watched",
            ["embed-old-pkg"] = "embed-survivor-watched",
        };

        var updated = ActiveModelsReconciler.TryReconcileFile(activePath, redirects, out var map);
        Assert.True(updated);
        Assert.Equal("chat-survivor-watched", map[ModelKinds.Chat]);
        Assert.Equal("embed-survivor-watched", map[ModelKinds.Embedding]);

        var persisted = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(activePath))!;
        Assert.Equal("chat-survivor-watched", persisted[ModelKinds.Chat]);
        Assert.Equal("embed-survivor-watched", persisted[ModelKinds.Embedding]);

        // Re-running with same redirects is a no-op once already pointed at survivors.
        Assert.False(ActiveModelsReconciler.TryReconcileFile(activePath, redirects, out _));
    }

    [Fact]
    public async Task HostShell_startup_reconcile_repoints_active_models_json_for_chat_and_embedding()
    {
        using var root = new TestRoot();
        var dataRoot = root.Path;
        var modelsDir = Path.Combine(dataRoot, "models");
        var watchedDir = Path.Combine(root.Path, "Watched");
        Directory.CreateDirectory(watchedDir);

        var chatP1 = SplitPartBytes(8, 2, 0, arch: "llama", name: "Watched Chat", filler: 2048);
        var chatP2 = SplitPartBytes(8, 2, 1, arch: null, name: null, filler: 2048);
        var chatWatched1 = Path.Combine(watchedDir, "chat-00001-of-00002.gguf");
        var chatWatched2 = Path.Combine(watchedDir, "chat-00002-of-00002.gguf");
        await File.WriteAllBytesAsync(chatWatched1, chatP1, Ct);
        await File.WriteAllBytesAsync(chatWatched2, chatP2, Ct);

        var embedBytes = TestGguf.BuildWithStrings([("general.type", "model"), ("general.architecture", "bert"), ("bert.block_count", "6"), ("general.name", "Watched Embed")], tensorCount: 1UL, filler: 1024);
        var embedWatched = Path.Combine(watchedDir, "embed.gguf");
        await File.WriteAllBytesAsync(embedWatched, embedBytes, Ct);
        var embedStoreCopy = Path.Combine(modelsDir, "embed.gguf");

        Guid storeId;
        using (var seed = ModelStore.OpenOrCreate(modelsDir))
        {
            storeId = seed.Location.StoreId;
        }

        await File.WriteAllBytesAsync(embedStoreCopy, embedBytes, Ct);

        var manifest = new
        {
            version = 1,
            store_id = storeId,
            models = new object[]
            {
                new
                {
                    id = "chat-watched-p1",
                    display_name = "Watched Chat",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.Watched,
                    files = new[] { new { name = Path.GetFileName(chatWatched1), path = chatWatched1, size = (long)chatP1.Length, state = "Verified" } },
                },
                new
                {
                    id = "chat-old-orphan",
                    display_name = "Chat-00002-of-00002",
                    kind = ModelKinds.Chat,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.Watched,
                    files = new[] { new { name = Path.GetFileName(chatWatched2), path = chatWatched2, size = (long)chatP2.Length, state = "Verified" } },
                },
                new
                {
                    id = "embed-watched",
                    display_name = "Watched Embed",
                    kind = ModelKinds.Embedding,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.Watched,
                    files = new[] { new { name = "embed.gguf", path = embedWatched, size = (long)embedBytes.Length, state = "Verified" } },
                },
                new
                {
                    id = "embed-old-own",
                    display_name = "Watched Embed",
                    kind = ModelKinds.Embedding,
                    engine = EngineKinds.LlamaServer,
                    origin = "External",
                    source_app = DiscoverySources.PortalPortable,
                    files = new[] { new { name = "embed.gguf", path = embedStoreCopy, size = (long)embedBytes.Length, state = "Verified" } },
                },
            },
        };
        await File.WriteAllTextAsync(Path.Combine(modelsDir, "store.json"), JsonSerializer.Serialize(manifest), Ct);

        // Point active-models.json at the old orphan/duplicate IDs before HostShell starts!
        var activeModelsPath = Path.Combine(dataRoot, "active-models.json");
        await File.WriteAllTextAsync(activeModelsPath, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [ModelKinds.Chat] = "chat-old-orphan",
            [ModelKinds.Embedding] = "embed-old-own",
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

        // Wait for startup reconcile to update active-models.json and Runtime active slots.
        Dictionary<string, string>? finalMap = null;
        // Poll for the finished reconcile (file and runtime slots both) with a generous limit for slow runners.
        for (var i = 0; i < 1500; i++)
        {
            try
            {
                var currentMap = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(activeModelsPath, Ct));
                if (currentMap is not null
                    && currentMap.GetValueOrDefault(ModelKinds.Chat) == "chat-watched-p1"
                    && currentMap.GetValueOrDefault(ModelKinds.Embedding) == "embed-watched"
                    && shell!.Runtime.GetActive(ModelKinds.Chat)?.ModelId == "chat-watched-p1"
                    && shell.Runtime.GetActive(ModelKinds.Embedding)?.ModelId == "embed-watched")
                {
                    finalMap = currentMap;
                    break;
                }
            }
            catch (IOException)
            {
                // Transient sharing conflict while AtomicFile replaces active-models.json.
            }

            await Task.Delay(20, Ct);
        }

        finalMap ??= JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(activeModelsPath, Ct))!;
        Assert.Equal("chat-watched-p1", finalMap[ModelKinds.Chat]);
        Assert.Equal("embed-watched", finalMap[ModelKinds.Embedding]);
        Assert.Equal("chat-watched-p1", shell!.Runtime.GetActive(ModelKinds.Chat)?.ModelId);
        Assert.Equal("embed-watched", shell.Runtime.GetActive(ModelKinds.Embedding)?.ModelId);

        // Verify linked size calculation in ModelCenter.ListAsync sums linked entries cleanly.
        var listing = await shell.Models.ListAsync(Ct);
        Assert.Equal(0, listing.ModelsBytes);
        Assert.Equal(chatP1.Length + chatP2.Length + embedBytes.Length, listing.LinkedModelsBytes);
    }

    private static class TestGguf
    {
        public static byte[] BuildWithStrings(IReadOnlyList<(string Key, string Value)> kv, ulong tensorCount, int filler)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true);
            bw.Write("GGUF"u8);
            bw.Write(3u);
            bw.Write(tensorCount);
            bw.Write((ulong)kv.Count);
            foreach (var (k, v) in kv)
            {
                WriteString(bw, k);
                bw.Write(8u); // string type
                WriteString(bw, v);
            }

            bw.Write(new byte[filler]);
            bw.Flush();
            return ms.ToArray();
        }

        private static void WriteString(BinaryWriter bw, string s)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(s);
            bw.Write((ulong)bytes.Length);
            bw.Write(bytes);
        }
    }
}
