using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.PromptCache;
using Portal.AiHost.Engine;
using Xunit;

namespace Portal.AiHost.Engine.Tests;

public sealed class LlamaServerAdapterPromptCacheTests
{
    [Fact]
    public void BuildArgs_wires_PromptCachePolicy_SlotSaveDirectory_when_configured_and_supported()
    {
        var adapter = new LlamaServerAdapter();
        var dataRoot = Path.Combine(Path.GetTempPath(), "pah-engine-pc");
        var spec = new EngineLaunchSpec
        {
            ModelId = "qwen/2.5:7b",
            ModelFiles = [@"C:\models\qwen.gguf"],
            PromptCacheDataDirectory = dataRoot,
        };
        var endpoint = new EngineEndpoint(18080, "tok");

        var args = adapter.BuildArgs(spec, endpoint, capabilities: null);
        var idx = args.ToList().IndexOf("--slot-save-path");
        Assert.True(idx >= 0, "Expected --slot-save-path in llama-server args.");
        Assert.Equal(PromptCachePolicy.SlotSaveDirectory(dataRoot, spec.ModelId), args[idx + 1]);
    }

    [Fact]
    public void BuildArgs_makes_the_slot_save_folder_because_llama_server_needs_it_to_exist()
    {
        var adapter = new LlamaServerAdapter();
        var dataRoot = Path.Combine(Path.GetTempPath(), "pah-engine-pc-" + Guid.NewGuid().ToString("N"));
        try
        {
            var spec = new EngineLaunchSpec { ModelId = "qwen-7b", ModelFiles = [@"C:\models\qwen.gguf"], PromptCacheDataDirectory = dataRoot };
            var args = adapter.BuildArgs(spec, new EngineEndpoint(18080, "tok"), capabilities: null);
            var idx = args.ToList().IndexOf("--slot-save-path");
            Assert.True(idx >= 0);
            Assert.True(Directory.Exists(args[idx + 1]));
        }
        finally
        {
            if (Directory.Exists(dataRoot)) Directory.Delete(dataRoot, true); // the test's own temp folder
        }
    }

    [Fact]
    public void BuildArgs_omits_slot_save_path_when_not_configured()
    {
        var adapter = new LlamaServerAdapter();
        var spec = new EngineLaunchSpec
        {
            ModelId = "qwen-7b",
            ModelFiles = [@"C:\models\qwen.gguf"],
        };
        var endpoint = new EngineEndpoint(18080, "tok");

        var args = adapter.BuildArgs(spec, endpoint, capabilities: null);
        Assert.DoesNotContain("--slot-save-path", args);
    }
}
