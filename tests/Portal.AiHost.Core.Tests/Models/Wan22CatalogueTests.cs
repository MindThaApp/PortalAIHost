using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Tests.Models;

public sealed class Wan22CatalogueTests
{
    private static ModelCatalogue LoadGenCatalogue()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "catalogue", "catalogue-gen.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var bytes = File.ReadAllBytes(Path.Combine(dir!.FullName, "catalogue", "catalogue-gen.json"));
        var (catalogue, errors) = CatalogueValidator.Parse(bytes);
        Assert.Empty(errors);
        Assert.NotNull(catalogue);
        return catalogue!;
    }

    [Theory]
    [InlineData("wan2.2-a14b-q4", 12)]
    [InlineData("wan2.2-a14b-q8", 16)]
    public void Wan22A14BEntryHasTwoExpertsAndCoversT2vAndI2v(string id, double expectedMinVramGb)
    {
        var catalogue = LoadGenCatalogue();
        var entry = catalogue.Models.FirstOrDefault(m => m.Id == id);
        Assert.NotNull(entry);
        Assert.Equal("wan", entry!.Family);
        Assert.Equal("video", entry.Kind);
        Assert.Equal("stable-diffusion-cpp", entry.Engine);
        Assert.Equal("Apache-2.0", entry.Licence.Spdx);
        Assert.True(entry.Licence.CommercialOk);
        Assert.True(entry.IsDownloadable);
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
    }
}
