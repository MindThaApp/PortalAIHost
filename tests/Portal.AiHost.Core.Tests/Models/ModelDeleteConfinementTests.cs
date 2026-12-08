using System.Diagnostics;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Download;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

public sealed class ModelDeleteConfinementTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static async Task<StoredFile> InstallCatalogueAsync(ModelStore store, string id, string fileName, byte[] data)
    {
        using var dl = store.AcquireDownload(id);
        await store.EnsureModelAsync(id, id, ModelKinds.Chat, EngineKinds.LlamaServer, Ct);
        var part = await store.BeginFileAsync(id, fileName, Ct);
        await File.WriteAllBytesAsync(part, data, Ct);
        return await store.CommitFileAsync(id, part, TestData.Sha(data), Ct);
    }

    [Fact]
    public async Task IsManagedHostPath_AcceptsHostDownloadedAndRejectsExternalPaths()
    {
        using var root = new TestRoot();
        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"), new FakeDisk());
        var data = TestData.RandomBytes(1024, 1);
        var managed = await InstallCatalogueAsync(store, "managed-m", "managed.gguf", data);

        var externalDir = root.Sub("external-ollama");
        var externalFile = Path.Combine(externalDir, "ext.gguf");
        await File.WriteAllBytesAsync(externalFile, data, Ct);
        await store.AddExternalAsync(externalFile, ModelKinds.Chat, EngineKinds.LlamaServer, Ct);

        // Unrecorded file placed inside store folder is also rejected
        var unrecorded = Path.Combine(store.Location.Path, "stray.gguf");
        await File.WriteAllBytesAsync(unrecorded, data, Ct);

        Assert.True(store.IsManagedHostPath(managed.Path));
        Assert.False(store.IsManagedHostPath(externalFile));
        Assert.False(store.IsManagedHostPath(unrecorded));
        Assert.False(store.IsManagedHostPath(Path.Combine(store.Location.Path, "..", "external-ollama", "ext.gguf")));
    }

    [Fact]
    public async Task ExternalModel_PassedToRemoveAndCancelApis_IsNeverDeletedFromDisk()
    {
        using var root = new TestRoot();
        using var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"), new FakeDisk());
        var data = TestData.RandomBytes(2048, 2);

        var externalDir = root.Sub("lmstudio");
        var externalFile = Path.Combine(externalDir, "model.gguf");
        await File.WriteAllBytesAsync(externalFile, data, Ct);

        var reg = await store.RegisterDiscoveredAsync(
            [new DiscoveredModelEntry(externalFile, "LM Model", ModelKinds.Chat, EngineKinds.LlamaServer, data.Length, DiscoverySources.LmStudio)],
            Ct);
        var extId = Assert.Single(reg).Id;

        var downloader = new ModelDownloader(new HttpClient(), store, new FakeDisk());
        // CancelAsync on external model throws and never touches external file
        await Assert.ThrowsAsync<InvalidOperationException>(() => downloader.CancelAsync(extId, Ct));
        Assert.True(File.Exists(externalFile));

        // DiscardPartAsync with external path throws StoreSafetyException and never touches external file
        await Assert.ThrowsAsync<StoreSafetyException>(() => store.DiscardPartAsync(extId, externalFile, Ct));
        Assert.True(File.Exists(externalFile));

        // RemoveAsync ("Stop using") only drops the store manifest entry, leaving the external file untouched
        await store.RemoveAsync(extId, Ct);
        Assert.Null(await store.GetAsync(extId, Ct));
        Assert.True(File.Exists(externalFile));
        Assert.Equal(data, await File.ReadAllBytesAsync(externalFile, Ct));
    }

    [Fact]
    public async Task TamperedManifestPointingOutsideStore_IsRejectedAndExternalFileSurvives()
    {
        using var root = new TestRoot();
        var outside = root.Sub("outside");
        var victim = Path.Combine(outside, "precious.gguf");
        var data = TestData.RandomBytes(512, 3);
        await File.WriteAllBytesAsync(victim, data, Ct);

        var storeDir = Path.Combine(root.Path, "models");
        using (var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk()))
        {
            await InstallCatalogueAsync(store, "m", "precious.gguf", data);
        }

        // Tamper store.json to point m's path to an external rooted path AND a traversal path
        var manifestPath = Path.Combine(storeDir, "store.json");
        var originalJson = await File.ReadAllTextAsync(manifestPath, Ct);
        var tamperedTraversal = originalJson.Replace("\"m\\\\precious.gguf\"", "\"..\\\\outside\\\\precious.gguf\"");
        await File.WriteAllTextAsync(manifestPath, tamperedTraversal, Ct);

        using (var reopened = ModelStore.Open(storeDir, new FakeDisk()))
        {
            await Assert.ThrowsAsync<StoreSafetyException>(() => reopened.RemoveAsync("m", Ct));
            Assert.True(File.Exists(victim));
        }

        var tamperedRooted = originalJson.Replace("\"m\\\\precious.gguf\"", System.Text.Json.JsonSerializer.Serialize(victim));
        await File.WriteAllTextAsync(manifestPath, tamperedRooted, Ct);

        using (var reopened2 = ModelStore.Open(storeDir, new FakeDisk()))
        {
            await Assert.ThrowsAsync<StoreSafetyException>(() => reopened2.RemoveAsync("m", Ct));
            Assert.True(File.Exists(victim));
        }
    }

    [Fact]
    public async Task ReparsePointJunctionInsideStore_IsRejectedAndTargetFileSurvives()
    {
        using var root = new TestRoot();
        var outside = root.Sub("outside");
        var victim = Path.Combine(outside, "victim.gguf");
        var data = TestData.RandomBytes(512, 4);
        await File.WriteAllBytesAsync(victim, data, Ct);

        var storeDir = Path.Combine(root.Path, "models");
        using var store = ModelStore.OpenOrCreate(storeDir, new FakeDisk());
        var own = await InstallCatalogueAsync(store, "m", "victim.gguf", data);
        var modelDir = Path.GetDirectoryName(own.Path)!;
        File.Delete(own.Path);
        Directory.Delete(modelDir);

        // Plant a directory junction at m -> outside
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{modelDir}\" \"{outside}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        using var proc = Process.Start(psi)!;
        proc.WaitForExit();
        Assert.Equal(0, proc.ExitCode);

        await Assert.ThrowsAsync<StoreSafetyException>(() => store.RemoveAsync("m", Ct));
        Assert.True(File.Exists(victim));
        Assert.Equal(data, await File.ReadAllBytesAsync(victim, Ct));
    }
}
