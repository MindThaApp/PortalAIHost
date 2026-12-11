using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;

namespace Portal.AiHost.Core.Backends.A1111;

public sealed class A1111BackendOptions
{
    public IHostResolver Resolver { get; init; } = SystemHostResolver.Instance;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan TestTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan JobTimeout { get; init; } = TimeSpan.FromMinutes(30);
    public TimeSpan CacheFor { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan MissRefreshAfter { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan HealthCheckInterval { get; init; } = TimeSpan.FromSeconds(30);
    public int MaxResponseBytes { get; init; } = 16 * 1024 * 1024;
    public int MaxOutputBytes { get; init; } = 128 * 1024 * 1024;
    public int MaxModels { get; init; } = 500;
    public int RetryAfterMs { get; init; } = 5000;
    public TimeProvider Time { get; init; } = TimeProvider.System;
    public Action<System.Net.IPAddress, int>? OnConnect { get; init; }
    public Action<string>? Log { get; init; }
}

/// <summary>One checkpoint model reported by Automatic1111 / Forge <c>/sdapi/v1/sd-models</c>.</summary>
public sealed record A1111Model(string EngineId, string Title, string ModelName);

/// <summary>Decoded image bytes returned by Automatic1111 / Forge <c>txt2img</c> or <c>img2img</c>.</summary>
public sealed record A1111OutputFile(byte[] Bytes, string Extension, string ContentType);

/// <summary>
/// Automatic1111 / Forge HTTP generation backend: manages the configured URL, discovers checkpoints via
/// <c>GET /sdapi/v1/sd-models</c>, runs <c>POST /sdapi/v1/txt2img</c> and <c>POST /sdapi/v1/img2img</c>,
/// and polls <c>GET /sdapi/v1/progress</c> for live Host progress updates.
/// Never launches or installs Automatic1111 / Forge.
/// </summary>
public sealed class A1111Backend : IDisposable
{
    public const string ModelPrefix = "a1111/";
    public const double DefaultDenoisingStrength = 0.75;

    private readonly A1111Store _store;
    private readonly A1111BackendOptions _o;
    private readonly HttpClient _http;
    private readonly Lock _stateGate = new();
    private readonly CancellationTokenSource _healthCts = new();
    private readonly PeriodicTimer? _healthTimer;
    private readonly Task? _healthLoop;
    private int _disposed;
    private string _lastStatus = BackendStatuses.Unknown;
    private DateTimeOffset? _checkedAt;
    private IReadOnlyList<A1111Model> _models = [];

    public A1111Backend(A1111Store store, A1111BackendOptions? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _o = options ?? new A1111BackendOptions();
        _http = new HttpClient(A1111Guard.CreateHandler(_o.Resolver, _o.ConnectTimeout, _o.OnConnect), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = _o.MaxOutputBytes,
        };
        if (!_store.Snapshot().Enabled)
        {
            _lastStatus = BackendStatuses.Disabled;
        }

        if (_o.HealthCheckInterval > TimeSpan.Zero)
        {
            _healthTimer = new PeriodicTimer(_o.HealthCheckInterval, _o.Time);
            _healthLoop = Task.Run(() => HealthCheckLoopAsync(_healthTimer, _healthCts.Token));
        }
    }

    public event EventHandler? Changed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _healthCts.Cancel();
        _healthTimer?.Dispose();
        _healthCts.Dispose();
        _http.Dispose();
    }

    public A1111StoreData Snapshot() => _store.Snapshot();

    public static bool IsA1111ModelId(string? modelId) =>
        !string.IsNullOrEmpty(modelId) && modelId.StartsWith(ModelPrefix, StringComparison.Ordinal);

    /// <summary>Cached models currently known while enabled and reachable (never hits network).</summary>
    public IReadOnlyList<A1111Model> CachedModels
    {
        get
        {
            if (!_store.Snapshot().Enabled)
            {
                return [];
            }

            lock (_stateGate)
            {
                return _lastStatus == BackendStatuses.Running ? _models : [];
            }
        }
    }

    /// <summary>Returns the current Automatic1111 / Forge configuration and cached models for the Settings UI.</summary>
    public A1111Config GetConfig()
    {
        var data = _store.Snapshot();
        var isRemote = A1111Guard.Parse(data.Url, out _)?.IsRemote ?? false;
        lock (_stateGate)
        {
            var status = !data.Enabled ? BackendStatuses.Disabled : _lastStatus;
            var models = data.Enabled && status == BackendStatuses.Running ? _models : [];
            return new A1111Config
            {
                Enabled = data.Enabled,
                Url = data.Url,
                Status = status,
                ModelCount = models.Count,
                IsRemote = isRemote,
                Models = models.Select(ToSummary).ToList(),
            };
        }
    }

    /// <summary>Saves the Automatic1111 / Forge enabled switch and URL (validated against loopback/LAN rules).</summary>
    public async Task<A1111Config> SaveConfigAsync(A1111SaveCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var urlText = string.IsNullOrWhiteSpace(command.Url) ? A1111Guard.DefaultUrl : command.Url;
        var address = A1111Guard.Parse(urlText, out var error)
            ?? throw new ApiException(ErrorCodes.InvalidRequest, error ?? "The Automatic1111 / Forge URL is not valid.", "url");
        try
        {
            await A1111Guard.ResolveAllowedAsync(_o.Resolver, address.Host, ct).ConfigureAwait(false);
        }
        catch (LoopbackRefusedException ex)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, ex.Message, "url");
        }

