# "Works with" — Tier 2 + Tier 3 Backends

## 1. Research (9 Apps)

### Tier 2

#### 1. GPT4All (Nomic)
- **Default port(s):** `4891`
- **API format:** OpenAI-compatible (`/v1/`)
- **Endpoints:** `GET /v1/models`, `POST /v1/chat/completions`, `POST /v1/completions`, health `GET /v1/models`
- **Auth:** None
- **Windows detection:** Processes `chat.exe`, `gpt4all.exe`; install paths `%LOCALAPPDATA%\nomic.ai\GPT4All`, `%PROGRAMFILES%\GPT4All`; env vars: none
- **Streaming:** Yes (OpenAI SSE)
- **Quirks:** Model IDs are human-readable display names with spaces; single-request concurrency; server disabled until enabled in Settings → Application → Enable Local API Server.
- **Platform:** Windows native (x64), no WSL required
- **Start:** Enable toggle in GPT4All Settings
- **Current stable version (late 2026):** UNVERIFIED (3.x)
- **Licence:** MIT
- **Adapter:** Uses `OpenAiCompatibleAdapter`

#### 2. Msty
- **Default port(s):** `10000`
- **API format:** OpenAI-compatible (`/v1/`) + Ollama-compatible (`/api/`)
- **Endpoints:** `GET /v1/models`, `POST /v1/chat/completions`, `POST /v1/embeddings`, health `GET /v1/models`
- **Auth:** Optional Bearer token; none by default
- **Windows detection:** Processes `Msty.exe`, `msty-server.exe`; install paths `%LOCALAPPDATA%\Programs\Msty`, `%APPDATA%\Msty`
- **Streaming:** Yes (OpenAI SSE)
- **Quirks:** Uses port `10000` to avoid colliding with Ollama on `11434`.
- **Platform:** Windows native (x64; ARM64 UNVERIFIED), no WSL required
- **Start:** Auto-starts with Msty desktop app
- **Current stable version (late 2026):** UNVERIFIED (1.x–2.x)
- **Licence:** Proprietary
- **Adapter:** Uses `OpenAiCompatibleAdapter`

#### 3. LocalAI
- **Default port(s):** `8080`
- **API format:** OpenAI-compatible (`/v1/`)
- **Endpoints:** `GET /v1/models`, `POST /v1/chat/completions`, `POST /v1/embeddings`, health `GET /readyz`
- **Auth:** Optional Bearer token (`API_KEY` env var); none by default
- **Windows detection:** Process `local-ai.exe` (or Docker/WSL2); env vars `LOCALAI_ADDRESS`, `LOCALAI_MODELS_PATH`
- **Streaming:** Yes (OpenAI SSE)
- **Quirks:** Port `8080` conflicts with `llama-server` and dev servers; check `/readyz` to distinguish.
- **Platform:** Docker/WSL2 primary on Windows (native binary experimental/UNVERIFIED)
- **Start:** `docker run -p 8080:8080 localai/localai` or `local-ai run`
- **Current stable version (late 2026):** UNVERIFIED (2.x–3.x)
- **Licence:** MIT
- **Adapter:** Uses `OpenAiCompatibleAdapter`

### Tier 3

#### 4. llama.cpp server (`llama-server`)
- **Default port(s):** `8080`
- **API format:** OpenAI-compatible (`/v1/`)
- **Endpoints:** `GET /v1/models`, `POST /v1/chat/completions`, `POST /v1/embeddings`, health `GET /health`
- **Auth:** Optional Bearer token (`--api-key`); none by default
- **Windows detection:** Process `llama-server.exe`; env vars `LLAMA_ARG_PORT`, `LLAMA_ARG_HOST`
- **Streaming:** Yes (OpenAI SSE)
- **Quirks:** `/health` returns `503` while loading model; embeddings require `--embedding` flag.
- **Platform:** Windows native (x64 & ARM64), no WSL required
- **Start:** Manual CLI `llama-server.exe -m model.gguf --port 8080`
- **Current stable version (late 2026):** Rolling builds (`b4xxx`+)
- **Licence:** MIT
- **Adapter:** Uses `OpenAiCompatibleAdapter`

