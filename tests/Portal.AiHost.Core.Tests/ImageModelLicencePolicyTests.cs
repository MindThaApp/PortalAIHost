using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Xunit;

namespace Portal.AiHost.Core.Tests;

/// <summary>
/// Offline policy tests for image model Store licence allow-list, companion-file licences,
/// Chroma uncensored gating, UK territory exclusion, upscaler/face-restore Store gates,
/// hardware fit, shared encoder deduplication, and generation family normalization.
/// </summary>
public sealed class ImageModelLicencePolicyTests
{
    private static CatalogueEntry MakeEntry(
        string id,
        string family,
        string spdx,
        bool commercialOk = true,
        bool uncensored = false,
        bool ukExcluded = false,
        double? minVramGb = null,
        List<CatalogueFile>? files = null) => new()
    {
        Id = id,
        DisplayName = id,
        Family = family,
        HfRepo = "example/" + id,
        HfCommit = "0123456789abcdef0123456789abcdef01234567",
        Licence = new CatalogueLicence { Spdx = spdx, CommercialOk = commercialOk },
        Uncensored = uncensored,
        UkExcluded = ukExcluded,
        MinVramGb = minVramGb,
        Files = files ?? [],
    };

    [Theory]
    [InlineData("Apache-2.0")]
    [InlineData("MIT")]
    [InlineData("BSD-3-Clause")]
    [InlineData("CreativeML-OpenRAIL++-M")]
    public void StoreBuildAllowsExplicitAllowListedLicences(string spdx)
    {
        var entry = MakeEntry("flux2-klein-4b", GenerationFamilies.Flux2, spdx, commercialOk: true);
        var decision = ImageModelLicencePolicy.Evaluate(entry, isStoreBuild: true);

        Assert.True(decision.Allowed);
        Assert.Equal(ImageModelBlockReason.None, decision.ReasonCode);
        Assert.Null(decision.Reason);
    }

    [Theory]
    [InlineData("FLUX Non-Commercial")]
    [InlineData("FLUX.1-dev Non-Commercial")]
    [InlineData("Stability AI Community License")]
    [InlineData("CC BY-NC-SA 4.0")]
    [InlineData("CC BY-NC-ND 4.0")]
    [InlineData("CC BY-NC 4.0")]
    [InlineData("CreativeML-OpenRAIL-M")]
    [InlineData("S-Lab License 1.0")]
    [InlineData("Tencent Hunyuan Community License")]
    [InlineData("Proprietary")]
    [InlineData("")]
    [InlineData("Unknown-SPDX-1.0")]
    public void StoreBuildRejectsAllNonAllowListedLicences(string spdx)
    {
        var entry = MakeEntry("test-model", GenerationFamilies.Flux, spdx, commercialOk: true);
        var decision = ImageModelLicencePolicy.Evaluate(entry, isStoreBuild: true);

        Assert.False(decision.Allowed);
        Assert.NotEqual(ImageModelBlockReason.None, decision.ReasonCode);
        Assert.False(string.IsNullOrWhiteSpace(decision.Reason));
    }

    [Fact]
    public void StoreBuildRejectsModelWhenCompanionEncoderHasNonAllowListedLicence()
    {
        var entry = MakeEntry(
            "hidream-i1-dev",
            GenerationFamilies.HiDream,
            "MIT",
            commercialOk: true,
            files:
            [
                new CatalogueFile { Name = "hidream.safetensors", Role = FileRoles.DiffusionModel },
                new CatalogueFile { Name = "llama-3.1-8b.gguf", Role = FileRoles.TextEncoder, LicenceSpdx = "Llama 3.1 Community License" },
            ]);

        var decision = ImageModelLicencePolicy.Evaluate(entry, isStoreBuild: true);

        Assert.False(decision.Allowed);
        Assert.Equal(ImageModelBlockReason.CompanionLicenceNotStoreAllowed, decision.ReasonCode);
        Assert.Contains("llama-3.1-8b.gguf", decision.Reason);
    }

    [Fact]
    public void ChromaIsAlwaysRejectedInStoreBuildEvenWithApacheLicenceAndAdultFlag()
    {
        var chroma = MakeEntry("chroma-v1", GenerationFamilies.Chroma, "Apache-2.0", commercialOk: true, uncensored: true);

        var storeOff = ImageModelLicencePolicy.Evaluate(chroma, isStoreBuild: true, adultModelsEnabled: false);
        var storeOn = ImageModelLicencePolicy.Evaluate(chroma, isStoreBuild: true, adultModelsEnabled: true);

        Assert.False(storeOff.Allowed);
        Assert.Equal(ImageModelBlockReason.UncensoredInStore, storeOff.ReasonCode);
        Assert.False(storeOn.Allowed);
        Assert.Equal(ImageModelBlockReason.UncensoredInStore, storeOn.ReasonCode);
    }

    [Fact]
    public void ChromaIsHiddenByDefaultInPersonalBuildAndAllowedOnlyWhenAdultToggleEnabled()
    {
        var chroma = MakeEntry("chroma-v1", GenerationFamilies.Chroma, "Apache-2.0", commercialOk: true, uncensored: true);

        var defaultPersonal = ImageModelLicencePolicy.Evaluate(chroma, isStoreBuild: false, adultModelsEnabled: false);
        var enabledPersonal = ImageModelLicencePolicy.Evaluate(chroma, isStoreBuild: false, adultModelsEnabled: true);

        Assert.False(defaultPersonal.Allowed);
        Assert.Equal(ImageModelBlockReason.AdultModelsDisabled, defaultPersonal.ReasonCode);
        Assert.True(enabledPersonal.Allowed);
        Assert.Equal(ImageModelBlockReason.None, enabledPersonal.ReasonCode);
    }