        var previous = _store.Snapshot();
        _store.Update(d =>
        {
            d.Enabled = command.Enabled;
            d.Url = address.Origin;
        });

        lock (_stateGate)
        {
            if (!command.Enabled)
            {
                _lastStatus = BackendStatuses.Disabled;
                _checkedAt = null;
            }
            else if (!string.Equals(previous.Url, address.Origin, StringComparison.OrdinalIgnoreCase) || !previous.Enabled)
            {
                _lastStatus = BackendStatuses.Unknown;
                _checkedAt = null;
                _models = [];
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return GetConfig();
    }

    /// <summary>Tests reachability and discovers models via <c>GET /sdapi/v1/sd-models</c>.</summary>
    public async Task<A1111TestResult> TestConnectionAsync(string? urlOverride, CancellationToken ct)
    {
        var data = _store.Snapshot();
        var urlText = string.IsNullOrWhiteSpace(urlOverride) ? data.Url : urlOverride;
        var address = A1111Guard.Parse(urlText, out var error);
        if (address is null)
        {
            return new A1111TestResult
            {
                Reachable = false,
                Status = BackendStatuses.Error,
                ErrorCode = "invalid_url",
                Message = error,
            };
        }

        var updatesSaved = string.IsNullOrWhiteSpace(urlOverride) ||
                           string.Equals(address.Origin, data.Url, StringComparison.OrdinalIgnoreCase);
        var fetch = await FetchModelsAsync(address, ct).ConfigureAwait(false);
        if (updatesSaved)
        {
            ApplyFetchResult(fetch, data.Enabled);
        }

        return new A1111TestResult
        {
            Reachable = fetch.Reachable,
            Status = fetch.Status,
            ModelCount = fetch.Models.Count,
            ErrorCode = fetch.ErrorCode,
            Message = fetch.Message,
            Models = fetch.Models.Select(ToSummary).ToList(),
        };
    }

    /// <summary>Ensures discovered models are up to date (cached for <see cref="A1111BackendOptions.CacheFor"/>). Never throws on offline server.</summary>
    public async Task<IReadOnlyList<A1111Model>> EnsureModelsAsync(CancellationToken ct, bool force = false)
    {
        var data = _store.Snapshot();
        if (!data.Enabled)
        {
            return [];
        }

        var now = _o.Time.GetUtcNow();
        lock (_stateGate)
        {
            if (!force && _checkedAt is { } at && now - at < _o.CacheFor)
            {
                return _lastStatus == BackendStatuses.Running ? _models : [];
            }
        }

        var address = A1111Guard.Parse(data.Url, out _);
        if (address is null)
        {
            return [];
        }

        var fetch = await FetchModelsAsync(address, ct).ConfigureAwait(false);
        ApplyFetchResult(fetch, enabled: true);
        return fetch.Reachable ? fetch.Models : [];
    }

    /// <summary>
    /// Resolves a requested <c>a1111/...</c> engine id for a generation job. Refreshes from <c>/sdapi/v1/sd-models</c>
    /// if the cache is stale or missing the model; throws <see cref="ApiException"/> with <see cref="ErrorCodes.BackendUnavailable"/>
    /// when offline, or <see cref="ErrorCodes.ModelNotInstalled"/> when online but the model does not exist.
    /// </summary>
    public async Task<A1111Model> ResolveModelForJobAsync(string modelId, CancellationToken ct)
    {
        var data = _store.Snapshot();
        if (!data.Enabled)
        {
            throw new ApiException(ErrorCodes.ModelNotInstalled, "Automatic1111 / Forge is turned off.", "model");
        }

        var address = A1111Guard.Parse(data.Url, out var urlError)
            ?? throw new ApiException(ErrorCodes.BackendUnavailable, urlError ?? "Automatic1111 / Forge URL is not valid.");

        A1111Model? found;
        bool needsRefresh;
        var now = _o.Time.GetUtcNow();
        lock (_stateGate)
        {
            found = FindModelLocked(modelId);
            var age = _checkedAt is { } at ? now - at : TimeSpan.MaxValue;
            needsRefresh = age >= _o.CacheFor ||
                           (_lastStatus == BackendStatuses.Running && found is null && age >= _o.MissRefreshAfter) ||
                           _lastStatus != BackendStatuses.Running;
        }

        if (needsRefresh)
        {
            var fetch = await FetchModelsAsync(address, ct).ConfigureAwait(false);
            ApplyFetchResult(fetch, enabled: true);
            if (!fetch.Reachable)
            {
                throw UnavailableException();
            }

            found = FindModel(fetch.Models, modelId);
        }

        if (found is null)
        {
            throw new ApiException(ErrorCodes.ModelNotInstalled, "That Automatic1111 / Forge model was not found.", "model");
        }

        return found;
    }

    /// <summary>
    /// Executes an image generation job against Automatic1111 / Forge via <c>POST /sdapi/v1/txt2img</c> or
    /// <c>POST /sdapi/v1/img2img</c> while polling <c>GET /sdapi/v1/progress</c>.
    /// </summary>
    public async Task<A1111OutputFile> RunGenerationAsync(
        A1111Model model,
        string prompt,
        string? negativePrompt,
        long seed,
        int width,
        int height,
        int steps,
        double cfgScale,
        string? sampler,
        double? denoisingStrength,
        string? initImagePath,
        string? maskImagePath,
        IProgress<GenerationProgress>? progress,
        CancellationToken ct)
    {
        var data = _store.Snapshot();
        var address = A1111Guard.Parse(data.Url, out var urlError)
            ?? throw new ApiException(ErrorCodes.BackendUnavailable, urlError ?? "Automatic1111 / Forge URL is not valid.");

        var isImg2Img = !string.IsNullOrWhiteSpace(initImagePath) && File.Exists(initImagePath);
        var payload = new JsonObject
        {
            ["prompt"] = prompt,
            ["negative_prompt"] = negativePrompt ?? "",
            ["seed"] = seed,
            ["width"] = width,
            ["height"] = height,
            ["steps"] = steps,
            ["cfg_scale"] = cfgScale,
            ["override_settings"] = new JsonObject
            {
                ["sd_model_checkpoint"] = model.Title,
            },
            ["override_settings_restore_afterwards"] = true,
        };

        if (MapSamplerName(sampler) is { } samplerName)
        {
            payload["sampler_name"] = samplerName;
        }

        if (isImg2Img)
        {
            var initBytes = await File.ReadAllBytesAsync(initImagePath!, ct).ConfigureAwait(false);
            payload["init_images"] = new JsonArray(Convert.ToBase64String(initBytes));
            payload["denoising_strength"] = denoisingStrength ?? DefaultDenoisingStrength;
            if (!string.IsNullOrWhiteSpace(maskImagePath) && File.Exists(maskImagePath))
            {
                var maskBytes = await File.ReadAllBytesAsync(maskImagePath, ct).ConfigureAwait(false);
                payload["mask"] = Convert.ToBase64String(maskBytes);
            }
        }

        var endpoint = isImg2Img ? "/sdapi/v1/img2img" : "/sdapi/v1/txt2img";
        progress?.Report(new GenerationProgress(GenerationStages.Sampling, 0, steps, 0));

        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        jobCts.CancelAfter(_o.JobTimeout);
        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(jobCts.Token);
        var pollTask = PollProgressLoopAsync(address, steps, progress, pollCts.Token);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, address.Resolve(endpoint))
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
            };

