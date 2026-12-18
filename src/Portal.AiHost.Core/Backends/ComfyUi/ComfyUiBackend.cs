using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Backends.ComfyUi;

public sealed class ComfyUiBackendOptions
{
    public IHostResolver Resolver { get; init; } = SystemHostResolver.Instance;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan TestTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan JobTimeout { get; init; } = TimeSpan.FromMinutes(30);
    public int MaxResponseBytes { get; init; } = 16 * 1024 * 1024;
    public int MaxOutputBytes { get; init; } = 128 * 1024 * 1024;
    public TimeProvider Time { get; init; } = TimeProvider.System;
    public Action<System.Net.IPAddress, int>? OnConnect { get; init; }
    public Action<string>? Log { get; init; }
}

/// <summary>Result of fetching an output file from ComfyUI <c>/view</c>.</summary>
public sealed record ComfyUiOutputFile(byte[] Bytes, string Extension, string ContentType);

/// <summary>
/// ComfyUI generation backend: manages the configured URL, imported API-format workflows, connection test,
/// and job execution via <c>POST /prompt</c>, <c>GET /history/{id}</c>, and <c>GET /view</c>.
/// Never starts or installs ComfyUI.
/// </summary>
public sealed class ComfyUiBackend : IDisposable
{
    private readonly ComfyUiStore _store;
    private readonly ComfyUiBackendOptions _o;
    private readonly HttpClient _http;
    private string _lastStatus = BackendStatuses.Unknown;

    public ComfyUiBackend(ComfyUiStore store, ComfyUiBackendOptions? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _o = options ?? new ComfyUiBackendOptions();
        _http = new HttpClient(ComfyUiGuard.CreateHandler(_o.Resolver, _o.ConnectTimeout, _o.OnConnect), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = _o.MaxOutputBytes,
        };
    }

    public event EventHandler? Changed;

    public void Dispose() => _http.Dispose();

    public ComfyUiStoreData Snapshot() => _store.Snapshot();

    public bool HasWorkflows(string kind)
    {
        var data = _store.Snapshot();
        return data.Enabled && data.Workflows.Any(w => w.Kind == kind);
    }

    public IReadOnlyList<StoredComfyUiWorkflow> ListWorkflows(string kind)
    {
        var data = _store.Snapshot();
        return data.Enabled ? data.Workflows.Where(w => w.Kind == kind).ToList() : [];
    }

    public StoredComfyUiWorkflow? FindWorkflow(string modelId, string kind)
    {
        if (!ComfyUiWorkflowHelper.TryExtractWorkflowId(modelId, out var workflowId))
        {
            return null;
        }

        var data = _store.Snapshot();
        if (!data.Enabled)
        {
            return null;
        }

        return data.Workflows.FirstOrDefault(w => w.Id == workflowId && w.Kind == kind);
    }

    /// <summary>Returns the current ComfyUI configuration and imported workflows for the Settings UI.</summary>
    public ComfyUiConfig GetConfig()
    {
        var data = _store.Snapshot();
        return new ComfyUiConfig
        {
            Enabled = data.Enabled,
            Url = data.Url,
            Status = !data.Enabled ? BackendStatuses.Disabled : Volatile.Read(ref _lastStatus),
            Workflows = data.Workflows.Select(ToSummary).ToList(),
        };
    }

