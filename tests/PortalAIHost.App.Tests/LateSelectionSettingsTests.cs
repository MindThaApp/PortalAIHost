using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class LateSelectionSettingsTests
{
    private const long Gb = 1L << 30;

    [Fact]
    public async Task Appearance_ignores_unselected_and_same_value_keeps_custom_and_saves_real_change_to_default()
    {
        var previous = DensityPreference.Current;
        try
        {
            DensityPreference.Set(DensityChoice.Compact);
            using var rig = new Rig(FakeScenario.Loaded);
            rig.State.SaveAppearance(new AppearancePrefs
            {
                Theme = (ThemeChoice)99, // custom/unmapped
                Material = MaterialChoice.Acrylic,
                Corners = CornerChoice.ExtraRound,
                Density = DensityChoice.Spacious,
                TextStep = 5, // custom/unmapped
                Motion = MotionChoice.Reduced,
            });
            var applier = new RecordingAppearance();
            using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, null, applier);

            // Unmapped custom values show as -1 (unselected), never snapped to 0.
            Assert.Equal(-1, vm.ThemeIndex);
            Assert.Equal(-1, vm.TextIndex);
            Assert.Empty(applier.Applied);

            // Late -1 selection on Material or Motion writes nothing.
            vm.MaterialIndex = -1;
            vm.MotionIndex = -1;
            Assert.Equal(MaterialChoice.Acrylic, rig.State.Appearance.Material);
            Assert.Equal(MotionChoice.Reduced, rig.State.Appearance.Motion);
            Assert.Empty(applier.Applied);

            // Late event matching saved Material (Acrylic) writes nothing.
            vm.MaterialIndex = (int)MaterialChoice.Acrylic;
            Assert.Empty(applier.Applied);

            // Changing Material to Solid (2) writes ONLY Material and preserves custom Theme (99) and TextStep (5).
            vm.MaterialIndex = (int)MaterialChoice.Solid;
            Assert.Single(applier.Applied);
            Assert.Equal(MaterialChoice.Solid, rig.State.Appearance.Material);
            Assert.Equal((ThemeChoice)99, rig.State.Appearance.Theme);
            Assert.Equal(5, rig.State.Appearance.TextStep);

            // Real change back to default Mica (0) saves at once.
            vm.MaterialIndex = (int)MaterialChoice.Mica;
            Assert.Equal(2, applier.Applied.Count);
            Assert.Equal(MaterialChoice.Mica, rig.State.Appearance.Material);
            await Task.CompletedTask;
        }
        finally
        {
            DensityPreference.Set(previous);
        }
    }

    [Fact]
    public async Task Performance_ignores_unselected_nan_and_same_value_keeps_custom_and_saves_real_change()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var initial = await rig.Host.GetSettingsAsync();
        initial.Preset = PerformancePresets.Fast;
        initial.Compute = "gpu";
        initial.Backend = "gpu";
        initial.ContextTokensOverride = 24576; // custom
        initial.ParallelSlotsOverride = 3; // custom
        initial.BatchOvernightStartHour = 23;
        await rig.Host.SetSettingsAsync(initial);
        rig.Host.SavedSettings.Clear();

        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };

        // Before LoadAsync completes, late events with defaults must not save.
        vm.BatchPauseOnBattery = false;
        vm.PauseMediaWhileGaming = true;
        Assert.Empty(rig.Host.SavedSettings);

        await vm.LoadAsync();
        Assert.Empty(rig.Host.SavedSettings);

        // Custom context (24576) and parallel slots (3) are shown as custom items, never snapped to 0.
        Assert.Equal(7, vm.ContextChoiceIndex);
        Assert.Contains("24,576", vm.ContextChoices[vm.ContextChoiceIndex]);
        Assert.Equal(4, vm.ParallelChoiceIndex);
        Assert.Contains("3", vm.ParallelChoices[vm.ParallelChoiceIndex]);

        // Unselected (-1) and NaN events write nothing and do not switch PresetIndex to Custom.
        vm.PresetIndex = -1;
        vm.RunOnIndex = -1;
        vm.PriorityIndex = -1;
        vm.ContextChoiceIndex = -1;
        vm.ParallelChoiceIndex = -1;
        vm.BatchOvernightStartHour = -1;
        vm.MemoryGb = double.NaN;
        vm.KeepFreeGb = double.NaN;
        vm.CeilingValue = double.NaN;
        await Task.Delay(40);
        Assert.Empty(rig.Host.SavedSettings);

        // Changing only PauseMediaWhileGaming saves ONLY PauseMediaJobsWhileGaming and preserves custom context/parallel + null MemoryLimitBytes.
        vm.PauseMediaWhileGaming = true;
        for (var i = 0; i < 100 && rig.Host.SavedSettings.Count < 1; i++) await Task.Delay(10);
        Assert.Single(rig.Host.SavedSettings);
        var saved = rig.Host.SavedSettings[^1];
        Assert.True(saved.PauseMediaJobsWhileGaming);
        Assert.Equal(24576, saved.ContextTokensOverride);
        Assert.Equal(3, saved.ParallelSlotsOverride);
        Assert.Null(saved.MemoryLimitBytes);
        Assert.Equal(PerformancePresets.Fast, saved.Preset);

        // Real change of Preset back to Balanced (default) saves at once.
        vm.PresetIndex = SettingsViewModel.BalancedIndex;
        for (var i = 0; i < 100 && rig.Host.SavedSettings.Count < 2; i++) await Task.Delay(10);
        Assert.Equal(PerformancePresets.Balanced, rig.Host.SavedSettings[^1].Preset);
        Assert.Equal(24576, rig.Host.SavedSettings[^1].ContextTokensOverride);
    }

    [Fact]
    public async Task Llama_features_ignore_unselected_and_same_value_keep_custom_draft_and_save_real_change()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var initial = await rig.Host.GetSettingsAsync();
        initial.Llama = new LlamaFeatureSettings
        {
            VisionProjector = false,
            ToolCallingAndGrammar = true,
            EmbeddingsAndRerank = true,
            RouterMode = false,
            SpeculativeDecoding = true,
            DraftModelId = "custom-unlisted-draft",
        };
        await rig.Host.SetSettingsAsync(initial);
        rig.Host.SavedSettings.Clear();

        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };

        // Before LoadAsync completes, late events must not save.
        vm.LlamaVisionEnabled = true;
        Assert.Empty(rig.Host.SavedSettings);

        await vm.LoadAsync();
        Assert.Empty(rig.Host.SavedSettings);

        // Custom DraftModelId is shown in DraftModelChoices and selected, not snapped to Auto (0).
        Assert.True(vm.DraftModelIndex > 0);
        Assert.Contains("custom-unlisted-draft", vm.DraftModelChoices[vm.DraftModelIndex]);

        // -1 and same-value events write nothing.
        vm.DraftModelIndex = -1;
        vm.LlamaVisionEnabled = false; // already false
        await Task.Delay(40);
        Assert.Empty(rig.Host.SavedSettings);

        // Toggling Vision back to default (true) saves ONLY VisionProjector and preserves custom DraftModelId.
        vm.LlamaVisionEnabled = true;
        for (var i = 0; i < 100 && rig.Host.SavedSettings.Count < 1; i++) await Task.Delay(10);
        Assert.Single(rig.Host.SavedSettings);
        Assert.True(rig.Host.SavedSettings[0].Llama!.VisionProjector);
        Assert.Equal("custom-unlisted-draft", rig.Host.SavedSettings[0].Llama!.DraftModelId);
    }

    [Fact]
    public async Task Media_ignores_unselected_nan_and_same_value_keeps_custom_and_saves_real_change()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var initial = await rig.Host.GetSettingsAsync();
        initial.Media = new MediaEncodePreferences
        {
            Encoder = "custom_encoder",
            Codec = "prores",
            Preset = EncodeValues.Best,
            Mode = EncodeValues.Bitrate,
            Quality = 88,
            BitrateKbps = 19500,
        };
        await rig.Host.SetSettingsAsync(initial);
        rig.Host.SavedSettings.Clear();

        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };

        // Before LoadAsync completes, late events must not save.
        vm.MediaPresetIndex = 0;
        Assert.Empty(rig.Host.SavedSettings);

        await vm.LoadAsync();
        Assert.Empty(rig.Host.SavedSettings);

        // Custom encoder is shown as custom item; unknown codec is -1 (never snapped to 0).
        Assert.True(vm.MediaEncoderIndex > 0);
        Assert.Contains("custom_encoder", vm.MediaEncoderChoices[vm.MediaEncoderIndex]);
        Assert.Equal(-1, vm.MediaCodecIndex);

        // -1 and NaN events write nothing.
        vm.MediaEncoderIndex = -1;
        vm.MediaCodecIndex = -1;
        vm.MediaPresetIndex = -1;
        vm.MediaRateModeIndex = -1;
        vm.MediaQualityValue = double.NaN;
        vm.MediaBitrateKbps = double.NaN;
        await Task.Delay(40);
        Assert.Empty(rig.Host.SavedSettings);

        // Real change of Preset back to Balanced (default, index 1) saves ONLY Preset and keeps custom Encoder/Codec.
        vm.MediaPresetIndex = 1;
        for (var i = 0; i < 100 && rig.Host.SavedSettings.Count < 1; i++) await Task.Delay(10);
        Assert.Single(rig.Host.SavedSettings);
        var media = rig.Host.SavedSettings[0].Media;
        Assert.Equal(EncodeValues.Balanced, media.Preset);
        Assert.Equal("custom_encoder", media.Encoder);
        Assert.Equal("prores", media.Codec);
        Assert.Equal(88, media.Quality);
        Assert.Equal(19500, media.BitrateKbps);
    }

    [Fact]
    public async Task HomePc_ignores_unselected_and_same_value_before_and_after_load_and_saves_real_change_to_default()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.ClientMode = true;
        rig.Host.SavedPairing = true;
        rig.Host.ClientFallbackValue = "local";
        rig.Host.RelayModeValue = "manual";
        rig.Host.UseRelayValue = true;

        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);

        // Before LoadAsync completes, late events with defaults must not call host.
        vm.ModeIndex = SettingsViewModel.ModeThisPc;
        vm.FallbackIndex = 0;
        vm.RelayModeIndex = 0;
        vm.UseRelay = false;
        await Task.Delay(40);
        Assert.Empty(rig.Host.ClientCalls);

        await vm.LoadAsync();
        Assert.Empty(rig.Host.ClientCalls);

        // Unselected (-1) and same-value events send nothing.
        vm.ModeIndex = -1;
        vm.FallbackIndex = -1;
        vm.RelayModeIndex = -1;
        vm.ModeIndex = SettingsViewModel.ModeHomePc;
        vm.FallbackIndex = 1;
        vm.RelayModeIndex = 1;
        vm.UseRelay = true;
        await Task.Delay(40);
        Assert.Empty(rig.Host.ClientCalls);

        // Real change back to default (Server / 0) sends setmode:server at once.
        vm.ModeIndex = SettingsViewModel.ModeThisPc;
        for (var i = 0; i < 100 && !rig.Host.ClientCalls.Contains("setmode:server"); i++) await Task.Delay(10);
        Assert.Contains("setmode:server", rig.Host.ClientCalls);
    }

    [Fact]
    public async Task Performance_controls_stay_disabled_with_a_reason_until_the_settings_have_loaded()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var gate = new TaskCompletionSource();
        rig.Host.HardwareGate = gate.Task;
        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        Assert.False(vm.PerformanceEnabled);

        var load = Task.Run(vm.LoadAsync);
        // The performance view has arrived, the settings have not: nothing may be editable, and the reason is shown.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!vm.PerformanceAvailable && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(vm.PerformanceAvailable);
        Assert.False(vm.PerformanceEnabled);
        Assert.False(string.IsNullOrEmpty(vm.PerformanceDisabledReason));
        rig.Host.SavedSettings.Clear();

        gate.SetResult();
        await load;
        Assert.True(vm.PerformanceEnabled);
        Assert.Null(vm.PerformanceDisabledReason);
    }
}
