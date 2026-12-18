using Portal.AiHost.Core.Backends.ComfyUi;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class LipSyncPresetStateModelTests
{
    [Theory]
    [InlineData(LipSyncWorkflowKind.MuseTalk)]
    [InlineData(LipSyncWorkflowKind.LatentSync)]
    [InlineData(LipSyncWorkflowKind.WanS2V)]
    [InlineData(LipSyncWorkflowKind.InfiniteTalk)]
    public void Evaluate_PersonalTrackWithSufficientVramAndWeights_IsRunnable(LipSyncWorkflowKind kind)
    {
        var view = LipSyncPresetStateModel.Evaluate(new LipSyncPresetInput(
            Track: DistributionTrack.Personal,
            Kind: kind,
            ComfyUiReachable: true,
            WeightsInstalled: true,
            AvailableVramMb: 24_576));

        Assert.True(view.CanRun);
        Assert.Null(view.RunDisabledReason);
        Assert.True(view.State is LipSyncPresetState.Ready or LipSyncPresetState.ReadyWithNotice);
    }

    [Fact]
    public void Evaluate_WanS2VWithInsufficientVram_BlocksAndSuggestsLighterPreset()
    {
        var view = LipSyncPresetStateModel.Evaluate(new LipSyncPresetInput(
            Track: DistributionTrack.Store,
            Kind: LipSyncWorkflowKind.WanS2V,
            ComfyUiReachable: true,
            WeightsInstalled: true,
            AvailableVramMb: 8_192));

        Assert.Equal(LipSyncPresetState.InsufficientVram, view.State);
        Assert.False(view.CanRun);
        Assert.Equal(LipSyncPresetAction.UseLighterPreset, view.PrimaryAction);
        Assert.NotNull(view.RunDisabledReason);
        Assert.Contains("16384", view.RunDisabledReason);
    }

    [Fact]
    public void Evaluate_MissingWeights_ReturnsMissingWeightsGuidance()
    {
        var view = LipSyncPresetStateModel.Evaluate(new LipSyncPresetInput(
            Track: DistributionTrack.Store,
            Kind: LipSyncWorkflowKind.MuseTalk,
            ComfyUiReachable: true,
            WeightsInstalled: false,
            AvailableVramMb: 16_384,
            MissingWeightsName: "musetalk_v15.safetensors"));

        Assert.Equal(LipSyncPresetState.MissingWeights, view.State);
        Assert.False(view.CanRun);
        Assert.Equal(LipSyncPresetAction.InstallWeights, view.PrimaryAction);
        Assert.Contains("musetalk_v15.safetensors", view.StatusLine);
        Assert.NotNull(view.RunDisabledReason);
    }

    [Fact]
    public void Evaluate_ComfyUiOffline_ReturnsOfflineState()
    {
        var view = LipSyncPresetStateModel.Evaluate(new LipSyncPresetInput(
            Track: DistributionTrack.Store,
            Kind: LipSyncWorkflowKind.LatentSync,
            ComfyUiReachable: false,
            WeightsInstalled: true,
            AvailableVramMb: 16_384));

        Assert.Equal(LipSyncPresetState.ComfyUiOffline, view.State);
        Assert.False(view.CanRun);
        Assert.Equal(LipSyncPresetAction.ReconnectComfyUi, view.PrimaryAction);
        Assert.NotNull(view.RunDisabledReason);
    }

    [Fact]
    public void Evaluate_DistinctStatesProduceUniqueHonestStatusLines()
    {
        var states = new[]
        {
            LipSyncPresetStateModel.Evaluate(new(DistributionTrack.Store, LipSyncWorkflowKind.MuseTalk, false, true, 16_384)),
            LipSyncPresetStateModel.Evaluate(new(DistributionTrack.Store, LipSyncWorkflowKind.MuseTalk, true, false, 16_384)),
            LipSyncPresetStateModel.Evaluate(new(DistributionTrack.Store, LipSyncWorkflowKind.WanS2V, true, true, 8_192)),
            LipSyncPresetStateModel.Evaluate(new(DistributionTrack.Store, LipSyncWorkflowKind.MuseTalk, true, true, 16_384)),
        };

        var unique = states.Select(s => s.StatusLine).Distinct(StringComparer.Ordinal).Count();
        Assert.Equal(states.Length, unique);
    }
}
