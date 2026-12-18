using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Backends.SwarmUi;

public sealed class SwarmUiBackendOptions
{
    public IHostResolver Resolver { get; init; } = SystemHostResolver.Instance;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(4);
    public TimeSpan GenerateTimeout { get; init; } = TimeSpan.FromMinutes(10);
    public int MaxResponseBytes { get; init; } = 4 * 1024 * 1024;
    public int MaxOutputBytes { get; init; } = 64 * 1024 * 1024;
    public int MaxModels { get; init; } = 500;
    public Action<System.Net.IPAddress, int>? OnConnect { get; init; }

    /// <summary>Replaces the network handler (tests only). The loopback guard is skipped when set.</summary>
    public HttpMessageHandler? Handler { get; init; }
}

/// <summary>One image model SwarmUI lists.</summary>
public sealed record SwarmUiModel(string Name);

/// <summary>What one probe found.</summary>
public sealed record SwarmUiProbeResult(SwarmUiProbeOutcome Outcome, IReadOnlyList<SwarmUiModel> Models);

/// <summary>Decoded image bytes returned by SwarmUI. The caller saves them under a unique name in the app's own folder.</summary>
public sealed record SwarmUiOutputFile(byte[] Bytes, string Extension, string ContentType);

/// <summary>
/// SwarmUI HTTP backend. Session: <c>POST /API/GetNewSession</c> (answers <c>session_id</c>). Models:
/// <c>POST /API/ListModels</c> (<c>files[].name</c>). Image: <c>POST /API/GenerateText2Image</c> (answers
/// <c>images[]</c>, relative paths fetched with GET). Never starts or installs SwarmUI and never writes a file itself.
/// </summary>
public sealed partial class SwarmUiBackend : IDisposable
{
    private readonly SwarmUiStore _store;
    private readonly SwarmUiBackendOptions _o;
    private readonly HttpClient _http;
    private readonly Lock _gate = new();
    private SwarmUiProbeResult _last = new(SwarmUiProbeOutcome.NotChecked, []);

    public SwarmUiBackend(SwarmUiStore store, SwarmUiBackendOptions? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _o = options ?? new SwarmUiBackendOptions();
        _http = _o.Handler is { } handler
            ? new HttpClient(handler, disposeHandler: false)
            : new HttpClient(SwarmUiGuard.CreateHandler(_o.Resolver, _o.ConnectTimeout, _o.OnConnect), disposeHandler: true);
        _http.Timeout = Timeout.InfiniteTimeSpan;
    }

    public void Dispose() => _http.Dispose();

    /// <summary>The last probe result, without touching the network.</summary>
    public SwarmUiProbeResult LastProbe
    {
        get
        {
            lock (_gate)
            {
                return _last;
            }
        }
    }

    /// <summary>The card for the current settings and the last probe (never hits the network).</summary>
    public BackendStateCard CurrentCard() => SwarmUiStateModel.Evaluate(BuildFacts(_store.Snapshot(), LastProbe));

    /// <summary>Looks at SwarmUI now and returns its card. Never throws for an offline or wrong server.</summary>
    public async Task<BackendStateCard> RefreshAsync(CancellationToken ct)
    {
        var data = _store.Snapshot();
        var probe = data.Enabled ? await ProbeAsync(data, ct).ConfigureAwait(false) : new SwarmUiProbeResult(SwarmUiProbeOutcome.NotChecked, []);
        lock (_gate)
        {
            _last = probe;
        }

        return SwarmUiStateModel.Evaluate(BuildFacts(data, probe));
    }

    private static SwarmUiFacts BuildFacts(SwarmUiStoreData data, SwarmUiProbeResult probe) =>
        new(data.Enabled, InstallState(data), probe.Outcome, probe.Models.Count);

