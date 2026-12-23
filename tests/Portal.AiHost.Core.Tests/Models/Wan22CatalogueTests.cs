using System.Text.Json;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Tests.Models;

public sealed class Wan22CatalogueTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "catalogue-gen-wan22.proposed.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static ModelCatalogue LoadProposedCatalogue()
    {
        var bytes = File.ReadAllBytes(Path.Combine(RepoRoot(), "docs", "catalogue-gen-wan22.proposed.json"));
        var (catalogue, errors) = CatalogueValidator.Parse(bytes);
        Assert.Empty(errors);
        Assert.NotNull(catalogue);
        return catalogue!;
    }

    [Theory]
    [InlineData("wan2.2-a14b-q4", 12)]
    [InlineData("wan2.2-a14b-q8", 16)]
    public void Wan22A14BProposedEntryHasTwoExpertsCoversT2vAndI2vAndFlagsPlaceholders(string id, double expectedMinVramGb)
    {
        var catalogue = LoadProposedCatalogue();
        var entry = catalogue.Models.FirstOrDefault(m => m.Id == id);
        Assert.NotNull(entry);
        Assert.Equal("wan", entry!.Family);
        Assert.Equal("video", entry.Kind);
        Assert.Equal("stable-diffusion-cpp", entry.Engine);
        Assert.Equal("Apache-2.0", entry.Licence.Spdx);
        Assert.True(entry.Licence.CommercialOk);
        Assert.Equal(expectedMinVramGb, entry.MinVramGb);
        Assert.NotNull(entry.Generation);
        Assert.True(entry.Generation!.ImageToVideo);

        var roles = entry.Files
            .Select(f => GenerationFileRoles.FromCatalogue(f.Role, f.Name, entry.Files.Count))
            .ToList();

        Assert.Contains(GenerationFileRoles.HighNoise, roles);
        Assert.Contains(GenerationFileRoles.Diffusion, roles);
        Assert.Contains(GenerationFileRoles.Vae, roles);
        Assert.Contains(GenerationFileRoles.T5xxl, roles);

        foreach (var file in entry.Files)
        {
            if (file.Placeholder)
            {
                Assert.False(file.HasVerifiedHash);
            }
            else
            {
                Assert.True(file.HasVerifiedHash);
            }
        }

        if (entry.Files.Any(f => f.Placeholder))
        {
            Assert.False(entry.IsDownloadable);
        }
    }

    [Fact]
    public void ProposedJsonMarksEveryPlaceholderHashExplicitly()
    {
        var json = File.ReadAllBytes(Path.Combine(RepoRoot(), "docs", "catalogue-gen-wan22.proposed.json"));
        using var doc = JsonDocument.Parse(json);
        var models = doc.RootElement.GetProperty("models").EnumerateArray().ToList();
        Assert.Equal(2, models.Count);

        foreach (var model in models)
        {
            foreach (var file in model.GetProperty("files").EnumerateArray())
            {
                var sha = file.GetProperty("sha256").GetString() ?? "";
                var isRealHex = sha.Length == 64 && sha.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')) && sha.Any(c => c != '0');
                if (!isRealHex)
                {
                    Assert.True(file.TryGetProperty("placeholder", out var ph) && ph.ValueKind == JsonValueKind.True,
                        $"Placeholder file '{file.GetProperty("name").GetString()}' must set \"placeholder\": true");
                }
            }
        }
    }

    [Fact]
    public void ShippedSignedGenCatalogueMatchesSignature()
    {
        var root = RepoRoot();
        var catPath = Path.Combine(root, "catalogue", "catalogue-gen.json");
        var sigPath = Path.Combine(root, "catalogue", "catalogue-gen.json.sig");
        Assert.True(File.Exists(catPath));
        Assert.True(File.Exists(sigPath));
        var bytes = File.ReadAllBytes(catPath);
        var sig = File.ReadAllText(sigPath);
        var result = new CatalogueVerifier(CatalogueTrust.PublicKeysSpkiBase64).Check(bytes, sig, 0, null, new Version(1, 0, 0));
        Assert.True(result.IsUsable, string.Join(" | ", result.Errors));
        Assert.NotNull(result.Catalogue);
    }
}
