using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Backends.ComfyUi;

/// <summary>Supported lip-sync and talking-head ComfyUI workflow families.</summary>
public enum LipSyncWorkflowKind
{
    MuseTalk,
    LatentSync,
    WanS2V,
    InfiniteTalk,
}

/// <summary>Parameters used to build a ComfyUI API-format lip-sync or talking-head workflow.</summary>
public sealed class LipSyncWorkflowRequest
{
    /// <summary>Uploaded video filename in ComfyUI input directory (required for MuseTalk and LatentSync).</summary>
    public string? SourceVideoName { get; set; }

    /// <summary>Uploaded portrait image filename in ComfyUI input directory (required for Wan S2V and InfiniteTalk).</summary>
    public string? SourceImageName { get; set; }

    /// <summary>Uploaded audio filename in ComfyUI input directory (required for all workflows).</summary>
    public string AudioFileName { get; set; } = "";

    public string? Prompt { get; set; }
    public string? NegativePrompt { get; set; }
    public int Width { get; set; } = 512;
    public int Height { get; set; } = 512;
    public int Fps { get; set; } = 25;
    public int Steps { get; set; } = 20;
    public long Seed { get; set; } = 1;
    public double CfgScale { get; set; } = 3.5;

    /// <summary>MuseTalk bounding-box vertical shift in pixels.</summary>
    public int BboxShift { get; set; }

    /// <summary>LatentSync lip-expression multiplier.</summary>
    public double LipsExpression { get; set; } = 1.5;

    /// <summary>Optional model checkpoint override.</summary>
    public string? CheckpointName { get; set; }
}

/// <summary>Builders for lip-sync (MuseTalk, LatentSync) and talking-head (Wan S2V, InfiniteTalk) ComfyUI workflows.</summary>
public static class ComfyUiLipSyncWorkflows
{
    public static StoredComfyUiWorkflow Build(LipSyncWorkflowKind kind, LipSyncWorkflowRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return kind switch
        {
            LipSyncWorkflowKind.MuseTalk => BuildMuseTalk(request),
            LipSyncWorkflowKind.LatentSync => BuildLatentSync(request),
            LipSyncWorkflowKind.WanS2V => BuildWanS2V(request),
            LipSyncWorkflowKind.InfiniteTalk => BuildInfiniteTalk(request),
            _ => throw new ApiException(ErrorCodes.InvalidRequest, $"Unsupported lip-sync workflow kind '{kind}'.", "workflow_kind"),
        };
    }

    public static StoredComfyUiWorkflow BuildMuseTalk(LipSyncWorkflowRequest request)
    {
        ValidateCommon(request);
        var videoName = RequireNonEmpty(request.SourceVideoName, "source_video_name", "MuseTalk requires a source video file.");

        var root = new JsonObject
        {
            ["1"] = Node("VHS_LoadVideo", new JsonObject
            {
                ["video"] = videoName,
                ["force_rate"] = request.Fps,
            }),
            ["2"] = Node("LoadAudio", new JsonObject
            {
                ["audio"] = request.AudioFileName.Trim(),
            }),
            ["3"] = Node("MuseTalkRun", new JsonObject
            {
                ["images"] = Link("1", 0),
                ["audio"] = Link("2", 0),
                ["bbox_shift"] = request.BboxShift,
                ["fps"] = request.Fps,
                ["version"] = string.IsNullOrWhiteSpace(request.CheckpointName) ? "v15" : request.CheckpointName.Trim(),
            }),
            ["4"] = Node("VHS_VideoCombine", new JsonObject
            {
                ["images"] = Link("3", 0),
                ["audio"] = Link("2", 0),
                ["frame_rate"] = request.Fps,
                ["format"] = "video/h264-mp4",
                ["filename_prefix"] = "musetalk_output",
            }),
        };

        var requestedMapping = new ComfyUiNodeMapping
        {
            InputVideoNodeId = "1",
            InputAudioNodeId = "2",
        };

        return Finalize("musetalk", "MuseTalk Lip-Sync", root, requestedMapping);
    }

