using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends.ComfyUi;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class LipSyncWorkflowTests
{
    [Fact]
    public void BuildMuseTalk_ProducesValidVideoWorkflow_WithVideoAndAudioMapping()
    {
        var workflow = ComfyUiLipSyncWorkflows.Build(LipSyncWorkflowKind.MuseTalk, new LipSyncWorkflowRequest
        {
            SourceVideoName = "speaker.mp4",
            AudioFileName = "voice.wav",
            Fps = 30,
            BboxShift = -4,
        });

        Assert.Equal("musetalk", workflow.Id);
        Assert.Equal(ModelKinds.Video, workflow.Kind);
        Assert.Equal("1", workflow.Mapping.InputVideoNodeId);
        Assert.Equal("2", workflow.Mapping.InputAudioNodeId);

        var root = JsonNode.Parse(workflow.WorkflowJson)!.AsObject();
        Assert.Equal("VHS_LoadVideo", root["1"]!["class_type"]!.GetValue<string>());
        Assert.Equal("speaker.mp4", root["1"]!["inputs"]!["video"]!.GetValue<string>());
        Assert.Equal("LoadAudio", root["2"]!["class_type"]!.GetValue<string>());
        Assert.Equal("voice.wav", root["2"]!["inputs"]!["audio"]!.GetValue<string>());
        Assert.Equal("MuseTalkRun", root["3"]!["class_type"]!.GetValue<string>());
        Assert.Equal(-4, root["3"]!["inputs"]!["bbox_shift"]!.GetValue<int>());
        Assert.Equal(30, root["4"]!["inputs"]!["frame_rate"]!.GetValue<int>());
    }

    [Fact]
    public void BuildLatentSync_ProducesValidVideoWorkflow_WithSeedAndStepsMapping()
    {
        var workflow = ComfyUiLipSyncWorkflows.Build(LipSyncWorkflowKind.LatentSync, new LipSyncWorkflowRequest
        {
            SourceVideoName = "clip.mp4",
            AudioFileName = "speech.wav",
            Seed = 42,
            Steps = 25,
            LipsExpression = 1.8,
        });

        Assert.Equal("latentsync", workflow.Id);
        Assert.Equal(ModelKinds.Video, workflow.Kind);
        Assert.Equal("1", workflow.Mapping.InputVideoNodeId);
        Assert.Equal("2", workflow.Mapping.InputAudioNodeId);
        Assert.Equal("3", workflow.Mapping.SeedNodeId);
        Assert.Equal("3", workflow.Mapping.StepsNodeId);

        var root = JsonNode.Parse(workflow.WorkflowJson)!.AsObject();
        Assert.Equal("LatentSyncNode", root["3"]!["class_type"]!.GetValue<string>());
        Assert.Equal(42, root["3"]!["inputs"]!["seed"]!.GetValue<long>());
        Assert.Equal(25, root["3"]!["inputs"]!["steps"]!.GetValue<int>());
        Assert.Equal(1.8, root["3"]!["inputs"]!["lips_expression"]!.GetValue<double>());
    }

    [Fact]
    public void BuildWanS2V_ProducesValidTalkingHeadWorkflow_WithPortraitAudioAndSamplerMapping()
    {
        var workflow = ComfyUiLipSyncWorkflows.Build(LipSyncWorkflowKind.WanS2V, new LipSyncWorkflowRequest
        {
            SourceImageName = "portrait.png",
            AudioFileName = "narration.wav",
            Prompt = "calm presenter speaking to camera",
            NegativePrompt = "distorted eyes",
            Width = 832,
            Height = 480,
            Fps = 24,
            Steps = 30,
            Seed = 99,
            CfgScale = 4.5,
        });

        Assert.Equal("wan-s2v", workflow.Id);
        Assert.Equal(ModelKinds.Video, workflow.Kind);
        Assert.Equal("1", workflow.Mapping.InputImageNodeId);
        Assert.Equal("2", workflow.Mapping.InputAudioNodeId);
        Assert.Equal("3", workflow.Mapping.PromptNodeId);
        Assert.Equal("4", workflow.Mapping.NegativeNodeId);
        Assert.Equal("5", workflow.Mapping.SizeNodeId);
        Assert.Equal("6", workflow.Mapping.SeedNodeId);
        Assert.Equal("6", workflow.Mapping.StepsNodeId);

        var root = JsonNode.Parse(workflow.WorkflowJson)!.AsObject();
        Assert.Equal("WanSoundImageToVideo", root["5"]!["class_type"]!.GetValue<string>());
        Assert.Equal(832, root["5"]!["inputs"]!["width"]!.GetValue<int>());
        Assert.Equal(480, root["5"]!["inputs"]!["height"]!.GetValue<int>());
        Assert.Equal("KSampler", root["6"]!["class_type"]!.GetValue<string>());
        Assert.Equal(99, root["6"]!["inputs"]!["seed"]!.GetValue<long>());
    }

    [Fact]
    public void BuildInfiniteTalk_ProducesValidTalkingHeadWorkflow_WithFullNodeMapping()
    {
        var workflow = ComfyUiLipSyncWorkflows.Build(LipSyncWorkflowKind.InfiniteTalk, new LipSyncWorkflowRequest
        {
            SourceImageName = "avatar.png",
            AudioFileName = "dialogue.wav",
            Width = 512,
            Height = 768,
            Fps = 25,
            Steps = 20,
            Seed = 7,
        });

        Assert.Equal("infinitetalk", workflow.Id);
        Assert.Equal(ModelKinds.Video, workflow.Kind);
        Assert.Equal("1", workflow.Mapping.InputImageNodeId);
        Assert.Equal("2", workflow.Mapping.InputAudioNodeId);
        Assert.Equal("3", workflow.Mapping.PromptNodeId);
        Assert.Equal("4", workflow.Mapping.NegativeNodeId);
        Assert.Equal("5", workflow.Mapping.SizeNodeId);
        Assert.Equal("5", workflow.Mapping.SeedNodeId);
        Assert.Equal("5", workflow.Mapping.StepsNodeId);

        var root = JsonNode.Parse(workflow.WorkflowJson)!.AsObject();
        Assert.Equal("InfiniteTalkSampler", root["5"]!["class_type"]!.GetValue<string>());
        Assert.Equal(512, root["5"]!["inputs"]!["width"]!.GetValue<int>());
        Assert.Equal(768, root["5"]!["inputs"]!["height"]!.GetValue<int>());
    }

    [Fact]
    public void PatchWorkflow_UpdatesAudioAndVideoInputs()
    {
        var workflow = ComfyUiLipSyncWorkflows.BuildLatentSync(new LipSyncWorkflowRequest
        {
            SourceVideoName = "initial.mp4",
            AudioFileName = "initial.wav",
            Seed = 1,
            Steps = 10,
        });

        var patched = ComfyUiWorkflowHelper.PatchWorkflow(
            workflow,
            prompt: "",
            negativePrompt: null,
            seed: 777,
            width: 512,
            height: 512,
            steps: 28,
            uploadedImageName: null,
            uploadedAudioName: "updated.wav",
            uploadedVideoName: "updated.mp4");

        Assert.Equal("updated.mp4", patched["1"]!["inputs"]!["video"]!.GetValue<string>());
        Assert.Equal("updated.wav", patched["2"]!["inputs"]!["audio"]!.GetValue<string>());
        Assert.Equal(777, patched["3"]!["inputs"]!["seed"]!.GetValue<long>());
        Assert.Equal(28, patched["3"]!["inputs"]!["steps"]!.GetValue<int>());
    }

    [Fact]
    public void ValidateAndResolve_AutoDetectsAudioAndVideoNodes()
    {
        var built = ComfyUiLipSyncWorkflows.BuildMuseTalk(new LipSyncWorkflowRequest
        {
            SourceVideoName = "v.mp4",
            AudioFileName = "a.wav",
        });

        var (_, autoMapping) = ComfyUiWorkflowHelper.ValidateAndResolve(built.WorkflowJson, null);
        Assert.Equal("1", autoMapping.InputVideoNodeId);
        Assert.Equal("2", autoMapping.InputAudioNodeId);
    }

    [Fact]
    public void Builders_RejectMissingRequiredInputsOrInvalidDimensions()
    {
        Assert.Throws<ApiException>(() => ComfyUiLipSyncWorkflows.BuildMuseTalk(new LipSyncWorkflowRequest
        {
            SourceVideoName = "v.mp4",
            AudioFileName = "",
        }));

        Assert.Throws<ApiException>(() => ComfyUiLipSyncWorkflows.BuildMuseTalk(new LipSyncWorkflowRequest
        {
            SourceVideoName = "",
            AudioFileName = "a.wav",
        }));

        Assert.Throws<ApiException>(() => ComfyUiLipSyncWorkflows.BuildLatentSync(new LipSyncWorkflowRequest
        {
            SourceVideoName = null,
            AudioFileName = "a.wav",
        }));

        Assert.Throws<ApiException>(() => ComfyUiLipSyncWorkflows.BuildWanS2V(new LipSyncWorkflowRequest
        {
            SourceImageName = "",
            AudioFileName = "a.wav",
        }));

        Assert.Throws<ApiException>(() => ComfyUiLipSyncWorkflows.BuildInfiniteTalk(new LipSyncWorkflowRequest
        {
            SourceImageName = "p.png",
            AudioFileName = "a.wav",
            Width = 0,
        }));

        Assert.Throws<ApiException>(() => ComfyUiLipSyncWorkflows.BuildInfiniteTalk(new LipSyncWorkflowRequest
        {
            SourceImageName = "p.png",
            AudioFileName = "a.wav",
            Fps = -1,
        }));

        Assert.Throws<ApiException>(() => ComfyUiLipSyncWorkflows.BuildInfiniteTalk(new LipSyncWorkflowRequest
        {
            SourceImageName = "p.png",
            AudioFileName = "a.wav",
            Steps = 0,
        }));
    }

    [Theory]
    [InlineData(LipSyncWorkflowKind.MuseTalk)]
    [InlineData(LipSyncWorkflowKind.WanS2V)]
    [InlineData(LipSyncWorkflowKind.InfiniteTalk)]
    public void MediaTrackPolicy_StoreAllowsPermissiveExternalHttpModels(LipSyncWorkflowKind kind)
    {
        var decision = MediaTrackPolicy.Evaluate(DistributionTrack.Store, kind);

        Assert.True(decision.Allowed);
        Assert.False(decision.RequiresLicenseNotice);
        Assert.Null(decision.BlockReason);
    }

    [Fact]
    public void MediaTrackPolicy_StoreAllowsLatentSync_AndFlagsOpenRailPlusPlusNotice()
    {
        var decision = MediaTrackPolicy.Evaluate(DistributionTrack.Store, LipSyncWorkflowKind.LatentSync);

        Assert.True(decision.Allowed);
        Assert.True(decision.RequiresLicenseNotice);
        Assert.Equal(MediaTrackPolicy.OpenRailPlusPlusNotice, decision.NoticeText);
        Assert.Null(decision.BlockReason);
    }

    [Theory]
    [InlineData(ModelLicense.CcByNc)]
    [InlineData(ModelLicense.Agpl3)]
    [InlineData(ModelLicense.NonCommercial)]
    [InlineData(ModelLicense.Unknown)]
    public void MediaTrackPolicy_StoreBlocksRestrictedLicences(ModelLicense licence)
    {
        var model = new MediaModelDescriptor(
            ModelId: "restricted-model",
            DisplayName: "Restricted Model",
            License: licence,
            Transport: BackendTransport.ExternalHttp);

        var decision = MediaTrackPolicy.Evaluate(DistributionTrack.Store, model);

        Assert.False(decision.Allowed);
        Assert.False(string.IsNullOrWhiteSpace(decision.BlockReason));
    }

    [Fact]
    public void MediaTrackPolicy_StoreBlocksBundledBinaryTransport()
    {
        var model = new MediaModelDescriptor(
            ModelId: "bundled-apache",
            DisplayName: "Bundled Apache Model",
            License: ModelLicense.Apache2,
            Transport: BackendTransport.BundledBinary);

        var decision = MediaTrackPolicy.Evaluate(DistributionTrack.Store, model);

        Assert.False(decision.Allowed);
        Assert.Contains("external HTTP-only", decision.BlockReason ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(ModelLicense.CcByNc, BackendTransport.ExternalHttp)]
    [InlineData(ModelLicense.Agpl3, BackendTransport.BundledBinary)]
    [InlineData(ModelLicense.NonCommercial, BackendTransport.ExternalHttp)]
    public void MediaTrackPolicy_PersonalAllowsAllLicencesAndTransports(ModelLicense licence, BackendTransport transport)
    {
        var model = new MediaModelDescriptor(
            ModelId: "personal-model",
            DisplayName: "Personal Model",
            License: licence,
            Transport: transport);

        var decision = MediaTrackPolicy.Evaluate(DistributionTrack.Personal, model);

        Assert.True(decision.Allowed);
        Assert.Null(decision.BlockReason);
    }

    [Fact]
    public void MediaTrackPolicy_PersonalStillFlagsOpenRailPlusPlusNoticeForLatentSync()
    {
        var decision = MediaTrackPolicy.Evaluate(DistributionTrack.Personal, LipSyncWorkflowKind.LatentSync);

        Assert.True(decision.Allowed);
        Assert.True(decision.RequiresLicenseNotice);
        Assert.Equal(MediaTrackPolicy.OpenRailPlusPlusNotice, decision.NoticeText);
    }
}
