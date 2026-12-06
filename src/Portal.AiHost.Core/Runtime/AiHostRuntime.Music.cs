using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Runtime;

/// <summary>Music creation and stems in capabilities (docs/design/music-stems.md section 2, "Capabilities").</summary>
public sealed partial class AiHostRuntime
{
    /// <summary>generation.music and generation.stems (set by the music service; null: not wired, both left out).</summary>
    public Func<MusicAvailability>? MusicInfo { get; set; }

    /// <summary>
    /// Adds the music and stems objects to the generation section for apps on this PC. Paired devices never see them (the
    /// routes are same-PC only). Without a generation section (no image engine wired) one is made for them.
    /// </summary>
    private GenerationAvailability? WithMusic(GenerationAvailability? generation, string? deviceId)
    {
        if (deviceId is not null || MusicInfoSafe() is not { } music)
        {
            return generation;
        }

        generation ??= new GenerationAvailability();
        generation.Music = music.Music;
        generation.Stems = music.Stems;
        if (generation.Detail is { } detail)
        {
            detail.Music = music.Music.Detail;
            detail.Stems = music.Stems.Detail;
        }

        return generation;
    }

    /// <summary>
    /// The generation section with the music and stems objects, for the window of this PC (the control pipe). Apps and
    /// devices keep the section they get from /host/status.
    /// </summary>
    public GenerationAvailability? WithMusicForWindow(GenerationAvailability? generation) => WithMusic(generation, null);

    /// <summary>The music section, or null when it is not wired or failed: capabilities never fail because of music.</summary>
    private MusicAvailability? MusicInfoSafe()
    {
        try
        {
            return MusicInfo?.Invoke();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The endpoint names music adds to capabilities while each kind is available.</summary>
    private static IEnumerable<string> MusicEndpoints(GenerationAvailability? generation) =>
    [
        .. generation?.Music is { Available: true } ? [EndpointNames.MusicJobs] : Array.Empty<string>(),
        .. generation?.Stems is { Available: true } ? [EndpointNames.StemsJobs] : Array.Empty<string>(),
    ];
}