    /// <summary>Saves the ComfyUI enabled switch and URL (validated against loopback/LAN rules).</summary>
    public async Task<ComfyUiConfig> SaveConfigAsync(ComfyUiSaveCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var urlText = string.IsNullOrWhiteSpace(command.Url) ? ComfyUiGuard.DefaultUrl : command.Url;
        var address = ComfyUiGuard.Parse(urlText, out var error)
            ?? throw new ApiException(ErrorCodes.InvalidRequest, error ?? "The ComfyUI URL is not valid.", "url");
        try
        {
            await ComfyUiGuard.ResolveAllowedAsync(_o.Resolver, address.Host, ct).ConfigureAwait(false);
        }
        catch (LoopbackRefusedException ex)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, ex.Message, "url");
        }

        _store.Update(d =>
        {
            d.Enabled = command.Enabled;
            d.Url = address.Origin;
        });
        Volatile.Write(ref _lastStatus, command.Enabled ? BackendStatuses.Unknown : BackendStatuses.Disabled);
        Changed?.Invoke(this, EventArgs.Empty);
        return GetConfig();
    }

    /// <summary>Tests whether ComfyUI is reachable at the given (or saved) URL via <c>GET /system_stats</c>.</summary>
    public async Task<ComfyUiTestResult> TestConnectionAsync(string? urlOverride, CancellationToken ct)
    {
        var data = _store.Snapshot();
        var urlText = string.IsNullOrWhiteSpace(urlOverride) ? data.Url : urlOverride;
        var address = ComfyUiGuard.Parse(urlText, out var error);
        if (address is null)
        {
            return new ComfyUiTestResult { Reachable = false, Status = BackendStatuses.Error, Message = error };
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, address.Resolve("/system_stats"));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_o.TestTimeout);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                Volatile.Write(ref _lastStatus, BackendStatuses.Error);
                return new ComfyUiTestResult { Reachable = false, Status = BackendStatuses.Error, Message = $"HTTP {(int)resp.StatusCode}" };
            }

            Volatile.Write(ref _lastStatus, BackendStatuses.Running);
            return new ComfyUiTestResult { Reachable = true, Status = BackendStatuses.Running };
        }
        catch (LoopbackRefusedException ex)
        {
            Volatile.Write(ref _lastStatus, BackendStatuses.Error);
            return new ComfyUiTestResult { Reachable = false, Status = BackendStatuses.Error, Message = ex.Message };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            if (ct.IsCancellationRequested)
            {
                throw;
            }

            Volatile.Write(ref _lastStatus, BackendStatuses.NotRunning);
            return new ComfyUiTestResult { Reachable = false, Status = BackendStatuses.NotRunning };
        }
    }

    /// <summary>Validates and imports a ComfyUI API-format workflow as a named generation engine.</summary>
    public ComfyUiConfig ImportWorkflow(ComfyUiImportCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var name = BackendText.Clean(command.Name, BackendProfileValidator.MaxNameLength);
        if (name.Length == 0)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Enter a name for the workflow.", "name");
        }

        var kind = command.Kind == ModelKinds.Video ? ModelKinds.Video : ModelKinds.Image;
        var requested = command.Mapping is null ? null : new ComfyUiNodeMapping
        {
            PromptNodeId = NullIfBlank(command.Mapping.PromptNodeId),
            NegativeNodeId = NullIfBlank(command.Mapping.NegativeNodeId),
            SeedNodeId = NullIfBlank(command.Mapping.SeedNodeId),
            SizeNodeId = NullIfBlank(command.Mapping.SizeNodeId),
            StepsNodeId = NullIfBlank(command.Mapping.StepsNodeId),
            InputImageNodeId = NullIfBlank(command.Mapping.InputImageNodeId),
        };

        var (normalizedJson, resolvedMapping) = ComfyUiWorkflowHelper.ValidateAndResolve(command.WorkflowJson, requested);

        _store.Update(d =>
        {
            var stem = BackendIds.FromName(name);
            var id = stem;
            for (var n = 2; d.Workflows.Any(w => w.Id == id); n++)
            {
                id = stem + "-" + n.ToString(CultureInfo.InvariantCulture);
            }

            d.Workflows.Add(new StoredComfyUiWorkflow
            {
                Id = id,
                Name = name,
                Kind = kind,
                WorkflowJson = normalizedJson,
                Mapping = resolvedMapping,
                ImportedAt = _o.Time.GetUtcNow(),
            });
        });

        _o.Log?.Invoke($"comfyui workflow imported: {name}");
        Changed?.Invoke(this, EventArgs.Empty);
        return GetConfig();
    }

    /// <summary>Removes an imported ComfyUI workflow by id.</summary>
    public ComfyUiConfig RemoveWorkflow(string? id)
    {
        _store.Update(d =>
        {
            if (d.Workflows.RemoveAll(w => w.Id == id) == 0)
            {
                throw new ApiException(ErrorCodes.NotFound, "Unknown ComfyUI workflow.");
            }
        });

        _o.Log?.Invoke($"comfyui workflow removed: {id}");
        Changed?.Invoke(this, EventArgs.Empty);
        return GetConfig();
    }

    /// <summary>
    /// Executes a workflow on ComfyUI: optionally uploads init image via <c>POST /upload/image</c>,
    /// queues via <c>POST /prompt</c>, polls <c>GET /history/{prompt_id}</c>, and fetches the output via <c>GET /view</c>.
    /// </summary>
    public async Task<ComfyUiOutputFile> RunWorkflowAsync(
        StoredComfyUiWorkflow workflow,
        string clientId,
        string prompt,
        string? negativePrompt,
        long seed,
        int width,
        int height,
        int steps,
        string? initImagePath,
        CancellationToken ct,
        IProgress<GenerationProgress>? progress = null,
        Action<PortalProgressEvent>? portalProgress = null)
    {
        var data = _store.Snapshot();
        var address = ComfyUiGuard.Parse(data.Url, out var error)
            ?? throw new ApiException(ErrorCodes.BackendUnavailable, error ?? "ComfyUI URL is not valid.");

        string? uploadedName = null;
        if (!string.IsNullOrWhiteSpace(initImagePath) && !string.IsNullOrWhiteSpace(workflow.Mapping.InputImageNodeId) &&
            File.Exists(initImagePath))
        {
            uploadedName = await UploadImageAsync(address, initImagePath, ct).ConfigureAwait(false);
        }

        var patched = ComfyUiWorkflowHelper.PatchWorkflow(
            workflow, prompt, negativePrompt, seed, width, height, steps, uploadedName);

        var promptId = await QueuePromptAsync(address, patched, clientId, ct).ConfigureAwait(false);

        using var wsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task? wsTask = null;
        if (progress is not null || portalProgress is not null)
        {
            wsTask = ComfyUiWebSocketProgress.ConnectAndListenAsync(
                address,
                clientId,
                promptId,
                msg =>
                {
                    if (progress is not null && ComfyUiWebSocketProgress.ToGenerationProgress(msg) is { } gp)
                    {
                        progress.Report(gp);
                    }

                    if (portalProgress is not null && ComfyUiWebSocketProgress.ToPortalProgressEvent(msg) is { } pe)
                    {
                        portalProgress(pe);
                    }
                },
                _o.ConnectTimeout,
                wsCts.Token);
        }

        (string Filename, string Subfolder, string Type) output;
        try
        {
            output = await PollHistoryAsync(address, promptId, ct).ConfigureAwait(false);
        }
        finally
        {
            await wsCts.CancelAsync().ConfigureAwait(false);
            if (wsTask is not null)
            {
                try
                {
                    await wsTask.ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }

        return await FetchViewAsync(address, output.Filename, output.Subfolder, output.Type, ct).ConfigureAwait(false);
    }

    private async Task<string> UploadImageAsync(BackendAddress address, string filePath, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
        var fileName = Path.GetFileName(filePath);
        using var content = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(
            fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                ? "image/jpeg"
                : "image/png");
        content.Add(fileContent, "image", fileName);
        content.Add(new StringContent("true"), "overwrite");

        using var req = new HttpRequestMessage(HttpMethod.Post, address.Resolve("/upload/image")) { Content = content };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_o.RequestTimeout);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new ApiException(ErrorCodes.BackendUnavailable, $"ComfyUI image upload failed (HTTP {(int)resp.StatusCode}).");
        }

        var body = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind == JsonValueKind.Object &&
            doc.RootElement.TryGetProperty("name", out var nameEl) &&
            nameEl.ValueKind == JsonValueKind.String &&
            nameEl.GetString() is { Length: > 0 } uploaded)
        {
            return uploaded;
        }

        throw new ApiException(ErrorCodes.BackendUnavailable, "ComfyUI did not return an uploaded image name.");
    }

    private async Task<string> QueuePromptAsync(BackendAddress address, JsonObject patchedWorkflow, string clientId, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["prompt"] = patchedWorkflow,
            ["client_id"] = clientId,
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, address.Resolve("/prompt"))
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_o.RequestTimeout);
        HttpResponseMessage resp;
        try
        {
            resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or LoopbackRefusedException)
        {
            Volatile.Write(ref _lastStatus, BackendStatuses.NotRunning);
            throw new ApiException(ErrorCodes.BackendUnavailable, "ComfyUI is not answering. Start ComfyUI and try again.");
        }

        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, $"ComfyUI rejected the workflow (HTTP {(int)resp.StatusCode}).");
            }

            var body = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("prompt_id", out var idEl) &&
                idEl.ValueKind == JsonValueKind.String &&
                idEl.GetString() is { Length: > 0 } promptId)
            {
                Volatile.Write(ref _lastStatus, BackendStatuses.Running);
                return promptId;
            }

            throw new ApiException(ErrorCodes.BackendUnavailable, "ComfyUI did not return a prompt_id.");
        }
    }

    private async Task<(string Filename, string Subfolder, string Type)> PollHistoryAsync(BackendAddress address, string promptId, CancellationToken ct)
    {
        var deadline = _o.Time.GetUtcNow() + _o.JobTimeout;
        var encodedId = Uri.EscapeDataString(promptId);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (_o.Time.GetUtcNow() > deadline)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, "ComfyUI timed out waiting for the workflow to finish.");
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, address.Resolve("/history/" + encodedId));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_o.RequestTimeout);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(promptId, out var entry) &&
                    entry.ValueKind == JsonValueKind.Object)
                {
                    if (entry.TryGetProperty("status", out var statusEl) &&
                        statusEl.ValueKind == JsonValueKind.Object &&
                        statusEl.TryGetProperty("status_str", out var statusStr) &&
                        string.Equals(statusStr.GetString(), "error", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ApiException(ErrorCodes.BackendUnavailable, "ComfyUI reported an error while running the workflow.");
                    }

                    if (TryFindOutput(entry, out var output))
                    {
                        return output;
                    }
                }
            }

            await Task.Delay(_o.PollInterval, _o.Time, ct).ConfigureAwait(false);
        }
    }

    private static bool TryFindOutput(JsonElement entry, out (string Filename, string Subfolder, string Type) output)
    {
        output = default;
        if (!entry.TryGetProperty("outputs", out var outputs) || outputs.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var nodeProp in outputs.EnumerateObject())
        {
            if (nodeProp.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var arrayName in new[] { "images", "gifs", "videos" })
            {
                if (nodeProp.Value.TryGetProperty(arrayName, out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object &&
                            item.TryGetProperty("filename", out var fn) &&
                            fn.ValueKind == JsonValueKind.String &&
                            fn.GetString() is { Length: > 0 } filename)
                        {
                            var subfolder = item.TryGetProperty("subfolder", out var sf) && sf.ValueKind == JsonValueKind.String
                                ? sf.GetString() ?? ""
                                : "";
                            var type = item.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
                                ? t.GetString() ?? "output"
                                : "output";
                            output = (filename, subfolder, type);
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private async Task<ComfyUiOutputFile> FetchViewAsync(
        BackendAddress address, string filename, string subfolder, string type, CancellationToken ct)
    {
        var query = $"/view?filename={Uri.EscapeDataString(filename)}&subfolder={Uri.EscapeDataString(subfolder)}&type={Uri.EscapeDataString(type)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, address.Resolve(query));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_o.RequestTimeout);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new ApiException(ErrorCodes.BackendUnavailable, $"ComfyUI output download failed (HTTP {(int)resp.StatusCode}).");
        }

        var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        var ext = Path.GetExtension(filename).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".mp4" or ".avi" or ".webp"))
        {
            ext = ".png";
        }
        else if (ext == ".jpeg")
        {
            ext = ".jpg";
        }

        var contentType = ext switch
        {
            ".jpg" => "image/jpeg",
            ".mp4" => "video/mp4",
            ".avi" => "video/x-msvideo",
            ".webp" => "image/webp",
            _ => "image/png",
        };
        return new ComfyUiOutputFile(bytes, ext, contentType);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ComfyUiWorkflowSummary ToSummary(StoredComfyUiWorkflow w) => new()
    {
        Id = w.Id,
        ModelId = ComfyUiWorkflowHelper.ModelIdFor(w.Id),
        Name = w.Name,
        Kind = w.Kind,
        Mapping = new ComfyUiWorkflowMappingDto
        {
            PromptNodeId = w.Mapping.PromptNodeId,
            NegativeNodeId = w.Mapping.NegativeNodeId,
            SeedNodeId = w.Mapping.SeedNodeId,
            SizeNodeId = w.Mapping.SizeNodeId,
            StepsNodeId = w.Mapping.StepsNodeId,
            InputImageNodeId = w.Mapping.InputImageNodeId,
        },
    };
}
