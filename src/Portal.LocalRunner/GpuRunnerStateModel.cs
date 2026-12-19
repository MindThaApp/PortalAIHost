using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Portal.Gpu;

/// <summary>The screen states. Each has its own status line and one primary action.</summary>
public enum GpuRunnerState
{
    NoGpu,
    SoftwareOnly,
    NvidiaCuda,
    NvidiaNeedsRuntime,
    NvidiaVulkan,
    AmdVulkan,
    IntelVulkan,
    OtherVulkan,
    RunnerMissing,
    OverrideApplied,
    OverrideImpossible,
}

public enum GpuPrimaryAction
{
    None,
    DownloadCuda,
    ChooseModel,
    ClearOverride,
    RepairInstall,
}

/// <summary>What the screen knows. The override is the saved Settings value.</summary>
public sealed record GpuRunnerFacts(
    IReadOnlyList<GpuAdapter> Adapters,
    GpuRunnerAvailability Availability,
    GpuRunnerOverride Override = GpuRunnerOverride.Auto);

/// <summary>One entry of the runner picker. A disabled entry carries the reason for its tooltip.</summary>
public sealed record GpuOverrideOption(GpuRunnerOverride Value, string Label, bool Enabled, string? DisabledReason);

/// <summary>Everything the screen shows. The download button is never automatic: it needs the user's consent.</summary>
public sealed record GpuRunnerView(
    GpuRunnerState State,
    string StatusLine,
    GpuPrimaryAction PrimaryAction,
    string? PrimaryActionLabel,
    string? PrimaryActionTooltip,
    bool PrimaryActionNeedsConsent,
    GpuRunnerOverride SelectedOverride,
    IReadOnlyList<GpuOverrideOption> OverrideOptions,
    GpuRunnerChoice Choice,
    GpuModelSize Sizing);

/// <summary>Turns the adapter facts into the view. Pure, so every state can be tested.</summary>
public static class GpuRunnerStateModel
{
    public static GpuRunnerView From(GpuRunnerFacts facts)
    {
        var choice = GpuRunnerSelector.Choose(facts.Adapters, facts.Availability, facts.Override);
        var state = StateOf(facts, choice);
        var line = StatusLine(state, facts, choice);
        var (action, label, tip) = Primary(state, choice);
        var sizing = GpuModelSizing.Recommend(choice.Runner, choice.Adapter?.DedicatedVramBytes ?? 0);
        return new GpuRunnerView(
            state, line, action, label, tip, action == GpuPrimaryAction.DownloadCuda,
            facts.Override, Options(facts), choice, sizing);
    }

    private static GpuRunnerState StateOf(GpuRunnerFacts facts, GpuRunnerChoice choice)
    {
        if (facts.Override != GpuRunnerOverride.Auto)
        {
            return choice.OverrideRejected ? GpuRunnerState.OverrideImpossible : GpuRunnerState.OverrideApplied;
        }

        return choice.Reason switch
        {
            GpuChoiceReason.NoAdapter => GpuRunnerState.NoGpu,
            GpuChoiceReason.SoftwareOnly => GpuRunnerState.SoftwareOnly,
            GpuChoiceReason.NvidiaCuda => GpuRunnerState.NvidiaCuda,
            GpuChoiceReason.NvidiaCudaNeedsDownload => GpuRunnerState.NvidiaNeedsRuntime,
            GpuChoiceReason.NvidiaVulkanFallback => GpuRunnerState.NvidiaVulkan,
            GpuChoiceReason.AmdVulkan => GpuRunnerState.AmdVulkan,
            GpuChoiceReason.IntelVulkan => GpuRunnerState.IntelVulkan,
            GpuChoiceReason.OtherVulkan => GpuRunnerState.OtherVulkan,
            _ => GpuRunnerState.RunnerMissing,
        };
    }

    private static (GpuPrimaryAction, string?, string?) Primary(GpuRunnerState state, GpuRunnerChoice choice)
    {
        const string ChooseLabel = "Choose a model";
        const string ChooseTip = "Pick a chat model that fits this PC.";
        const string DownloadLabel = "Download CUDA runtime";
        const string DownloadTip = "Downloads the CUDA runtime only after you confirm.";
        switch (state)
        {
            case GpuRunnerState.NvidiaNeedsRuntime:
                return (GpuPrimaryAction.DownloadCuda, DownloadLabel, DownloadTip);
            case GpuRunnerState.RunnerMissing:
                return (GpuPrimaryAction.RepairInstall, "Repair install", "Reinstalls the missing runner files.");
            case GpuRunnerState.OverrideImpossible:
                return (GpuPrimaryAction.ClearOverride, "Use Auto", "Go back to picking the runner automatically.");
            case GpuRunnerState.OverrideApplied when choice.NeedsDownload:
                return (GpuPrimaryAction.DownloadCuda, DownloadLabel, DownloadTip);
            default:
                return (GpuPrimaryAction.ChooseModel, ChooseLabel, ChooseTip);
        }
    }

    private static IReadOnlyList<GpuOverrideOption> Options(GpuRunnerFacts facts)
    {
        var list = new List<GpuOverrideOption> { new(GpuRunnerOverride.Auto, "Auto", true, null) };
        foreach (var (value, label) in new[]
                 {
                     (GpuRunnerOverride.Cuda, "CUDA"),
                     (GpuRunnerOverride.Vulkan, "Vulkan"),
                     (GpuRunnerOverride.Cpu, "CPU"),
                 })
        {
            var block = GpuRunnerSelector.OverrideBlock(value, facts.Adapters, facts.Availability);
            list.Add(new GpuOverrideOption(value, label, block == null, block is { } b ? BlockText(b) : null));
        }

        return list;
    }

