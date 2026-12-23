using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Planning;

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

    public static TheoryData<int, int> CardAndRamPairs => new()
    {
        { 8, 16 }, { 8, 32 }, { 8, 64 },
        { 12, 16 }, { 12, 32 }, { 12, 64 },
        { 16, 16 }, { 16, 32 }, { 16, 64 },
        { 32, 16 }, { 32, 32 }, { 32, 64 },
    };

    private static (HardwareProfile Hw, MemorySnapshot Mem) MachineFor(int cardGb, int ramGb)
    {
        const long GiB = 1L << 30;
        var gpu = new GpuProfile($"AMD {cardGb} GB", "amd", "0x1", "31.0", cardGb * GiB, cardGb * GiB,
            SharedMemoryBytes: 16 * GiB, IsIntegrated: false);
        var hw = new HardwareProfile("windows", "x64", 12, ramGb * GiB, [gpu],
            [new DriveProfile("C:\\", "NTFS", 2000 * GiB)], $"gpu-{cardGb}-ram-{ramGb}");
        var mem = new MemorySnapshot(ramGb * GiB, (long)(ramGb * 0.75) * GiB, [cardGb * GiB]);
        return (hw, mem);
    }

    [Theory]
    [MemberData(nameof(CardAndRamPairs))]
    public void Image_and_video_catalogue_fit_uses_GenerationPlanner_for_every_card_and_ram_pair(int cardGb, int ramGb)
    {
        const long GiB = 1L << 30;
        var catalogue = LoadGenCatalogue();
        var (hw, mem) = MachineFor(cardGb, ramGb);
        var settings = new PlannerSettings();
        var budget = MemoryBudget.From(hw, Recommender.Typical(hw, mem, settings), settings);

        foreach (var kind in new[] { ModelKinds.Image, ModelKinds.Video })
        {
            var rec = Recommender.Recommend(catalogue.Models, kind, hw, mem, new RecommendContext(new HashSet<string>(), 4000 * GiB));
            foreach (var entry in catalogue.Models.Where(m => m.Kind == kind))
            {
                var fit = ModelFitCheck.Evaluate(new FitModel(entry.Kind, entry.TotalBytes, entry, entry.MinVramGb), hw, mem, settings);
                var family = GenerationFamilies.Normalize(entry.Family, entry.Id + " " + entry.DisplayName)
                    ?? (kind == ModelKinds.Video ? GenerationFamilies.Wan : GenerationFamilies.Sd15);
                var g = entry.Generation;
                var width = g?.DefaultWidth ?? (kind == ModelKinds.Video ? 832 : family == GenerationFamilies.Sd15 ? 512 : 1024);
                var height = g?.DefaultHeight ?? (kind == ModelKinds.Video ? 480 : family == GenerationFamilies.Sd15 ? 512 : 1024);
                var frames = kind == ModelKinds.Video ? g?.DefaultFrames ?? 33 : 1;
                var components = entry.Files.Select(f =>
                    new GenerationComponent(GenerationFileRoles.FromCatalogue(f.Role, f.Name, entry.Files.Count), f.Name, f.Size)).ToList();
                var compute = g?.ComputeBytes ?? (entry.Memory.ComputeOverheadBytes > 0 ? entry.Memory.ComputeOverheadBytes : null);
                var needs = GenerationPlanner.Estimate(components, family, kind == ModelKinds.Video, width, height, frames, compute, (long)width * height);
                var minVram = entry.MinVramGb is { } gb && gb > 0 ? (long)(gb * GiB) : 0;
                var plan = GenerationPlanner.Plan(needs, budget, settings.Backend, gpuBuild: true, (long)width * height, minVram);

                Assert.Equal(plan.Fits, fit.Level != FitLevels.No);
                var candidate = Assert.Single(rec.Candidates, c => c.Entry.Id == entry.Id);
                Assert.Equal(plan.Fits, candidate.Plan.Fits);
            }
        }

        // FLUX.1 schnell specific verdict per card/RAM pair:
        // - 32 GB card: fits on GPU with 16, 32, or 64 GB RAM (Yes)
        // - 12 or 16 GB card: T5-XXL runs on CPU (~10.6 GB RAM), so 16 GB RAM (8.6 GB budget) is refused (No/RamShort), 32/64 GB fits (Tight)
        // - 8 GB card: weights + T5 + 1024 px CPU VAE decode (~7.4 GB) run in RAM (~25.2 GB total), so 16 & 32 GB RAM are refused (No/RamShort), 64 GB fits (Tight)
        var schnell = catalogue.Models.Single(m => m.Id == "flux1-schnell-q4");
        var schnellFit = ModelFitCheck.Evaluate(new FitModel(schnell.Kind, schnell.TotalBytes, schnell, schnell.MinVramGb), hw, mem, settings);
        var expectedSchnellFits = (cardGb, ramGb) switch
        {
            (32, _) => true,
            (12 or 16, 32 or 64) => true,
            (8, 64) => true,
            _ => false,
        };
        Assert.Equal(expectedSchnellFits, schnellFit.Level != FitLevels.No);
        if (!expectedSchnellFits)
        {
            Assert.Equal(FitReasons.RamShort, schnellFit.Reason);
        }
    }

    [Fact]
    public void Flux1_schnell_advice_and_notes_do_not_understate_system_ram_and_sdxl_lightning_declares_sgm_uniform()
    {
        var catalogue = LoadGenCatalogue();
        var schnell = catalogue.Models.Single(m => m.Id == "flux1-schnell-q4");
        Assert.NotNull(schnell.Advice);
        Assert.DoesNotContain("16 GB of system RAM recommended", schnell.Notes ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("16-32 GB", schnell.Advice!.Hardware ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Contains(schnell.Advice.Caveats, c => c.Contains("7.4 GB", StringComparison.OrdinalIgnoreCase));

        using var doc = JsonDocument.Parse(TestData.GenCatalogueBytes());
        var sdxlJson = doc.RootElement.GetProperty("models").EnumerateArray()
            .Single(m => m.GetProperty("id").GetString() == "sdxl-lightning-4step");
        var gen = sdxlJson.GetProperty("generation");
        Assert.Equal("euler", gen.GetProperty("sampler").GetString());
        Assert.Equal("sgm_uniform", gen.GetProperty("scheduler").GetString());
    }
}
