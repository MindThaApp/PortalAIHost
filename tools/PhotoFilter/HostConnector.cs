using Portal.AiHost.Client;
using Portal.AiHost.Contracts;

namespace PhotoFilter;

/// <summary>How to reach the Host.</summary>
internal sealed class ConnectSettings
{
    /// <summary>Host address to use instead of discovery (also read from <c>PORTAL_AI_HOST_URL</c> by the client library).</summary>
    public Uri? HostUrl { get; init; }

    /// <summary>Keep the access token (encrypted for this Windows user) between runs. Off: memory only.</summary>
    public bool PersistToken { get; init; } = true;

    /// <summary>Open the Host if it is installed but not running.</summary>
    public bool StartHost { get; init; } = true;

    public HostAnalyserOptions? AnalyserOptions { get; init; }

    /// <summary>Use this face model of the Host (<c>--face-model</c>). Null: the cache's model if the Host still has it, else the Host's first.</summary>
    public string? FaceModelId { get; init; }

    /// <summary>The <c>id|version</c> of the model the cache was made with.</summary>
    public string? PreferredModelKey { get; set; }

    /// <summary>How long to wait for the user to answer the access question in the Host window.</summary>
    public TimeSpan ApprovalWait { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The "Using the Host at ..." line has been printed.</summary>
    public bool Announced { get; set; }
}

/// <summary>A connected Host: its analyser and the client that owns discovery and the token.</summary>
internal sealed class HostConnection(AiHostClient client, HostFaceAnalyser analyser) : IDisposable
{
    public AiHostClient Client { get; } = client;

    public HostFaceAnalyser Analyser { get; } = analyser;

    public void Dispose()
    {
        Analyser.Dispose();
        Client.Dispose();
    }
}

/// <summary>Finds the Host, gets the user's approval if needed, and checks that face analysis works.</summary>
internal static class HostConnector
{
    public const string AppId = "com.mindthaapp.photofilter";
    public const string AppName = "Photo Filter";

    public static string TokenFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortalPhotoFilter");

    /// <summary>Set to 1 (tests, end-to-end runs) to make the tool talk only to the address it was given, and to refuse to start without one.</summary>
    public const string StrictVariable = "PORTALPHOTOFILTER_STRICT_URL";

    /// <summary>Where to look for the installed Host's discovery file instead of %LOCALAPPDATA%\Packages. Tests only.</summary>
    internal static string? PackagesRootOverride { get; set; }

    /// <summary>Refuses a Host address that is not on this PC, before any network call is made.</summary>
    public static void RequireLoopbackOverride()
    {
        var env = Environment.GetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(env))
        {
            return;
        }

        if (!Uri.TryCreate(env, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !HostFaceAnalyser.IsLoopback(uri))
        {
            throw new RunAbortedException(
                $"The environment variable {ApiInfo.UrlOverrideEnvironmentVariable} does not point to this PC (127.0.0.1). Photo Filter only talks to a Host on this PC, so it stopped before contacting anything. Remove the variable or set it to http://127.0.0.1:<port>.",
                ExitCodes.Usage);
        }
    }

    /// <summary>The Host address that was asked for (--host-url, else the environment variable), or null for normal discovery.</summary>
    public static Uri? ExplicitUrl(ConnectSettings settings)
    {
        if (settings.HostUrl is { } url)
        {
            return url;
        }

        var env = Environment.GetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable);
        return !string.IsNullOrWhiteSpace(env) && Uri.TryCreate(env, UriKind.Absolute, out var parsed) ? parsed : null;
    }

    private static bool Strict => Environment.GetEnvironmentVariable(StrictVariable) == "1";

    /// <summary>With the strict variable set, no address means no run: nothing is contacted.</summary>
    public static void RequireStrictSetup(ConnectSettings settings)
    {
        if (Strict && ExplicitUrl(settings) is null)
        {
            throw new RunAbortedException(
                $"{StrictVariable}=1 is set, so a Host address is required: use --host-url or {ApiInfo.UrlOverrideEnvironmentVariable}. Nothing was contacted.",
                ExitCodes.Usage);
        }
    }