    /// <summary>"Found" when the chosen folder holds SwarmUI's launcher; "Unknown" when no folder was chosen or the address is another PC.</summary>
    internal static SwarmUiInstall InstallState(SwarmUiStoreData data)
    {
        if (string.IsNullOrWhiteSpace(data.InstallFolder) || SwarmUiGuard.Parse(data.Url, out _) is not { IsRemote: false })
        {
            return SwarmUiInstall.Unknown;
        }

        try
        {
            var folder = data.InstallFolder;
            var found = Directory.Exists(folder) &&
                (File.Exists(Path.Combine(folder, "launch-windows.bat")) || File.Exists(Path.Combine(folder, "launch-linux.sh")));
            return found ? SwarmUiInstall.Found : SwarmUiInstall.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return SwarmUiInstall.Missing;
        }
    }

    public async Task<SwarmUiProbeResult> ProbeAsync(SwarmUiStoreData data, CancellationToken ct)
    {
        var address = SwarmUiGuard.Parse(data.Url, out _);
        if (address is null)
        {
            return new(SwarmUiProbeOutcome.BadAddress, []);
        }

        try
        {
            var session = await NewSessionAsync(address, _o.ProbeTimeout, ct).ConfigureAwait(false);
            if (session is null)
            {
                return new(SwarmUiProbeOutcome.WrongApp, []);
            }

            try
            {
                return new(SwarmUiProbeOutcome.Answered, await ListModelsAsync(address, session, ct).ConfigureAwait(false));
            }
            catch (BackendCallException ex) when (ex.Status != BackendStatuses.NeedsKey)
            {
                return new(SwarmUiProbeOutcome.ModelListFailed, []);
            }
        }
        catch (BackendCallException ex)
        {
            return new(ex.Status switch
            {
                BackendStatuses.NotRunning => SwarmUiProbeOutcome.NoAnswer,
                BackendStatuses.NeedsKey => SwarmUiProbeOutcome.AccessRefused,
                _ => SwarmUiProbeOutcome.WrongApp,
            }, []);
        }
    }

    private async Task<string?> NewSessionAsync(BackendAddress address, TimeSpan timeout, CancellationToken ct)
    {
        var reply = await PostAsync(address, "/API/GetNewSession", new JsonObject(), timeout, ct).ConfigureAwait(false);
        return ReadObject(reply)?["session_id"] is JsonValue v && v.TryGetValue<string>(out var id) && id.Length is > 0 and <= 200 ? id : null;
    }

    private async Task<IReadOnlyList<SwarmUiModel>> ListModelsAsync(BackendAddress address, string session, CancellationToken ct)
    {
        var body = new JsonObject { ["session_id"] = session, ["path"] = "", ["depth"] = 3, ["subtype"] = "Stable-Diffusion" };
        var reply = await PostAsync(address, "/API/ListModels", body, _o.ProbeTimeout, ct).ConfigureAwait(false);
        if (ReadObject(reply)?["files"] is not JsonArray files)
        {
            throw new BackendCallException(BackendStatuses.Error, "bad_reply");
        }

        var models = new List<SwarmUiModel>();
        foreach (var item in files)
        {
            if (item?["name"] is JsonValue n && n.TryGetValue<string>(out var name) && name.Length is > 0 and <= 300 && BackendText.IsDisplaySafe(name))
            {
                models.Add(new SwarmUiModel(name));
                if (models.Count >= _o.MaxModels)
                {
                    break;
                }
            }
        }

        return models;
    }

