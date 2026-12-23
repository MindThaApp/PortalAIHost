using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;

namespace Portal.AiHost.Core.Tests.Models;

public class CatalogueCategoryTests
{
    private static ModelCatalogue Shipped() => CatalogueValidator.Parse(TestData.SeedCatalogueBytes()).Catalogue!;

    private static ModelCatalogue Gen() => CatalogueValidator.Parse(TestData.GenCatalogueBytes()).Catalogue!;

    /// <summary>Main list plus the generation list, as a new host sees it.</summary>
    private static ModelCatalogue All() => new() { CatalogueVersion = 1, Models = [.. Shipped().Models, .. Gen().Models] };

    private static ModelCatalogue ParseWith(Func<string, string> edit)
    {
        var json = edit(Encoding.UTF8.GetString(TestData.SeedCatalogueBytes()));
        var (catalogue, errors) = CatalogueValidator.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Empty(errors);
        return catalogue!;
    }

    [Fact]
    public void Every_shipped_entry_names_a_known_category()
    {
        Assert.All(All().Models, m =>
        {
            Assert.False(string.IsNullOrEmpty(m.Category), m.Id);
            Assert.Contains(m.Category!, ModelCategories.Ordered);
        });
    }

    [Fact]
    public void Category_is_read_from_the_entry()
    {
        var c = All();
        Assert.Equal(ModelCategories.Search, c.Models.Single(m => m.Id == "nomic-embed-text-v1.5-q8").EffectiveCategory);
        Assert.Equal(ModelCategories.Reasoning, c.Models.Single(m => m.Id == "gpt-oss-20b").EffectiveCategory);
        Assert.Equal(ModelCategories.Video, c.Models.Single(m => m.Id == "wan2.1-t2v-1.3b").EffectiveCategory);
    }

    [Fact]
    public void An_entry_without_a_category_falls_back_to_its_kind()
    {
        var c = ParseWith(s => s.Replace("\"category\": \"search\",", "", StringComparison.Ordinal)
                                .Replace("\"category\": \"chat\",", "", StringComparison.Ordinal)
                                );
        Assert.Null(c.Models.First(m => m.Kind == "chat" && m.Category is null).Category);
        Assert.Equal(ModelCategories.Chat, c.Models.First(m => m.Id == "qwen3-8b-q4km").EffectiveCategory);
        Assert.Equal(ModelCategories.Search, c.Models.First(m => m.Kind == "embedding").EffectiveCategory);
    }

    [Fact]
    public void An_unknown_category_falls_back_to_the_kind_and_does_not_reject_the_list()
    {
        var c = ParseWith(s => s.Replace("\"category\": \"search\",", "\"category\": \"time-travel\",", StringComparison.Ordinal));
        Assert.Equal(ModelCategories.Search, c.Models.First(m => m.Kind == "embedding").EffectiveCategory);
    }

    [Fact]
    public void Kinds_map_to_categories()
    {
        Assert.Equal(ModelCategories.Chat, ModelCategories.FromKind("chat"));
        Assert.Equal(ModelCategories.Search, ModelCategories.FromKind("embedding"));
        Assert.Equal(ModelCategories.Speech, ModelCategories.FromKind("transcription"));
        Assert.Equal(ModelCategories.Video, ModelCategories.FromKind("video"));
        Assert.Equal(ModelCategories.Other, ModelCategories.FromKind("something-new"));
        Assert.Equal(ModelCategories.Coding, ModelCategories.Resolve("CODING", "chat"));
    }

    [Fact]
    public void Video_and_image_entries_are_available_pinned_and_kept_to_the_generation_engine()
    {
        var media = Gen().Models.Where(m => m.Kind is "video" or "image").ToList();
        Assert.Equal(
            ["flux1-schnell-q4", "flux2-klein-4b-q4", "sd-1.5", "sdxl-lightning-4step", "wan2.1-flf2v-14b-q4", "wan2.1-t2v-1.3b", "wan2.1-vace-1.3b-q8", "wan2.2-ti2v-5b-q4", "wan2.2-ti2v-5b-q8", "z-image-turbo-q4"],
            media.Select(m => m.Id).Order(StringComparer.Ordinal));
        Assert.All(media, m =>
        {
            Assert.True(m.Available, m.Id);
            Assert.True(m.IsDownloadable, m.Id);
            Assert.False(CatalogueValidator.IsSupported(m), m.Id); // the chat engine does not run them
            Assert.NotNull(m.MinVramGb);
            Assert.True(m.RecommendedVramGb >= m.MinVramGb);
            Assert.All(m.Files, f => Assert.True(f.HasVerifiedHash, m.Id + "/" + f.Name));
            Assert.Equal(ModelCategories.FromKind(m.Kind), m.EffectiveCategory);
        });
    }

