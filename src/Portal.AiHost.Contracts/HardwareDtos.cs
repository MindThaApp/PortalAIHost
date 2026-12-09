namespace Portal.AiHost.Contracts;

/// <summary>The <c>hardware</c> block of /host/capabilities (docs/hardware-backends-and-upscaling.md 5.3).</summary>
public sealed class HardwareCapabilities
{
    public List<HardwareGpu> Gpus { get; set; } = new();

    /// <summary>Flavour in use per engine: <c>chat</c>, <c>generation</c>, <c>upscale</c> (for example <c>vulkan</c>).</summary>
    public Dictionary<string, string> Backends { get; set; } = new();

    /// <summary>Engine flavours installed on this PC.</summary>
    public List<string> AvailableFlavours { get; set; } = new();

    /// <summary>Flavours this PC could use that are not installed yet.</summary>
    public List<string> DownloadableFlavours { get; set; } = new();
}

public sealed class HardwareGpu
{
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public long VramBytes { get; set; }
    public long DedicatedVramBytes { get; set; }
    public long DedicatedVramFreeBytes { get; set; }
    public long SharedVramBytes { get; set; }
    public long SharedVramFreeBytes { get; set; }
    public bool IsUnifiedMemory { get; set; }

    /// <summary>Driver version. Left out for paired devices.</summary>
    public string? Driver { get; set; }
}

/// <summary>Status of one downloadable engine flavour shown in Settings > Hardware.</summary>
public sealed class EngineFlavourStatus
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Engine { get; set; } = "";
    public long SizeBytes { get; set; }
    public long UnpackedBytes { get; set; }
    public string? MinDriver { get; set; }
    public string? Licence { get; set; }
    public string? Notice { get; set; }
    public bool Installed { get; set; }
    public bool Downloading { get; set; }
    public double Progress { get; set; }
    public bool Available { get; set; }
    public string? UnavailableReason { get; set; }
    public bool BlockedByWindows { get; set; }
}

/// <summary>Hardware, downloadable engine flavours, Smart App Control state, and probed media encoders for Settings.</summary>
public sealed class HardwareView
{
    public List<HardwareGpu> Gpus { get; set; } = new();
    public Dictionary<string, string> Backends { get; set; } = new();
    public List<EngineFlavourStatus> Flavours { get; set; } = new();
    public bool NvidiaCudaOffer { get; set; }
    public string? SmartAppControlState { get; set; }
    public string? BlockedByWindowsReason { get; set; }
    public MediaEncoderList Encoders { get; set; } = new();

    /// <summary>Optional llama-server CLI capabilities discovered via --help for capability-gated Settings toggles.</summary>
    public LlamaEngineFeatureCapabilities? LlamaFeatures { get; set; }
}

/// <summary>Probed capabilities of the bundled/active llama-server binary (via <c>llama-server --help</c>).</summary>
public sealed class LlamaEngineFeatureCapabilities
{
    public bool Probed { get; set; }
    public bool VisionMmproj { get; set; }
    public bool ToolCallingAndGrammar { get; set; }
    public bool Embeddings { get; set; }
    public bool Rerank { get; set; }
    public bool EmbeddingsAndRerank { get; set; }
    public bool RouterMode { get; set; }
    public bool SpeculativeDecoding { get; set; }
}

/// <summary>Payload for flavour download, cancel, and remove actions.</summary>
public sealed class FlavourCommand
{
    public string FlavourId { get; set; } = "";
}

/// <summary>Default MP4 / video encoding preferences stored in Settings.</summary>
public sealed class MediaEncodePreferences
{
    public string Encoder { get; set; } = EncodeValues.Auto;
    public string Codec { get; set; } = EncodeValues.H264;
    public string Preset { get; set; } = EncodeValues.Balanced;
    public string Mode { get; set; } = EncodeValues.Quality;
    public int Quality { get; set; } = 75;
    public int BitrateKbps { get; set; } = 12000;
}
