using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Planning;

namespace Portal.AiHost.Core.Tests.Models;

/// <summary>The generation planner (docs/media-and-agents-plan.md 6.3 and 6.4).</summary>
public sealed class GenerationPlannerTests
{
    private const long GiB = 1L << 30;
    private const long MiB = 1L << 20;

    private static MemoryBudget Budget(long ramGb, double vramGb, bool gpu = true) =>
        new(ramGb * GiB, gpu ? new GpuProfile("AMD Radeon RX 6600", "amd", "0x1", "31.0", 8 * GiB, 0) : null,
            gpu ? (long)(vramGb * GiB) : 0, false, 250e9);

    private static GenerationNeeds Wan13(long diffusion = 1400 * MiB) => GenerationPlanner.Estimate(
    [
        new(GenerationFileRoles.Diffusion, @"C:\m\wan.gguf", diffusion),
        new(GenerationFileRoles.T5xxl, @"C:\m\umt5.gguf", 6 * GiB),
        new(GenerationFileRoles.Vae, @"C:\m\vae.safetensors", 250 * MiB),
    ], GenerationFamilies.Wan, video: true, 832, 480, 33);

    private static GenerationNeeds Wan22(long diffusion) => GenerationPlanner.Estimate(
    [
        new(GenerationFileRoles.Diffusion, @"C:\m\Wan2.2-TI2V-5B.gguf", diffusion),
        new(GenerationFileRoles.T5xxl, @"C:\m\umt5-xxl-encoder-Q4_K_M.gguf", 3_655_145_312),
        new(GenerationFileRoles.Vae, @"C:\m\Wan2.2_VAE.safetensors", 1_409_400_960),
    ], GenerationFamilies.Wan, video: true, 832, 480, 33);

    [Theory]
    [InlineData("amd", false)]
    [InlineData("nvidia", true)]
    public void FlashAttention_IsOffOnAmdCards_AndOnElsewhere(string vendor, bool expected)
    {
        var budget = new MemoryBudget(16 * GiB, new GpuProfile("Card", vendor, "0x1", "31.0", 12 * GiB, 0), 11 * GiB, false, 250e9);
        var plan = GenerationPlanner.Plan(Wan13(), budget, "auto", gpuBuild: true, 832 * 480, minVramBytes: 8 * GiB);
        Assert.True(plan.Fits);
        Assert.Equal(expected, plan.Placement!.FlashAttention);
    }

    [Fact]
    public void A_Card_Sold_As_8Gb_Meets_An_8Gb_Minimum_But_A_6Gb_Card_Does_Not()
    {
        var rx6600 = new MemoryBudget(16 * GiB, new GpuProfile("AMD Radeon RX 6600", "amd", "0x1", "31.0", 8_541_929_472, 0), 7 * GiB, false, 250e9);
        Assert.True(GenerationPlanner.Plan(Wan13(), rx6600, "auto", gpuBuild: true, 832 * 480, minVramBytes: 8 * GiB).Fits);

        var rx6500 = new MemoryBudget(16 * GiB, new GpuProfile("AMD Radeon RX 6500 XT", "amd", "0x1", "31.0", 4L * GiB, 0), 3 * GiB, false, 250e9);
        var small = GenerationPlanner.Plan(Wan13(), rx6500, "auto", gpuBuild: true, 832 * 480, minVramBytes: 8 * GiB);
        Assert.False(small.Fits);
        Assert.Contains("at least 8", small.Reason);
    }

