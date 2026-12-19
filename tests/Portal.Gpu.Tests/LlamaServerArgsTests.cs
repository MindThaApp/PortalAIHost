namespace Portal.Gpu.Tests;

public sealed class LlamaServerArgsTests
{
    private static LlamaServerLaunch Valid(int ngl = 99) => new("C:\\models\\m.gguf", 8080, 8192, ngl);

    private static string After(IReadOnlyList<string> args, string flag) => args[args.ToList().IndexOf(flag) + 1];

    [Fact]
    public void Valid_HasCoreFlags()
    {
        var a = LlamaServerArgs.Build(Valid());
        Assert.Equal("127.0.0.1", After(a, "--host"));
        Assert.Equal("8080", After(a, "--port"));
        Assert.Equal("C:\\models\\m.gguf", After(a, "-m"));
        Assert.Equal("8192", After(a, "-c"));
        Assert.Equal("99", After(a, "-ngl"));
        Assert.Equal("1", After(a, "-np"));
        Assert.DoesNotContain("--flash-attn", a);
        Assert.DoesNotContain("--mmproj", a);
        Assert.DoesNotContain("--jinja", a);
    }

    [Fact]
    public void OptionalFlags_AreAdded()
    {
        var a = LlamaServerArgs.Build(Valid() with { FlashAttention = true, Jinja = true, MmprojPath = "p.gguf", Slots = 4 });
        Assert.Contains("--flash-attn", a);
        Assert.Contains("--jinja", a);
        Assert.Equal("p.gguf", After(a, "--mmproj"));
        Assert.Equal("4", After(a, "-np"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    [InlineData(-1)]
    public void BadPort_Throws(int port) =>
        Assert.Throws<ArgumentException>(() => LlamaServerArgs.Build(Valid() with { Port = port }));

    [Theory]
    [InlineData(511)]
    [InlineData(262145)]
    public void BadContext_Throws(int ctx) =>
        Assert.Throws<ArgumentException>(() => LlamaServerArgs.Build(Valid() with { ContextSize = ctx }));

    [Theory]
    [InlineData("192.168.1.5")]
    [InlineData("example.com")]
    [InlineData("")]
    public void NonLoopbackHost_Throws(string host) =>
        Assert.Throws<ArgumentException>(() => LlamaServerArgs.Build(Valid() with { Host = host }));

    [Fact]
    public void EveryInterfaceAddress_Throws() =>
        Assert.Throws<ArgumentException>(() => LlamaServerArgs.Build(Valid() with { Host = string.Join('.', 0, 0, 0, 0) }));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("localhost")]
    public void LoopbackHost_Passes(string host) =>
        Assert.Equal(host, After(LlamaServerArgs.Build(Valid() with { Host = host }), "--host"));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a\nb.gguf")]
    [InlineData("a\0b.gguf")]
    public void BadModelPath_Throws(string path) =>
        Assert.Throws<ArgumentException>(() => LlamaServerArgs.Build(Valid() with { ModelPath = path }));

    [Fact]
    public void ControlCharacterInMmproj_Throws() =>
        Assert.Throws<ArgumentException>(() => LlamaServerArgs.Build(Valid() with { MmprojPath = "x\ty" }));

    [Fact]
    public void FullOffload_UsesAllLayers()
    {
        var choice = new GpuRunnerChoice(GpuRunner.Vulkan, GpuTestData.Rtx3070, GpuChoiceReason.NvidiaVulkanFallback);
        var size = new GpuModelSize(8, "Q4_K_M", true, 8192);
        var l = LlamaServerLaunch.ForAdapter(choice, size, "m.gguf", 8080, totalLayers: 33);
        Assert.Equal(LlamaServerLaunch.AllLayers, l.GpuLayers);
        Assert.Equal(8192, l.ContextSize);
    }

    [Fact]
    public void PartialOffload_UsesVramShare()
    {
        var choice = new GpuRunnerChoice(GpuRunner.Vulkan, GpuTestData.Rtx3070, GpuChoiceReason.OtherVulkan);
        var size = new GpuModelSize(14, "Q4_K_M", false, 4096);
        var l = LlamaServerLaunch.ForAdapter(choice, size, "m.gguf", 8080, totalLayers: 40, vramShare: 0.5, contextSize: 2048);
        Assert.Equal(20, l.GpuLayers);
        Assert.Equal(2048, l.ContextSize);
        Assert.Equal("20", After(LlamaServerArgs.Build(l), "-ngl"));
    }

    [Fact]
    public void PartialOffload_UnknownLayers_IsZero()
    {
        var choice = new GpuRunnerChoice(GpuRunner.Vulkan, null, GpuChoiceReason.OtherVulkan);
        var l = LlamaServerLaunch.ForAdapter(choice, new GpuModelSize(3, "Q4_K_M", false, 4096), "m.gguf", 8080);
        Assert.Equal(0, l.GpuLayers);
    }

    [Fact]
    public void CpuRunner_UsesZeroLayers()
    {
        var choice = new GpuRunnerChoice(GpuRunner.Cpu, null, GpuChoiceReason.NoAdapter);
        var size = GpuModelSizing.Recommend(GpuRunner.Cpu, 0);
        var l = LlamaServerLaunch.ForAdapter(choice, size, "m.gguf", 8080, flashAttention: true);
        Assert.Equal("0", After(LlamaServerArgs.Build(l), "-ngl"));
        Assert.False(l.FlashAttention);
    }
}
