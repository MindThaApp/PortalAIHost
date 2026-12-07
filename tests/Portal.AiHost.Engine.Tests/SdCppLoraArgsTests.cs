using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine;

namespace Portal.AiHost.Engine.Tests;

public sealed class SdCppLoraArgsTests
{
    private const string OutImage = @"C:\work\gen_00000000000000000000000000000001\output.png";
    private const string OutVideo = @"C:\work\gen_00000000000000000000000000000001\output.avi";

    private static GenerationLaunch SdxlLaunch(params GenerationLora[] loras) => new()
    {
        Kind = "image",
        Family = GenerationFamilies.Sdxl,
        BaseModelFamily = LoraBaseFamilies.Sdxl,
        Components = [new(GenerationFileRoles.Model, @"C:\m\sdxl_base.safetensors", 1)],
        Prompt = "a sunlit mountain cabin",
        Width = 1024,
        Height = 1024,
        Steps = 4,
        Seed = 7,
        CfgScale = 1.0,
        Sampler = "euler",
        OutputPath = OutImage,
        Loras = loras,
    };

    private static GenerationLaunch Wan22Launch(params GenerationLora[] loras) => new()
    {
        Kind = "video",
        Family = GenerationFamilies.Wan,
        BaseModelFamily = LoraBaseFamilies.Wan22,
        Components =
        [
            new(GenerationFileRoles.HighNoise, @"C:\m\wan2.2_high.gguf", 1),
            new(GenerationFileRoles.Diffusion, @"C:\m\wan2.2_low.gguf", 1),
        ],
        Prompt = "ocean waves at dusk",
        Width = 832,
        Height = 480,
        Steps = 4,
        Seed = 11,
        CfgScale = 1.0,
        Sampler = "euler",
        Frames = 33,
        Fps = 16,
        OutputPath = OutVideo,
        Loras = loras,
    };

    private static string ValueOf(IReadOnlyList<string> args, string flag)
    {
        var i = args.ToList().IndexOf(flag);
        Assert.True(i >= 0 && i + 1 < args.Count, $"{flag} missing");
        return args[i + 1];
    }

    [Fact]
    public void SingleLoraPassesLoraModelDirAndPromptTag()
    {
        var launch = SdxlLaunch(new GenerationLora(@"C:\loras\sdxl_lightning_4step_lora.safetensors", 1.0, LoraBaseFamilies.Sdxl));
        var args = SdCppArgs.Build(launch);

        Assert.Equal(@"C:\loras", ValueOf(args, "--lora-model-dir"));
        Assert.Equal("a sunlit mountain cabin <lora:sdxl_lightning_4step_lora:1>", ValueOf(args, "-p"));
    }

    [Fact]
    public void MultipleLorasInNestedFoldersUseCommonRootAndRelativeStems()
    {
        var launch = SdxlLaunch(
            new GenerationLora(@"C:\loras\sdxl\sdxl_lightning_4step_lora.safetensors", 1.0, LoraBaseFamilies.Sdxl),
            new GenerationLora(@"C:\loras\styles\watercolor.safetensors", 0.75, LoraBaseFamilies.Sdxl));
        var args = SdCppArgs.Build(launch);

        Assert.Equal(@"C:\loras", ValueOf(args, "--lora-model-dir"));
        Assert.Equal(
            "a sunlit mountain cabin <lora:sdxl/sdxl_lightning_4step_lora:1> <lora:styles/watercolor:0.75>",
            ValueOf(args, "-p"));
    }

    [Fact]
    public void MismatchedBaseModelPairsAreBlocked()
    {
        // SDXL LoRA on Wan 2.2 base model
        var sdxlOnWan22 = Wan22Launch(new GenerationLora(@"C:\loras\sdxl_lightning_4step_lora.safetensors", 1.0, LoraBaseFamilies.Sdxl, "SDXL Lightning"));
        var ex1 = Assert.Throws<ArgumentException>(() => SdCppArgs.Build(sdxlOnWan22));
        Assert.Contains("SDXL", ex1.Message, StringComparison.Ordinal);
        Assert.Contains("Wan 2.2", ex1.Message, StringComparison.Ordinal);

        // Wan 2.1 LoRA on Wan 2.2 base model
        var wan21OnWan22 = Wan22Launch(new GenerationLora(@"C:\loras\wan21_light.safetensors", 1.0, LoraBaseFamilies.Wan21, "Wan 2.1 Light"));
        var ex2 = Assert.Throws<ArgumentException>(() => SdCppArgs.Build(wan21OnWan22));
        Assert.Contains("Wan 2.1", ex2.Message, StringComparison.Ordinal);
        Assert.Contains("Wan 2.2", ex2.Message, StringComparison.Ordinal);

        // Qwen-Image LoRA on SDXL base model
        var qwenOnSdxl = SdxlLaunch(new GenerationLora(@"C:\loras\qwen_light.safetensors", 1.0, LoraBaseFamilies.QwenImage));
        Assert.Throws<ArgumentException>(() => SdCppArgs.Build(qwenOnSdxl));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void ValidStrengthBoundsAreAccepted(double strength)
    {
        var launch = SdxlLaunch(new GenerationLora(@"C:\loras\style.safetensors", strength, LoraBaseFamilies.Sdxl));
        var args = SdCppArgs.Build(launch);
        Assert.Contains("--lora-model-dir", args);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(2.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void OutOfRangeStrengthIsRejected(double strength)
    {
        var launch = SdxlLaunch(new GenerationLora(@"C:\loras\style.safetensors", strength, LoraBaseFamilies.Sdxl));
        Assert.Throws<ArgumentException>(() => SdCppArgs.Build(launch));
    }

    [Fact]
    public void ExtraArgsCannotOverrideLoraModelDir()
    {
        var launch = SdxlLaunch();
        Assert.Throws<ArgumentException>(() =>
            SdCppArgs.Build(launch, new SdCppOptions { ExtraArgs = ["--lora-model-dir", @"C:\evil"] }));
    }
}
