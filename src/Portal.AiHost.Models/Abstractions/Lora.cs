using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Abstractions;

/// <summary>
/// Specific base-model families used to match LoRA weights against their target base model.
/// Unlike <see cref="GenerationFamilies"/> (which groups Wan 2.1 and Wan 2.2 under "wan" for the engine),
/// LoRA compatibility distinguishes Wan 2.1 from Wan 2.2 and includes Qwen-Image.
/// </summary>
public static class LoraBaseFamilies
{
    public const string Sd15 = "sd1.5";
    public const string Sd2 = "sd2";
    public const string Sdxl = "sdxl";
    public const string Sd3 = "sd3";
    public const string Flux = "flux";
    public const string QwenImage = "qwen-image";
    public const string Wan21 = "wan2.1";
    public const string Wan22 = "wan2.2";

    /// <summary>
    /// Normalizes a family label and optional model id/name/path hint to a canonical LoRA base-model family, or null.
    /// </summary>
    public static string? Normalize(string? family, string? hint = null)
    {
        var raw = (family ?? "").Trim().ToLowerInvariant()
            .Replace(" ", "", StringComparison.Ordinal)
            .Replace("_", "-", StringComparison.Ordinal);
        var h = (hint ?? "").Trim().ToLowerInvariant()
            .Replace(" ", "", StringComparison.Ordinal)
            .Replace("_", "-", StringComparison.Ordinal);

        if (raw.Contains("qwen-image", StringComparison.Ordinal) || raw == "qwenimage"
            || (raw.Length == 0 && (h.Contains("qwen-image", StringComparison.Ordinal) || h.Contains("qwenimage", StringComparison.Ordinal))))
        {
            return QwenImage;
        }

        if (raw is "wan2.2" or "wan-2.2" or "wan22" || raw.StartsWith("wan2.2-", StringComparison.Ordinal) || raw.StartsWith("wan-2.2-", StringComparison.Ordinal))
        {
            return Wan22;
        }

        if (raw is "wan2.1" or "wan-2.1" or "wan21" || raw.StartsWith("wan2.1-", StringComparison.Ordinal) || raw.StartsWith("wan-2.1-", StringComparison.Ordinal))
        {
            return Wan21;
        }

        if (raw == "wan" || (raw.Length == 0 && h.Contains("wan", StringComparison.Ordinal)))
        {
            if (h.Contains("wan2.2", StringComparison.Ordinal) || h.Contains("wan-2.2", StringComparison.Ordinal) || h.Contains("wan22", StringComparison.Ordinal))
            {
                return Wan22;
            }

            if (h.Contains("wan2.1", StringComparison.Ordinal) || h.Contains("wan-2.1", StringComparison.Ordinal) || h.Contains("wan21", StringComparison.Ordinal))
            {
                return Wan21;
            }

            return null;
        }

        var gen = GenerationFamilies.Normalize(raw.Length > 0 ? raw : GuessFromHint(h), hint);
        return gen is GenerationFamilies.Wan ? null : gen;
    }

    private static string? GuessFromHint(string h)
    {
        if (h.Length == 0)
        {
            return null;
        }

        if (h.Contains("sdxl", StringComparison.Ordinal) || h.Contains("sd-xl", StringComparison.Ordinal))
        {
            return Sdxl;
        }

        if (h.Contains("flux", StringComparison.Ordinal))
        {
            return Flux;
        }

        if (h.Contains("sd3", StringComparison.Ordinal))
        {
            return Sd3;
        }

        if (h.Contains("sd2", StringComparison.Ordinal))
        {
            return Sd2;
        }

        if (h.Contains("sd1.5", StringComparison.Ordinal) || h.Contains("sd15", StringComparison.Ordinal))
        {
            return Sd15;
        }

        return null;
    }

    /// <summary>Human-readable label for diagnostics and error messages.</summary>
    public static string DisplayName(string? family) => family switch
    {
        Sd15 => "SD 1.5",
        Sd2 => "SD 2",
        Sdxl => "SDXL",
        Sd3 => "SD 3",
        Flux => "FLUX",
        QwenImage => "Qwen-Image",
        Wan21 => "Wan 2.1",
        Wan22 => "Wan 2.2",
        _ => string.IsNullOrWhiteSpace(family) ? "unknown" : family,
    };
}

