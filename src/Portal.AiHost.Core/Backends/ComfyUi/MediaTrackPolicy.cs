namespace Portal.AiHost.Core.Backends.ComfyUi;

/// <summary>App distribution track that governs which media models and transports are permitted.</summary>
public enum DistributionTrack
{
    /// <summary>Commercial Microsoft Store distribution with strict licence and transport rules.</summary>
    Store,

    /// <summary>Direct / personal sideloaded build with permissive local model selection.</summary>
    Personal,
}

/// <summary>Licence classification for a media generation model.</summary>
public enum ModelLicense
{
    Apache2,
    Mit,
    Bsd3,
    OpenRailPlusPlus,
    CcByNc,
    Agpl3,
    NonCommercial,
    Unknown,
}

/// <summary>How the media backend is invoked by Portal AI Host.</summary>
public enum BackendTransport
{
    /// <summary>External user-managed ComfyUI server called over HTTP only.</summary>
    ExternalHttp,

    /// <summary>In-package or bundled runtime/weights shipped inside the app.</summary>
    BundledBinary,
}

/// <summary>Metadata describing a media model's licence and transport characteristics.</summary>
public sealed record MediaModelDescriptor(
    string ModelId,
    string DisplayName,
    ModelLicense License,
    BackendTransport Transport,
    bool RequiresAttributionNotice = false);

/// <summary>Result of evaluating a media model against a distribution track's licence policy.</summary>
public sealed record MediaTrackDecision(
    bool Allowed,
    bool RequiresLicenseNotice,
    string? NoticeText,
    string? BlockReason);

/// <summary>
/// Pure policy evaluator enforcing Store vs Personal licence and transport rules
/// for lip-sync and talking-head models.
/// </summary>
public static class MediaTrackPolicy
{
    public const string OpenRailPlusPlusNotice =
        "This model is governed by the OpenRAIL++ licence. Display the upstream licence and use-based restrictions notice to users.";

    public static MediaModelDescriptor GetDescriptor(LipSyncWorkflowKind kind) => kind switch
    {
        LipSyncWorkflowKind.MuseTalk => new MediaModelDescriptor(
            ModelId: "musetalk",
            DisplayName: "MuseTalk",
            License: ModelLicense.Mit,
            Transport: BackendTransport.ExternalHttp,
            RequiresAttributionNotice: false),

        LipSyncWorkflowKind.LatentSync => new MediaModelDescriptor(
            ModelId: "latentsync",
            DisplayName: "LatentSync",
            License: ModelLicense.OpenRailPlusPlus,
            Transport: BackendTransport.ExternalHttp,
            RequiresAttributionNotice: true),

        LipSyncWorkflowKind.WanS2V => new MediaModelDescriptor(
            ModelId: "wan-s2v",
            DisplayName: "Wan S2V",
            License: ModelLicense.Apache2,
            Transport: BackendTransport.ExternalHttp,
            RequiresAttributionNotice: false),

        LipSyncWorkflowKind.InfiniteTalk => new MediaModelDescriptor(
            ModelId: "infinitetalk",
            DisplayName: "InfiniteTalk",
            License: ModelLicense.Apache2,
            Transport: BackendTransport.ExternalHttp,
            RequiresAttributionNotice: false),

        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown lip-sync workflow kind."),
    };

    public static MediaTrackDecision Evaluate(DistributionTrack track, LipSyncWorkflowKind kind)
        => Evaluate(track, GetDescriptor(kind));

    public static MediaTrackDecision Evaluate(DistributionTrack track, MediaModelDescriptor model)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (track == DistributionTrack.Personal)
        {
            var personalNotice = BuildNotice(model);
            return new MediaTrackDecision(
                Allowed: true,
                RequiresLicenseNotice: personalNotice is not null,
                NoticeText: personalNotice,
                BlockReason: null);
        }

        // Store track: require external HTTP-only ComfyUI transport.
        if (model.Transport != BackendTransport.ExternalHttp)
        {
            return new MediaTrackDecision(
                Allowed: false,
                RequiresLicenseNotice: false,
                NoticeText: null,
                BlockReason: $"'{model.DisplayName}' uses {model.Transport}; Store track allows external HTTP-only ComfyUI backends.");
        }

        // Store track: block non-commercial, copyleft AGPL, and unknown licences.
        switch (model.License)
        {
            case ModelLicense.CcByNc:
                return Blocked($"'{model.DisplayName}' uses CC-BY-NC weights, which are blocked in the Store track.");

            case ModelLicense.Agpl3:
                return Blocked($"'{model.DisplayName}' uses AGPL-3.0, which is blocked in the Store track.");

            case ModelLicense.NonCommercial:
                return Blocked($"'{model.DisplayName}' uses non-commercial weights, which are blocked in the Store track.");

            case ModelLicense.Unknown:
                return Blocked($"'{model.DisplayName}' has an unknown licence and is blocked in the Store track.");

            case ModelLicense.OpenRailPlusPlus:
                return new MediaTrackDecision(
                    Allowed: true,
                    RequiresLicenseNotice: true,
                    NoticeText: OpenRailPlusPlusNotice,
                    BlockReason: null);

            case ModelLicense.Apache2:
            case ModelLicense.Mit:
            case ModelLicense.Bsd3:
                var notice = BuildNotice(model);
                return new MediaTrackDecision(
                    Allowed: true,
                    RequiresLicenseNotice: notice is not null,
                    NoticeText: notice,
                    BlockReason: null);

            default:
                return Blocked($"'{model.DisplayName}' has an unsupported licence '{model.License}' for the Store track.");
        }
    }

    private static string? BuildNotice(MediaModelDescriptor model)
    {
        if (model.License == ModelLicense.OpenRailPlusPlus)
        {
            return OpenRailPlusPlusNotice;
        }

        if (model.RequiresAttributionNotice)
        {
            return $"Display upstream attribution notice for '{model.DisplayName}' ({model.License}).";
        }

        return null;
    }

    private static MediaTrackDecision Blocked(string reason) => new(
        Allowed: false,
        RequiresLicenseNotice: false,
        NoticeText: null,
        BlockReason: reason);
}