    [Fact]
    public void The_video_model_has_three_pinned_parts_with_roles_from_two_repos()
    {
        var wan = Gen().Models.Single(m => m.Id == "wan2.1-t2v-1.3b");
        Assert.Equal(["diffusion_model", "vae", "text_encoder"], wan.Files.Select(f => f.Role));
        Assert.Equal(6_747_264_190, wan.TotalBytes);
        Assert.Equal("city96/umt5-xxl-encoder-gguf", wan.Files[2].HfRepo);
        Assert.All(wan.Files, f => Assert.True(f.HasPinnedSource));
        Assert.Equal(4, Gen().Models.Single(m => m.Id == "sd-1.5").MinVramGb);
    }

    [Fact]
    public void The_first_last_frame_entry_pins_its_four_files_and_reports_the_ability()
    {
        var m = Gen().Models.Single(e => e.Id == "wan2.1-flf2v-14b-q4");
        Assert.Equal(["diffusion_model", "vae", "text_encoder", "text_encoder"], m.Files.Select(f => f.Role));
        Assert.Equal(["wan2.1-flf2v-14b-720p-Q4_K_M.gguf", "wan_2.1_vae.safetensors", "clip_vision_h.safetensors", "umt5-xxl-encoder-Q4_K_M.gguf"],
            m.Files.Select(f => f.Name));
        Assert.Equal("city96/Wan2.1-FLF2V-14B-720P-gguf", m.HfRepo);
        Assert.Equal("0fef557a0a13cbe66000526d2161436e693de93a", m.HfCommit);
        Assert.Equal(11_343_816_128L, m.Files[0].Size);
        Assert.Equal("7652d7d8b0795009ff21ed83d806af762aae8a8faa8640dd07b3a67e4dfab445", m.Files[0].Sha256);
        Assert.All(m.Files, f => Assert.True(f.HasPinnedSource && f.HasVerifiedHash, f.Name));
        Assert.Equal(m.Files.Sum(f => f.Size), m.Memory.WeightsBytes);
        Assert.True(m.Generation!.FirstLastFrame);
        Assert.False(m.Generation.ImageToVideo);
        Assert.Equal(0, m.Generation.ReferenceImages);
        Assert.Equal((12, 16), (m.MinVramGb, m.RecommendedVramGb));
        Assert.True(m.Licence.CommercialOk);
        // The picture encoder is told apart by its name, the rest by role.
        Assert.Equal(GenerationFileRoles.ClipVision, GenerationFileRoles.FromCatalogue(m.Files[2].Role, m.Files[2].Name, m.Files.Count));
        Assert.Equal(GenerationFileRoles.T5xxl, GenerationFileRoles.FromCatalogue(m.Files[3].Role, m.Files[3].Name, m.Files.Count));
    }

    [Fact]
    public void The_vace_entry_takes_one_reference_picture_and_is_not_a_start_picture_model()
    {
        var m = Gen().Models.Single(e => e.Id == "wan2.1-vace-1.3b-q8");
        Assert.Equal(["diffusion_model", "vae", "text_encoder"], m.Files.Select(f => f.Role));
        Assert.Equal("samuelchristlie/Wan2.1-VACE-1.3B-GGUF", m.HfRepo);
        Assert.Equal("839f67aa27bb81ce7f0dc6005132d32df64e14df", m.HfCommit);
        Assert.Equal(2_317_975_232L, m.Files[0].Size);
        Assert.Equal("bbde4d08c4eeaaf8eaa68731878788b6ff0117cc22b3c3b489c1860b49c560a1", m.Files[0].Sha256);
        Assert.All(m.Files, f => Assert.True(f.HasPinnedSource && f.HasVerifiedHash, f.Name));
        Assert.Equal(m.Files.Sum(f => f.Size), m.Memory.WeightsBytes);
        Assert.Equal(1, m.Generation!.ReferenceImages);
        Assert.False(m.Generation.ImageToVideo);
        Assert.False(m.Generation.FirstLastFrame);
        Assert.Equal((6, 8), (m.MinVramGb, m.RecommendedVramGb));
        // The VAE and the text encoder are the same pinned files the other Wan 2.1 entries use.
        var t2v = Gen().Models.Single(e => e.Id == "wan2.1-t2v-1.3b");
        Assert.Equal(t2v.Files[1].Sha256, m.Files[1].Sha256);
        Assert.Equal(t2v.Files[2].Sha256, m.Files[2].Sha256);
    }