            HttpResponseMessage resp;
            try
            {
                resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, jobCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or LoopbackRefusedException)
            {
                MarkOffline(BackendStatuses.NotRunning);
                throw UnavailableException();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && jobCts.IsCancellationRequested)
            {
                MarkOffline(BackendStatuses.NotRunning);
                throw new ApiException(ErrorCodes.BackendUnavailable, "Automatic1111 / Forge timed out waiting for the image.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await TryInterruptAsync(address).ConfigureAwait(false);
                throw;
            }

            using (resp)
            {
                if (!resp.IsSuccessStatusCode)
                {
                    MarkOffline(BackendStatuses.Error);
                    throw new ApiException(ErrorCodes.BackendUnavailable,
                        $"Automatic1111 / Forge returned an error (HTTP {(int)resp.StatusCode}).");
                }

                byte[] body;
                try
                {
                    body = await resp.Content.ReadAsByteArrayAsync(jobCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    await TryInterruptAsync(address).ConfigureAwait(false);
                    throw;
                }

                var output = ParseGenerationOutput(body);
                MarkOnline();
                progress?.Report(new GenerationProgress(GenerationStages.Saving, steps, steps, 1.0));
                return output;
            }
        }
        finally
        {
            await pollCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await pollTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        }
    }

    private async Task PollProgressLoopAsync(
        BackendAddress address, int fallbackSteps, IProgress<GenerationProgress>? progress, CancellationToken ct)
    {
        if (progress is null || _o.PollInterval <= TimeSpan.Zero)
        {
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_o.PollInterval, _o.Time, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, address.Resolve("/sdapi/v1/progress?skip_current_image=true"));
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(_o.TestTimeout);
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    continue;
                }

