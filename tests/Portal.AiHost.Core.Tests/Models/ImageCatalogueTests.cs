using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Tests.Models;

public sealed class ImageCatalogueTests
{
    private static readonly string[] ExpectedMovedImageIds =
    [
        "flux1-schnell-q4",
        "flux2-klein-4b-q4",
        "sdxl-lightning-4step",
        "z-image-turbo-q4",
    ];

    private static ModelCatalogue LoadGenCatalogue()
    {
        var (catalogue, errors) = CatalogueValidator.Parse(TestData.GenCatalogueBytes());
        Assert.Empty(errors);
        Assert.NotNull(catalogue);
        return catalogue!;
    }

    private static ModelCatalogue LoadProposedImagesCatalogue()
    {
        var path = Path.Combine(TestData.RepoRoot(), "docs", "catalogue-gen-images.proposed.json");
        var (catalogue, errors) = CatalogueValidator.Parse(File.ReadAllBytes(path));
        Assert.Empty(errors);
        Assert.NotNull(catalogue);
        return catalogue!;
    }

    [Theory]
    [InlineData("sdxl-lightning-4step", GenerationFamilies.Sdxl, "CreativeML-OpenRAIL++-M")]
    [InlineData("flux1-schnell-q4", GenerationFamilies.Flux, "Apache-2.0")]
    [InlineData("flux2-klein-4b-q4", GenerationFamilies.Flux2, "Apache-2.0")]
    [InlineData("z-image-turbo-q4", GenerationFamilies.ZImage, "Apache-2.0")]
    public void Verified_store_image_entries_are_in_generation_catalogue(string id, string expectedFamily, string expectedSpdx)
    {
        var catalogue = LoadGenCatalogue();
        var entry = catalogue.Models.FirstOrDefault(m => m.Id == id);
        Assert.NotNull(entry);
        Assert.Equal(EngineKinds.StableDiffusionCpp, entry!.Engine);
        Assert.Equal(ModelKinds.Image, entry.Kind);
        Assert.Equal(ModelCategories.Image, entry.EffectiveCategory);
        Assert.True(entry.Available);
        Assert.True(entry.IsDownloadable);
        Assert.True(entry.IsStoreAllowed);
        Assert.Equal(expectedSpdx, entry.Licence.Spdx);
        Assert.True(ImageModelLicencePolicy.Evaluate(entry, isStoreBuild: true).Allowed);
        Assert.Equal(expectedFamily, GenerationFamilies.Normalize(entry.Family, entry.Id));
        Assert.Equal(entry.Files.Sum(f => f.Size), entry.Memory.WeightsBytes);
        Assert.All(entry.Files, f =>
        {
            Assert.True(f.HasPinnedSource, f.Name);
            Assert.True(f.HasVerifiedHash, f.Name);
            Assert.True(f.Size > 0, f.Name);
        });
    }

    [Fact]
    public void Flux2_klein_4b_uses_apache2_vae_and_fits_8gb_profile()
    {
        var entry = LoadGenCatalogue().Models.Single(m => m.Id == "flux2-klein-4b-q4");
        Assert.Equal("Apache-2.0", entry.Licence.Spdx);
        Assert.True(ImageModelLicencePolicy.FitsVramProfile(entry, availableVramGb: 8.0));

        var vae = Assert.Single(entry.Files, f => f.Role == FileRoles.Vae);
        Assert.Equal("Comfy-Org/flux2-klein-4B", vae.HfRepo);
        Assert.Equal("flux2-vae.safetensors", vae.Name);
        Assert.Equal(
            [GenerationFileRoles.Diffusion, GenerationFileRoles.Llm, GenerationFileRoles.Vae],
            entry.Files.Select(f => GenerationFileRoles.FromCatalogue(f.Role, f.Name, entry.Files.Count)));
    }

    [Fact]
    public void Proposed_image_catalogue_retains_only_unverified_or_external_engine_entries()
    {
        var genIds = LoadGenCatalogue().Models.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var proposedPath = Path.Combine(TestData.RepoRoot(), "docs", "catalogue-gen-images.proposed.json");
        var proposedBytes = File.ReadAllBytes(proposedPath);
        var proposed = LoadProposedImagesCatalogue();

        foreach (var movedId in ExpectedMovedImageIds)
        {
            Assert.DoesNotContain(proposed.Models, m => m.Id == movedId);
        }

        Assert.Equal(["qwen-image-2512-q4", "qwen-image-edit-2511-q4"],
            proposed.Models.Select(m => m.Id).Order(StringComparer.Ordinal));

        Assert.All(proposed.Models, m =>
        {
            Assert.DoesNotContain(m.Id, genIds);
            Assert.False(m.IsDownloadable);
        });

        using var doc = JsonDocument.Parse(proposedBytes);
        foreach (var model in doc.RootElement.GetProperty("models").EnumerateArray())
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
}