#### 5. Kobold.cpp
- **Default port(s):** `5001`
- **API format:** Native KoboldAI API (`/api/v1/`) + OpenAI-compatible (`/v1/`)
- **Endpoints:** Native `GET /api/v1/model`, `POST /api/v1/generate`, `POST /api/extra/generate/stream`; OpenAI `GET /v1/models`, `POST /v1/chat/completions`, `POST /v1/embeddings`
- **Auth:** Optional Bearer token (`--password`); none by default
- **Windows detection:** Processes `koboldcpp.exe`, `koboldcpp_cu12.exe`, `koboldcpp_nocuda.exe`
- **Streaming:** Yes (Kobold SSE on `/api/extra/generate/stream` and OpenAI SSE on `/v1/chat/completions`)
- **Quirks:** Single-model, single-request queue unless `--multiuser` is enabled.
- **Platform:** Windows native (x64), no WSL required
- **Start:** Launch GUI or CLI `koboldcpp.exe --model model.gguf --port 5001`
- **Current stable version (late 2026):** UNVERIFIED (1.8x+)
- **Licence:** AGPL-3.0
- **Adapter:** Custom `KoboldNativeAdapter` (or `OpenAiCompatibleAdapter` via `/v1/`)

#### 6. text-generation-webui (oobabooga)
- **Default port(s):** `5000` (API; Web UI is `7860`)
- **API format:** OpenAI-compatible (`/v1/`)
- **Endpoints:** `GET /v1/models`, `POST /v1/chat/completions`, `POST /v1/embeddings`, health `GET /v1/models`
- **Auth:** Optional Bearer token (`--api-key`)
- **Windows detection:** Process `python.exe` (must probe `localhost:5000/v1/models` since no WMI is used)
- **Streaming:** Yes (OpenAI SSE)
- **Quirks:** Requires `--api` flag at startup to enable port `5000`.
- **Platform:** Windows native (Python), no WSL required
- **Start:** `start_windows.bat --api`
- **Current stable version (late 2026):** Rolling (`v2.x`–`v3.x`, UNVERIFIED)
- **Licence:** AGPL-3.0
- **Adapter:** Uses `OpenAiCompatibleAdapter`

#### 7. vLLM
- **Default port(s):** `8000`
- **API format:** OpenAI-compatible (`/v1/`)
- **Endpoints:** `GET /v1/models`, `POST /v1/chat/completions`, `POST /v1/embeddings`, health `GET /health`
- **Auth:** Optional Bearer token (`VLLM_API_KEY`)
- **Windows detection:** Runs in WSL2/Docker — detect via HTTP probe on `localhost:8000/health` + `GET /v1/models` (`owned_by: "vllm"`)
- **Streaming:** Yes (OpenAI SSE)
- **Quirks:** Requires WSL2 or Docker on Windows; high concurrency.
- **Platform:** Linux/WSL2 required on Windows
- **Start:** `vllm serve <model> --port 8000`
- **Current stable version (late 2026):** UNVERIFIED (0.7+)
- **Licence:** Apache-2.0
- **Adapter:** Uses `OpenAiCompatibleAdapter`

#### 8. AnythingLLM
- **Default port(s):** `3001`
- **API format:** OpenAI-compatible developer API (`/api/v1/openai/`)
- **Endpoints:** `GET /api/v1/openai/models`, `POST /api/v1/openai/chat/completions`, health `GET /api/ping`
- **Auth:** **Required** Bearer token from Settings → Developer API
- **Windows detection:** Process `AnythingLLM.exe`; install path `%LOCALAPPDATA%\Programs\anythingllm-desktop`
- **Streaming:** Yes (OpenAI SSE)
- **Quirks:** Exposes workspaces as models; requires API key even on localhost.
- **Platform:** Windows native (x64 & ARM64), no WSL required
- **Start:** Auto-starts with AnythingLLM Desktop
- **Current stable version (late 2026):** UNVERIFIED (1.7+)
- **Licence:** MIT
- **Adapter:** Uses `OpenAiCompatibleAdapter` (with custom endpoint paths + Bearer header)

