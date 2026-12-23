using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Backends.ComfyUi;

/// <summary>Node IDs inside a ComfyUI API-format workflow that Portal AI Host patches per job.</summary>
public sealed class ComfyUiNodeMapping
{
    public string? PromptNodeId { get; set; }
    public string? NegativeNodeId { get; set; }
    public string? SeedNodeId { get; set; }
    public string? SizeNodeId { get; set; }
    public string? StepsNodeId { get; set; }
    public string? InputImageNodeId { get; set; }
    public string? InputAudioNodeId { get; set; }
    public string? InputVideoNodeId { get; set; }

    public ComfyUiNodeMapping Copy() => (ComfyUiNodeMapping)MemberwiseClone();
}

/// <summary>One imported ComfyUI API-format workflow exposed as a named generation engine.</summary>
public sealed class StoredComfyUiWorkflow
{
    /// <summary>Short slug id (unique within ComfyUI). Exposed on generation routes as <c>comfyui/&lt;id&gt;</c>.</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary><c>image</c> or <c>video</c>.</summary>
    public string Kind { get; set; } = ModelKinds.Image;

    /// <summary>The validated ComfyUI API-format JSON object (node id -> { class_type, inputs }).</summary>
    public string WorkflowJson { get; set; } = "{}";

    public ComfyUiNodeMapping Mapping { get; set; } = new();

    public DateTimeOffset ImportedAt { get; set; }

    public StoredComfyUiWorkflow Copy() => new()
    {
        Id = Id,
        Name = Name,
        Kind = Kind,
        WorkflowJson = WorkflowJson ?? "{}",
        Mapping = Mapping?.Copy() ?? new(), // a damaged file may hold a null
        ImportedAt = ImportedAt,
    };
}

/// <summary>Validates, auto-detects node mappings for, and patches ComfyUI API-format workflows.</summary>
public static class ComfyUiWorkflowHelper
{
    public const int MaxWorkflowBytes = 2 * 1024 * 1024;
    public const int MaxWorkflows = 64;
    public const string ModelPrefix = "comfyui/";

    public static string ModelIdFor(string workflowId) => ModelPrefix + workflowId;

    public static bool TryExtractWorkflowId(string? modelId, out string workflowId)
    {
        if (modelId is not null && modelId.StartsWith(ModelPrefix, StringComparison.Ordinal) && modelId.Length > ModelPrefix.Length)
        {
            workflowId = modelId[ModelPrefix.Length..];
            return BackendIds.IsValid(workflowId);
        }

        workflowId = "";
        return false;
    }

    /// <summary>
    /// Validates an API-format ComfyUI workflow JSON and resolves/validates its node mapping.
    /// Returns the normalized JSON and resolved mapping, or throws <see cref="ApiException"/> with a clear message.
    /// </summary>
    public static (string NormalizedJson, ComfyUiNodeMapping ResolvedMapping) ValidateAndResolve(
        string workflowJson, ComfyUiNodeMapping? requestedMapping)
    {
        if (string.IsNullOrWhiteSpace(workflowJson))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Workflow JSON is empty.", "workflow_json");
        }