    /// <summary>The Host that was chosen must be the one that was asked for. Throws before anything is sent to another one.</summary>
    public static void RequireChosenEndpoint(ConnectSettings settings, Uri chosen)
    {
        if (ExplicitUrl(settings) is not { } wanted)
        {
            RequireStrictSetup(settings);
            return;
        }

        if (!string.Equals(Root(wanted).AbsoluteUri, Root(chosen).AbsoluteUri, StringComparison.OrdinalIgnoreCase))
        {
            throw new RunAbortedException(
                $"The Host at {Root(chosen)} was chosen, but {Root(wanted)} was asked for. Photo Filter only uses the address it was given, so it stopped before sending anything.",
                ExitCodes.RunFailed);
        }
    }

    private static Uri Root(Uri uri) => new(uri.GetLeftPart(UriPartial.Authority) + "/");

    private static RunAbortedException DidNotAnswer(Uri url) =>
        new($"The Host at {Root(url)} did not answer. Start the portable Host and try again.", ExitCodes.RunFailed);

    /// <summary>GET /host/ping. The answer must come from a Portal AI Host; anything else (or no answer) is null.</summary>
    public static async Task<PingResponse?> PingAsync(Uri baseUri, CancellationToken ct)
    {
        using var http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var response = await http.GetAsync(new Uri(Root(baseUri), "host/ping"), cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var ping = AiHostJson.Deserialize(await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false),
                AiHostJsonContext.Default.PingResponse);
            return ping is not null && ping.Service == ApiInfo.ServiceName ? ping : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException
            && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// When a Host address was given: refuses a strict run without one, asks the Host to ping, stops (exit 6) if nothing that
    /// is a Portal AI Host answers, and prints which Host is used. Nothing is sent to any other Host. Without an address it does nothing.
    /// </summary>
    public static async Task AnnounceAsync(ConnectSettings settings, TextWriter log, CancellationToken ct)
    {
        RequireStrictSetup(settings);
        if (ExplicitUrl(settings) is not { } url || settings.Announced)
        {
            return;
        }

        var ping = await PingAsync(url, ct).ConfigureAwait(false) ?? throw DidNotAnswer(url);
        await AnnounceLineAsync(settings, log, url, ping).ConfigureAwait(false);
    }

    private static async Task AnnounceLineAsync(ConnectSettings settings, TextWriter log, Uri url, PingResponse ping)
    {
        settings.Announced = true;
        await log.WriteLineAsync($"Using the Host at {Root(url)} (version {ping.HostVersion}). Approve \"{AppName}\" in THAT Host's window.")
            .ConfigureAwait(false);
    }

    public static async Task<HostConnection> ConnectAsync(ConnectSettings settings, TextWriter log, CancellationToken ct)
    {
        RequireLoopbackOverride();
        await AnnounceAsync(settings, log, ct).ConfigureAwait(false);
        var explicitUrl = ExplicitUrl(settings);
        var client = AiHostClient.Create(new AiHostClientOptions
        {
            AppId = AppId,
            AppDisplayName = AppName,
            AppVersion = typeof(HostConnector).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
            AccessReason = "Find your family photos among recovered pictures. Everything stays on this PC.",
            TokenStore = CreateTokenStore(settings.PersistToken),
            DiscoveryOverride = explicitUrl,
            OverrideOnly = explicitUrl is not null, // never fall back to the installed Host's discovery file or the default port
            Discovery = DiscoveryOptions(),
            // an address that was given is never replaced by starting the installed Host
            HostLauncher = settings.StartHost && explicitUrl is null ? null : (_ => Task.FromResult(false)),
        });
        try
        {
            await EnsureReadyAsync(client, settings, explicitUrl, log, ct).ConfigureAwait(false);
            if (client.BaseAddress is not { } address || client.GetBearerToken() is null)
            {
                throw new RunAbortedException("Portal AI Host did not give access.", ExitCodes.HostUnavailable);
            }

            await CheckCapabilitiesAsync(client, ct).ConfigureAwait(false);
            var analyser = new HostFaceAnalyser(address, client.GetBearerToken, settings.AnalyserOptions);
            try
            {
                await analyser.ResolveModelAsync(settings.FaceModelId, settings.PreferredModelKey, ct).ConfigureAwait(false);
            }
            catch
            {
                analyser.Dispose();
                throw;
            }

            return new HostConnection(client, analyser);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static HostDiscoveryOptions DiscoveryOptions() =>
        PackagesRootOverride is { } root
            ? new HostDiscoveryOptions
            {
                PackagesRoot = root,
                PackageFamilyNames = Directory.Exists(root) ? [.. Directory.GetDirectories(root).Select(d => Path.GetFileName(d))] : [],
            }
            : new HostDiscoveryOptions { PackageFamilyNames = HostPackageNames() };

    private static ITokenStore CreateTokenStore(bool persist)
    {
        if (persist && OperatingSystem.IsWindows())
        {
            // Encrypted for the current Windows user; the file is only this tool's own.
            return new DpapiTokenStore(TokenFolder, AppId);
        }

        return new MemoryTokenStore();
    }

    /// <summary>The Host's package folders under %LOCALAPPDATA%\Packages (names only), then the library's defaults.</summary>
    private static List<string> HostPackageNames()
    {
        var names = new List<string>();
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            if (Directory.Exists(root))
            {
                foreach (var dir in Directory.EnumerateDirectories(root, "*PortalAIHost*"))
                {
                    names.Add(Path.GetFileName(dir));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // fall back to the defaults
        }

        names.AddRange(new HostDiscoveryOptions().PackageFamilyNames);
        return names;
    }

    private static async Task EnsureReadyAsync(AiHostClient client, ConnectSettings settings, Uri? explicitUrl, TextWriter log, CancellationToken ct)
    {
        var state = await client.CheckAsync(ct).ConfigureAwait(false);
        if (state is AiHostState.NotInstalled or AiHostState.NotRunning)
        {
            if (explicitUrl is not null)
            {
                throw DidNotAnswer(explicitUrl);
            }

            if (state == AiHostState.NotRunning)
            {
                await log.WriteLineAsync("Portal AI Host is not running. Trying to open it...").ConfigureAwait(false);
                if (await client.TryStartHostAsync(ct).ConfigureAwait(false))
                {
                    state = client.State;
                }
            }

            if (state is AiHostState.NotInstalled or AiHostState.NotRunning)
            {
                throw new RunAbortedException(
                    "Portal AI Host is not running. Open Portal AI Host from the Start menu, wait until its window is ready, and run the command again.",
                    ExitCodes.HostUnavailable);
            }
        }

        // Nothing is sent to a Host that has not answered ping as a Portal AI Host, and it must be the one that was asked for.
        var address = client.BaseAddress ?? throw new RunAbortedException("Portal AI Host did not answer.", ExitCodes.HostUnavailable);
        RequireChosenEndpoint(settings, address);
        var ping = await PingAsync(address, ct).ConfigureAwait(false) ?? throw DidNotAnswer(address);
        if (!settings.Announced)
        {
            await AnnounceLineAsync(settings, log, address, ping).ConfigureAwait(false);
        }

        if (state is AiHostState.NeedsAccess or AiHostState.Denied or AiHostState.Revoked or AiHostState.Unknown)
        {
            await RequestApprovalAsync(client, settings, log, ct).ConfigureAwait(false);
            state = client.State;
        }

        if (state is not (AiHostState.Ready or AiHostState.NoModel))
        {
            throw new RunAbortedException($"Portal AI Host is not ready (state: {state}).", ExitCodes.HostUnavailable);
        }
    }

    private static async Task RequestApprovalAsync(AiHostClient client, ConnectSettings settings, TextWriter log, CancellationToken ct)
    {
        await log.WriteLineAsync(
            $"Portal AI Host will ask you to allow \"{AppName}\". Look for the question in the Host window and choose Allow. Waiting up to {settings.ApprovalWait.TotalSeconds:0} seconds...")
            .ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(settings.ApprovalWait);
        var approved = false;
        try
        {
            for (var round = 0; round < 3 && !approved; round++)
            {
                var result = await client.RequestAccessAsync(wait: true, timeout.Token).ConfigureAwait(false);
                if (result.Status == AuthStatuses.Approved)
                {
                    approved = true;
                }
                else if (result.Status == AuthStatuses.Denied)
                {
                    throw new RunAbortedException(
                        "Access was denied in Portal AI Host. Open the Host, go to Apps, allow \"Photo Filter\" and run again. Nothing was changed.",
                        ExitCodes.HostUnavailable);
                }
                else if (result.Status == "unavailable")
                {
                    throw new RunAbortedException("Portal AI Host stopped answering while waiting for approval.", ExitCodes.HostUnavailable);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new RunAbortedException(
                $"The access question in Portal AI Host was not answered within {settings.ApprovalWait.TotalSeconds:0} seconds. Run the command again and choose Allow in the Host window (the question may still be waiting there), or use --approval-wait <seconds> to wait longer.",
                ExitCodes.HostUnavailable);
        }
        catch (AiHostException ex)
        {
            throw MapAccessError(ex);
        }

        if (!approved)
        {
            throw new RunAbortedException(
                "The access question in Portal AI Host was not answered in time. Run the command again and choose Allow in the Host window.",
                ExitCodes.HostUnavailable);
        }

        await log.WriteLineAsync("Access allowed.").ConfigureAwait(false);
    }

    /// <summary>A Host-side error while asking for access, in words the user can act on.</summary>
    internal static RunAbortedException MapAccessError(AiHostException ex) =>
        ex is AiHostUnavailableException
            ? new("Portal AI Host stopped answering while asking for access. Check that it is running, then run the command again.", ExitCodes.HostUnavailable)
            : ex.Code == ErrorCodes.RateLimited && ex.Message.Contains("already waiting", StringComparison.OrdinalIgnoreCase)
                ? new("An access request from this tool is already waiting in the Host window: allow or deny it, then run again.", ExitCodes.HostUnavailable)
                : ex.Code == ErrorCodes.RateLimited
                    ? new("Portal AI Host has too many access questions open right now. Answer or close them in the Host window, then run again.", ExitCodes.HostUnavailable)
                    : new($"Portal AI Host did not accept the access request ({ex.Code}). Check the Host window, then run the command again.", ExitCodes.HostUnavailable);

    private static async Task CheckCapabilitiesAsync(AiHostClient client, CancellationToken ct)
    {
        HostCapabilities caps;
        try
        {
            caps = await client.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        }
        catch (AiHostException ex)
        {
            throw new RunAbortedException(
                $"Could not read what Portal AI Host can do ({ex.Code}). Check the Host window, then run again.", ExitCodes.HostUnavailable);
        }

        if (!caps.Endpoints.Contains(EndpointNames.FacesAnalyse))
        {
            throw new RunAbortedException(
                "Portal AI Host does not offer face analysis yet (\"faces.analyse\" is not listed). It needs its vision helper, ffmpeg and the face models. "
                + "Open the Host window, install the face models, wait until it says they are ready, then run the command again.",
                ExitCodes.FacesUnavailable);
        }

        if (!caps.Endpoints.Contains(EndpointNames.Uploads))
        {
            throw new RunAbortedException("Portal AI Host does not accept picture uploads (\"uploads\" is not listed).", ExitCodes.FacesUnavailable);
        }
    }
}
