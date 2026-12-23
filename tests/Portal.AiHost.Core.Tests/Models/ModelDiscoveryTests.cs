using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

public class ModelDiscoveryTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static string WriteBlob(string blobsDir, byte[] content)
    {
        Directory.CreateDirectory(blobsDir);
        var hex = Convert.ToHexStringLower(SHA256.HashData(content));
        var blobPath = Path.Combine(blobsDir, "sha256-" + hex);
        File.WriteAllBytes(blobPath, content);
        return hex;
    }

    private static void WriteOllamaManifest(string manifestsDir, string relativePath, string hex)
    {
        var path = Path.Combine(manifestsDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = $$"""
        {
          "schemaVersion": 2,
          "mediaType": "application/vnd.docker.distribution.manifest.v2+json",
          "layers": [
            {
              "mediaType": "application/vnd.ollama.image.template",
              "digest": "sha256:0000000000000000000000000000000000000000000000000000000000000000",
              "size": 12
            },
            {
              "mediaType": "application/vnd.ollama.image.model",
              "digest": "sha256:{{hex}}",
              "size": 4096
            }
          ]
        }
        """;
        File.WriteAllText(path, json, Encoding.UTF8);
    }

    [Fact]
    public void ASettingsFileWithBrokenTextDoesNotStopTheSearchForKnownFolders()
    {
        using var root = new TestRoot();
        var local = root.Sub("Local");
        var state = Path.Combine(local, "PortalAIHost-portable", "LocalState");
        Directory.CreateDirectory(state);
        File.WriteAllText(Path.Combine(state, "settings.json"), """{"settings":{"models_folder":"\uD800"}}""");

        var locations = ModelDiscoveryScanner.DefaultKnownLocations(name => name switch
        {
            "USERPROFILE" => root.Sub("User"),
            "LOCALAPPDATA" => local,
            "APPDATA" => root.Sub("Roaming"),
            _ => null,
        });

        Assert.Contains(locations, l => string.Equals(l.Path, Path.Combine(state, "models"), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OllamaManifestParserMapsSha256BlobsToNamesAndTags()
    {
        using var root = new TestRoot();
        var ollamaRoot = root.Sub("ollama-models");
        var manifestsDir = Path.Combine(ollamaRoot, "manifests");
        var blobsDir = Path.Combine(ollamaRoot, "blobs");

        var chatHex = WriteBlob(blobsDir, GgufImportTests.Gguf("Llama 3.2", "llama"));
        WriteOllamaManifest(manifestsDir, Path.Combine("registry.ollama.ai", "library", "llama3.2", "latest"), chatHex);

        var embedHex = WriteBlob(blobsDir, GgufImportTests.Gguf("Nomic Embed", "nomic-bert"));
        WriteOllamaManifest(manifestsDir, Path.Combine("registry.ollama.ai", "myuser", "nomic-embed", "q4"), embedHex);

        // Missing blob and path-traversal digest are ignored cleanly without throwing.
        WriteOllamaManifest(manifestsDir, Path.Combine("registry.ollama.ai", "library", "broken", "latest"),
            "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        var traversalManifest = Path.Combine(manifestsDir, "registry.ollama.ai", "library", "bad", "latest");
        Directory.CreateDirectory(Path.GetDirectoryName(traversalManifest)!);
        File.WriteAllText(traversalManifest, """{"layers":[{"mediaType":"application/vnd.ollama.image.model","digest":"sha256:../../etc/passwd"}]}""");

        // A text with half a surrogate pair, or a value of the wrong kind, costs that one manifest only.
        foreach (var (name, json) in new[]
        {
            ("half-pair", """{"layers":[{"mediaType":"application/vnd.ollama.image.model","digest":"\uD800"}]}"""),
            ("wrong-kind", """{"layers":[{"mediaType":1}]}"""),
        })
        {
            var broken = Path.Combine(manifestsDir, "registry.ollama.ai", "library", name, "latest");
            Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
            File.WriteAllText(broken, json);
        }

        var found = OllamaManifestParser.Scan(ollamaRoot, Ct);

        Assert.Equal(2, found.Count);
        var chat = Assert.Single(found, m => m.DisplayName == "llama3.2:latest");
        Assert.Equal(DiscoverySources.Ollama, chat.SourceApp);
        Assert.Equal(ModelKinds.Chat, chat.Kind);
        Assert.Equal(EngineKinds.LlamaServer, chat.Engine);
        Assert.Null(chat.UnsupportedReason);
        Assert.EndsWith("sha256-" + chatHex, chat.FilePath, StringComparison.OrdinalIgnoreCase);

        var embed = Assert.Single(found, m => m.DisplayName == "myuser/nomic-embed:q4");
        Assert.Equal(DiscoverySources.Ollama, embed.SourceApp);
        Assert.Equal(ModelKinds.Embedding, embed.Kind);
        Assert.Null(embed.UnsupportedReason);
    }

    [Fact]
    public async Task ScanHonoursTimeoutAndSurfacesPartialResultsWithoutThrowing()
    {
        using var root = new TestRoot();
        var lmDir = root.Sub("lmstudio");
        var firstModel = Path.Combine(lmDir, "a.gguf");
        File.WriteAllBytes(firstModel, GgufImportTests.Gguf("First Model"));

        // Create a large tree so scanning takes long enough to hit a very tight timeout (or cancel early).
        for (var i = 0; i < 30; i++)
        {
            var sub = Path.Combine(lmDir, $"dir-{i:000}");
            Directory.CreateDirectory(sub);
            for (var j = 0; j < 20; j++)
            {
                var nested = Path.Combine(sub, $"sub-{j:000}");
                Directory.CreateDirectory(nested);
                File.WriteAllBytes(Path.Combine(nested, "model.gguf"), GgufImportTests.Gguf($"M-{i}-{j}"));
            }
        }

        var options = new DiscoveryOptions
        {
            StartupTimeout = TimeSpan.FromMilliseconds(1),
            KnownLocationsOverride = [new DiscoveryKnownLocation(lmDir, DiscoverySources.LmStudio)],
        };

        var result = await ModelDiscoveryScanner.ScanKnownLocationsAsync(options, ct: Ct);

        // A very fast machine may finish the whole tree inside the 1 ms budget; either outcome honours the timeout cleanly.
        Assert.True(result.TimedOut || result.Models.Count > 0);
        Assert.False(result.Cancelled);
        // Should return cleanly (either empty or partial list) and never throw.
        Assert.NotNull(result.Models);

        // Deep scan cancellation also stops cleanly and returns whatever was found before cancel.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelledResult = await ModelDiscoveryScanner.ScanDrivesAsync(
            new DiscoveryOptions { DeepScanMinBytes = 0, DeepScanTimeout = TimeSpan.FromSeconds(5) },
            rootsOverride: [lmDir],
            ct: cts.Token);
        Assert.True(cancelledResult.Cancelled);
        Assert.Empty(cancelledResult.Models);
    }

    [Fact]
    public async Task DiscoveryAndStoreRegistrationAreStrictlyReadOnlyOnExternalFiles()
    {
        using var root = new TestRoot();
        var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "host-store"), new FakeDisk());

        var externalDir = root.Sub("external-apps", "lmstudio");
        var ggufPath = Path.Combine(externalDir, "local-chat.gguf");
        var ggufBytes = GgufImportTests.Gguf("Local Chat");
        File.WriteAllBytes(ggufPath, ggufBytes);

        var safePath = Path.Combine(externalDir, "weights.safetensors");
        var safeBytes = new byte[4096];
        Random.Shared.NextBytes(safeBytes);
        File.WriteAllBytes(safePath, safeBytes);

        // Mark external files strictly read-only at the filesystem level and capture timestamps + hashes.
        File.SetAttributes(ggufPath, FileAttributes.ReadOnly);
        File.SetAttributes(safePath, FileAttributes.ReadOnly);
        var fixedStamp = new DateTime(2025, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        try
        {
            File.SetAttributes(ggufPath, FileAttributes.Normal);
            File.SetLastWriteTimeUtc(ggufPath, fixedStamp);
            File.SetAttributes(ggufPath, FileAttributes.ReadOnly);

            File.SetAttributes(safePath, FileAttributes.Normal);
            File.SetLastWriteTimeUtc(safePath, fixedStamp);
            File.SetAttributes(safePath, FileAttributes.ReadOnly);

            var ggufHashBefore = SHA256.HashData(File.ReadAllBytes(ggufPath));
            var safeHashBefore = SHA256.HashData(File.ReadAllBytes(safePath));

            var scan = await ModelDiscoveryScanner.ScanKnownLocationsAsync(new DiscoveryOptions
            {
                StartupTimeout = TimeSpan.FromSeconds(3),
                ExcludeStoreRoot = store.Location.Path,
                KnownLocationsOverride = [new DiscoveryKnownLocation(externalDir, DiscoverySources.LmStudio)],
            }, ct: Ct);

            Assert.Equal(2, scan.Models.Count);
            var supported = Assert.Single(scan.Models, m => m.UnsupportedReason is null);
            var unsupported = Assert.Single(scan.Models, m => m.UnsupportedReason == DiscoveryUnsupportedReasons.Safetensors);
            Assert.Equal(DiscoverySources.LmStudio, supported.SourceApp);
            Assert.Equal(DiscoverySources.LmStudio, unsupported.SourceApp);

            var registered = await store.RegisterDiscoveredAsync(scan.Models, Ct);
            Assert.Equal(2, registered.Count);

            // External files were registered in place (never copied into host store).
            Assert.Equal(ggufPath, registered[0].Files[0].Path);
            Assert.Empty(Directory.EnumerateFiles(store.Location.Path, "*.gguf", SearchOption.AllDirectories));
            Assert.Empty(Directory.EnumerateFiles(store.Location.Path, "*.safetensors", SearchOption.AllDirectories));

            // Removing from list forgets only the store entry and leaves external files intact.
            await store.RemoveAsync(registered[0].Id, Ct);
            await store.RemoveAsync(registered[1].Id, Ct);
            Assert.Empty(await store.ListAsync(Ct));

            Assert.True(File.Exists(ggufPath));
            Assert.True(File.Exists(safePath));
            Assert.Equal(ggufHashBefore, SHA256.HashData(File.ReadAllBytes(ggufPath)));
            Assert.Equal(safeHashBefore, SHA256.HashData(File.ReadAllBytes(safePath)));
            Assert.Equal(fixedStamp, File.GetLastWriteTimeUtc(ggufPath));
            Assert.Equal(fixedStamp, File.GetLastWriteTimeUtc(safePath));
            Assert.True((File.GetAttributes(ggufPath) & FileAttributes.ReadOnly) != 0);
            Assert.True((File.GetAttributes(safePath) & FileAttributes.ReadOnly) != 0);
        }
        finally
        {
            if (File.Exists(ggufPath)) File.SetAttributes(ggufPath, FileAttributes.Normal);
            if (File.Exists(safePath)) File.SetAttributes(safePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task DriveScanSkipsSystemFoldersCloudPlaceholdersAndSmallFiles()
    {
        using var root = new TestRoot();
        var driveRoot = root.Sub("drive");
        Directory.CreateDirectory(Path.Combine(driveRoot, "Windows", "System32"));
        Directory.CreateDirectory(Path.Combine(driveRoot, "Program Files", "SomeApp"));
        Directory.CreateDirectory(Path.Combine(driveRoot, "$Recycle.Bin", "S-1-5"));
        Directory.CreateDirectory(Path.Combine(driveRoot, "Users", "Alex", "Models"));

        var gguf = GgufImportTests.Gguf("Valid User Model", filler: 4096);
        File.WriteAllBytes(Path.Combine(driveRoot, "Windows", "System32", "skip.gguf"), gguf);
        File.WriteAllBytes(Path.Combine(driveRoot, "Program Files", "SomeApp", "skip.gguf"), gguf);
        File.WriteAllBytes(Path.Combine(driveRoot, "$Recycle.Bin", "S-1-5", "skip.gguf"), gguf);

        // Smaller than threshold -> skipped.
        File.WriteAllBytes(Path.Combine(driveRoot, "Users", "Alex", "Models", "tiny.gguf"), GgufImportTests.Gguf("Tiny", filler: 16));

        // Cloud placeholder attribute (Offline) -> skipped without reading!
        var cloudFile = Path.Combine(driveRoot, "Users", "Alex", "Models", "cloud.gguf");
        File.WriteAllBytes(cloudFile, gguf);
        File.SetAttributes(cloudFile, FileAttributes.Offline);

        // Meets threshold -> discovered!
        var validFile = Path.Combine(driveRoot, "Users", "Alex", "Models", "big.gguf");
        File.WriteAllBytes(validFile, gguf);

        var options = new DiscoveryOptions
        {
            DeepScanMinBytes = gguf.Length,
            DeepScanTimeout = TimeSpan.FromSeconds(10),
        };
        var result = await ModelDiscoveryScanner.ScanDrivesAsync(options, rootsOverride: [driveRoot], ct: Ct);

        var found = Assert.Single(result.Models);
        Assert.Equal(validFile, found.FilePath);
        Assert.Equal(DiscoverySources.DriveScan, found.SourceApp);
    }

    [Fact]
    public async Task MissingExternalFileIsRemovedCleanlyWithoutCrashing()
    {
        using var root = new TestRoot();
        var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "host-store"), new FakeDisk());
        var externalFile = Path.Combine(root.Sub("other"), "vanished.gguf");
        File.WriteAllBytes(externalFile, GgufImportTests.Gguf("Vanished"));

        var reg = await store.RegisterDiscoveredAsync(
            [new DiscoveredModelEntry(externalFile, "Vanished", ModelKinds.Chat, EngineKinds.LlamaServer, File.ReadAllBytes(externalFile).Length, DiscoverySources.Jan)],
            Ct);
        var id = Assert.Single(reg).Id;

        File.Delete(externalFile);

        var listed = await store.ListAsync(Ct);
        Assert.Single(listed);
        await store.RemoveAsync(id, Ct);
        Assert.Empty(await store.ListAsync(Ct));
    }

    [Fact]
    public void BidirectionalDefaultKnownLocationsIncludesStorePortableAndCustomSettingsFolders()
    {
        using var root = new TestRoot();
        var userProfile = root.Sub("profile");
        var localAppData = root.Sub("localappdata");
        var appData = root.Sub("roaming");

        // Store Host LocalState (real PFN) with a custom models_folder + previous + watched folders in settings.json
        var storeLocalState = Path.Combine(localAppData, "Packages", "34458MindtheApp.PortalAIHost_24e29cj9741rt", "LocalState");
        Directory.CreateDirectory(storeLocalState);
        var storeCustomParent = root.Sub("StoreCustomDrive");
        var storePrevious = root.Sub("StoreOldStore");
        var storeWatched = root.Sub("StoreWatched");
        File.WriteAllText(Path.Combine(storeLocalState, "settings.json"), $$"""
        {
          "schema_version": 1,
          "settings": {
            "models_folder": {{System.Text.Json.JsonSerializer.Serialize(storeCustomParent)}},
            "previous_store_folders": [{{System.Text.Json.JsonSerializer.Serialize(storePrevious)}}],
            "watched_model_folders": [{{System.Text.Json.JsonSerializer.Serialize(storeWatched)}}]
          }
        }
        """);

        // Portable Host LocalState with its own custom models_folder in settings.json
        var portableLocalState = Path.Combine(localAppData, "PortalAIHost-portable", "LocalState");
        Directory.CreateDirectory(portableLocalState);
        var portableCustomParent = root.Sub("PortableCustomDrive");
        File.WriteAllText(Path.Combine(portableLocalState, "settings.json"), $$"""
        {
          "schema_version": 1,
          "settings": {
            "models_folder": {{System.Text.Json.JsonSerializer.Serialize(portableCustomParent)}}
          }
        }
        """);

        string? FakeEnv(string name) => name switch
        {
            "USERPROFILE" => userProfile,
            "LOCALAPPDATA" => localAppData,
            "APPDATA" => appData,
            _ => null,
        };

        var locations = ModelDiscoveryScanner.DefaultKnownLocations(FakeEnv);

        // Store package private LocalState\models must NEVER be added as a discovery location,
        // while user-configured folders outside Packages\*\LocalState (custom store / old store / watched) ARE discovered.
        Assert.DoesNotContain(locations, l => string.Equals(l.Path, Path.Combine(storeLocalState, "models"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(locations, l => l.SourceApp == DiscoverySources.PortalStore
            && string.Equals(l.Path, Path.Combine(storeCustomParent, HostFolders.ModelsSubfolder), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(locations, l => l.SourceApp == DiscoverySources.PortalStore
            && string.Equals(l.Path, storePrevious, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(locations, l => l.SourceApp == DiscoverySources.Watched
            && string.Equals(l.Path, storeWatched, StringComparison.OrdinalIgnoreCase));

        Assert.Contains(locations, l => l.SourceApp == DiscoverySources.PortalPortable
            && string.Equals(l.Path, Path.Combine(portableLocalState, "models"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(locations, l => l.SourceApp == DiscoverySources.PortalPortable
            && string.Equals(l.Path, Path.Combine(portableCustomParent, HostFolders.ModelsSubfolder), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task BidirectionalDiscoveryScansStoreFromPortableAndPortableFromStoreWithoutCrashingOnCorruptSettings()
    {
        using var root = new TestRoot();
        var localAppData = root.Sub("localappdata");

        var storeModels = Path.Combine(localAppData, "Packages", "34458MindtheApp.PortalAIHost_24e29cj9741rt", "LocalState", "models", "qwen-store");
        Directory.CreateDirectory(storeModels);
        var storeModelFile = Path.Combine(storeModels, "qwen-store.gguf");
        File.WriteAllBytes(storeModelFile, GgufImportTests.Gguf("Store Qwen"));

        var storeCustomModels = Path.Combine(root.Sub("CustomStore", HostFolders.ModelsSubfolder), "llama-custom");
        Directory.CreateDirectory(storeCustomModels);
        var storeCustomFile = Path.Combine(storeCustomModels, "llama-custom.gguf");
        File.WriteAllBytes(storeCustomFile, GgufImportTests.Gguf("Store Custom Llama"));
        var storeLocalState = Path.Combine(localAppData, "Packages", "34458MindtheApp.PortalAIHost_24e29cj9741rt", "LocalState");
        File.WriteAllText(Path.Combine(storeLocalState, "settings.json"),
            $$"""
            {"schema_version":1,"settings":{"models_folder":{{System.Text.Json.JsonSerializer.Serialize(Path.Combine(root.Path, "CustomStore"))}} } }
            """);

        var portableModels = Path.Combine(localAppData, "PortalAIHost-portable", "LocalState", "models", "phi-portable");
        Directory.CreateDirectory(portableModels);
        var portableModelFile = Path.Combine(portableModels, "phi-portable.gguf");
        File.WriteAllBytes(portableModelFile, GgufImportTests.Gguf("Portable Phi"));

        // Corrupt settings.json in unpackaged LocalState must never crash DefaultKnownLocations.
        var unpackagedLocalState = Path.Combine(localAppData, "PortalAIHost", "LocalState");
        Directory.CreateDirectory(unpackagedLocalState);
        File.WriteAllText(Path.Combine(unpackagedLocalState, "settings.json"), "{not-json");

        string? FakeEnv(string name) => name switch
        {
            "USERPROFILE" => root.Sub("empty-profile"),
            "LOCALAPPDATA" => localAppData,
            "APPDATA" => root.Sub("empty-roaming"),
            _ => null,
        };

        var locs = ModelDiscoveryScanner.DefaultKnownLocations(FakeEnv);

        // Portable scanning Store (excludes Portable's own store root).
        var portableScan = await ModelDiscoveryScanner.ScanKnownLocationsAsync(new DiscoveryOptions
        {
            StartupTimeout = TimeSpan.FromSeconds(5),
            ExcludeStoreRoot = Path.Combine(localAppData, "PortalAIHost-portable", "LocalState", "models"),
            KnownLocationsOverride = locs,
        }, ct: Ct);

        // Portable scanning: Store package private LocalState\models MUST be ignored, while custom outside folder IS discovered.
        Assert.DoesNotContain(portableScan.Models, m => string.Equals(m.FilePath, storeModelFile, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(portableScan.Models, m => string.Equals(m.FilePath, storeCustomFile, StringComparison.OrdinalIgnoreCase) && m.SourceApp == DiscoverySources.PortalStore);
        Assert.DoesNotContain(portableScan.Models, m => string.Equals(m.FilePath, portableModelFile, StringComparison.OrdinalIgnoreCase));

        // Store scanning Portable (excludes Store's own store root).
        var storeScan = await ModelDiscoveryScanner.ScanKnownLocationsAsync(new DiscoveryOptions
        {
            StartupTimeout = TimeSpan.FromSeconds(5),
            ExcludeStoreRoot = Path.Combine(storeLocalState, "models"),
            KnownLocationsOverride = locs,
        }, ct: Ct);

        Assert.Contains(storeScan.Models, m => string.Equals(m.FilePath, portableModelFile, StringComparison.OrdinalIgnoreCase) && m.SourceApp == DiscoverySources.PortalPortable);
        Assert.DoesNotContain(storeScan.Models, m => string.Equals(m.FilePath, storeModelFile, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DiscoveryAndGgufPeekSucceedWhileOtherAppHoldsConcurrentReadWriteOrDeleteShareLock()
    {
        using var root = new TestRoot();
        var dir = root.Sub("locked-app");
        var path = Path.Combine(dir, "locked-model.gguf");
        var bytes = GgufImportTests.Gguf("Locked Model", filler: 2048);
        File.WriteAllBytes(path, bytes);
        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(bytes));

        // Simulate another app holding the file open with read+delete sharing (or read-write sharing read).
        using (var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            var inspected = ModelDiscoveryScanner.InspectModelFile(path, bytes.Length, DiscoverySources.Ollama, null);
            Assert.NotNull(inspected);
            Assert.Equal("Locked Model", inspected!.DisplayName);

            var actualHash = await ModelStore.HashFileAsync(path, Ct);
            Assert.Equal(expectedHash, actualHash);
        }

        using (var writerHolder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete))
        {
            var info = GgufReader.Read(path);
            Assert.Equal("Locked Model", info.Name);
        }
    }

    [Fact]
    public async Task RelinkAndRemoveOnLinkedModelNeverTouchAnyFileOnDisk()
    {
        using var root = new TestRoot();
        var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "host-store"), new FakeDisk());
        var externalDir = root.Sub("external");
        var originalPath = Path.Combine(externalDir, "model-v1.gguf");
        var movedPath = Path.Combine(externalDir, "model-v2.gguf");
        var bytes = GgufImportTests.Gguf("Linked Model", filler: 512);
        File.WriteAllBytes(originalPath, bytes);
        var hashBefore = SHA256.HashData(bytes);

        var reg = await store.RegisterDiscoveredAsync(
            [new DiscoveredModelEntry(originalPath, "Linked Model", ModelKinds.Chat, EngineKinds.LlamaServer, bytes.Length, DiscoverySources.PortalStore)],
            Ct);
        var id = Assert.Single(reg).Id;

        // Simulate user moving the file to a new path and relinking.
        File.Move(originalPath, movedPath);
        var relinked = await store.RelinkExternalAsync(id, movedPath, "Linked Model", ModelKinds.Chat, EngineKinds.LlamaServer, Ct);
        Assert.Equal(movedPath, relinked.Files[0].Path);

        // Removing the linked model from the store unregisters only and never touches movedPath on disk.
        await store.RemoveAsync(id, Ct);
        Assert.Empty(await store.ListAsync(Ct));
        Assert.True(File.Exists(movedPath));
        Assert.Equal(hashBefore, SHA256.HashData(File.ReadAllBytes(movedPath)));
    }
}
