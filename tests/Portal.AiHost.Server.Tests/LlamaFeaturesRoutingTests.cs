using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Server.Tests;

public class LlamaFeaturesRoutingTests
{
    private static LlamaEngineFeatureCapabilities AllLlamaFeatures() => new()
    {
        Probed = true,
        VisionMmproj = true,
        ToolCallingAndGrammar = true,
        Embeddings = true,
        Rerank = true,
        EmbeddingsAndRerank = true,
        RouterMode = true,
        SpeculativeDecoding = true,
    };

    [Fact]
    public void VisionFiles_auto_detects_companion_mmproj_in_files_and_on_disk()
    {
        // 1. Companion mmproj passed alongside weights with null CatalogueEntry
        var (weights1, mmproj1) = VisionFiles.Split(
            [@"C:\models\qwen-vl\qwen-vl-Q4_K_M.gguf", @"C:\models\qwen-vl\mmproj-model-f16.gguf"],
            entry: null);
        Assert.Single(weights1);
        Assert.Equal(@"C:\models\qwen-vl\qwen-vl-Q4_K_M.gguf", weights1[0]);
        Assert.Equal(@"C:\models\qwen-vl\mmproj-model-f16.gguf", mmproj1);

        // 2. Companion mmproj discovered in same folder on disk when only primary weight path is listed
        var dir = Path.Combine(Path.GetTempPath(), "pah-mmproj-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var weightPath = Path.Combine(dir, "gemma3-4b-Q4_K_M.gguf");
            var mmprojPath = Path.Combine(dir, "gemma3-mmproj-f16.gguf");
            File.WriteAllBytes(weightPath, [1]);
            File.WriteAllBytes(mmprojPath, [2]);

            var (weights2, mmproj2) = VisionFiles.Split([weightPath], entry: null);
            Assert.Equal([weightPath], weights2);
            Assert.Equal(mmprojPath, mmproj2);

            // Adding a second unrelated model in the same folder prevents ambiguous matching
            var otherWeight = Path.Combine(dir, "llama3-8b.gguf");
            File.WriteAllBytes(otherWeight, [3]);
            var (_, matchedByPrefix) = VisionFiles.Split([weightPath], entry: null);
            Assert.Equal(mmprojPath, matchedByPrefix);
            var (_, unrelated) = VisionFiles.Split([otherWeight], entry: null);
            Assert.Null(unrelated);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Rerank_endpoint_routes_validates_scopes_and_gates_on_settings()
    {
        var settings = new HostSettings { Llama = new LlamaFeatureSettings() };
        await using var host = await TestHost.StartAsync(
            withModels: false,
            settings: settings,
            llamaCapabilities: AllLlamaFeatures);
        await host.Runtime.SetActiveAsync(
            ModelKinds.Embedding,
            new ActiveModel(ModelKinds.Embedding, "bge-reranker", "BGE Reranker", [@"C:\models\bge.gguf"]),
            CancellationToken.None);
        var token = await host.GetTokenAsync("com.portal.search");

        // 1. Capabilities advertise rerank endpoint and flag
        using (var capsReq = new HttpRequestMessage(HttpMethod.Get, Routes.Capabilities))
        {
            capsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var capsResp = await host.Http.SendAsync(capsReq);
            Assert.Equal(HttpStatusCode.OK, capsResp.StatusCode);
            var caps = JsonSerializer.Deserialize(await capsResp.Content.ReadAsStringAsync(), AiHostJsonContext.Default.HostCapabilities)!;
            Assert.True(caps.Embeddings.Rerank);
            Assert.Contains(EndpointNames.Rerank, caps.Endpoints);
            Assert.Contains(HostFeatureNames.Rerank, caps.HostFeatures!);
        }

        // 2. POST /v1/rerank forwards query/documents and returns ranked scores
        var rerankBody = new RerankRequest
        {
            Query = "vulkan unified memory",
            Documents = ["cooking recipe", "vulkan unified memory placement guide", "vulkan guide"],
            TopN = 2,
            ReturnDocuments = true,
        };
        using (var req = JsonPost(Routes.Rerank, token, JsonSerializer.SerializeToUtf8Bytes(rerankBody, AiHostJsonContext.Default.RerankRequest)))
        {
            using var resp = await host.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var parsed = JsonSerializer.Deserialize(await resp.Content.ReadAsStringAsync(), AiHostJsonContext.Default.RerankResponse)!;
            Assert.Equal(2, parsed.Results.Count);
            Assert.Equal(1, parsed.Results[0].Index);
            Assert.Contains("unified memory", parsed.Results[0].Document?.Text);
        }

        // 3. Tool token with embeddings scope allowed; chat-only tool token denied
        await host.Registry.SetToolAccessAsync(true, CancellationToken.None);
        var embTool = await CreateToolTokenAsync(host, "emb-tool", [ToolScopes.Embeddings]);
        using (var req = JsonPost(Routes.Rerank, embTool, JsonSerializer.SerializeToUtf8Bytes(rerankBody, AiHostJsonContext.Default.RerankRequest)))
        {
            using var resp = await host.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        var chatTool = await CreateToolTokenAsync(host, "chat-tool", [ToolScopes.Chat]);
        using (var req = JsonPost(Routes.Rerank, chatTool, JsonSerializer.SerializeToUtf8Bytes(rerankBody, AiHostJsonContext.Default.RerankRequest)))
        {
            using var resp = await host.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }

        // 4. Disabling EmbeddingsAndRerank in Settings gates /v1/rerank cleanly
        settings.Llama!.EmbeddingsAndRerank = false;
        using (var req = JsonPost(Routes.Rerank, token, JsonSerializer.SerializeToUtf8Bytes(rerankBody, AiHostJsonContext.Default.RerankRequest)))
        {
            using var resp = await host.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
            var err = await resp.Content.ReadAsStringAsync();
            Assert.Contains(ErrorCodes.FeatureDisabled, err);
        }
    }

    [Fact]
    public async Task Chat_tools_json_schema_grammar_and_vision_are_forwarded_when_enabled_and_gated_when_disabled()
    {
        var settings = new HostSettings { Llama = new LlamaFeatureSettings() };
        await using var host = await TestHost.StartAsync(
            withModels: false,
            settings: settings,
            llamaCapabilities: AllLlamaFeatures);
        var token = await host.GetTokenAsync("com.portal.chat");
        var mmprojEntry = new Portal.AiHost.Core.Catalogue.CatalogueEntry
        {
            Id = "vision-chat",
            Kind = ModelKinds.Chat,
            DisplayName = "Vision Chat",
            Features = new Portal.AiHost.Core.Catalogue.ModelFeatures { Vision = true, Tools = true, Reasoning = true },
            Files =
            [
                new() { Name = "model.gguf", Size = 1000 },
                new() { Name = "mmproj.gguf", Role = Portal.AiHost.Core.Catalogue.FileRoles.Mmproj, Size = 200 },
            ],
        };
        await host.Runtime.SetActiveAsync(
            ModelKinds.Chat,
            new ActiveModel(
                ModelKinds.Chat,
                "vision-chat",
                "Vision Chat",
                [@"C:\models\model.gguf", @"C:\models\mmproj.gguf"],
                Entry: mmprojEntry,
                SupportsTools: true,
                SupportsReasoning: true),
            CancellationToken.None);

        // 1. Enabled: tools, response_format json_schema, and grammar all forward
        using var schemaDoc = JsonDocument.Parse("""{"type":"object","properties":{"answer":{"type":"string"}}}""");
        using var paramDoc = JsonDocument.Parse("""{"type":"object","properties":{"q":{"type":"string"}}}""");
        var reqBody = new ChatCompletionRequest
        {
            Messages = [new ChatMessage { Role = ChatRoles.User, Content = "hi" }],
            Tools = [new ToolDefinition { Function = new FunctionDefinition { Name = "lookup", Parameters = paramDoc.RootElement } }],
            ResponseFormat = new ResponseFormat { Type = "json_schema", JsonSchema = new JsonSchemaFormat { Name = "reply", Schema = schemaDoc.RootElement } },
            Grammar = "root ::= [a-z]+",
        };
        using (var req = JsonPost(Routes.ChatCompletions, token, JsonSerializer.SerializeToUtf8Bytes(reqBody, AiHostJsonContext.Default.ChatCompletionRequest)))
        {
            using var resp = await host.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        Assert.NotNull(host.Chat.LastChatRequest);
        Assert.Single(host.Chat.LastChatRequest!.Tools!);
        Assert.Equal("json_schema", host.Chat.LastChatRequest.ResponseFormat?.Type);
        Assert.Equal("root ::= [a-z]+", host.Chat.LastChatRequest.Grammar);
        Assert.Equal(@"C:\models\mmproj.gguf", host.Chat.Current?.MmprojFile);

        // 2. Disabled ToolCallingAndGrammar rejects tools / json_schema / grammar cleanly
        settings.Llama!.ToolCallingAndGrammar = false;
        using (var req = JsonPost(Routes.ChatCompletions, token, JsonSerializer.SerializeToUtf8Bytes(reqBody, AiHostJsonContext.Default.ChatCompletionRequest)))
        {
            using var resp = await host.Http.SendAsync(req);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var err = await resp.Content.ReadAsStringAsync();
            Assert.Contains(ErrorCodes.UnsupportedParameter, err);
        }

        // 3. Disabled VisionProjector omits MmprojFile on next load
        settings.Llama.VisionProjector = false;
        await host.Chat.StopAsync(CancellationToken.None);
        await host.Runtime.EnsureLoadedAsync(ModelKinds.Chat, CancellationToken.None);
        Assert.Null(host.Chat.Current?.MmprojFile);
    }

    [Fact]
    public async Task Router_mode_and_speculative_decoding_wire_EngineLaunchSpec_and_capabilities()
    {
        var settings = new HostSettings
        {
            Llama = new LlamaFeatureSettings
            {
                RouterMode = true,
                RouterMaxModels = 3,
                SpeculativeDecoding = true,
                DraftModelId = "qwen3-0.6b",
            },
        };
        await using var host = await TestHost.StartAsync(
            withModels: false,
            settings: settings,
            llamaCapabilities: AllLlamaFeatures,
            modelsDirectory: () => @"C:\models-store",
            draftModelResolver: (_, _, _) => Task.FromResult<string?>(@"C:\models-store\qwen3-0.6b.gguf"));
        await host.Runtime.SetActiveAsync(
            ModelKinds.Chat,
            new ActiveModel(ModelKinds.Chat, "qwen3-32b", "Qwen3 32B", [@"C:\models-store\qwen3-32b.gguf"]),
            CancellationToken.None);
        await host.Runtime.EnsureLoadedAsync(ModelKinds.Chat, CancellationToken.None);

        Assert.NotNull(host.Chat.Current);
        Assert.True(host.Chat.Current!.RouterMode);
        Assert.Equal(@"C:\models-store", host.Chat.Current.ModelsDirectory);
        Assert.Equal(3, host.Chat.Current.RouterMaxModels);
        Assert.Equal(@"C:\models-store\qwen3-0.6b.gguf", host.Chat.Current.DraftModelFile);

        var token = await host.GetTokenAsync("com.portal.chat");
        using var capsReq = new HttpRequestMessage(HttpMethod.Get, Routes.Capabilities);
        capsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var capsResp = await host.Http.SendAsync(capsReq);
        Assert.Equal(HttpStatusCode.OK, capsResp.StatusCode);
        var caps = JsonSerializer.Deserialize(await capsResp.Content.ReadAsStringAsync(), AiHostJsonContext.Default.HostCapabilities)!;
        Assert.True(caps.Chat.Features?.RouterMode);
        Assert.True(caps.Chat.Features?.SpeculativeDecoding);
        Assert.Contains(HostFeatureNames.RouterMode, caps.HostFeatures!);
        Assert.Contains(HostFeatureNames.SpeculativeDecoding, caps.HostFeatures!);
    }

    [Fact]
    public void Missing_explicit_draft_model_returns_null_instead_of_substituting_smallest_chat_model()
    {
        using var root = new TestRoot();
        var smallPath = Path.Combine(root.Path, "small-draft.gguf");
        File.WriteAllBytes(smallPath, [1, 2, 3, 4]);
        var primaryPath = Path.Combine(root.Path, "primary.gguf");
        File.WriteAllBytes(primaryPath, [1, 2, 3, 4, 5, 6]);

        var records = new List<StoredModel>
        {
            new("small-chat", "Small Chat", ModelKinds.Chat, EngineKinds.LlamaServer, ModelOrigin.Catalogue,
                [new StoredFile("small-draft.gguf", smallPath, 4, "sha", StoredFileState.Verified)]),
            new("primary-chat", "Primary Chat", ModelKinds.Chat, EngineKinds.LlamaServer, ModelOrigin.Catalogue,
                [new StoredFile("primary.gguf", primaryPath, 6, "sha2", StoredFileState.Verified)]),
        };
        var primary = new ActiveModel(ModelKinds.Chat, "primary-chat", "Primary Chat", [primaryPath]);

        // Automatic (null/empty DraftModelId) picks the smallest other chat model.
        var autoPicked = PortalAIHost.Service.HostShell.ResolveDraftModelFileFromInstalled(
            records, null, null, primary, new HostSettings { Llama = new LlamaFeatureSettings { SpeculativeDecoding = true, DraftModelId = null } });
        Assert.Equal(smallPath, autoPicked);

        // Explicit missing DraftModelId must NOT silently substitute small-chat.
        var missingPicked = PortalAIHost.Service.HostShell.ResolveDraftModelFileFromInstalled(
            records, null, null, primary, new HostSettings { Llama = new LlamaFeatureSettings { SpeculativeDecoding = true, DraftModelId = "deleted-draft" } });
        Assert.Null(missingPicked);

        // Explicit DraftModelId matching the primary chat model must NOT silently substitute small-chat.
        var sameAsPrimary = PortalAIHost.Service.HostShell.ResolveDraftModelFileFromInstalled(
            records, null, null, primary, new HostSettings { Llama = new LlamaFeatureSettings { SpeculativeDecoding = true, DraftModelId = "primary-chat" } });
        Assert.Null(sameAsPrimary);
    }

    private static async Task<string> CreateToolTokenAsync(TestHost host, string name, string[] scopes)
    {
        var created = await host.Registry.CreateToolTokenAsync(
            new ToolTokenCreate { Name = name, Scopes = [.. scopes], RequestsPerMinute = 60, MaxConcurrent = 1 },
            CancellationToken.None);
        return created.Token;
    }

    private static HttpRequestMessage JsonPost(string path, string token, byte[] jsonBytes)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new ByteArrayContent(jsonBytes),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }
}