    [Fact]
    public void The_wan_22_five_b_entries_share_the_text_encoder_and_pin_the_vae_and_a_gguf()
    {
        var compact = Gen().Models.Single(m => m.Id == "wan2.2-ti2v-5b-q4");
        var high = Gen().Models.Single(m => m.Id == "wan2.2-ti2v-5b-q8");
        Assert.Equal(6, compact.MinVramGb);
        Assert.Equal(8, high.MinVramGb);
        Assert.All(new[] { compact, high }, m =>
        {
            Assert.Equal(["diffusion_model", "vae", "text_encoder"], m.Files.Select(f => f.Role));
            Assert.Equal("Apache-2.0", m.Licence.Spdx);
            Assert.True(m.Licence.CommercialOk);
            Assert.True(m.Generation!.ImageToVideo);
            Assert.Equal(24, m.Generation.Fps);
            Assert.Equal(m.Files.Sum(f => f.Size), m.Memory.WeightsBytes);
            Assert.Equal("Wan2.2_VAE.safetensors", m.Files[1].Name);
        });
        Assert.Equal(Gen().Models.Single(m => m.Id == "wan2.1-t2v-1.3b").Files[2].Sha256, compact.Files[2].Sha256);
        Assert.Equal(3_433_116_000L + 1_409_400_960L + 3_655_145_312L, compact.TotalBytes);
    }

    [Fact]
    public void A_file_from_another_repo_needs_a_pinned_commit_and_a_matching_url()
    {
        var json = Encoding.UTF8.GetString(TestData.GenCatalogueBytes())
            .Replace("b535255bee98c2b0a59ea7c0ae2dcd0c6657b3b7\",", "PLACEHOLDER-NOPE\",", StringComparison.Ordinal);
        var (catalogue, errors) = CatalogueValidator.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Null(catalogue);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Available_false_blocks_download_even_with_verified_files()
    {
        var c = ParseWith(s => s.Replace("\"min_host_version\": \"1.0.0\",\n      \"notes\": \"Commit, sizes and SHA-256 pinned from the Hugging Face file listing. Layer and KV numbers from the model config (unverified). Non-thinking.\"",
            "\"min_host_version\": \"1.0.0\", \"available\": false,\n      \"notes\": \"x\"", StringComparison.Ordinal));
        var m = c.Models.Single(e => e.Id == "qwen3-30b-a3b-instruct-2507-q4km");
        Assert.False(m.Available);
        Assert.False(m.IsDownloadable);
        Assert.True(c.Models.Single(e => e.Id == "qwen3-8b-q4km").IsDownloadable);
    }

    [Fact]
    public void Available_defaults_to_true_and_the_field_round_trips()
    {
        var c = All();
        Assert.True(c.Models.Single(m => m.Id == "qwen3-8b-q4km").Available);
        var again = CatalogueValidator.Parse(Encoding.UTF8.GetBytes(CatalogueValidator.Serialize(c))).Catalogue!;
        Assert.Equal(c.Models.Count, again.Models.Count);
        Assert.All(again.Models.Where(m => m.Category is "image" or "video"), m => Assert.True(m.Available, m.Id));
        Assert.Equal("video", again.Models.Single(m => m.Id == "wan2.1-t2v-1.3b").Category);
        Assert.True(again.Models.Single(m => m.Id == "wan2.1-t2v-1.3b").Available);
        Assert.Equal(8, again.Models.Single(m => m.Id == "wan2.1-t2v-1.3b").MinVramGb);
        Assert.Equal("text_encoder", again.Models.Single(m => m.Id == "wan2.1-t2v-1.3b").Files[2].Role);
    }

    [Fact]
    public void The_main_list_has_no_generation_entries_and_keeps_to_what_host_1_0_0_knows()
    {
        var text = Encoding.UTF8.GetString(TestData.SeedCatalogueBytes());
        Assert.All(Shipped().Models, m => Assert.True(m.Kind is "chat" or "embedding" && m.Available));
        Assert.DoesNotContain("safetensors", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"available\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"role\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PLACEHOLDER", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_main_list_passes_the_validator_of_the_shipped_host_1_0_0()
    {
        // Host 1.0.0 is in the Store. If the published list ever fails its rules, that host refuses the whole list.
        var (catalogue, errors) = LegacyHost.CatalogueValidator.Parse(TestData.SeedCatalogueBytes());
        Assert.Empty(errors);
        Assert.NotNull(catalogue);
        Assert.Equal(Shipped().Models.Count, catalogue.Models.Count);
    }

    [Fact]
    public void The_generation_list_is_for_new_hosts_only_and_the_old_validator_would_reject_it()
    {
        var (catalogue, _) = LegacyHost.CatalogueValidator.Parse(TestData.GenCatalogueBytes());
        Assert.Null(catalogue);
    }
}