#### 9. Open WebUI
- **Default port(s):** `3000`, `8080`
- **API format:** OpenAI-compatible proxy (`/api/models`, `/api/chat/completions`)
- **Endpoints:** `GET /api/models`, `POST /api/chat/completions`, health `GET /health`
- **Auth:** **Required** Bearer token (`sk-...` API key)
- **Windows detection:** Process `open-webui.exe` or Docker/WSL2 probe on `:3000/health` / `:8080/health`
- **Streaming:** Yes (OpenAI SSE)
- **Quirks:** Requires API key; may duplicate models already discovered from Ollama directly.
- **Platform:** Windows native via `pip` or Docker/WSL2
- **Start:** `open-webui serve` or Docker
- **Current stable version (late 2026):** UNVERIFIED (0.5+)
- **Licence:** Open WebUI License
- **Adapter:** Uses `OpenAiCompatibleAdapter` (with custom endpoint paths + Bearer header)

---

## 2. `backends-tier2-3.json`

```json src/PortalAIHost/Assets/backends-tier2-3.json
[
  {
    "id": "gpt4all",
    "name": "GPT4All",
    "tier": 2,
    "website": "https://www.nomic.ai/gpt4all",
    "defaultPorts": [4891],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions" },
      "embeddings": null,
      "health": { "method": "GET", "path": "/v1/models" }
    },
    "auth": { "required": false, "type": null, "header": null, "defaultKey": null },
    "detection": {
      "processNames": ["chat.exe", "gpt4all.exe"],
      "installPaths": ["%LOCALAPPDATA%\\nomic.ai\\GPT4All", "%PROGRAMFILES%\\GPT4All"],
      "registryKeys": [],
      "envVars": []
    },
    "capabilities": {
      "streaming": true, "embeddings": false, "vision": false,
      "functionCalling": false, "concurrentRequests": false
    },
    "modelNameFormat": "display_name",
    "quirks": ["Single-request concurrency", "Server disabled by default in Settings"],
    "windowsNative": true, "arm64": false, "requiresWsl": false,
    "autoStarts": false, "licence": "MIT"
  },
  {
    "id": "msty",
    "name": "Msty",
    "tier": 2,
    "website": "https://msty.app",
    "defaultPorts": [10000],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/v1/models" }
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "defaultKey": null },
    "detection": {
      "processNames": ["Msty.exe", "msty-server.exe"],
      "installPaths": ["%LOCALAPPDATA%\\Programs\\Msty", "%APPDATA%\\Msty"],
      "registryKeys": [],
      "envVars": []
    },
    "capabilities": {
      "streaming": true, "embeddings": true, "vision": true,
      "functionCalling": true, "concurrentRequests": true
    },
    "modelNameFormat": "name:tag",
    "quirks": ["Runs on port 10000 to avoid Ollama conflict"],
    "windowsNative": true, "arm64": false, "requiresWsl": false,
    "autoStarts": true, "licence": "Proprietary"
  },
  {
    "id": "localai",
    "name": "LocalAI",
    "tier": 2,
    "website": "https://localai.io",
    "defaultPorts": [8080],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/readyz" }
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "defaultKey": null },
    "detection": {
      "processNames": ["local-ai.exe"],
      "installPaths": [],
      "registryKeys": [],
      "envVars": ["LOCALAI_ADDRESS", "LOCALAI_MODELS_PATH"]
    },
    "capabilities": {
      "streaming": true, "embeddings": true, "vision": true,
      "functionCalling": true, "concurrentRequests": true
    },
    "modelNameFormat": "model-name",
    "quirks": ["Port 8080 may conflict with llama.cpp server", "Usually runs in Docker/WSL2"],
    "windowsNative": false, "arm64": false, "requiresWsl": true,
    "autoStarts": false, "licence": "MIT"
  },
  {
    "id": "llamacpp",
    "name": "llama.cpp server",
    "tier": 3,
    "website": "https://github.com/ggml-org/llama.cpp",
    "defaultPorts": [8080],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/health" }
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "defaultKey": null },
    "detection": {
      "processNames": ["llama-server.exe"],
      "installPaths": [],
      "registryKeys": [],
      "envVars": ["LLAMA_ARG_PORT", "LLAMA_ARG_HOST"]
    },
    "capabilities": {
      "streaming": true, "embeddings": true, "vision": true,
      "functionCalling": true, "concurrentRequests": true
    },
    "modelNameFormat": "filename.gguf",
    "quirks": ["/health returns 503 while loading model"],
    "windowsNative": true, "arm64": true, "requiresWsl": false,
    "autoStarts": false, "licence": "MIT"
  },
  {
    "id": "koboldcpp",
    "name": "Kobold.cpp",
    "tier": 3,
    "website": "https://github.com/LostRuins/koboldcpp",
    "defaultPorts": [5001],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["kobold", "openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/api/v1/model" },
      "chat": { "method": "POST", "path": "/api/v1/generate" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/api/v1/model" }
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "defaultKey": null },
    "detection": {
      "processNames": ["koboldcpp.exe", "koboldcpp_cu12.exe", "koboldcpp_nocuda.exe"],
      "installPaths": [],
      "registryKeys": [],
      "envVars": []
    },
    "capabilities": {
      "streaming": true, "embeddings": true, "vision": true,
      "functionCalling": false, "concurrentRequests": false
    },
    "modelNameFormat": "koboldcpp/filename",
    "quirks": ["Single-request queue unless --multiuser is enabled"],
    "windowsNative": true, "arm64": false, "requiresWsl": false,
    "autoStarts": false, "licence": "AGPL-3.0"
  },
  {
    "id": "oobabooga",
    "name": "text-generation-webui",
    "tier": 3,
    "website": "https://github.com/oobabooga/text-generation-webui",
    "defaultPorts": [5000],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/v1/models" }
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "defaultKey": null },
    "detection": {
      "processNames": ["python.exe"],
      "installPaths": [],
      "registryKeys": [],
      "envVars": []
    },
    "capabilities": {
      "streaming": true, "embeddings": true, "vision": false,
      "functionCalling": false, "concurrentRequests": false
    },
    "modelNameFormat": "folder-name",
    "quirks": ["Requires --api flag to expose OpenAI API on port 5000"],
    "windowsNative": true, "arm64": false, "requiresWsl": false,
    "autoStarts": false, "licence": "AGPL-3.0"
  },
  {
    "id": "vllm",
    "name": "vLLM",
    "tier": 3,
    "website": "https://docs.vllm.ai",
    "defaultPorts": [8000],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/health" }
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "defaultKey": null },
    "detection": {
      "processNames": [],
      "installPaths": [],
      "registryKeys": [],
      "envVars": ["VLLM_API_KEY", "VLLM_HOST_IP"]
    },
    "capabilities": {
      "streaming": true, "embeddings": true, "vision": true,
      "functionCalling": true, "concurrentRequests": true
    },
    "modelNameFormat": "org/model-name",
    "quirks": ["Requires WSL2 or Docker on Windows"],
    "windowsNative": false, "arm64": false, "requiresWsl": true,
    "autoStarts": false, "licence": "Apache-2.0"
  },
  {
    "id": "anythingllm",
    "name": "AnythingLLM",
    "tier": 3,
    "website": "https://anythingllm.com",
    "defaultPorts": [3001],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/api/v1/openai/models" },
      "chat": { "method": "POST", "path": "/api/v1/openai/chat/completions" },
      "embeddings": null,
      "health": { "method": "GET", "path": "/api/ping" }
    },
    "auth": { "required": true, "type": "bearer", "header": "Authorization", "defaultKey": null },
    "detection": {
      "processNames": ["AnythingLLM.exe"],
      "installPaths": ["%LOCALAPPDATA%\\Programs\\anythingllm-desktop"],
      "registryKeys": [],
      "envVars": []
    },
    "capabilities": {
      "streaming": true, "embeddings": false, "vision": false,
      "functionCalling": false, "concurrentRequests": true
    },
    "modelNameFormat": "workspace-slug",
    "quirks": ["Requires Developer API key", "Workspaces are exposed as models"],
    "windowsNative": true, "arm64": true, "requiresWsl": false,
    "autoStarts": true, "licence": "MIT"
  },
  {
    "id": "openwebui",
    "name": "Open WebUI",
    "tier": 3,
    "website": "https://openwebui.com",
    "defaultPorts": [3000, 8080],
    "baseUrlTemplate": "http://localhost:{port}",
    "apiFormats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/api/models" },
      "chat": { "method": "POST", "path": "/api/chat/completions" },
      "embeddings": null,
      "health": { "method": "GET", "path": "/health" }
    },
    "auth": { "required": true, "type": "bearer", "header": "Authorization", "defaultKey": null },
    "detection": {
      "processNames": ["open-webui.exe"],
      "installPaths": [],
      "registryKeys": [],
      "envVars": ["WEBUI_SECRET_KEY"]
    },
    "capabilities": {
      "streaming": true, "embeddings": false, "vision": true,
      "functionCalling": true, "concurrentRequests": true
    },
    "modelNameFormat": "provider-model-id",
    "quirks": ["Requires API key", "May duplicate models already discovered from Ollama"],
    "windowsNative": true, "arm64": false, "requiresWsl": false,
    "autoStarts": false, "licence": "Open WebUI License"
  }
]
```

