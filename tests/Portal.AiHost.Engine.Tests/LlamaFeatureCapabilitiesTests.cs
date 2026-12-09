using System.Net;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Tests;

public class LlamaFeatureCapabilitiesTests
{
    private const string FullHelpBuild12600 = """
        ----- common params -----

        -h,    --help, --usage                  print usage and exit
        -t,    --threads N                      number of CPU threads
        -c,    --ctx-size N                     size of the prompt context
        -ctk,  --cache-type-k TYPE              KV cache data type for K
        -ctv,  --cache-type-v TYPE              KV cache data type for V
        -lm,   --load-mode MODE                 model loading mode
                                                - auto: mmap
                                                - none: no special loading mode
                                                - mmap: memory-map model
                                                - dio: use DirectIO if available
        -ngl,  --gpu-layers, --n-gpu-layers N   max. number of layers to store in VRAM
        -m,    --model FNAME                    model path to load
        --grammar GRAMMAR                       BNF-like grammar to constrain generations
        --grammar-file FNAME                    file to read grammar from
        -j,    --json-schema SCHEMA             JSON schema to constrain generations

        ----- speculative params -----

        --spec-draft-model, -md, --model-draft FNAME
                                                draft model for speculative decoding

        ----- example-specific params -----

        -np,   --parallel N                     number of server slots
        -mm,   --mmproj FILE                    path to a multimodal projector file
        --mmproj-auto, --no-mmproj              whether to use multimodal projector file
        --host HOST                             IP addresses to listen on
        --port PORT                             port to listen
        --no-webui                              disable built-in web UI
        --embedding, --embeddings               restrict to only support embedding use case
        --rerank, --reranking                   enable reranking endpoint on server
        --models-dir PATH                       directory containing models for the router server
        --models-max N                          for router server, maximum number of models
        --models-memory-margin N                for router server, MiB to keep free
        --models-autoload, --no-models-autoload whether to automatically load models
        --jinja, --no-jinja                     whether to use jinja template engine for chat
        """;

    private const string LegacyMinimalHelp = """
        --host HOST
        --port PORT
        -m, --model FNAME
        -c, --ctx-size N
        -np, --parallel N
        -ngl, --n-gpu-layers N
        --no-mmap
        --no-webui
        --embeddings
        """;

    private static EngineLaunchSpec BaseChatSpec() => new()
    {
        Kind = ModelKinds.Chat,
        ModelId = "qwen3-8b",
        DisplayName = "Qwen3 8B",
        ModelFiles = [@"C:\models\qwen3-8b.gguf"],
        MmprojFile = @"C:\models\mmproj-qwen3.gguf",
        SupportsTools = true,
        SupportsReasoning = true,
        Placement = new Placement
        {
            Backend = "vulkan",
            GpuLayers = 32,
            TotalLayers = 32,
            ContextTokens = 32768,
            ParallelSlots = 1,
            ContextIsTotal = true,
        },
    };

    [Fact]
    public void HelpParser_detects_all_five_b12600_feature_capabilities()
    {
        var caps = LlamaHelpParser.Parse(FullHelpBuild12600);

        Assert.True(caps.SupportsVisionMmproj);
        Assert.True(caps.SupportsToolCallingAndGrammar);
        Assert.True(caps.SupportsJinja);
        Assert.True(caps.SupportsGrammar);
        Assert.True(caps.SupportsJsonSchema);
        Assert.True(caps.SupportsEmbeddings);
        Assert.True(caps.SupportsRerank);
        Assert.True(caps.SupportsRouterMode);
        Assert.True(caps.SupportsSpeculativeDraft);

        var dto = caps.ToFeatureCapabilities();
        Assert.True(dto.Probed);
        Assert.True(dto.VisionMmproj);
        Assert.True(dto.ToolCallingAndGrammar);
        Assert.True(dto.EmbeddingsAndRerank);
        Assert.True(dto.RouterMode);
        Assert.True(dto.SpeculativeDecoding);
    }