    [Fact]
    public void Wan22FiveBCompactFitsA6GbCardByStreamingAndAn8GbCardWithoutStreaming()
    {
        // Q4_K_M diffusion file: 3,433,116,000 bytes. A 6 GB card leaves about 5 GiB of budget.
        var small = GenerationPlanner.Plan(Wan22(3_433_116_000), Budget(16, 5.0), "auto", gpuBuild: true, 832 * 480, minVramBytes: 6 * GiB);
        Assert.True(small.Fits);
        Assert.True(small.Placement!.OffloadToCpu && small.Placement.ClipOnCpu && small.Placement.VaeOnCpu);
        Assert.Equal(["text_encoder", "vae", "weights"], small.OnCpu);
        Assert.True(small.GpuBytes <= (long)(5.0 * GiB));

        var mid = GenerationPlanner.Plan(Wan22(3_433_116_000), Budget(16, 6.7), "auto", gpuBuild: true, 832 * 480, minVramBytes: 6 * GiB);
        Assert.True(mid.Fits);
        Assert.False(mid.Placement!.OffloadToCpu);
    }

    [Fact]
    public void Wan22FiveBDoesNotFitA2GbBudgetOrASmallSystemMemory()
    {
        var tiny = GenerationPlanner.Plan(Wan22(3_433_116_000), Budget(16, 2.0), "auto", gpuBuild: true, 832 * 480);
        Assert.False(tiny.Fits);
        var noRam = GenerationPlanner.Plan(Wan22(3_433_116_000), Budget(6, 5.0), "auto", gpuBuild: true, 832 * 480, minVramBytes: 6 * GiB);
        Assert.False(noRam.Fits);
    }

    [Fact]
    public void ASmallPictureModelRunsWhollyOnTheCard()
    {
        var needs = GenerationPlanner.Estimate([new(GenerationFileRoles.Model, @"C:\m\sd15.safetensors", 2 * GiB)],
            GenerationFamilies.Sd15, video: false, 512, 512, 1);
        Assert.True(needs.EncoderBytes > 0 && needs.VaeBytes > 0, "a whole checkpoint is split by family");
        Assert.Equal(2 * GiB, needs.WeightsBytes);
        var plan = GenerationPlanner.Plan(needs, Budget(40, 6.7), "auto", gpuBuild: true, 512 * 512);
        Assert.True(plan.Fits);
        Assert.Equal("vulkan", plan.Placement!.Backend);
        Assert.False(plan.Placement.ClipOnCpu || plan.Placement.VaeOnCpu || plan.Placement.OffloadToCpu || plan.Placement.VaeTiling);
        Assert.False(plan.Placement.FlashAttention); // the budget's card is an AMD one
        Assert.Empty(plan.OnCpu);
    }

    [Fact]
    public void Wan13OnAn8GbCardMovesTheTextEncoderToTheProcessor()
    {
        var plan = GenerationPlanner.Plan(Wan13(), Budget(40, 6.7), "auto", gpuBuild: true, 832 * 480);
        Assert.True(plan.Fits);
        var p = plan.Placement!;
        Assert.Equal("vulkan", p.Backend);
        Assert.True(p.ClipOnCpu);
        Assert.False(p.OffloadToCpu);
        Assert.True(p.VaeTiling && !p.FlashAttention); // AMD card
        Assert.Equal(["text_encoder"], plan.OnCpu);
        Assert.True(plan.GpuBytes <= (long)(6.7 * GiB));
        Assert.True(plan.CpuBytes >= 6 * GiB);
    }

    [Fact]
    public void ABigVideoModelUsesOffloadAndNeverFallsBackToTheProcessor()
    {
        var plan = GenerationPlanner.Plan(Wan13(10 * GiB), Budget(40, 6.7), "auto", gpuBuild: true, 832 * 480);
        Assert.True(plan.Fits);
        Assert.True(plan.Placement!.OffloadToCpu);
        Assert.Contains("weights", plan.OnCpu);

        var tooBig = GenerationPlanner.Plan(Wan13(30 * GiB), Budget(40, 6.7), "auto", gpuBuild: true, 832 * 480);
        Assert.False(tooBig.Fits);
        Assert.Null(tooBig.Placement);

        var noCard = GenerationPlanner.Plan(Wan13(), Budget(40, 0, gpu: false), "auto", gpuBuild: true, 832 * 480);
        Assert.False(noCard.Fits);
        Assert.Contains("graphics card", noCard.Reason, StringComparison.Ordinal);

        // Only when the user chose the processor does video run there.
        var chosen = GenerationPlanner.Plan(Wan13(), Budget(40, 6.7), "cpu", gpuBuild: true, 832 * 480);
        Assert.True(chosen.Fits);
        Assert.Equal("cpu", chosen.Placement!.Backend);
    }

