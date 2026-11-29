using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Tests.Models;

public class VisionCatalogueTests
{
    private static List<CatalogueEntry> Shipped() => CatalogueValidator.Parse(TestData.GenCatalogueBytes()).Catalogue!.Models;

    [Fact]
    public void Shipped_generation_list_has_pinned_commercial_vision_models()
    {
        var vision = Shipped().Where(m => m.Features.Vision).ToList();
        Assert.True(vision.Count >= 2);
        Assert.All(vision, m =>
        {
            Assert.True(m.IsVision, m.Id);
            Assert.True(m.Licence.CommercialOk, m.Id);
            Assert.Equal(ModelCategories.Vision, m.EffectiveCategory);
            Assert.True(m.IsDownloadable, m.Id);
            var projector = Assert.Single(m.Files, f => f.Role == FileRoles.Mmproj);
            Assert.Equal(2, m.Files.Count);
            Assert.NotEqual(projector.Name, m.Files[0].Name);
            Assert.Null(m.Files[0].Role);
            Assert.True(m.Memory.ComputeOverheadBytes >= projector.Size, m.Id + ": projector counted in overhead");
        });
    }

    [Fact]
    public void A_vision_entry_without_a_projector_file_does_not_validate()
    {
        var json = System.Text.Encoding.UTF8.GetString(TestData.GenCatalogueBytes())
            .Replace("\"role\": \"mmproj\",", "\"role\": \"vae\",");
        var (catalogue, errors) = CatalogueValidator.Parse(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.True(catalogue is null || errors.Any(e => e.Contains("mmproj")), string.Join("; ", errors));
    }

    [Fact]
    public void Split_separates_the_projector_from_the_weights()
    {
        var entry = Shipped().First(m => m.IsVision);
        var weights = Path.Combine("C:/models", entry.Files[0].Name);
        var projector = Path.Combine("C:/models", entry.Files[1].Name);
        var (w, mm) = VisionFiles.Split([weights, projector], entry);
        Assert.Equal([weights], w);
        Assert.Equal(projector, mm);
    }

    [Fact]
    public void Split_leaves_text_models_and_missing_projectors_alone()
    {
        var text = CatalogueValidator.Parse(TestData.SeedCatalogueBytes()).Catalogue!.Models.First(m => m.Kind == "chat");
        Assert.Null(VisionFiles.Split(["a.gguf"], text).Mmproj);
        Assert.Null(VisionFiles.Split(["a.gguf"], null).Mmproj);
        var vision = Shipped().First(m => m.IsVision);
        var (w, mm) = VisionFiles.Split([Path.Combine("C:/models", vision.Files[0].Name)], vision);
        Assert.Null(mm);
        Assert.Single(w);
    }
}
