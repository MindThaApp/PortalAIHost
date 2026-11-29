using System.Security.Cryptography;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

/// <summary>The upscale model list: its committed signature verifies with the compiled key, and the store takes ONNX files.</summary>
public class UpscaleCatalogueTests
{
    [Fact]
    public void CommittedUpscaleListVerifiesWithTheCompiledPublicKey()
    {
        var dir = Path.Combine(TestData.RepoRoot(), "catalogue");
        var bytes = File.ReadAllBytes(Path.Combine(dir, "catalogue-upscale.json"));
        var sig = File.ReadAllText(Path.Combine(dir, "catalogue-upscale.json.sig"));
        var result = new CatalogueVerifier(CatalogueTrust.PublicKeysSpkiBase64).Check(bytes, sig, 0, null, new Version(1, 0, 0));
        Assert.True(result.IsUsable, string.Join(" | ", result.Errors));
        Assert.Equal(4, result.Catalogue!.Models.Count(m => m.Kind == "upscale" && m.Available));
    }

    [Fact]
    public async Task TheStoreAcceptsAnOnnxFileDownload()
    {
        using var root = new TestRoot();
        var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"), new FakeDisk());
        await store.EnsureModelAsync("realesr-general-x4v3", "Real-ESRGAN", "upscale", "portal-upscale", CancellationToken.None);
        var part = await store.BeginFileAsync("realesr-general-x4v3", "realesr-general-x4v3.onnx", CancellationToken.None);
        var data = new byte[] { 1, 2, 3, 4 };
        await File.WriteAllBytesAsync(part, data);
        var file = await store.CommitFileAsync("realesr-general-x4v3", part, Convert.ToHexStringLower(SHA256.HashData(data)), CancellationToken.None);
        Assert.EndsWith(".onnx", file.Path);
        Assert.True(File.Exists(file.Path));
    }
}