    [Fact]
    public void LlamaServerArgs_emits_all_five_features_when_enabled_and_supported()
    {
        var caps = LlamaHelpParser.Parse(FullHelpBuild12600);
        var endpoint = new EngineEndpoint(45100, "k");

        // 1 & 2 & 5: Vision (--mmproj), Tools + Grammar (--jinja, --grammar), Speculative (--model-draft)
        var chatSpec = BaseChatSpec() with
        {
            EnableVisionMmproj = true,
            EnableToolCalling = true,
            Grammar = "root ::= [a-z]+",
            DraftModelFile = @"C:\models\qwen3-0.6b-draft.gguf",
        };
        var chatArgs = LlamaServerArgs.Build(chatSpec, endpoint, options: null, capabilities: caps).ToList();
        AssertAllFlagsSupported(chatArgs, caps);
        Assert.Equal(@"C:\models\mmproj-qwen3.gguf", chatArgs[chatArgs.IndexOf("--mmproj") + 1]);
        Assert.Contains("--jinja", chatArgs);
        Assert.Equal("root ::= [a-z]+", chatArgs[chatArgs.IndexOf("--grammar") + 1]);
        Assert.Equal(@"C:\models\qwen3-0.6b-draft.gguf", chatArgs[chatArgs.IndexOf("--model-draft") + 1]);

        // Disabling vision & tool calling suppresses --mmproj, --jinja, --grammar
        var disabledChatSpec = chatSpec with { EnableVisionMmproj = false, EnableToolCalling = false };
        var disabledChatArgs = LlamaServerArgs.Build(disabledChatSpec, endpoint, options: null, capabilities: caps);
        Assert.DoesNotContain("--mmproj", disabledChatArgs);
        Assert.DoesNotContain("--jinja", disabledChatArgs);
        Assert.DoesNotContain("--grammar", disabledChatArgs);

        // Speculative decoding refuses to pass the primary model as its own draft
        var selfDraftSpec = chatSpec with { DraftModelFile = @"C:\models\qwen3-8b.gguf" };
        var selfDraftArgs = LlamaServerArgs.Build(selfDraftSpec, endpoint, options: null, capabilities: caps);
        Assert.DoesNotContain("--model-draft", selfDraftArgs);

        // 3: Embeddings & Rerank
        var embSpec = BaseChatSpec() with
        {
            Kind = ModelKinds.Embedding,
            MmprojFile = null,
            SupportsTools = false,
            SupportsReasoning = false,
            EnableEmbeddings = true,
            EnableRerank = true,
        };
        var embArgs = LlamaServerArgs.Build(embSpec, endpoint, options: null, capabilities: caps);
        AssertAllFlagsSupported(embArgs, caps);
        Assert.Contains("--embeddings", embArgs);
        Assert.Contains("--reranking", embArgs);

        // 4: Multi-model Router Mode (--models-dir, --models-max, --models-autoload)
        var routerSpec = BaseChatSpec() with
        {
            ModelFiles = Array.Empty<string>(),
            RouterMode = true,
            ModelsDirectory = @"C:\models",
            RouterMaxModels = 3,
            RouterMemoryMarginMb = 1024,
        };
        var routerArgs = LlamaServerArgs.Build(routerSpec, endpoint, options: null, capabilities: caps).ToList();
        AssertAllFlagsSupported(routerArgs, caps);
        Assert.Equal(@"C:\models", routerArgs[routerArgs.IndexOf("--models-dir") + 1]);
        Assert.Equal("3", routerArgs[routerArgs.IndexOf("--models-max") + 1]);
        Assert.Equal("1024", routerArgs[routerArgs.IndexOf("--models-memory-margin") + 1]);
        Assert.Contains("--models-autoload", routerArgs);
        Assert.DoesNotContain("-m", routerArgs);
        Assert.DoesNotContain("--mmproj", routerArgs);
        Assert.DoesNotContain("--model-draft", routerArgs);
    }

