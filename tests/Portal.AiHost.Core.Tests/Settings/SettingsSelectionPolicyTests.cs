using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Tests.Settings;

public sealed class SettingsSelectionPolicyTests
{
    [Fact]
    public void Appearance_ignores_unselected_and_same_value_preserves_custom_and_saves_real_change_to_default()
    {
        // Unselected (-1) keeps saved Dark (2).
        var unselected = SettingsSelectionPolicy.DecideAppearanceIndexChange(isReady: true, chosenIndex: -1, maxInclusiveIndex: 2, savedValue: 2);
        Assert.False(unselected.ShouldWrite);
        Assert.Equal(2, unselected.ValueToWrite);

        // Late event with default (0) when saved is default (0) does not write.
        var lateDefault = SettingsSelectionPolicy.DecideAppearanceIndexChange(isReady: true, chosenIndex: 0, maxInclusiveIndex: 2, savedValue: 0);
        Assert.False(lateDefault.ShouldWrite);

        // Before ready, default (0) does not overwrite saved Dark (2).
        var notReady = SettingsSelectionPolicy.DecideAppearanceIndexChange(isReady: false, chosenIndex: 0, maxInclusiveIndex: 2, savedValue: 2);
        Assert.False(notReady.ShouldWrite);
        Assert.Equal(2, notReady.ValueToWrite);

        // Custom/unmapped value maps to -1 instead of snapping to 0.
        Assert.Equal(-1, SettingsSelectionPolicy.MapEnumIndexToDisplay(99, 2));

        // Real change back to default (0) from Dark (2) writes 0.
        var backToDefault = SettingsSelectionPolicy.DecideAppearanceIndexChange(isReady: true, chosenIndex: 0, maxInclusiveIndex: 2, savedValue: 2);
        Assert.True(backToDefault.ShouldWrite);
        Assert.Equal(0, backToDefault.ValueToWrite);
    }

    [Fact]
    public void Performance_ignores_unselected_nan_and_same_value_preserves_custom_and_saves_real_change()
    {
        string[] presets = [PerformancePresets.Quiet, PerformancePresets.Balanced, PerformancePresets.Fast, PerformancePresets.Custom];

        // Preset -1 keeps saved Fast.
        var presetUnselected = SettingsSelectionPolicy.DecidePerformancePresetChange(isReady: true, PerformancePresets.Fast, -1, presets);
        Assert.False(presetUnselected.ShouldWrite);
        Assert.Equal(PerformancePresets.Fast, presetUnselected.ValueToWrite);

        // Late event with Balanced (1) when saved is Balanced does not write.
        var presetSame = SettingsSelectionPolicy.DecidePerformancePresetChange(isReady: true, PerformancePresets.Balanced, 1, presets);
        Assert.False(presetSame.ShouldWrite);

        // Real change back to Balanced (1) from Quiet writes Balanced.
        var presetBackToDefault = SettingsSelectionPolicy.DecidePerformancePresetChange(isReady: true, PerformancePresets.Quiet, 1, presets);
        Assert.True(presetBackToDefault.ShouldWrite);
        Assert.Equal(PerformancePresets.Balanced, presetBackToDefault.ValueToWrite);

        // Custom context override (24576) is preserved as a custom item instead of snapping to Auto (0).
        var ctxList = new List<int?> { null, 8192, 16384, 32768 };
        var ctxRes = SettingsSelectionPolicy.ResolveNullableIntChoiceIndex(24576, ctxList);
        Assert.True(ctxRes.AddedCustom);
        Assert.Equal(4, ctxRes.SelectedIndex);
        Assert.Equal(24576, ctxList[ctxRes.SelectedIndex]);

        // Unselected (-1) on context keeps custom 24576.
        var ctxUnselected = SettingsSelectionPolicy.DecideNullableIntChoiceChange(isReady: true, 24576, -1, ctxList);
        Assert.False(ctxUnselected.ShouldWrite);
        Assert.Equal(24576, ctxUnselected.ValueToWrite);

        // NaN slider keeps saved value.
        var nanSlider = SettingsSelectionPolicy.DecideFiniteLongChange(isReady: true, 16, double.NaN, v => (long)Math.Round(v));
        Assert.False(nanSlider.ShouldWrite);
        Assert.Equal(16, nanSlider.ValueToWrite);

        // Late bool event with default false when saved is false writes nothing.
        var boolSame = SettingsSelectionPolicy.DecideBoolChange(isReady: true, savedValue: false, chosenValue: false);
        Assert.False(boolSame.ShouldWrite);

        // Batch hour -1 writes nothing.
        var badHour = SettingsSelectionPolicy.DecideBoundedIntChange(isReady: true, savedValue: 22, chosenValue: -1, 0, 23);
        Assert.False(badHour.ShouldWrite);
        Assert.Equal(22, badHour.ValueToWrite);
    }