        if (workflowJson.Length > MaxWorkflowBytes)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Workflow JSON is too large.", "workflow_json");
        }

        JsonNode? rootNode;
        try
        {
            rootNode = JsonNode.Parse(workflowJson);
        }
        catch (JsonException)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The file is not valid JSON.", "workflow_json");
        }

        if (rootNode is not JsonObject root || root.Count == 0)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Workflow JSON must be a non-empty JSON object of nodes.", "workflow_json");
        }

        // Detect ComfyUI UI-format workflow (saved via "Save" instead of "Save (API Format)").
        if (root.ContainsKey("nodes") && root["nodes"] is JsonArray && root.ContainsKey("links"))
        {
            throw new ApiException(ErrorCodes.InvalidRequest,
                "This looks like a ComfyUI UI workflow. Export it using Save (API Format) in ComfyUI.", "workflow_json");
        }

        var nodes = new Dictionary<string, (string ClassType, JsonObject Inputs)>(StringComparer.Ordinal);
        foreach (var kv in root)
        {
            if (kv.Value is not JsonObject nodeObj ||
                nodeObj["class_type"]?.GetValueKind() != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(nodeObj["class_type"]?.GetValue<string>()) ||
                nodeObj["inputs"] is not JsonObject inputsObj)
            {
                throw new ApiException(ErrorCodes.InvalidRequest,
                    $"Node '{kv.Key}' is not a valid ComfyUI API node (expected class_type and inputs).", "workflow_json");
            }

            nodes[kv.Key] = (nodeObj["class_type"]!.GetValue<string>(), inputsObj);
        }

        var mapping = requestedMapping?.Copy() ?? new ComfyUiNodeMapping();

        // Validate explicitly supplied node IDs exist in the workflow.
        CheckNodeExists(nodes, mapping.PromptNodeId, "prompt_node_id");
        CheckNodeExists(nodes, mapping.NegativeNodeId, "negative_node_id");
        CheckNodeExists(nodes, mapping.SeedNodeId, "seed_node_id");
        CheckNodeExists(nodes, mapping.SizeNodeId, "size_node_id");
        CheckNodeExists(nodes, mapping.StepsNodeId, "steps_node_id");
        CheckNodeExists(nodes, mapping.InputImageNodeId, "input_image_node_id");
        CheckNodeExists(nodes, mapping.InputAudioNodeId, "input_audio_node_id");
        CheckNodeExists(nodes, mapping.InputVideoNodeId, "input_video_node_id");

        // Auto-detect any unmapped node IDs from common ComfyUI node classes.
        AutoDetect(nodes, mapping);

        return (root.ToJsonString(), mapping);
    }

    private static void CheckNodeExists(Dictionary<string, (string ClassType, JsonObject Inputs)> nodes, string? nodeId, string param)
    {
        if (!string.IsNullOrWhiteSpace(nodeId) && !nodes.ContainsKey(nodeId.Trim()))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, $"Node ID '{nodeId}' was not found in the workflow.", param);
        }
    }

    private static void AutoDetect(Dictionary<string, (string ClassType, JsonObject Inputs)> nodes, ComfyUiNodeMapping mapping)
    {
        // KSampler / KSamplerAdvanced -> seed, steps, and linked positive/negative CLIPTextEncode nodes.
        var sampler = nodes.FirstOrDefault(n =>
            n.Value.ClassType.Contains("KSampler", StringComparison.OrdinalIgnoreCase));
        if (sampler.Key is not null)
        {
            mapping.SeedNodeId ??= sampler.Key;
            mapping.StepsNodeId ??= sampler.Key;

            if (mapping.PromptNodeId is null && TryLinkedNodeId(sampler.Value.Inputs["positive"], out var posId) && nodes.ContainsKey(posId))
            {
                mapping.PromptNodeId = posId;
            }

            if (mapping.NegativeNodeId is null && TryLinkedNodeId(sampler.Value.Inputs["negative"], out var negId) && nodes.ContainsKey(negId))
            {
                mapping.NegativeNodeId = negId;
            }
        }

        // Fallback CLIPTextEncode detection when not linked from KSampler.
        if (mapping.PromptNodeId is null || mapping.NegativeNodeId is null)
        {
            var clipNodes = nodes.Where(n => n.Value.ClassType.Contains("CLIPTextEncode", StringComparison.OrdinalIgnoreCase))
                .Select(n => n.Key)
                .ToList();
            if (mapping.PromptNodeId is null && clipNodes.Count > 0)
            {
                mapping.PromptNodeId = clipNodes[0];
            }

            if (mapping.NegativeNodeId is null && clipNodes.Count > 1)
            {
                mapping.NegativeNodeId = clipNodes.FirstOrDefault(id => id != mapping.PromptNodeId);
            }
        }

        // EmptyLatentImage / EmptySD3LatentImage / EmptyHunyuanLatentVideo -> size.
        if (mapping.SizeNodeId is null)
        {
            var sizeNode = nodes.FirstOrDefault(n =>
                n.Value.Inputs.ContainsKey("width") && n.Value.Inputs.ContainsKey("height"));
            if (sizeNode.Key is not null)
            {
                mapping.SizeNodeId = sizeNode.Key;
            }
        }

        // LoadImage -> input image.
        if (mapping.InputImageNodeId is null)
        {
            var imgNode = nodes.FirstOrDefault(n =>
                string.Equals(n.Value.ClassType, "LoadImage", StringComparison.OrdinalIgnoreCase));
            if (imgNode.Key is not null)
            {
                mapping.InputImageNodeId = imgNode.Key;
            }
        }

        // LoadAudio / VHS_LoadAudio -> input audio.
        if (mapping.InputAudioNodeId is null)
        {
            var audioNode = nodes.FirstOrDefault(n =>
                string.Equals(n.Value.ClassType, "LoadAudio", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n.Value.ClassType, "VHS_LoadAudio", StringComparison.OrdinalIgnoreCase));
            if (audioNode.Key is not null)
            {
                mapping.InputAudioNodeId = audioNode.Key;
            }
        }

        // LoadVideo / VHS_LoadVideo -> input video.
        if (mapping.InputVideoNodeId is null)
        {
            var videoNode = nodes.FirstOrDefault(n =>
                string.Equals(n.Value.ClassType, "LoadVideo", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n.Value.ClassType, "VHS_LoadVideo", StringComparison.OrdinalIgnoreCase));
            if (videoNode.Key is not null)
            {
                mapping.InputVideoNodeId = videoNode.Key;
            }
        }
    }

    private static bool TryLinkedNodeId(JsonNode? node, out string id)
    {
        if (node is JsonArray arr && arr.Count > 0 && arr[0]?.GetValueKind() == JsonValueKind.String &&
            arr[0]?.GetValue<string>() is { Length: > 0 } s)
        {
            id = s;
            return true;
        }

        id = "";
        return false;
    }

    /// <summary>Produces a patched deep copy of the workflow JSON with the job's parameters applied.</summary>
    public static JsonObject PatchWorkflow(
        StoredComfyUiWorkflow workflow,
        string prompt,
        string? negativePrompt,
        long seed,
        int width,
        int height,
        int steps,
        string? uploadedImageName,
        string? uploadedAudioName = null,
        string? uploadedVideoName = null)
    {
        var root = JsonNode.Parse(workflow.WorkflowJson) as JsonObject
            ?? throw new ApiException(ErrorCodes.InternalError, "Stored ComfyUI workflow is invalid.");
        var m = workflow.Mapping;

        if (!string.IsNullOrWhiteSpace(m.PromptNodeId) && TryGetInputs(root, m.PromptNodeId, out var promptInputs))
        {
            promptInputs["text"] = prompt;
        }

        if (!string.IsNullOrWhiteSpace(m.NegativeNodeId) && negativePrompt is not null &&
            TryGetInputs(root, m.NegativeNodeId, out var negInputs))
        {
            negInputs["text"] = negativePrompt;
        }

        if (!string.IsNullOrWhiteSpace(m.SeedNodeId) && TryGetInputs(root, m.SeedNodeId, out var seedInputs))
        {
            if (seedInputs.ContainsKey("noise_seed") && !seedInputs.ContainsKey("seed"))
            {
                seedInputs["noise_seed"] = seed;
            }
            else
            {
                seedInputs["seed"] = seed;
            }
        }

        if (!string.IsNullOrWhiteSpace(m.SizeNodeId) && TryGetInputs(root, m.SizeNodeId, out var sizeInputs))
        {
            sizeInputs["width"] = width;
            sizeInputs["height"] = height;
        }

        if (!string.IsNullOrWhiteSpace(m.StepsNodeId) && TryGetInputs(root, m.StepsNodeId, out var stepsInputs))
        {
            stepsInputs["steps"] = steps;
        }

        if (!string.IsNullOrWhiteSpace(m.InputImageNodeId) && !string.IsNullOrWhiteSpace(uploadedImageName) &&
            TryGetInputs(root, m.InputImageNodeId, out var imgInputs))
        {
            imgInputs["image"] = uploadedImageName;
        }

        if (!string.IsNullOrWhiteSpace(m.InputAudioNodeId) && !string.IsNullOrWhiteSpace(uploadedAudioName) &&
            TryGetInputs(root, m.InputAudioNodeId, out var audioInputs))
        {
            audioInputs["audio"] = uploadedAudioName;
        }

        if (!string.IsNullOrWhiteSpace(m.InputVideoNodeId) && !string.IsNullOrWhiteSpace(uploadedVideoName) &&
            TryGetInputs(root, m.InputVideoNodeId, out var videoInputs))
        {
            videoInputs["video"] = uploadedVideoName;
        }

        return root;
    }

    private static bool TryGetInputs(JsonObject root, string nodeId, out JsonObject inputs)
    {
        if (root[nodeId.Trim()] is JsonObject node && node["inputs"] is JsonObject obj)
        {
            inputs = obj;
            return true;
        }

        inputs = null!;
        return false;
    }
}