                var body = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
                if (TryParseProgress(body, fallbackSteps, out var update))
                {
                    progress.Report(update);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Best-effort polling; transient read/parse errors must never fail the running generation.
            }
        }
    }

    internal static bool TryParseProgress(byte[] body, int fallbackSteps, out GenerationProgress progress)
    {
        progress = default!;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            double fraction = 0;
            if (doc.RootElement.TryGetProperty("progress", out var progEl) && progEl.ValueKind == JsonValueKind.Number)
            {
                fraction = Math.Clamp(progEl.GetDouble(), 0, 1);
            }

            var step = 0;
            var steps = fallbackSteps;
            if (doc.RootElement.TryGetProperty("state", out var stateEl) && stateEl.ValueKind == JsonValueKind.Object)
            {
                if (stateEl.TryGetProperty("sampling_step", out var stepEl) && stepEl.ValueKind == JsonValueKind.Number)
                {
                    step = Math.Max(0, stepEl.GetInt32());
                }

                if (stateEl.TryGetProperty("sampling_steps", out var stepsEl) && stepsEl.ValueKind == JsonValueKind.Number && stepsEl.GetInt32() > 0)
                {
                    steps = stepsEl.GetInt32();
                }
            }

            if (fraction <= 0 && steps > 0 && step > 0)
            {
                fraction = Math.Clamp((double)step / steps, 0, 1);
            }

            progress = new GenerationProgress(GenerationStages.Sampling, step, steps, fraction);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static A1111OutputFile ParseGenerationOutput(byte[] body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("images", out var imagesEl) ||
                imagesEl.ValueKind != JsonValueKind.Array ||
                imagesEl.GetArrayLength() == 0)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, "Automatic1111 / Forge did not return any generated image.");
            }

            var raw = imagesEl[0].ValueKind == JsonValueKind.String ? imagesEl[0].GetString() : null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, "Automatic1111 / Forge returned an empty image.");
            }

            var comma = raw.IndexOf(',', StringComparison.Ordinal);
            if (raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma >= 0)
            {
                raw = raw[(comma + 1)..];
            }

            byte[] decoded;
            try
            {
                decoded = Convert.FromBase64String(raw.Trim());
            }
            catch (FormatException)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, "Automatic1111 / Forge returned invalid image data.");
            }

            if (decoded.Length == 0)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, "Automatic1111 / Forge returned an empty image.");
            }

            var (ext, contentType) = DetectImageFormat(decoded);
            return new A1111OutputFile(decoded, ext, contentType);
        }
        catch (JsonException)
        {
            throw new ApiException(ErrorCodes.BackendUnavailable, "Automatic1111 / Forge returned an unreadable response.");
        }
    }

    private static (string Extension, string ContentType) DetectImageFormat(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return (".jpg", "image/jpeg");
        }

        if (bytes.Length >= 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
        {
            return (".webp", "image/webp");
        }

        return (".png", "image/png");
    }

    private async Task TryInterruptAsync(BackendAddress address)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, address.Resolve("/sdapi/v1/interrupt"));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            using var _ = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private sealed record FetchOutcome(
        bool Reachable, string Status, IReadOnlyList<A1111Model> Models, string? ErrorCode, string? Message);

    private async Task<FetchOutcome> FetchModelsAsync(BackendAddress address, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, address.Resolve("/sdapi/v1/sd-models"));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_o.TestTimeout);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new FetchOutcome(false, BackendStatuses.Error, [], "http_error", $"HTTP {(int)resp.StatusCode}");
            }

            if (resp.Content.Headers.ContentLength is { } len && len > _o.MaxResponseBytes)
            {
                return new FetchOutcome(false, BackendStatuses.Error, [], "invalid_response",
                    "Automatic1111 / Forge returned a model list that is too large.");
            }

            var body = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            if (body.Length > _o.MaxResponseBytes)
            {
                return new FetchOutcome(false, BackendStatuses.Error, [], "invalid_response",
                    "Automatic1111 / Forge returned a model list that is too large.");
            }

            var models = ParseSdModels(body, _o.MaxModels);
            return new FetchOutcome(true, BackendStatuses.Running, models, null, null);
        }
        catch (LoopbackRefusedException ex)
        {
            return new FetchOutcome(false, BackendStatuses.Error, [], "invalid_url", ex.Message);
        }
        catch (JsonException)
        {
            return new FetchOutcome(false, BackendStatuses.Error, [], "invalid_response",
                "Automatic1111 / Forge returned an unreadable model list.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            if (ct.IsCancellationRequested)
            {
                throw;
            }

            return new FetchOutcome(false, BackendStatuses.NotRunning, [], "offline", null);
        }
    }

    internal static IReadOnlyList<A1111Model> ParseSdModels(byte[] body, int maxModels)
    {
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Expected JSON array from /sdapi/v1/sd-models.");
        }

        var result = new List<A1111Model>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var title = item.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String
                ? titleEl.GetString()?.Trim() ?? ""
                : "";
            var modelName = item.TryGetProperty("model_name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? nameEl.GetString()?.Trim() ?? ""
                : "";

            if (title.Length == 0 && modelName.Length == 0)
            {
                continue;
            }

            if (title.Length == 0)
            {
                title = modelName;
            }

            var displayName = BackendText.Clean(modelName.Length > 0 ? modelName : title, 80);
            if (displayName.Length == 0)
            {
                displayName = "model";
            }

            var stem = MakeSlug(modelName.Length > 0 ? modelName : title);
            var engineId = ModelPrefix + stem;
            for (var n = 2; !usedIds.Add(engineId); n++)
            {
                engineId = ModelPrefix + stem + "-" + n.ToString(CultureInfo.InvariantCulture);
            }

            result.Add(new A1111Model(engineId, title, displayName));
            if (result.Count >= maxModels)
            {
                break;
            }
        }

        return result;
    }

    private static string MakeSlug(string text)
    {
        var sb = new StringBuilder(Math.Min(text.Length, 64));
        foreach (var ch in text.ToLowerInvariant())
        {
            if (ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_')
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }

            if (sb.Length >= 60)
            {
                break;
            }
        }

        var slug = sb.ToString().Trim('-', '.', '_');
        return slug.Length > 0 ? slug : "model";
    }

    private void ApplyFetchResult(FetchOutcome fetch, bool enabled)
    {
        var changed = false;
        lock (_stateGate)
        {
            _checkedAt = _o.Time.GetUtcNow();
            var nextStatus = !enabled ? BackendStatuses.Disabled : fetch.Status;
            if (_lastStatus != nextStatus)
            {
                _lastStatus = nextStatus;
                changed = true;
            }

            if (fetch.Reachable && !_models.SequenceEqual(fetch.Models))
            {
                _models = fetch.Models;
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void MarkOffline(string status)
    {
        var changed = false;
        lock (_stateGate)
        {
            _checkedAt = _o.Time.GetUtcNow();
            if (_lastStatus != status)
            {
                _lastStatus = status;
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void MarkOnline()
    {
        var changed = false;
        lock (_stateGate)
        {
            _checkedAt = _o.Time.GetUtcNow();
            if (_lastStatus != BackendStatuses.Running)
            {
                _lastStatus = BackendStatuses.Running;
                changed = true;
            }
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private A1111Model? FindModelLocked(string modelId) => FindModel(_models, modelId);

    private static A1111Model? FindModel(IReadOnlyList<A1111Model> models, string modelId)
    {
        foreach (var m in models)
        {
            if (string.Equals(m.EngineId, modelId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ModelPrefix + m.Title, modelId, StringComparison.Ordinal) ||
                string.Equals(ModelPrefix + m.ModelName, modelId, StringComparison.OrdinalIgnoreCase))
            {
                return m;
            }
        }

        return null;
    }

    private ApiException UnavailableException() =>
        new(ErrorCodes.BackendUnavailable,
            "Automatic1111 / Forge is not answering. Start it and try again.",
            retryAfterMs: _o.RetryAfterMs);

    private async Task HealthCheckLoopAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    var data = _store.Snapshot();
                    if (!data.Enabled)
                    {
                        continue;
                    }

                    var address = A1111Guard.Parse(data.Url, out _);
                    if (address is null || !address.IsRemote)
                    {
                        continue;
                    }

                    var fetch = await FetchModelsAsync(address, ct).ConfigureAwait(false);
                    ApplyFetchResult(fetch, enabled: true);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static string? MapSamplerName(string? sampler)
    {
        if (string.IsNullOrWhiteSpace(sampler))
        {
            return null;
        }

        return sampler.Trim().ToLowerInvariant() switch
        {
            "euler_a" => "Euler a",
            "euler" => "Euler",
            "heun" => "Heun",
            "dpmpp_2m" or "dpm++2m" => "DPM++ 2M",
            "dpmpp_2s_a" => "DPM++ 2S a",
            "dpmpp_sde" => "DPM++ SDE",
            "ddim" => "DDIM",
            "lms" => "LMS",
            _ => sampler.Trim(),
        };
    }

    private static A1111ModelSummary ToSummary(A1111Model m) => new()
    {
        Title = m.Title,
        ModelName = m.ModelName,
        EngineId = m.EngineId,
    };
}