    [Theory]
    [InlineData("hunyuan-image-2.1", "Tencent Hunyuan Community License")]
    [InlineData("hunyuan-image-3.0", "Tencent Hunyuan Community License")]
    public void UkExcludedHunyuanImageIsRejectedInBothStoreAndPersonalBuilds(string id, string spdx)
    {
        var entry = MakeEntry(id, "hunyuan-image", spdx, commercialOk: false, ukExcluded: true);

        var store = ImageModelLicencePolicy.Evaluate(entry, isStoreBuild: true, adultModelsEnabled: true);
        var personal = ImageModelLicencePolicy.Evaluate(entry, isStoreBuild: false, adultModelsEnabled: true);

        Assert.False(store.Allowed);
        Assert.Equal(ImageModelBlockReason.UkExcluded, store.ReasonCode);
        Assert.False(personal.Allowed);
        Assert.Equal(ImageModelBlockReason.UkExcluded, personal.ReasonCode);
    }

    [Fact]
    public void UpscalerAndFaceRestoreStoreGateAllowsPermissiveAndBlocksNonCommercial()
    {
        var entries = new[]
        {
            MakeEntry("codeformer", "face-restore", "S-Lab License 1.0", commercialOk: false),
            MakeEntry("4x-ultrasharp", "upscale", "CC BY-NC-SA 4.0", commercialOk: false),
            MakeEntry("4x-nmkd-siax", "upscale", "CC BY-NC-SA 4.0", commercialOk: false),
            MakeEntry("gfpgan", "face-restore", "Apache-2.0", commercialOk: true),
            MakeEntry("restoreformer-pp", "face-restore", "Apache-2.0", commercialOk: true),
            MakeEntry("realesrgan", "upscale", "BSD-3-Clause", commercialOk: true),
            MakeEntry("span", "upscale", "Apache-2.0", commercialOk: true),
        };

        var allowed = ImageModelLicencePolicy.Filter(entries, isStoreBuild: true);
        var allowedIds = allowed.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(4, allowed.Count);
        Assert.Contains("gfpgan", allowedIds);
        Assert.Contains("restoreformer-pp", allowedIds);
        Assert.Contains("realesrgan", allowedIds);
        Assert.Contains("span", allowedIds);
        Assert.DoesNotContain("codeformer", allowedIds);
        Assert.DoesNotContain("4x-ultrasharp", allowedIds);
        Assert.DoesNotContain("4x-nmkd-siax", allowedIds);
    }

    [Fact]
    public void EightGbVramProfileFitsKlein4BAndZImageTurboAndDeduplicatesSharedQwen3Encoder()
    {
        var sharedEncoderHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var qwen3EncoderA = new CatalogueFile
        {
            Name = "Qwen3-4B-Q4_K_M.gguf",
            Role = GenerationFileRoles.Llm,
            HfRepo = "Qwen/Qwen3-4B-GGUF",
            HfCommit = "1111111111111111111111111111111111111111",
            Sha256 = sharedEncoderHash,
            Size = 2_500_000_000,
        };
        var qwen3EncoderB = new CatalogueFile
        {
            Name = "Qwen3-4B-Q4_K_M.gguf",
            Role = GenerationFileRoles.Llm,
            HfRepo = "Qwen/Qwen3-4B-GGUF",
            HfCommit = "1111111111111111111111111111111111111111",
            Sha256 = sharedEncoderHash,
            Size = 2_500_000_000,
        };

        var flux2Klein = MakeEntry(
            "flux2-klein-4b-q4",
            GenerationFamilies.Flux2,
            "Apache-2.0",
            minVramGb: 6.0,
            files:
            [
                new CatalogueFile { Name = "flux2-klein-4b-q4.gguf", Role = FileRoles.DiffusionModel },
                qwen3EncoderA,
            ]);
        var zImageTurbo = MakeEntry(
            "z-image-turbo-q4",
            GenerationFamilies.ZImage,
            "Apache-2.0",
            minVramGb: 6.5,
            files:
            [
                new CatalogueFile { Name = "z-image-turbo-q4.gguf", Role = FileRoles.DiffusionModel },
                qwen3EncoderB,
            ]);

        Assert.True(ImageModelLicencePolicy.FitsVramProfile(flux2Klein, availableVramGb: 8.0));
        Assert.True(ImageModelLicencePolicy.FitsVramProfile(zImageTurbo, availableVramGb: 8.0));

        var uniqueFiles = ImageModelLicencePolicy.DeduplicateSharedFiles([flux2Klein, zImageTurbo]);
        Assert.Equal(3, uniqueFiles.Count);
        Assert.Single(uniqueFiles, f => f.Name == "Qwen3-4B-Q4_K_M.gguf");
    }

    [Theory]
    [InlineData("flux2", GenerationFamilies.Flux2)]
    [InlineData("FLUX.2-klein", GenerationFamilies.Flux2)]
    [InlineData("qwen-image-2512", GenerationFamilies.QwenImage)]
    [InlineData("chroma", GenerationFamilies.Chroma)]
    [InlineData("hidream-i1", GenerationFamilies.HiDream)]
    public void GenerationFamiliesNormalizeHandlesNewImageModelFamilies(string input, string expected)
    {
        Assert.Equal(expected, GenerationFamilies.Normalize(input));
    }
}