    /// <summary>
    /// Generates one image. Only runs when the last probe says ready; the model must be one SwarmUI listed. A new session is
    /// opened for each job, so an expired session can never fail a job.
    /// </summary>
    public async Task<SwarmUiOutputFile> GenerateAsync(string model, string prompt, string? negativePrompt, long seed, int width, int height,
        int steps, double cfgScale, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 8000)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The prompt is empty or too long.", "prompt");
        }

        if (width is < 64 or > 4096 || height is < 64 or > 4096 || steps is < 1 or > 200 || cfgScale is < 0 or > 50)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The image size, steps or guidance value is out of range.");
        }

        var card = CurrentCard();
        if (!card.CanUse)
        {
            throw new ApiException(ErrorCodes.BackendUnavailable, card.StatusLine);
        }

        if (!LastProbe.Models.Any(m => string.Equals(m.Name, model, StringComparison.Ordinal)))
        {
            throw new ApiException(ErrorCodes.ModelNotInstalled, "SwarmUI does not list that model.", "model");
        }

        var address = SwarmUiGuard.Parse(_store.Snapshot().Url, out var error)
            ?? throw new ApiException(ErrorCodes.BackendUnavailable, error ?? "The SwarmUI address is not valid.");
        try
        {
            var session = await NewSessionAsync(address, _o.ProbeTimeout, ct).ConfigureAwait(false)
                ?? throw new ApiException(ErrorCodes.BackendUnavailable, "Another app answers on the SwarmUI address.");
            var body = new JsonObject
            {
                ["session_id"] = session,
                ["images"] = 1,
                ["prompt"] = prompt,
                ["negativeprompt"] = negativePrompt ?? "",
                ["model"] = model,
                ["width"] = width,
                ["height"] = height,
                ["steps"] = steps,
                ["cfgscale"] = cfgScale,
                ["seed"] = seed,
            };
            var reply = await PostAsync(address, "/API/GenerateText2Image", body, _o.GenerateTimeout, ct).ConfigureAwait(false);
            var root = ReadObject(reply);
            if (root?["error"] is not null)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, "SwarmUI could not make the image.");
            }

            var path = root?["images"] is JsonArray { Count: > 0 } images && images[0] is JsonValue v && v.TryGetValue<string>(out var p) ? p : null;
            if (path is null || !ImagePath().IsMatch(path) || path.Contains("..", StringComparison.Ordinal))
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, "SwarmUI answered without a usable image.");
            }

            var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            if (extension is not ("png" or "jpg" or "webp"))
            {
                extension = "png";
            }

            var file = await GetAsync(address, "/" + path, ct).ConfigureAwait(false);
            if (file.Body.Length == 0)
            {
                throw new ApiException(ErrorCodes.BackendUnavailable, "SwarmUI answered without a usable image.");
            }

            return new SwarmUiOutputFile(file.Body, extension, extension == "jpg" ? "image/jpeg" : "image/" + extension);
        }
        catch (BackendCallException)
        {
            throw new ApiException(ErrorCodes.BackendUnavailable, "SwarmUI stopped answering while making the image.");
        }
    }

    private async Task<BackendReply> PostAsync(BackendAddress address, string path, JsonObject body, TimeSpan timeout, CancellationToken ct)
    {
        using var request = BackendHttp.Request(HttpMethod.Post, address.Resolve(path), null, System.Text.Encoding.UTF8.GetBytes(body.ToJsonString()));
        var reply = await BackendHttp.SendAsync(_http, request, _o.MaxResponseBytes, timeout, ct).ConfigureAwait(false);
        return reply.Status is >= 200 and < 300 ? reply : throw BackendHttp.StatusFailure(reply.Status);
    }

    private async Task<BackendReply> GetAsync(BackendAddress address, string path, CancellationToken ct)
    {
        using var request = BackendHttp.Request(HttpMethod.Get, address.Resolve(path), null);
        var reply = await BackendHttp.SendAsync(_http, request, _o.MaxOutputBytes, _o.GenerateTimeout, ct).ConfigureAwait(false);
        return reply.Status is >= 200 and < 300 ? reply : throw BackendHttp.StatusFailure(reply.Status);
    }

    private static JsonObject? ReadObject(BackendReply reply)
    {
        try
        {
            return JsonNode.Parse(reply.Body) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^(View|Output)/[A-Za-z0-9/_.\-]{1,200}$", RegexOptions.CultureInvariant)]
    private static partial Regex ImagePath();
}
