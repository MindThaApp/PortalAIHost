using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class HardwareAndMediaSettingsTests
{
    private static async Task<(Rig Rig, SettingsViewModel Vm)> StartAsync(HardwareView? hardware = null)
    {
        var rig = new Rig(FakeScenario.Loaded);
        if (hardware is not null)
        {
            rig.Host.HardwareOverride = hardware;
        }

        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();
        return (rig, vm);
    }

    private static async Task WaitForSavesAsync(Rig rig, int count)
    {
        for (var i = 0; i < 200 && rig.Host.SavedSettings.Count < count; i++) await Task.Delay(10);
        Assert.True(rig.Host.SavedSettings.Count >= count, "expected settings to be saved");
    }

    [Fact]
    public async Task Loads_detected_gpus_engine_flavours_and_probed_encoders()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;

        Assert.True(vm.HardwareAvailable);
        Assert.True(vm.HasDetectedGpus);
        Assert.False(vm.NoDetectedGpus);
        Assert.Single(vm.DetectedGpus);
        Assert.Equal("AMD Radeon RX 6600", vm.DetectedGpus[0].Name);
        Assert.False(vm.NvidiaOfferOpen);
        Assert.False(vm.SmartAppControlBlocked);
        Assert.Single(vm.EngineFlavours);
        Assert.False(vm.EngineFlavours[0].CanAct); // no NVIDIA card

        Assert.True(vm.MediaAvailable);
        Assert.Equal(5, vm.MediaEncoderChoices.Count); // Auto + 4 probed encoders
        Assert.Equal(0, vm.MediaEncoderIndex);
        Assert.Equal(0, vm.MediaCodecIndex); // H.264
        Assert.Equal(1, vm.MediaPresetIndex); // Balanced
        Assert.True(vm.MediaQualityVisible);
        Assert.False(vm.MediaBitrateVisible);
    }

    [Fact]
    public async Task A_PC_without_video_tools_says_so_and_disables_the_media_card()
    {
        // An Arm PC: the host found no ffmpeg, so the encoder list is empty.
        var hw = new HardwareView { Encoders = new MediaEncoderList { Data = [] } };
        var (rig, vm) = await StartAsync(hw);
        using var _ = rig;

        Assert.True(vm.MediaMissing);
        Assert.False(vm.MediaAvailable);
    }

    [Fact]
    public async Task Nvidia_card_without_cuda_shows_offer_infobar_and_downloads_after_notice()
    {
        var hw = new HardwareView
        {
            Gpus = [new HardwareGpu { Name = "NVIDIA GeForce RTX 4070", Vendor = "nvidia", VramBytes = 12L << 30, Driver = "572.16" }],
            NvidiaCudaOffer = true,
            SmartAppControlState = "off",
            Flavours =
            [
                new EngineFlavourStatus
                {
                    Id = "llama-cuda12",
                    DisplayName = "llama.cpp CUDA 12",
                    Engine = "llama",
                    SizeBytes = 210_000_000,
                    MinDriver = "570",
                    Licence = "MIT",
                    Notice = "NVIDIA CUDA Runtime",
                    Available = true,
                    Installed = false,
                },
            ],
        };
        var (rig, vm) = await StartAsync(hw);
        using var _ = rig;

        Assert.True(vm.NvidiaOfferOpen);
        Assert.Equal("Vm_Hw_NvidiaOffer", vm.NvidiaOfferMessage);
        Assert.True(vm.EngineFlavours[0].CanAct);

        // Declining the NVIDIA notice does not start the download.
        rig.Dialogs.Answer = false;
        await vm.DownloadNvidiaCudaCommand.ExecuteAsync(null);
        Assert.Empty(rig.Host.FlavourDownloads);
        Assert.True(vm.NvidiaOfferOpen);

        // Accepting the NVIDIA notice starts the download and closes the offer bar.
        rig.Dialogs.Answer = true;
        await vm.DownloadNvidiaCudaCommand.ExecuteAsync(null);
        Assert.Equal(["llama-cuda12"], rig.Host.FlavourDownloads);
        Assert.False(vm.NvidiaOfferOpen);
        Assert.True(vm.EngineFlavours[0].Downloading);
        Assert.Equal("Vm_Hw_Flavour_Cancel", vm.EngineFlavours[0].ActionLabel);

        // Clicking Cancel stops the download.
        await vm.ActOnFlavourCommand.ExecuteAsync("llama-cuda12");
        Assert.Equal(["llama-cuda12"], rig.Host.FlavourCancels);
    }

    [Fact]
    public async Task Dismissing_nvidia_offer_keeps_it_hidden_and_sac_enforced_blocks_offer()
    {
        var hw = new HardwareView
        {
            Gpus = [new HardwareGpu { Name = "NVIDIA GeForce RTX 4070", Vendor = "nvidia", VramBytes = 12L << 30, Driver = "572.16" }],
            NvidiaCudaOffer = true,
            SmartAppControlState = "off",
        };
        var (rig, vm) = await StartAsync(hw);
        using var _ = rig;

        Assert.True(vm.NvidiaOfferOpen);
        vm.DismissNvidiaOfferCommand.Execute(null);
        Assert.False(vm.NvidiaOfferOpen);

        // Reprobe with Smart App Control enforced surfaces the blocked banner instead of the offer.
        rig.Host.HardwareOverride = new HardwareView
        {
            Gpus = hw.Gpus,
            NvidiaCudaOffer = true,
            SmartAppControlState = "enforced",
            BlockedByWindowsReason = "Blocked by Windows Smart App Control.",
        };
        await vm.CheckHardwareCommand.ExecuteAsync(null);
        Assert.True(vm.SmartAppControlBlocked);
        Assert.Equal("Blocked by Windows Smart App Control.", vm.SmartAppControlMessage);
        Assert.False(vm.NvidiaOfferOpen);
        Assert.Equal(2, rig.Host.HardwareProbeCalls);
    }

    [Fact]
    public async Task Removing_installed_flavour_asks_confirmation_before_removing()
    {
        var hw = new HardwareView
        {
            Gpus = [new HardwareGpu { Name = "NVIDIA GeForce RTX 4070", Vendor = "nvidia", VramBytes = 12L << 30, Driver = "572.16" }],
            Flavours =
            [
                new EngineFlavourStatus
                {
                    Id = "llama-cuda12",
                    DisplayName = "llama.cpp CUDA 12",
                    Available = true,
                    Installed = true,
                },
            ],
        };
        var (rig, vm) = await StartAsync(hw);
        using var _ = rig;

        Assert.False(vm.NvidiaOfferOpen);
        Assert.Equal("Vm_Hw_Flavour_Remove", vm.EngineFlavours[0].ActionLabel);

        rig.Dialogs.Answer = false;
        await vm.ActOnFlavourCommand.ExecuteAsync("llama-cuda12");
        Assert.Empty(rig.Host.FlavourRemovals);

        rig.Dialogs.Answer = true;
        await vm.ActOnFlavourCommand.ExecuteAsync("llama-cuda12");
        Assert.Equal(["llama-cuda12"], rig.Host.FlavourRemovals);
    }

    [Fact]
    public async Task Backend_overrides_and_media_settings_save_and_reset_cleanly()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;

        vm.ChatBackendIndex = 2; // vulkan
        vm.GenerationBackendIndex = 3; // cpu
        await WaitForSavesAsync(rig, 2);
        var saved = rig.Host.SavedSettings[^1];
        Assert.Equal("vulkan", saved.ChatBackend);
        Assert.Equal("cpu", saved.GenerationBackend);

        vm.MediaEncoderIndex = 1; // h264_amf
        vm.MediaCodecIndex = 1; // hevc
        vm.MediaPresetIndex = 2; // best
        vm.MediaRateModeIndex = 1; // bitrate
        Assert.False(vm.MediaQualityVisible);
        Assert.True(vm.MediaBitrateVisible);
        vm.MediaBitrateKbps = 18000;
        await WaitForSavesAsync(rig, 7);

        var mediaSaved = rig.Host.SavedSettings[^1].Media;
        Assert.Equal("h264_amf", mediaSaved.Encoder);
        Assert.Equal(EncodeValues.Hevc, mediaSaved.Codec);
        Assert.Equal(EncodeValues.Best, mediaSaved.Preset);
        Assert.Equal(EncodeValues.Bitrate, mediaSaved.Mode);
        Assert.Equal(18000, mediaSaved.BitrateKbps);

        await vm.ResetMediaCommand.ExecuteAsync(null);
        var resetMedia = rig.Host.SavedSettings[^1].Media;
        Assert.Equal(EncodeValues.Auto, resetMedia.Encoder);
        Assert.Equal(EncodeValues.H264, resetMedia.Codec);
        Assert.Equal(EncodeValues.Balanced, resetMedia.Preset);
        Assert.Equal(EncodeValues.Quality, resetMedia.Mode);
        Assert.Equal(75, resetMedia.Quality);
        Assert.True(vm.MediaQualityVisible);
        Assert.False(vm.MediaBitrateVisible);
    }

    [Fact]
    public async Task Clearing_media_bitrate_box_to_nan_keeps_valid_label_and_does_not_save_invalid_bitrate()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;

        vm.MediaRateModeIndex = 1; // bitrate
        vm.MediaBitrateKbps = 15000;
        await WaitForSavesAsync(rig, 2);
        var savesBefore = rig.Host.SavedSettings.Count;

        // WinUI NumberBox sets Value = double.NaN when the user clears the field.
        vm.MediaBitrateKbps = double.NaN;
        await Task.Delay(50);

        Assert.Equal("Vm_Media_BitrateValue:15000", vm.MediaBitrateLabel);
        Assert.Equal(savesBefore, rig.Host.SavedSettings.Count);

        // Saving another setting while bitrate is NaN falls back to the last valid bitrate, never int.MinValue.
        vm.MediaPresetIndex = 2; // best
        await WaitForSavesAsync(rig, savesBefore + 1);
        Assert.Equal(15000, rig.Host.SavedSettings[^1].Media.BitrateKbps);
    }
}