    /// <summary>The plain-words cause of a rejected override.</summary>
    public static string BlockText(GpuChoiceReason reason) => reason switch
    {
        GpuChoiceReason.OverrideCudaNoNvidia => "No NVIDIA card was found",
        GpuChoiceReason.OverrideCudaNoBuild => "The CUDA runtime is not installed and cannot be downloaded here",
        GpuChoiceReason.OverrideVulkanNoGpu => "No usable graphics card was found",
        GpuChoiceReason.OverrideVulkanSoftwareOnly => "Only a software graphics adapter was found",
        GpuChoiceReason.OverrideVulkanNoBuild => "The Vulkan runner is not installed",
        GpuChoiceReason.OverrideCpuNoBuild => "The CPU runner is not installed",
        _ => "This runner cannot be used on this PC",
    };

    private static string StatusLine(GpuRunnerState state, GpuRunnerFacts facts, GpuRunnerChoice choice)
    {
        var card = choice.Adapter == null ? "" : Describe(choice.Adapter);
        var ignored = IgnoredIntegrated(facts, choice);
        switch (state)
        {
            case GpuRunnerState.NoGpu:
                return "No usable graphics card found; the CPU runs the model.";
            case GpuRunnerState.SoftwareOnly:
                var soft = facts.Adapters.First(a => a.IsSoftware);
                return $"Only a software graphics adapter ({soft.Name}) was found, which is too slow for the model; the CPU runs it.";
            case GpuRunnerState.NvidiaCuda:
                return $"NVIDIA card {card} found; the CUDA runner uses it.{ignored}";
            case GpuRunnerState.NvidiaNeedsRuntime:
                var meanwhile = facts.Availability.VulkanPresent ? "the Vulkan runner" : "the CPU";
                return $"NVIDIA card {card} found, but the CUDA runtime is not installed. Until you download it, {meanwhile} runs the model.{ignored}";
            case GpuRunnerState.NvidiaVulkan:
                return $"NVIDIA card {card} found; the CUDA runtime is not available here, so the Vulkan runner uses it.{ignored}";
            case GpuRunnerState.AmdVulkan:
                return $"AMD card {card} found; the Vulkan runner uses it.{ignored}";
            case GpuRunnerState.IntelVulkan:
                return $"Intel graphics {card} found; the Vulkan runner uses it.{ignored}";
            case GpuRunnerState.OtherVulkan:
                return $"Graphics card {card} found; the Vulkan runner uses it.{ignored}";
            case GpuRunnerState.RunnerMissing:
                return $"Graphics card {card} found, but the Vulkan runner is not installed; the CPU runs the model.{ignored}";
            case GpuRunnerState.OverrideApplied:
                return AppliedLine(choice, card, ignored);
            default:
                return $"You chose the {RunnerName(facts.Override)} runner, but it cannot run: {BlockText(choice.Reason)}. "
                    + $"The {RunnerName(choice.Runner)} runner is used until you set the runner back to Auto.";
        }
    }

    private static string AppliedLine(GpuRunnerChoice choice, string card, string ignored)
    {
        switch (choice.Runner)
        {
            case GpuRunner.Cpu:
                return "You chose the CPU runner; the graphics card is not used.";
            case GpuRunner.Cuda:
                var need = choice.NeedsDownload ? " The CUDA runtime must be downloaded first." : "";
                return $"You chose the CUDA runner; it uses {card}.{need}{ignored}";
            default:
                return $"You chose the Vulkan runner; it uses {card}.{ignored}";
        }
    }

    private static string IgnoredIntegrated(GpuRunnerFacts facts, GpuRunnerChoice choice)
    {
        if (choice.Adapter is not { IsIntegrated: false })
        {
            return "";
        }

        var other = facts.Adapters.FirstOrDefault(a => a.IsIntegrated && !a.IsSoftware);
        return other == null ? "" : $" The integrated {other.Name} is ignored.";
    }

    private static string RunnerName(GpuRunnerOverride value) => value switch
    {
        GpuRunnerOverride.Cuda => "CUDA",
        GpuRunnerOverride.Vulkan => "Vulkan",
        GpuRunnerOverride.Cpu => "CPU",
        _ => "Auto",
    };

    private static string RunnerName(GpuRunner value) => value switch
    {
        GpuRunner.Cuda => "CUDA",
        GpuRunner.Vulkan => "Vulkan",
        _ => "CPU",
    };

    /// <summary>"Name (8 GB)". Integrated cards use system memory, so no size is shown.</summary>
    public static string Describe(GpuAdapter a)
    {
        if (a.IsIntegrated || a.DedicatedVramBytes <= 0)
        {
            return $"{a.Name} (shared memory)";
        }

        var gb = System.Math.Round(a.DedicatedVramBytes / (double)GpuModelSizing.Gib, 1);
        var text = gb == System.Math.Floor(gb)
            ? ((long)gb).ToString(CultureInfo.InvariantCulture)
            : gb.ToString("0.0", CultureInfo.InvariantCulture);
        return $"{a.Name} ({text} GB)";
    }
}