    public static StoredComfyUiWorkflow BuildLatentSync(LipSyncWorkflowRequest request)
    {
        ValidateCommon(request);
        var videoName = RequireNonEmpty(request.SourceVideoName, "source_video_name", "LatentSync requires a source video file.");

        var root = new JsonObject
        {
            ["1"] = Node("VHS_LoadVideo", new JsonObject
            {
                ["video"] = videoName,
                ["force_rate"] = request.Fps,
            }),
            ["2"] = Node("LoadAudio", new JsonObject
            {
                ["audio"] = request.AudioFileName.Trim(),
            }),
            ["3"] = Node("LatentSyncNode", new JsonObject
            {
                ["images"] = Link("1", 0),
                ["audio"] = Link("2", 0),
                ["seed"] = request.Seed,
                ["steps"] = request.Steps,
                ["lips_expression"] = request.LipsExpression,
                ["checkpoint"] = string.IsNullOrWhiteSpace(request.CheckpointName) ? "latentsync_unet.pt" : request.CheckpointName.Trim(),
            }),
            ["4"] = Node("VHS_VideoCombine", new JsonObject
            {
                ["images"] = Link("3", 0),
                ["audio"] = Link("2", 0),
                ["frame_rate"] = request.Fps,
                ["format"] = "video/h264-mp4",
                ["filename_prefix"] = "latentsync_output",
            }),
        };

        var requestedMapping = new ComfyUiNodeMapping
        {
            InputVideoNodeId = "1",
            InputAudioNodeId = "2",
            SeedNodeId = "3",
            StepsNodeId = "3",
        };

        return Finalize("latentsync", "LatentSync Lip-Sync", root, requestedMapping);
    }

    public static StoredComfyUiWorkflow BuildWanS2V(LipSyncWorkflowRequest request)
    {
        ValidateCommon(request);
        var imageName = RequireNonEmpty(request.SourceImageName, "source_image_name", "Wan S2V requires a source portrait image.");

        var root = new JsonObject
        {
            ["1"] = Node("LoadImage", new JsonObject
            {
                ["image"] = imageName,
            }),
            ["2"] = Node("LoadAudio", new JsonObject
            {
                ["audio"] = request.AudioFileName.Trim(),
            }),
            ["3"] = Node("CLIPTextEncode", new JsonObject
            {
                ["text"] = string.IsNullOrWhiteSpace(request.Prompt) ? "natural talking head portrait, clear lip sync" : request.Prompt.Trim(),
            }),
            ["4"] = Node("CLIPTextEncode", new JsonObject
            {
                ["text"] = request.NegativePrompt ?? "blurry, distorted face, static mouth",
            }),
            ["5"] = Node("WanSoundImageToVideo", new JsonObject
            {
                ["image"] = Link("1", 0),
                ["audio"] = Link("2", 0),
                ["positive"] = Link("3", 0),
                ["negative"] = Link("4", 0),
                ["width"] = request.Width,
                ["height"] = request.Height,
                ["fps"] = request.Fps,
                ["model"] = string.IsNullOrWhiteSpace(request.CheckpointName) ? "wan2.2_s2v_14B_fp8.safetensors" : request.CheckpointName.Trim(),
            }),
            ["6"] = Node("KSampler", new JsonObject
            {
                ["seed"] = request.Seed,
                ["steps"] = request.Steps,
                ["cfg"] = request.CfgScale,
                ["sampler_name"] = "uni_pc",
                ["scheduler"] = "simple",
                ["denoise"] = 1.0,
                ["positive"] = Link("3", 0),
                ["negative"] = Link("4", 0),
                ["latent_image"] = Link("5", 0),
            }),
            ["7"] = Node("VAEDecode", new JsonObject
            {
                ["samples"] = Link("6", 0),
            }),
            ["8"] = Node("VHS_VideoCombine", new JsonObject
            {
                ["images"] = Link("7", 0),
                ["audio"] = Link("2", 0),
                ["frame_rate"] = request.Fps,
                ["format"] = "video/h264-mp4",
                ["filename_prefix"] = "wan_s2v_output",
            }),
        };

        var requestedMapping = new ComfyUiNodeMapping
        {
            InputImageNodeId = "1",
            InputAudioNodeId = "2",
            PromptNodeId = "3",
            NegativeNodeId = "4",
            SizeNodeId = "5",
            SeedNodeId = "6",
            StepsNodeId = "6",
        };

        return Finalize("wan-s2v", "Wan S2V Talking Head", root, requestedMapping);
    }