---

## 3. Custom Adapter: `KoboldNativeAdapter.cs`

```csharp src/PortalAIHost/Services/Backends/KoboldNativeAdapter.cs
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace PortalAIHost.Services.Backends;

/// <summary>
/// Adapter for Kobold.cpp's native KoboldAI API (<c>/api/v1/model</c>, <c>/api/v1/generate</c>, <c>/api/extra/generate/stream</c>).
/// </summary>
public sealed class KoboldNativeAdapter : IBackendAdapter
{
    public async Task<(bool Healthy, string? Version)> HealthCheckAsync(
        HttpClient httpClient, string baseUrl, BackendDefinition definition, CancellationToken ct = default)
    {
        using var resp = await httpClient.GetAsync($"{baseUrl}/api/v1/model", ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return (false, null);

        string? version = null;
        try
        {
            using var vResp = await httpClient.GetAsync($"{baseUrl}/api/extra/version", ct).ConfigureAwait(false);
            if (vResp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await vResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                if (doc.RootElement.TryGetProperty("version", out var v)) version = v.GetString();
            }
        }
        catch { }

        return (true, version);
    }

    public async Task<IReadOnlyList<ExternalModel>> ListModelsAsync(
        HttpClient httpClient, string baseUrl, BackendDefinition definition, CancellationToken ct = default)
    {
        using var resp = await httpClient.GetAsync($"{baseUrl}/api/v1/model", ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        var raw = doc.RootElement.TryGetProperty("result", out var r) ? r.GetString() : null;
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("ReadOnly", StringComparison.OrdinalIgnoreCase))
            return [];

        var (size, quant, vision, embed) = ModelNameParser.Parse(raw);
        return [new ExternalModel(raw, raw.Split('/').Last(), definition.Id, definition.Name, size, quant, vision, embed)];
    }

    public async Task<ChatResponse> ChatAsync(
        HttpClient httpClient, string baseUrl, BackendDefinition definition, ChatRequest request, CancellationToken ct = default)
    {
        var json = BuildPayload(request);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var resp = await httpClient.PostAsync($"{baseUrl}/api/v1/generate", content, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        var text = doc.RootElement.GetProperty("results")[0].GetProperty("text").GetString() ?? string.Empty;

        return new ChatResponse(
            $"kobold-{Guid.NewGuid():N}",
            "chat.completion",
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            request.Model,
            [new ChatChoice(0, new ChatMessage("assistant", text.Trim()), "stop")]);
    }

    public async IAsyncEnumerable<StreamChunk> ChatStreamAsync(
        HttpClient httpClient, string baseUrl, BackendDefinition definition, ChatRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/extra/generate/stream")
        {
            Content = new StringContent(BuildPayload(request), Encoding.UTF8, "application/json")
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), Encoding.UTF8);
        var id = $"kobold-{Guid.NewGuid():N}";
        var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
            var data = line["data:".Length..].Trim();
            if (string.IsNullOrEmpty(data)) continue;

            using var doc = JsonDocument.Parse(data);
            var token = doc.RootElement.TryGetProperty("token", out var t) ? t.GetString() : null;
            var finish = doc.RootElement.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            yield return new StreamChunk(id, "chat.completion.chunk", created, request.Model, [new StreamChoice(0, new StreamDelta("assistant", token), finish)]);
        }
    }

    public Task<EmbeddingResponse> EmbedAsync(
        HttpClient httpClient, string baseUrl, BackendDefinition definition, EmbeddingRequest request, CancellationToken ct = default)
        => new OpenAiAdapter().EmbedAsync(httpClient, baseUrl, definition, request, ct);

    private static string BuildPayload(ChatRequest request)
    {
        var sb = new StringBuilder();
        foreach (var m in request.Messages)
            sb.Append($"{m.Role}: {m.Content}\n");
        sb.Append("assistant:");

        return JsonSerializer.Serialize(new
        {
            prompt = sb.ToString(),
            max_length = request.MaxTokens ?? 512,
            temperature = request.Temperature ?? 0.7,
            stop_sequence = new[] { "\nuser:" }
        });
    }
}
```

