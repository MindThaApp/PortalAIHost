using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine;

namespace Portal.AiHost.Engine.Tests;

public class SplitGgufLaunchTests
{
    [Fact]
    public void BuildArgsAlwaysPassesPartOneEvenWhenModelFilesAreOutOfOrder()
    {
        var ep = new EngineEndpoint(45124, "secret");
        var spec = new EngineLaunchSpec
        {
            ModelId = "split-model",
            ModelFiles =
            [
                @"C:\models\qwen-00003-of-00003.gguf",
                @"C:\models\qwen-00002-of-00003.gguf",
                @"C:\models\qwen-00001-of-00003.GGUF",
            ],
            Placement = new Placement { Backend = "cpu", GpuLayers = 0, ContextTokens = 4096, ParallelSlots = 1 },
        };

        var args = LlamaServerArgs.Build(spec, ep).ToList();
        var modelFlagIndex = args.IndexOf("-m");
        Assert.True(modelFlagIndex >= 0);
        Assert.Equal(@"C:\models\qwen-00001-of-00003.GGUF", args[modelFlagIndex + 1]);
    }

    [Fact]
    public async Task SupervisorFailsBeforeSpawningWhenShardTwoOrOneIsMissing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "split-launch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p1 = Path.Combine(dir, "phi-00001-of-00003.gguf");
            var p2 = Path.Combine(dir, "phi-00002-of-00003.gguf");
            var p3 = Path.Combine(dir, "phi-00003-of-00003.gguf");
            File.WriteAllBytes(p1, new byte[64]);
            File.WriteAllBytes(p3, new byte[64]);

            var adapter = new StubAdapter();
            var marks = new Hardware.FlavourMarks();
            await using var sup = new EngineSupervisor(ModelKinds.Chat, adapter, Stub.Options(
                resolve: (_, forceCpu) => new EngineBinary(forceCpu ? RuntimeProbe.Cpu : RuntimeProbe.Vulkan, Stub.Exe),
                marks: marks));

            // Shard 2 missing -> "Part 2 of 3 missing" without spawning engine or marking Vulkan bad.
            var specMissingTwo = new EngineLaunchSpec
            {
                ModelId = "phi-split",
                ModelFiles = [p1, p2, p3],
                Placement = new Placement { Backend = "vulkan", GpuLayers = 10, ContextTokens = 1024 },
            };

            var exTwo = await Assert.ThrowsAsync<EngineException>(() => sup.StartAsync(specMissingTwo, CancellationToken.None));
            Assert.Equal(ErrorCodes.ModelNotInstalled, exTwo.ErrorCode);
            Assert.Equal("Part 2 of 3 missing", exTwo.Message);
            Assert.Equal(0, adapter.Launches);
            Assert.False(marks.IsBad(RuntimeProbe.Vulkan, "b1", null));

            // Restore shard 2 and delete shard 1 -> "Part 1 of 3 missing" without spawning engine.
            File.WriteAllBytes(p2, new byte[64]);
            File.Delete(p1);
            var exOne = await Assert.ThrowsAsync<EngineException>(() => sup.StartAsync(specMissingTwo, CancellationToken.None));
            Assert.Equal(ErrorCodes.ModelNotInstalled, exOne.ErrorCode);
            Assert.Equal("Part 1 of 3 missing", exOne.Message);
            Assert.Equal(0, adapter.Launches);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