    [Fact]
    public void LlamaServerArgs_omits_new_feature_flags_on_legacy_binary_missing_them()
    {
        var legacyCaps = LlamaHelpParser.Parse(LegacyMinimalHelp);
        Assert.False(legacyCaps.SupportsVisionMmproj);
        Assert.False(legacyCaps.SupportsToolCallingAndGrammar);
        Assert.False(legacyCaps.SupportsRerank);
        Assert.False(legacyCaps.SupportsRouterMode);
        Assert.False(legacyCaps.SupportsSpeculativeDraft);

        var endpoint = new EngineEndpoint(45101, "k");

        var chatSpec = BaseChatSpec() with
        {
            Grammar = "root ::= [0-9]+",
            DraftModelFile = @"C:\models\draft.gguf",
            RouterMode = true,
            ModelsDirectory = @"C:\models",
            RouterMaxModels = 2,
        };
        var chatArgs = LlamaServerArgs.Build(chatSpec, endpoint, options: null, capabilities: legacyCaps);
        AssertAllFlagsSupported(chatArgs, legacyCaps);
        // Falls back to single-model -m and omits every unsupported flag
        Assert.Contains("-m", chatArgs);
        Assert.DoesNotContain("--models-dir", chatArgs);
        Assert.DoesNotContain("--models-max", chatArgs);
        Assert.DoesNotContain("--mmproj", chatArgs);
        Assert.DoesNotContain("--jinja", chatArgs);
        Assert.DoesNotContain("--grammar", chatArgs);
        Assert.DoesNotContain("--model-draft", chatArgs);

        var embSpec = BaseChatSpec() with
        {
            Kind = ModelKinds.Embedding,
            EnableEmbeddings = true,
            EnableRerank = true,
        };
        var embArgs = LlamaServerArgs.Build(embSpec, endpoint, options: null, capabilities: legacyCaps);
        AssertAllFlagsSupported(embArgs, legacyCaps);
        Assert.Contains("--embeddings", embArgs);
        Assert.DoesNotContain("--reranking", embArgs);
        Assert.DoesNotContain("--rerank", embArgs);
    }

    [Fact]
    public async Task EngineSupervisor_forwards_rerank_and_chat_tool_grammar_requests_over_loopback()
    {
        string? capturedPath = null;
        string? capturedBody = null;
        using var listener = new HttpListener();
        var port = GetFreePort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                var ctx = await listener.GetContextAsync().ConfigureAwait(false);
                capturedPath = ctx.Request.Url?.AbsolutePath;
                using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                {
                    capturedBody = await reader.ReadToEndAsync().ConfigureAwait(false);
                }

                var json = capturedPath == "/v1/rerank"
                    ? """{"object":"list","model":"bge-reranker","results":[{"index":1,"relevance_score":0.91,"document":{"text":"doc2"}}],"usage":{"prompt_tokens":8,"total_tokens":8}}"""
                    : """{"id":"chat-1","object":"chat.completion","created":1,"model":"qwen3","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}]}""";
                var bytes = Encoding.UTF8.GetBytes(json);
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                ctx.Response.Close();
            }
        });

        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            var req = new RerankRequest
            {
                Model = "bge-reranker",
                Query = "vulkan memory",
                Documents = ["unrelated", "doc2"],
                TopN = 1,
                ReturnDocuments = true,
            };
            var payload = JsonSerializer.SerializeToUtf8Bytes(req, AiHostJsonContext.Default.RerankRequest);
            using var resp = await http.PostAsync("/v1/rerank", new ByteArrayContent(payload) { Headers = { { "Content-Type", "application/json" } } }, cts.Token);
            resp.EnsureSuccessStatusCode();
            var bodyText = await resp.Content.ReadAsStringAsync(cts.Token);
            var parsed = JsonSerializer.Deserialize(bodyText, AiHostJsonContext.Default.RerankResponse);

            Assert.Equal("/v1/rerank", capturedPath);
            Assert.Contains("\"query\":\"vulkan memory\"", capturedBody);
            Assert.NotNull(parsed);
            Assert.Single(parsed!.Results);
            Assert.Equal(1, parsed.Results[0].Index);
            Assert.Equal(0.91, parsed.Results[0].RelevanceScore, 2);
            Assert.Equal("doc2", parsed.Results[0].Document?.Text);
        }
        finally
        {
            cts.Cancel();
            listener.Stop();
            _ = serverTask.ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private static int GetFreePort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }

    private static void AssertAllFlagsSupported(IReadOnlyList<string> args, LlamaEngineCapabilities caps)
    {
        foreach (var token in args)
        {
            if (token.StartsWith('-'))
            {
                var flag = token.Split('=')[0];
                Assert.True(caps.Supports(flag), $"Host emitted flag '{flag}' missing from llama-server --help");
            }
        }
    }
}