---

## 4. Summary Table

| App | Tier | Default Port(s) | Adapter | Auth Required | Windows Native | WSL Required |
| --- | --- | --- | --- | --- | --- | --- |
| GPT4All | 2 | 4891 | `OpenAiCompatibleAdapter` | No | Yes | No |
| Msty | 2 | 10000 | `OpenAiCompatibleAdapter` | No (optional) | Yes | No |
| LocalAI | 2 | 8080 | `OpenAiCompatibleAdapter` | No (optional) | No | Yes (Docker/WSL2) |
| llama.cpp server | 3 | 8080 | `OpenAiCompatibleAdapter` | No (optional) | Yes | No |
| Kobold.cpp | 3 | 5001 | `KoboldNativeAdapter` / OpenAI | No (optional) | Yes | No |
| text-generation-webui | 3 | 5000 | `OpenAiCompatibleAdapter` | No (optional) | Yes | No |
| vLLM | 3 | 8000 | `OpenAiCompatibleAdapter` | No (optional) | No | Yes (WSL2/Docker) |
| AnythingLLM | 3 | 3001 | `OpenAiCompatibleAdapter` | Yes (Bearer) | Yes | No |
| Open WebUI | 3 | 3000, 8080 | `OpenAiCompatibleAdapter` | Yes (Bearer) | Yes / Docker | Optional |

```
=== GEMINI WORKS WITH TIER 2-3 COMPLETE ===
Apps researched: 9
JSON entries: 9
Custom adapters needed: KoboldNativeAdapter
Status: READY_FOR_REVIEW
```
