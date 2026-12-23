using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Generation;

namespace Portal.AiHost.Core.Tests;

public sealed class LoraAndLightningTests
{
    [Theory]
    [InlineData("sdxl", null, LoraBaseFamilies.Sdxl)]
    [InlineData("SDXL", null, LoraBaseFamilies.Sdxl)]
    [InlineData("qwen-image", null, LoraBaseFamilies.QwenImage)]
    [InlineData("Qwen Image", null, LoraBaseFamilies.QwenImage)]
    [InlineData("wan", "wan2.1-t2v-1.3b", LoraBaseFamilies.Wan21)]
    [InlineData("wan", "wan2.2-a14b-q4", LoraBaseFamilies.Wan22)]
    [InlineData("Wan 2.2", null, LoraBaseFamilies.Wan22)]
    [InlineData("Wan 2.1", null, LoraBaseFamilies.Wan21)]
    public void NormalizeMapsSpecificBaseModelFamilies(string family, string? hint, string expected)
    {
        Assert.Equal(expected, LoraBaseFamilies.Normalize(family, hint));
    }

    [Theory]
    [InlineData(LoraBaseFamilies.Sdxl, LoraBaseFamilies.Sdxl, true)]
    [InlineData(LoraBaseFamilies.Wan22, LoraBaseFamilies.Wan22, true)]
    [InlineData(LoraBaseFamilies.Wan21, LoraBaseFamilies.Wan21, true)]
    [InlineData(LoraBaseFamilies.QwenImage, LoraBaseFamilies.QwenImage, true)]
    [InlineData(LoraBaseFamilies.Wan22, LoraBaseFamilies.Sdxl, false)]
    [InlineData(LoraBaseFamilies.Wan22, LoraBaseFamilies.Wan21, false)]
    [InlineData(LoraBaseFamilies.Sdxl, LoraBaseFamilies.QwenImage, false)]
    [InlineData(LoraBaseFamilies.Sdxl, null, false)]
    [InlineData(null, LoraBaseFamilies.Sdxl, false)]
    public void AreCompatibleBlocksMismatchedPairs(string? baseFamily, string? loraFamily, bool expected)
    {
        Assert.Equal(expected, LoraValidation.AreCompatible(baseFamily, loraFamily));
    }

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(1.0, true)]
    [InlineData(2.0, true)]
    [InlineData(-0.1, false)]
    [InlineData(2.1, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.NegativeInfinity, false)]
    public void IsValidStrengthEnforcesDocumentedBounds(double strength, bool expected)
    {
        Assert.Equal(expected, LoraValidation.IsValidStrength(strength));
    }

    [Fact]
    public void LightningPresetsHaveDocumentedValuesAndOfficialSources()
    {
        Assert.True(LightningPresets.TryGet(LoraBaseFamilies.Sdxl, out var sdxl));
        Assert.Equal(4, sdxl!.Steps);
        Assert.Equal(1.0, sdxl.CfgScale);
        Assert.Equal("euler", sdxl.Sampler);
        Assert.Equal("sgm_uniform", sdxl.Scheduler);
        Assert.True(sdxl.CommercialOk);
        Assert.StartsWith("https://huggingface.co/ByteDance/SDXL-Lightning", sdxl.SourceUrl, StringComparison.Ordinal);

        Assert.True(LightningPresets.TryGet(LoraBaseFamilies.Wan22, out var wan22));
        Assert.Equal(4, wan22!.Steps);
        Assert.Equal(1.0, wan22.CfgScale);
        Assert.True(wan22.CommercialOk);
        Assert.StartsWith("https://huggingface.co/lightx2v/Wan2.2-Lightning", wan22.SourceUrl, StringComparison.Ordinal);

        Assert.True(LightningPresets.TryGet(LoraBaseFamilies.Wan21, out var wan21));
        Assert.Equal(4, wan21!.Steps);
        Assert.Equal(1.0, wan21.CfgScale);
        Assert.True(wan21.CommercialOk);

        // Personal build includes Qwen-Image-Lightning; Store build excludes it (non-commercial licence)
        Assert.True(LightningPresets.TryGet(LoraBaseFamilies.QwenImage, out var qwenPersonal, isStoreBuild: false));
        Assert.False(qwenPersonal!.CommercialOk);
        Assert.False(LightningPresets.TryGet(LoraBaseFamilies.QwenImage, out _, isStoreBuild: true));

        // Unsupported families leave the preset off
        Assert.False(LightningPresets.TryGet(LoraBaseFamilies.Sd15, out _));
        Assert.False(LightningPresets.TryGet(LoraBaseFamilies.Sd2, out _));
        Assert.False(LightningPresets.TryGet(LoraBaseFamilies.Sd3, out _));
        Assert.False(LightningPresets.TryGet(LoraBaseFamilies.Flux, out _));
    }

    [Fact]
    public void StoreBuildFilterExcludesNonCommercialAndUnclearLicences()
    {
        var commercial = new CatalogueEntry
        {
            Id = "sdxl-lightning-4step-lora",
            Kind = ModelKinds.Lora,
            BaseModelFamily = LoraBaseFamilies.Sdxl,
            Licence = new CatalogueLicence { Spdx = "OpenRAIL++-M", CommercialOk = true },
        };
        var nonCommercial = new CatalogueEntry
        {
            Id = "qwen-image-lightning-4step-lora",
            Kind = ModelKinds.Lora,
            BaseModelFamily = LoraBaseFamilies.QwenImage,
            Licence = new CatalogueLicence { Spdx = "Qwen-Research", CommercialOk = false },
        };
        var unclear = new CatalogueEntry
        {
            Id = "unclear-lora",
            Kind = ModelKinds.Lora,
            BaseModelFamily = LoraBaseFamilies.Sdxl,
            Licence = new CatalogueLicence { Spdx = "", CommercialOk = true },
        };

        var store = CatalogueLicenceFilter.FilterForBuild([commercial, nonCommercial, unclear], isStoreBuild: true);
        Assert.Single(store);
        Assert.Equal("sdxl-lightning-4step-lora", store[0].Id);

        var personal = CatalogueLicenceFilter.FilterForBuild([commercial, nonCommercial, unclear], isStoreBuild: false);
        Assert.Equal(3, personal.Count);
    }

    [Fact]
    public void LoraFolderScannerReadsInPlaceWithoutMutatingFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "pah-lora-scan-" + Guid.NewGuid().ToString("N"));
        var sdxlDir = Path.Combine(root, "sdxl");
        var wanDir = Path.Combine(root, "wan2.2");
        Directory.CreateDirectory(sdxlDir);
        Directory.CreateDirectory(wanDir);
        try
        {
            var sdxlFile = Path.Combine(sdxlDir, "sdxl_lightning_4step_lora.safetensors");
            var wanFile = Path.Combine(wanDir, "Wan2.2-Lightning_I2V-A14B-4steps-lora_HIGH_fp16.safetensors");
            var ignoredTxt = Path.Combine(root, "readme.txt");
            File.WriteAllBytes(sdxlFile, [1, 2, 3, 4]);
            File.WriteAllBytes(wanFile, [5, 6, 7, 8, 9]);
            File.WriteAllText(ignoredTxt, "ignore");

            var found = LoraFolderScanner.Scan([root]);
            Assert.Equal(2, found.Count);
            Assert.Contains(found, f => f.FullPath == sdxlFile && f.BaseModelFamily == LoraBaseFamilies.Sdxl);
            Assert.Contains(found, f => f.FullPath == wanFile && f.BaseModelFamily == LoraBaseFamilies.Wan22);

            var lightning = LoraFolderScanner.FindLightningLora([root], LightningPresets.Sdxl);
            Assert.NotNull(lightning);
            Assert.Equal(sdxlFile, lightning!.FullPath);

            // Original files untouched
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(sdxlFile));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ProposedLoraCatalogueMarksUnpinnedHashesAsPlaceholderAndFiltersForStore()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? proposedPath = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "catalogue-gen-lora.proposed.json");
            if (File.Exists(candidate))
            {
                proposedPath = candidate;
                break;
            }

            dir = dir.Parent;
        }

        Assert.NotNull(proposedPath);
        var (catalogue, error) = CatalogueValidator.Parse(File.ReadAllBytes(proposedPath!), new Version(1, 0, 0));
        Assert.Empty(error);
        Assert.NotNull(catalogue);
        Assert.Equal(4, catalogue!.Models.Count);

        foreach (var entry in catalogue.Models)
        {
            Assert.Equal(ModelKinds.Lora, entry.Kind);
            Assert.False(string.IsNullOrWhiteSpace(entry.BaseModelFamily));
            Assert.All(entry.Files, f =>
            {
                Assert.True(f.Placeholder);
                Assert.False(f.HasVerifiedHash);
            });
        }

        var storeEntries = CatalogueLicenceFilter.FilterForBuild(catalogue.Models, isStoreBuild: true);
        Assert.DoesNotContain(storeEntries, e => e.Id == "qwen-image-lightning-4step-lora");
        Assert.Contains(storeEntries, e => e.Id == "sdxl-lightning-4step-lora");
        Assert.Contains(storeEntries, e => e.Id == "wan2.2-lightning-4step-lora");
        Assert.Contains(storeEntries, e => e.Id == "wan2.1-lightning-4step-lora");
    }
}