    [Fact]
    public void PicturesFallBackToTheProcessorWhenTheCardOrItsBuildIsMissing()
    {
        var needs = GenerationPlanner.Estimate([new(GenerationFileRoles.Model, @"C:\m\sdxl.safetensors", 7 * GiB)],
            GenerationFamilies.Sdxl, video: false, 1024, 1024, 1);
        var noBuild = GenerationPlanner.Plan(needs, Budget(40, 6.7), "auto", gpuBuild: false, 1024 * 1024);
        Assert.Equal("cpu", noBuild.Placement!.Backend);
        Assert.Equal(0, noBuild.GpuBytes);

        var noRam = GenerationPlanner.Plan(needs, Budget(4, 0, gpu: false), "auto", gpuBuild: true, 1024 * 1024);
        Assert.False(noRam.Fits);
    }

    [Fact]
    public void ComputeGrowsWithSizeAndFramesAndHonoursTheCatalogue()
    {
        var file = new GenerationComponent(GenerationFileRoles.Model, @"C:\m\sd15.safetensors", 2 * GiB);
        var small = GenerationPlanner.Estimate([file], GenerationFamilies.Sd15, false, 512, 512, 1);
        var large = GenerationPlanner.Estimate([file], GenerationFamilies.Sd15, false, 1024, 1024, 1);
        Assert.True(large.ComputeBytes > small.ComputeBytes);
        var fromCatalogue = GenerationPlanner.Estimate([file], GenerationFamilies.Sd15, false, 1024, 1024, 1, 8 * GiB, 512 * 512);
        Assert.Equal(32 * GiB, fromCatalogue.ComputeBytes); // 8 GB at 512x512, four times the pixels
        Assert.True(Wan13().ComputeBytes < GenerationPlanner.Estimate(
            [new(GenerationFileRoles.Diffusion, @"C:\m\wan.gguf", 1)], GenerationFamilies.Wan, true, 832, 480, 81).ComputeBytes);
    }