/// <summary>One validated LoRA adapter applied on top of a base generation model.</summary>
public sealed record GenerationLora(string Path, double Strength, string BaseFamily, string? Name = null);

/// <summary>Validation helpers for LoRA strength bounds and base-model family compatibility.</summary>
public static class LoraValidation
{
    public static bool IsValidStrength(double strength) =>
        !double.IsNaN(strength) && !double.IsInfinity(strength)
        && strength >= GenerationLimits.MinLoraStrength
        && strength <= GenerationLimits.MaxLoraStrength;

    /// <summary>
    /// Returns true only when both families normalize to known values and match exactly.
    /// Mismatched pairs (for example SDXL LoRA on a Wan 2.2 base model, or Wan 2.1 LoRA on Wan 2.2) are blocked.
    /// </summary>
    public static bool AreCompatible(string? baseModelFamily, string? loraBaseFamily)
    {
        var baseNorm = LoraBaseFamilies.Normalize(baseModelFamily);
        var loraNorm = LoraBaseFamilies.Normalize(loraBaseFamily);
        return baseNorm is not null && loraNorm is not null && string.Equals(baseNorm, loraNorm, StringComparison.Ordinal);
    }

    /// <summary>Builds a clear diagnostic message when a LoRA does not match the selected base model.</summary>
    public static string MismatchMessage(string? loraName, string? loraBaseFamily, string? baseModelFamily)
    {
        var label = string.IsNullOrWhiteSpace(loraName) ? "LoRA" : $"LoRA '{loraName}'";
        var loraDisp = LoraBaseFamilies.DisplayName(LoraBaseFamilies.Normalize(loraBaseFamily) ?? loraBaseFamily);
        var baseDisp = LoraBaseFamilies.DisplayName(LoraBaseFamilies.Normalize(baseModelFamily) ?? baseModelFamily);
        return $"{label} targets {loraDisp} and cannot be used with a {baseDisp} base model.";
    }
}

/// <summary>Documented "Fast (Lightning)" speed preset for one base-model family.</summary>
public sealed record LightningPreset(
    string BaseFamily,
    string LoraCatalogueId,
    string DefaultFileName,
    int Steps,
    double CfgScale,
    string Sampler,
    double DefaultStrength,
    bool CommercialOk,
    string LicenceSpdx,
    string SourceUrl,
    string? Scheduler = null);

/// <summary>
/// Verified "Fast (Lightning)" speed presets per base-model family.
/// Every step and CFG value is taken from the official Hugging Face model card linked in <see cref="LightningPreset.SourceUrl"/>.
/// </summary>
public static class LightningPresets
{
    // Source: https://huggingface.co/ByteDance/SDXL-Lightning
    // Official 4-step LoRA (sdxl_lightning_4step_lora.safetensors): 4 inference steps, CFG disabled
    // (diffusers guidance_scale=0.0; in stable-diffusion.cpp cfg_scale=1.0 disables CFG), Euler sampler with sgm_uniform (trailing) schedule.
    // Licence: CreativeML Open RAIL++-M (https://huggingface.co/ByteDance/SDXL-Lightning/blob/main/LICENSE.md), commercial_ok = true.
    public static LightningPreset Sdxl { get; } = new(
        BaseFamily: LoraBaseFamilies.Sdxl,
        LoraCatalogueId: "sdxl-lightning-4step-lora",
        DefaultFileName: "sdxl_lightning_4step_lora.safetensors",
        Steps: 4,
        CfgScale: 1.0,
        Sampler: "euler",
        DefaultStrength: 1.0,
        CommercialOk: true,
        LicenceSpdx: "OpenRAIL++-M",
        SourceUrl: "https://huggingface.co/ByteDance/SDXL-Lightning",
        Scheduler: "sgm_uniform");