    [Fact]
    public void Llama_features_ignore_unselected_and_unchanged_preserve_custom_draft_and_save_real_change()
    {
        var draftIds = new List<string> { "", "chat-8b", "chat-14b" };

        // Custom draft id not in catalog is added as custom and kept.
        var resolved = SettingsSelectionPolicy.ResolveCustomStringChoice("custom-draft-gguf", draftIds, StringComparison.Ordinal);
        Assert.True(resolved.AddedCustom);
        Assert.Equal(3, resolved.SelectedIndex);
        Assert.Equal("custom-draft-gguf", draftIds[3]);

        // Unselected (-1) keeps saved custom draft.
        var unselected = SettingsSelectionPolicy.DecideLlamaDraftModelChange(isReady: true, "custom-draft-gguf", -1, draftIds);
        Assert.False(unselected.ShouldWrite);
        Assert.Equal("custom-draft-gguf", unselected.ValueToWrite);

        // Late event with Auto (0) when saved is Auto (null) writes nothing.
        var lateDefault = SettingsSelectionPolicy.DecideLlamaDraftModelChange(isReady: true, null, 0, draftIds);
        Assert.False(lateDefault.ShouldWrite);

        // Real change back to Auto (0) from a selected draft writes null.
        var backToAuto = SettingsSelectionPolicy.DecideLlamaDraftModelChange(isReady: true, "chat-8b", 0, draftIds);
        Assert.True(backToAuto.ShouldWrite);
        Assert.Null(backToAuto.ValueToWrite);

        // Bool toggle before ready keeps saved.
        var notReady = SettingsSelectionPolicy.DecideBoolChange(isReady: false, savedValue: true, chosenValue: false);
        Assert.False(notReady.ShouldWrite);
        Assert.True(notReady.ValueToWrite);
    }

    [Fact]
    public void Media_ignores_unselected_nan_and_unchanged_preserves_custom_and_saves_real_change()
    {
        string[] codecs = [EncodeValues.H264, EncodeValues.Hevc, EncodeValues.Av1, EncodeValues.Vp9];

        // Custom codec ("prores") stays preserved when -1 arrives.
        var unselected = SettingsSelectionPolicy.DecideStringChoiceChange(isReady: true, "prores", EncodeValues.H264, -1, codecs);
        Assert.False(unselected.ShouldWrite);
        Assert.Equal("prores", unselected.ValueToWrite);

        // Custom encoder is appended instead of snapping to Auto.
        var encoders = new List<string> { EncodeValues.Auto, "h264_amf" };
        var encRes = SettingsSelectionPolicy.ResolveCustomStringChoice("custom_nvenc", encoders, StringComparison.OrdinalIgnoreCase);
        Assert.True(encRes.AddedCustom);
        Assert.Equal(2, encRes.SelectedIndex);

        // Quality NaN writes nothing.
        var nanQuality = SettingsSelectionPolicy.DecideMediaQualityChange(isReady: true, savedQuality: 85, chosenQuality: double.NaN);
        Assert.False(nanQuality.ShouldWrite);
        Assert.Equal(85, nanQuality.ValueToWrite);

        // Late default quality (75) when saved is 75 writes nothing.
        var sameQuality = SettingsSelectionPolicy.DecideMediaQualityChange(isReady: true, savedQuality: 75, chosenQuality: 75);
        Assert.False(sameQuality.ShouldWrite);

        // Real change back to default H264 (0) from HEVC writes H264.
        var backToDefault = SettingsSelectionPolicy.DecideStringChoiceChange(isReady: true, EncodeValues.Hevc, EncodeValues.H264, 0, codecs);
        Assert.True(backToDefault.ShouldWrite);
        Assert.Equal(EncodeValues.H264, backToDefault.ValueToWrite);

        // Bitrate NaN writes nothing.
        var nanBitrate = SettingsSelectionPolicy.DecideMediaBitrateChange(isReady: true, savedBitrateKbps: 18000, chosenBitrateKbps: double.NaN, EncodeValues.MaxKbps);
        Assert.False(nanBitrate.ShouldWrite);
        Assert.Equal(18000, nanBitrate.ValueToWrite);
    }

    [Fact]
    public void HomePc_ignores_unselected_and_unchanged_and_saves_real_change_to_default()
    {
        string[] modes = [HostModes.Server, HostModes.Client];

        // -1 keeps saved Client mode.
        var unselected = SettingsSelectionPolicy.DecideHomePcChoiceChange(isReady: true, HostModes.Client, -1, modes);
        Assert.False(unselected.ShouldWrite);
        Assert.Equal(HostModes.Client, unselected.ValueToWrite);

        // Late event with Server (0) when already Server writes nothing.
        var lateDefault = SettingsSelectionPolicy.DecideHomePcChoiceChange(isReady: true, HostModes.Server, 0, modes);
        Assert.False(lateDefault.ShouldWrite);

        // Not ready keeps saved Client mode.
        var notReady = SettingsSelectionPolicy.DecideHomePcChoiceChange(isReady: false, HostModes.Client, 0, modes);
        Assert.False(notReady.ShouldWrite);
        Assert.Equal(HostModes.Client, notReady.ValueToWrite);

        // Real change back to Server (0) from Client writes Server.
        var backToDefault = SettingsSelectionPolicy.DecideHomePcChoiceChange(isReady: true, HostModes.Client, 0, modes);
        Assert.True(backToDefault.ShouldWrite);
        Assert.Equal(HostModes.Server, backToDefault.ValueToWrite);
    }
}