    [Fact]
    public void CpuVaeDecodeCountsAbout7_4GbRamWhenVaeRunsOnProcessor()
    {
        // FLUX-style 1024x1024 layout: diffusion ~6.41 GiB, T5+CLIP ~9.34 GiB, VAE ~0.31 GiB.
        GenerationComponent[] files =
        [
            new(GenerationFileRoles.Diffusion, @"C:\m\flux-diff.gguf", 6_884_606_880),
            new(GenerationFileRoles.ClipL, @"C:\m\clip_l.safetensors", 246_144_152),
            new(GenerationFileRoles.T5xxl, @"C:\m\t5xxl.safetensors", 9_787_841_024),
            new(GenerationFileRoles.Vae, @"C:\m\ae.safetensors", 335_304_388),
        ];
        var needs = GenerationPlanner.Estimate(files, GenerationFamilies.Flux, video: false, 1024, 1024, 1);

        // Option 2 (ClipOnCpu, VAE stays on GPU): ~9.34 GiB + 512 MiB; must NOT add the 7.4 GB CPU decode cost.
        var clipOnlyCpu = GenerationPlanner.Plan(needs, Budget(64, 10.0), "auto", gpuBuild: true, 1024 * 1024, minVramBytes: 8 * GiB);
        Assert.True(clipOnlyCpu.Fits);
        Assert.True(clipOnlyCpu.Placement!.ClipOnCpu);
        Assert.False(clipOnlyCpu.Placement.VaeOnCpu);
        Assert.Equal(needs.EncoderBytes + GenerationPlanner.ProcessOverheadBytes, clipOnlyCpu.CpuBytes);

        // Option 4 (OffloadToCpu + ClipOnCpu + VaeOnCpu) on an 8 GB card (~5.7 GiB VRAM budget):
        // must add ~7.4 GB RAM for 1024 px VAE decode on the processor.
        var vaeOnCpu = GenerationPlanner.Plan(needs, Budget(64, 5.7), "auto", gpuBuild: true, 1024 * 1024, minVramBytes: 8 * GiB);
        Assert.True(vaeOnCpu.Fits);
        Assert.True(vaeOnCpu.Placement!.VaeOnCpu);
        Assert.True(vaeOnCpu.CpuBytes >= needs.WeightsBytes + GenerationPlanner.ProcessOverheadBytes + 7_400_000_000L,
            $"Expected CpuBytes >= weights + overhead + 7.4 GB, got {vaeOnCpu.CpuBytes}");

        // 8 GB card + 32 GB typical RAM budget (~19.2 GiB): must refuse because ~25.2 GB > 19.2 GiB.
        var tooTightRam = GenerationPlanner.Plan(needs, Budget(19, 5.7), "auto", gpuBuild: true, 1024 * 1024, minVramBytes: 8 * GiB);
        Assert.False(tooTightRam.Fits);

        // Processor-only 1024x1024 run also runs VAE decode on CPU and counts ~7.4 GB RAM.
        var cpuOnly = GenerationPlanner.Plan(needs, Budget(64, 0, gpu: false), "cpu", gpuBuild: true, 1024 * 1024);
        Assert.True(cpuOnly.Fits);
        Assert.True(cpuOnly.CpuBytes >= needs.WeightsBytes + needs.ComputeBytes + GenerationPlanner.ProcessOverheadBytes + 7_400_000_000L);
    }
}

/// <summary>The host-owned output folder: unique names, never overwrite, deletes only its own partial files.</summary>
public sealed class GenerationOutputFolderTests : IDisposable
{
    private readonly TestRoot _root = new();

    public void Dispose() => _root.Dispose();

    private const string Job = "gen_0123456789abcdef0123456789abcdef";

    [Fact]
    public void PublishNeverReplacesAFileAndKeepsTheOriginal()
    {
        var output = new GenerationOutputFolder(Path.Combine(_root.Path, "generated"));
        var created = new DateTimeOffset(2026, 11, 27, 14, 3, 22, TimeSpan.Zero);

        var work1 = output.CreateWorkFolder(Job);
        var partial1 = GenerationOutputFolder.PartialPath(work1, ".png");
        File.WriteAllText(partial1, "first");
        var first = output.Publish(partial1, "image", Job, created);

        // Same job id and time (as if repeated): the second file gets a new name, the first stays as it was.
        Directory.Delete(work1);
        var work2 = output.CreateWorkFolder(Job);
        var partial2 = GenerationOutputFolder.PartialPath(work2, ".png");
        File.WriteAllText(partial2, "second");
        var second = output.Publish(partial2, "image", Job, created);

        Assert.NotEqual(first, second);
        Assert.EndsWith(" (2).png", second, StringComparison.Ordinal);
        Assert.Equal("first", File.ReadAllText(first));
        Assert.Equal("second", File.ReadAllText(second));
        Assert.False(File.Exists(partial2));
        Assert.Equal(output.FinishedFolder("image"), Path.GetDirectoryName(first));
        Assert.True(File.Exists(Path.Combine(output.Root, GenerationOutputFolder.MarkerName)));
    }

