using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using PortalAIHost.Service;

namespace Portal.AiHost.Server.Tests;

/// <summary>On a PC without the image and video engine (Arm), its models are listed as not available, not offered for download.</summary>
public sealed class ImageVideoEngineListingTests
{
    private static CatalogueEntry Model(string id, string kind, string engine) => new()
    {
        Id = id, DisplayName = id, Kind = kind, Engine = engine, Quality = 3,
        Licence = new CatalogueLicence { Spdx = "apache-2.0", Url = "https://example.invalid/licence" },
    };

    private static async Task<IReadOnlyDictionary<string, bool>> ComingSoonAsync(Func<bool>? enginePresent)
    {
        var catalogue = new[]
        {
            Model("pic", ModelKinds.Image, EngineKinds.StableDiffusionCpp),
            Model("clip", ModelKinds.Video, EngineKinds.StableDiffusionCpp),
            Model("chat", ModelKinds.Chat, EngineKinds.LlamaServer),
        };
        var center = new ModelCenter(null, catalogue, null, null, () => new HostSettings(), _ => null, _ => Task.CompletedTask)
        {
            ImageVideoEnginePresent = enginePresent,
        };
        var listing = await center.ListAsync(CancellationToken.None);
        return listing.Models.ToDictionary(m => m.Id, m => m.ComingSoon);
    }

    [Fact]
    public async Task Without_the_engine_image_and_video_models_are_not_offered()
    {
        var soon = await ComingSoonAsync(() => false);

        Assert.True(soon["pic"]);
        Assert.True(soon["clip"]);
        Assert.False(soon["chat"]);
    }

    [Fact]
    public async Task With_the_engine_they_download_like_any_other_model()
    {
        var soon = await ComingSoonAsync(() => true);

        Assert.False(soon["pic"]);
        Assert.False(soon["clip"]);
    }
}