    // Source: https://huggingface.co/lightx2v/Wan2.2-Lightning
    // Official 4-step CFG-free distilled LoRA for Wan 2.2: 4 inference steps, CFG = 1.0 (CFG-free), Euler sampler.
    // Licence: Apache-2.0, commercial_ok = true.
    public static LightningPreset Wan22 { get; } = new(
        BaseFamily: LoraBaseFamilies.Wan22,
        LoraCatalogueId: "wan2.2-lightning-4step-lora",
        DefaultFileName: "Wan2.2-Lightning_I2V-A14B-4steps-lora_HIGH_fp16.safetensors",
        Steps: 4,
        CfgScale: 1.0,
        Sampler: "euler",
        DefaultStrength: 1.0,
        CommercialOk: true,
        LicenceSpdx: "Apache-2.0",
        SourceUrl: "https://huggingface.co/lightx2v/Wan2.2-Lightning");

    // Source: https://huggingface.co/lightx2v/Wan2.1-I2V-14B-480P-StepDistill-CfgDistill-Lightx2v
    // Official 4-step CFG-distilled LightX2V LoRA for Wan 2.1: 4 inference steps, CFG = 1.0 (CFG-free), Euler sampler.
    // Licence: Apache-2.0, commercial_ok = true.
    public static LightningPreset Wan21 { get; } = new(
        BaseFamily: LoraBaseFamilies.Wan21,
        LoraCatalogueId: "wan2.1-lightning-4step-lora",
        DefaultFileName: "Wan21_T2V_14B_lightx2v_cfg_step_distill_lora_rank32.safetensors",
        Steps: 4,
        CfgScale: 1.0,
        Sampler: "euler",
        DefaultStrength: 1.0,
        CommercialOk: true,
        LicenceSpdx: "Apache-2.0",
        SourceUrl: "https://huggingface.co/lightx2v/Wan2.1-I2V-14B-480P-StepDistill-CfgDistill-Lightx2v");

    // Source: https://huggingface.co/lightx2v/Qwen-Image-Lightning
    // Official 4-step LightX2V LoRA for Qwen-Image: 4 inference steps, CFG = 1.0 (true_cfg_scale=1.0), Euler sampler.
    // Licence: Qwen Research License (Non-Commercial) — Personal-build only, NEVER in Store builds!
    public static LightningPreset QwenImage { get; } = new(
        BaseFamily: LoraBaseFamilies.QwenImage,
        LoraCatalogueId: "qwen-image-lightning-4step-lora",
        DefaultFileName: "Qwen-Image-Lightning-4steps-V1.0.safetensors",
        Steps: 4,
        CfgScale: 1.0,
        Sampler: "euler",
        DefaultStrength: 1.0,
        CommercialOk: false,
        LicenceSpdx: "Qwen-Research",
        SourceUrl: "https://huggingface.co/lightx2v/Qwen-Image-Lightning");

    // ASSUMPTION: sd1.5, sd2, sd3, and flux do not have a verified official Lightning LoRA preset in this host;
    // their Lightning speed presets are intentionally left off.

    public static IReadOnlyList<LightningPreset> All { get; } = [Sdxl, Wan22, Wan21, QwenImage];

    /// <summary>
    /// Looks up the verified Lightning speed preset for a base-model family.
    /// When <paramref name="isStoreBuild"/> is true, non-commercial presets (such as Qwen-Image-Lightning) are excluded.
    /// </summary>
    public static bool TryGet(string? baseModelFamily, out LightningPreset? preset, bool isStoreBuild = false)
    {
        var norm = LoraBaseFamilies.Normalize(baseModelFamily);
        preset = norm is null
            ? null
            : All.FirstOrDefault(p => p.BaseFamily == norm && (!isStoreBuild || p.CommercialOk));
        return preset is not null;
    }

    /// <summary>Returns all presets allowed for the build flavour (Store builds exclude non-commercial entries).</summary>
    public static IReadOnlyList<LightningPreset> ForBuild(bool isStoreBuild) =>
        isStoreBuild ? All.Where(p => p.CommercialOk).ToList() : All;
}