    public static StoredComfyUiWorkflow BuildInfiniteTalk(LipSyncWorkflowRequest request)
    {
        ValidateCommon(request);
        var imageName = RequireNonEmpty(request.SourceImageName, "source_image_name", "InfiniteTalk requires a source portrait image.");

        var root = new JsonObject
        {
            ["1"] = Node("LoadImage", new JsonObject
            {
                ["image"] = imageName,
            }),
            ["2"] = Node("LoadAudio", new JsonObject
            {
                ["audio"] = request.AudioFileName.Trim(),
            }),
            ["3"] = Node("CLIPTextEncode", new JsonObject
            {
                ["text"] = string.IsNullOrWhiteSpace(request.Prompt) ? "expressive speaking portrait, synchronized audio" : request.Prompt.Trim(),
            }),
            ["4"] = Node("CLIPTextEncode", new JsonObject
            {
                ["text"] = request.NegativePrompt ?? "blurry, deformed mouth, flicker",
            }),
            ["5"] = Node("InfiniteTalkSampler", new JsonObject
            {
                ["image"] = Link("1", 0),
                ["audio"] = Link("2", 0),
                ["positive"] = Link("3", 0),
                ["negative"] = Link("4", 0),
                ["width"] = request.Width,
                ["height"] = request.Height,
                ["fps"] = request.Fps,
                ["seed"] = request.Seed,
                ["steps"] = request.Steps,
                ["cfg"] = request.CfgScale,
                ["model"] = string.IsNullOrWhiteSpace(request.CheckpointName) ? "infinitetalk_single.safetensors" : request.CheckpointName.Trim(),
            }),
            ["6"] = Node("VHS_VideoCombine", new JsonObject
            {
                ["images"] = Link("5", 0),
                ["audio"] = Link("2", 0),
                ["frame_rate"] = request.Fps,
                ["format"] = "video/h264-mp4",
                ["filename_prefix"] = "infinitetalk_output",
            }),
        };

        var requestedMapping = new ComfyUiNodeMapping
        {
            InputImageNodeId = "1",
            InputAudioNodeId = "2",
            PromptNodeId = "3",
            NegativeNodeId = "4",
            SizeNodeId = "5",
            SeedNodeId = "5",
            StepsNodeId = "5",
        };

        return Finalize("infinitetalk", "InfiniteTalk Talking Head", root, requestedMapping);
    }

    private static void ValidateCommon(LipSyncWorkflowRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireNonEmpty(request.AudioFileName, "audio_file_name", "An audio file name is required.");

        if (request.Width <= 0 || request.Height <= 0)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Width and height must be positive.", "size");
        }

        if (request.Fps <= 0)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "FPS must be positive.", "fps");
        }

        if (request.Steps <= 0)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Steps must be positive.", "steps");
        }
    }

    private static string RequireNonEmpty(string? value, string param, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, message, param);
        }

        return value.Trim();
    }

    private static JsonObject Node(string classType, JsonObject inputs) => new()
    {
        ["class_type"] = classType,
        ["inputs"] = inputs,
    };

    private static JsonArray Link(string nodeId, int slot) => new(nodeId, slot);

    private static StoredComfyUiWorkflow Finalize(string id, string name, JsonObject root, ComfyUiNodeMapping requestedMapping)
    {
        var (normalizedJson, resolvedMapping) = ComfyUiWorkflowHelper.ValidateAndResolve(root.ToJsonString(), requestedMapping);
        return new StoredComfyUiWorkflow
        {
            Id = id,
            Name = name,
            Kind = ModelKinds.Video,
            WorkflowJson = normalizedJson,
            Mapping = resolvedMapping,
            ImportedAt = DateTimeOffset.UtcNow,
        };
    }
}