    [Fact]
    public void OnlyTheJobsOwnFilesAreEverDeleted()
    {
        var output = new GenerationOutputFolder(Path.Combine(_root.Path, "generated"));
        var work = output.CreateWorkFolder(Job);
        var partial = GenerationOutputFolder.PartialPath(work, ".avi");
        File.WriteAllText(partial, "partial");
        File.WriteAllText(GenerationOutputFolder.PreviewPath(work), "preview");
        var stray = Path.Combine(work, "something-else.txt");
        File.WriteAllText(stray, "not ours");
        var finished = output.FinishedFolder("video");
        Directory.CreateDirectory(finished);
        var kept = Path.Combine(finished, "earlier.avi");
        File.WriteAllText(kept, "earlier");

        output.DeletePartial(partial);
        output.CleanWorkFolder(work);
        Assert.False(File.Exists(partial));
        Assert.True(File.Exists(stray), "an unknown file is never deleted");
        Assert.True(Directory.Exists(work), "a folder that is not empty stays");
        Assert.Equal("earlier", File.ReadAllText(kept));

        // Paths outside a work folder, or not the fixed partial name, are refused.
        Assert.Throws<InvalidOperationException>(() => output.DeletePartial(kept));
        Assert.Throws<InvalidOperationException>(() => output.DeletePartial(stray));
        Assert.Throws<InvalidOperationException>(() => output.CleanWorkFolder(finished));
        Assert.Throws<ArgumentException>(() => output.CreateWorkFolder("..\\escape"));
        Assert.Throws<IOException>(() => output.CreateWorkFolder(Job));
    }

    private static string Id(int n) => "gen_" + n.ToString("x32", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void TheStartSweepNeverDeletesAFinishedOrDoubtfulOutput()
    {
        var output = new GenerationOutputFolder(Path.Combine(_root.Path, "generated"));
        string Leftover(int n, string? state, string ext, string content)
        {
            var work = output.CreateWorkFolder(Id(n));
            if (state is not null)
            {
                output.MarkState(work, state);
            }

            File.WriteAllText(GenerationOutputFolder.PartialPath(work, ext), content);
            return work;
        }

        Leftover(1, GenerationOutputFolder.StateFinished, ".avi", "a finished clip");
        Leftover(2, GenerationOutputFolder.StateRunning, ".png", "half a picture");
        Leftover(3, GenerationOutputFolder.StateCancelled, ".png", "cancelled");
        Leftover(4, null, ".png", "no marker");
        Leftover(5, GenerationOutputFolder.StateFailed, ".png", "failed run");
        Leftover(6, GenerationOutputFolder.StateFinished, ".png", "");
        var init = output.CreateWorkFolder(Id(7));
        output.WriteInitImage(init, [0x89, 0x50, 0x4E, 0x47], ".png");
        var foreign = Path.Combine(output.WorkRoot, "not-a-job");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "output.png"), "keep");

        var result = output.SweepStaleWork();
        Assert.Equal(7, result.Folders);
        Assert.Equal(1, result.DeletedPartials);

        // Finished and not empty: published under a unique name in the finished folder.
        var clip = Assert.Single(result.Published);
        Assert.Equal(output.FinishedFolder("video"), Path.GetDirectoryName(clip));
        Assert.Equal("a finished clip", File.ReadAllText(clip));

        // Running when the Host stopped, no marker, failed, or finished but empty: kept in recovered.
        Assert.Equal(4, result.Recovered.Count);
        Assert.All(result.Recovered, r => Assert.Equal(Path.Combine(output.Root, GenerationOutputFolder.RecoveredFolderName), Path.GetDirectoryName(r)));
        Assert.Equal(["", "failed run", "half a picture", "no marker"], result.Recovered.Select(File.ReadAllText).Order());

        Assert.DoesNotContain(Directory.GetDirectories(output.WorkRoot), d => Path.GetFileName(d).StartsWith("gen_", StringComparison.Ordinal));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(foreign, "output.png")));

        // A recovered name that exists already is never replaced.
        Leftover(4, null, ".png", "second leftover of job 4");
        var again = output.SweepStaleWork();
        Assert.EndsWith(" (2).png", Assert.Single(again.Recovered), StringComparison.Ordinal);
        Assert.Equal("no marker", File.ReadAllText(Path.Combine(output.Root, GenerationOutputFolder.RecoveredFolderName, Id(4) + ".png")));
    }
}
